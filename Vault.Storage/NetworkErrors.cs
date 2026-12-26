using System.Net;
using System.Net.Sockets;

namespace Vault.Storage;

/// <summary>
/// Reconhece falhas de rede (sem internet, DNS, tempo esgotado) venham de onde vierem. No Android o HttpClient não
/// lança só <see cref="HttpRequestException"/>: aparece <see cref="WebException"/> ("Connection failure") ou
/// exceções Java (<c>Java.Net.UnknownHostException</c>...), que não herdam de nenhuma exceção do .NET.
/// </summary>
public static class NetworkErrors
{
    public static bool IsNetworkFailure(Exception? ex, CancellationToken ct = default)
    {
        for (var e = ex; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case HttpRequestException or WebException or SocketException or TimeoutException:
                    return true;
                case TaskCanceledException when !ct.IsCancellationRequested: // timeout do HttpClient
                    return true;
                case OperationCanceledException:
                    return false;
            }
            var name = e.GetType().FullName ?? "";
            if (name.StartsWith("Java.Net.", StringComparison.Ordinal) ||
                name.StartsWith("Javax.Net.", StringComparison.Ordinal) ||
                name == "Java.IO.IOException")
                return true;
        }
        return false;
    }
}
