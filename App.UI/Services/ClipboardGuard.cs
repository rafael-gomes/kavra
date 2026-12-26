using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Kavra.Services;

/// <summary>
/// Copia texto para a área de transferência e limpa depois de um tempo, mas só se o conteúdo
/// ainda for o que nós copiamos (não apaga algo que o usuário copiou depois).
/// Guarda apenas o hash do texto copiado, nunca o texto.
/// </summary>
public sealed class ClipboardGuard(Func<IUiServices?> ui, TimeProvider time)
{
    public static readonly TimeSpan DefaultClearAfter = TimeSpan.FromSeconds(20);

    private byte[]? _copiedHash;
    private CancellationTokenSource? _pending;

    public TimeSpan ClearAfter { get; set; } = DefaultClearAfter;

    public async Task CopyAsync(string text)
    {
        if (ui() is not { } services) return;
        await services.SetClipboardTextAsync(text);
        _copiedHash = Hash(text);

        _pending?.Cancel();
        if (ClearAfter <= TimeSpan.Zero) return; // limpeza desligada nas configurações
        var cts = _pending = new CancellationTokenSource();
        _ = ClearLaterAsync(cts.Token);
    }

    /// <summary>Limpa agora se o conteúdo ainda for nosso (usado ao bloquear/fechar).</summary>
    public async Task ClearIfOursAsync()
    {
        _pending?.Cancel();
        if (_copiedHash is null || ui() is not { } services) return;
        var current = await services.GetClipboardTextAsync();
        if (current is not null && CryptographicOperations.FixedTimeEquals(Hash(current), _copiedHash))
            await services.ClearClipboardAsync();
        _copiedHash = null;
    }

    private async Task ClearLaterAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(ClearAfter, time, ct);
            await ClearIfOursAsync();
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static byte[] Hash(string s) => SHA256.HashData(Encoding.UTF8.GetBytes(s));
}
