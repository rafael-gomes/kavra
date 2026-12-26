using Avalonia;
using Avalonia.Headless;
using Kavra;

[assembly: AvaloniaTestApplication(typeof(App.UI.Tests.TestAppBuilder))]

namespace App.UI.Tests;

public static class TestAppBuilder
{
    // Skia de verdade (não o desenho headless) para poder salvar capturas da tela.
    public static AppBuilder BuildAvaloniaApp()
    {
        // Animações desligadas: as capturas não podem sair no meio de uma transição.
        Kavra.Controls.Motion.ForcedOff = true;
        return AppBuilder.Configure<Kavra.App>()
            .UseSkia()
            .WithKavraFonts()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
