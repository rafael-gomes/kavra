using System;
using System.Threading;
using System.Threading.Tasks;

namespace Kavra.Android;

/// <summary>Entrega a URL de retorno do OAuth (recebida pela DropboxAuthActivity) a quem está esperando.</summary>
public static class OAuthRedirectBroker
{
    private static TaskCompletionSource<Uri>? s_pending;

    public static Task<Uri> WaitAsync(Uri redirect, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref s_pending, tcs)?.TrySetCanceled();
        ct.Register(() => tcs.TrySetCanceled(ct));
        return tcs.Task;
    }

    public static void Deliver(Uri callback) => Interlocked.Exchange(ref s_pending, null)?.TrySetResult(callback);
}
