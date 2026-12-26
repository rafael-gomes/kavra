using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Kavra.Services;

namespace Kavra.Desktop.MacOS;

/// <summary>
/// Touch ID pelo LocalAuthentication (<c>LAContext</c>), chamado pelo runtime do Objective-C sem código nativo próprio.
/// O <c>evaluatePolicy:localizedReason:reply:</c> pede um bloco (closure) do Objective-C: montado à mão em
/// <see cref="Authenticate"/>. Política 1 = só biometria; 2 = biometria ou senha do usuário do Mac.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
internal sealed unsafe class MacBiometricPrompt : IBiometricPrompt
{
    private const long PolicyBiometrics = 1;
    private const long PolicyBiometricsOrPassword = 2;
    private const long ErrorBiometryNotEnrolled = -7;

    public static MacBiometricPrompt? TryCreate()
    {
        if (!OperatingSystem.IsMacOS()) return null;
        try
        {
            NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
            NativeLibrary.Load("/System/Library/Frameworks/LocalAuthentication.framework/LocalAuthentication");
            return ObjC.GetClass("LAContext") == IntPtr.Zero ? null : new MacBiometricPrompt();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    public QuickUnlockState GetState()
    {
        // Chamado por bindings da interface: qualquer falha aqui vira "sem suporte", nunca derruba o app.
        try
        {
            var ctx = NewContext();
            try
            {
                IntPtr error = IntPtr.Zero;
                if (ObjC.SendBool(ctx, ObjC.Sel("canEvaluatePolicy:error:"), PolicyBiometrics, &error) != 0)
                    return QuickUnlockState.Available;
                var code = error == IntPtr.Zero ? 0 : ObjC.SendLong(error, ObjC.Sel("code"));
                return code == ErrorBiometryNotEnrolled ? QuickUnlockState.NotEnrolled : QuickUnlockState.Unsupported;
            }
            finally { ObjC.Release(ctx); }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return QuickUnlockState.Unsupported;
        }
    }

    public Task<bool> AuthenticateAsync(string reason, bool strongOnly)
    {
        try { return Authenticate(reason, strongOnly); }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return Task.FromResult(false); // sem prompt: segue com a senha digitada
        }
    }

    private static IntPtr NewContext() => ObjC.Send(ObjC.Send(ObjC.GetClass("LAContext"), ObjC.Sel("alloc")), ObjC.Sel("init"));

    // Layout de um bloco do Objective-C (Block_layout da libclosure) com um campo extra no fim para o nosso GCHandle.
    [StructLayout(LayoutKind.Sequential)]
    private struct Block
    {
        public IntPtr Isa;
        public int Flags;
        public int Reserved;
        public IntPtr Invoke;
        public IntPtr Descriptor;
        public IntPtr Handle; // GCHandle do TaskCompletionSource + o contexto a liberar
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor
    {
        public ulong Reserved;
        public ulong Size;
    }

    private sealed record Pending(TaskCompletionSource<bool> Tcs, IntPtr Context);

    private static Task<bool> Authenticate(string reason, bool strongOnly)
    {
        var ctx = NewContext();
        // Sem o botão "Inserir senha" no modo só-biometria (um toque nele chamaria o reply com erro de fallback).
        if (strongOnly) ObjC.Send(ctx, ObjC.Sel("setLocalizedFallbackTitle:"), ObjC.NSString(""));

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle = GCHandle.Alloc(new Pending(tcs, ctx));

        // Bloco "de pilha" sem helpers de cópia: o Block_copy do LocalAuthentication copia os bytes (inclusive o Handle).
        var descriptor = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
        descriptor->Size = (ulong)sizeof(Block);
        var block = (Block*)NativeMemory.AllocZeroed((nuint)sizeof(Block));
        block->Isa = ObjC.StackBlockClass;
        block->Invoke = (IntPtr)(delegate* unmanaged[Cdecl]<Block*, byte, IntPtr, void>)&OnReply;
        block->Descriptor = (IntPtr)descriptor;
        block->Handle = GCHandle.ToIntPtr(handle);

        var policy = strongOnly ? PolicyBiometrics : PolicyBiometricsOrPassword;
        // O LocalAuthentication copia o bloco para o heap; os nossos bytes podem ser liberados quando o reply chegar.
        ObjC.SendEvaluate(ctx, ObjC.Sel("evaluatePolicy:localizedReason:reply:"), policy, ObjC.NSString(reason), (IntPtr)block);
        return tcs.Task.ContinueWith(t =>
        {
            NativeMemory.Free(block);
            NativeMemory.Free(descriptor);
            return t.Result;
        }, TaskScheduler.Default);
    }

    // Chamado numa fila privada do sistema. Não pode lançar exceção (derrubaria o processo).
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnReply(Block* self, byte success, IntPtr error)
    {
        var handle = GCHandle.FromIntPtr(self->Handle);
        try
        {
            var pending = (Pending)handle.Target!;
            ObjC.Release(pending.Context);
            pending.Tcs.TrySetResult(success != 0);
        }
        catch
        {
            // sem ter como avisar: o Task fica sem resultado, melhor que derrubar o app
        }
        finally { handle.Free(); }
    }
}

/// <summary>Chamadas mínimas ao runtime do Objective-C (libobjc). Em arm64 e x86_64 o objc_msgSend tipado serve.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
internal static unsafe class ObjC
{
    private const string Lib = "/usr/lib/libobjc.dylib";

    [DllImport(Lib, EntryPoint = "objc_getClass")] private static extern IntPtr objc_getClass(string name);
    [DllImport(Lib, EntryPoint = "sel_registerName")] private static extern IntPtr sel_registerName(string name);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr msg(IntPtr self, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern IntPtr msg(IntPtr self, IntPtr sel, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern long msgLong(IntPtr self, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern int msgInt(IntPtr self, IntPtr sel);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern byte msgBool(IntPtr self, IntPtr sel, long policy, IntPtr* error);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] private static extern void msgEvaluate(IntPtr self, IntPtr sel, long policy, IntPtr reason, IntPtr block);

    public static IntPtr GetClass(string name) => objc_getClass(name);
    public static IntPtr Sel(string name) => sel_registerName(name);
    public static IntPtr Send(IntPtr self, IntPtr sel) => msg(self, sel);
    public static IntPtr Send(IntPtr self, IntPtr sel, IntPtr arg) => msg(self, sel, arg);
    public static int SendInt(IntPtr self, IntPtr sel) => msgInt(self, sel);
    public static long SendLong(IntPtr self, IntPtr sel) => msgLong(self, sel);
    public static byte SendBool(IntPtr self, IntPtr sel, long policy, IntPtr* error) => msgBool(self, sel, policy, error);
    public static void SendEvaluate(IntPtr self, IntPtr sel, long policy, IntPtr reason, IntPtr block) =>
        msgEvaluate(self, sel, policy, reason, block);
    public static void Release(IntPtr obj) { if (obj != IntPtr.Zero) msg(obj, Sel("release")); }

    /// <summary>NSString autoliberada (stringWithUTF8String:).</summary>
    public static IntPtr NSString(string s)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(s + "\0");
        fixed (byte* p = bytes) return msg(GetClass("NSString"), Sel("stringWithUTF8String:"), (IntPtr)p);
    }

    /// <summary>Texto de um NSString/CFString (null se o objeto é nulo).</summary>
    public static string? ToManaged(IntPtr nsString) =>
        nsString == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(msg(nsString, Sel("UTF8String")));

    /// <summary>Endereço de <c>_NSConcreteStackBlock</c> (o "isa" dos blocos de pilha).</summary>
    public static readonly IntPtr StackBlockClass =
        System.Runtime.InteropServices.NativeLibrary.GetExport(
            System.Runtime.InteropServices.NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteStackBlock");
}
