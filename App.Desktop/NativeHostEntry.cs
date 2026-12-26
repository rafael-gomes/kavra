using System;
using System.Threading.Tasks;
using Vault.Core.Browser;

namespace Kavra.Desktop;

/// <summary>
/// Modo <c>--native-host</c>: sem janela, só repassa as mensagens da extensão ao app aberto. Nada pode ir para o stdout
/// além do protocolo (o navegador lê o stdout como mensagens), então não há log aqui.
/// </summary>
internal static class NativeHostEntry
{
    public static int Run()
    {
        var path = BrowserListener.DefaultPath();
        var bridge = new NativeHostBridge(Console.OpenStandardInput(), Console.OpenStandardOutput(),
            ct => BrowserListener.ConnectAsync(path, ct));
        try
        {
            Task.Run(() => bridge.RunAsync()).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException or System.IO.InvalidDataException)
        {
            return 1;
        }
    }
}
