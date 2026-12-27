using System.Net.Sockets;

namespace Vault.Core.Browser;

/// <summary>
/// Escuta o socket local (Unix domain socket; no Windows também) onde o host nativo da extensão se conecta e entrega
/// cada conexão ao <see cref="BrowserServer"/>. Só aceita conexões do mesmo usuário: no Linux a pasta do socket é
/// 0700; no Windows ela fica dentro do perfil do usuário.
/// </summary>
public sealed class BrowserListener : IDisposable
{
    private readonly Socket _socket;
    private readonly Func<Stream, CancellationToken, Task> _serve;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public string Path { get; }

    private BrowserListener(string path, Socket socket, Func<Stream, CancellationToken, Task> serve)
    {
        Path = path;
        _socket = socket;
        _serve = serve;
    }

    /// <summary>Pasta/arquivo padrão do socket: <c>$XDG_RUNTIME_DIR/Kavra/browser.sock</c> (Linux) ou a pasta de dados.</summary>
    public static string DefaultPath()
    {
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        var dir = OperatingSystem.IsWindows() || string.IsNullOrEmpty(runtime)
            ? AppPaths.DataDirectory
            : System.IO.Path.Combine(runtime, AppPaths.AppFolderName);
        return System.IO.Path.Combine(dir, "browser.sock");
    }

    /// <summary>
    /// Começa a escutar em <paramref name="path"/>. Devolve null se já há outro Kavra escutando ali (não rouba o socket).
    /// Um arquivo de socket velho, de um app que fechou sem limpar, é removido.
    /// </summary>
    public static BrowserListener? TryStart(string path, BrowserServer server) => TryStart(path, server.ServeAsync);

    /// <summary>
    /// Escuta para um navegador isolado (Flatpak), que não consegue abrir o Kavra como host nativo: a ponte dele só copia bytes, e o
    /// papel do host (<see cref="NativeHostBridge"/>) é feito aqui, ligado ao socket normal em <paramref name="appPath"/>.
    /// Pareamento e autenticação são os mesmos.
    /// </summary>
    public static BrowserListener? TryStartRelay(string path, string appPath) =>
        TryStart(path, (stream, ct) => new NativeHostBridge(stream, stream, c => ConnectAsync(appPath, c)).RunAsync(ct));

    private static BrowserListener? TryStart(string path, Func<Stream, CancellationToken, Task> serve)
    {
        var dir = System.IO.Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        if (File.Exists(path))
        {
            if (IsAlive(path)) return null;
            File.Delete(path);
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            socket.Bind(new UnixDomainSocketEndPoint(path));
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            socket.Listen(8);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
        var listener = new BrowserListener(path, socket, serve);
        listener._loop = Task.Run(listener.AcceptLoopAsync);
        return listener;
    }

    private static bool IsAlive(string path)
    {
        try
        {
            using var probe = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            probe.Connect(new UnixDomainSocketEndPoint(path));
            return true;
        }
        catch (SocketException) { return false; }
    }

    /// <summary>Conecta ao socket do app (usado pelo host nativo).</summary>
    public static async Task<Stream> ConnectAsync(string path, CancellationToken ct = default)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            Socket client;
            try { client = await _socket.AcceptAsync(_cts.Token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            _ = Task.Run(async () =>
            {
                try
                {
                    await using var stream = new NetworkStream(client, ownsSocket: true);
                    await _serve(stream, _cts.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or System.Security.Cryptography.CryptographicException
                                               or InvalidDataException or ObjectDisposedException)
                {
                    // Conexão encerrada, adulterada ou fora do protocolo: só descarta. Nada disso vai para log (pode ter segredo).
                }
            });
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _socket.Dispose();
        try { File.Delete(Path); } catch (IOException) { }
    }
}
