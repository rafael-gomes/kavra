using System.Net;
using System.Text;

namespace Vault.Storage.Dropbox;

/// <summary>
/// Desktop: escuta o redirect do OAuth em http://localhost:PORTA/... e devolve a URL recebida.
/// No Android o retorno virá por um esquema de URL do app, não por isto.
/// </summary>
public static class LoopbackCallbackListener
{
    public static async Task<Uri> WaitForCallbackAsync(Uri redirectUri, CancellationToken ct)
    {
        if (!redirectUri.IsLoopback || redirectUri.Scheme != Uri.UriSchemeHttp)
            throw new ArgumentException("O redirect precisa ser http://localhost:PORTA/...", nameof(redirectUri));

        var prefix = redirectUri.GetLeftPart(UriPartial.Path);
        if (!prefix.EndsWith('/')) prefix += "/";

        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();
        await using var _ = ct.Register(listener.Stop);

        while (true)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }

            var url = ctx.Request.Url!;
            // Ignora pedidos que não sejam o callback (ex.: /favicon.ico).
            if (!url.AbsolutePath.TrimEnd('/').Equals(redirectUri.AbsolutePath.TrimEnd('/'), StringComparison.Ordinal))
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                continue;
            }

            var html = "<!doctype html><meta charset=utf-8><title>Kavra</title>"
                       + "<p style='font-family:sans-serif'>Pronto. Pode fechar esta aba e voltar ao Kavra.</p>";
            var bytes = Encoding.UTF8.GetBytes(html);
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
            ctx.Response.Close();
            return url;
        }
    }
}
