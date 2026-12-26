using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Kavra.Controls;

namespace App.UI.Tests;

/// <summary>O Avalonia copia a seleção para a "seleção primária" do Linux no OnPointerReleased: nessa hora ela precisa estar vazia.</summary>
public sealed class PrimarySelectionGuardTests
{
    private sealed class ProbeBox : TextBox
    {
        protected override Type StyleKeyOverride => typeof(TextBox);
        public string? AtRelease;
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { AtRelease = SelectedText; base.OnPointerReleased(e); }
    }

    private sealed class ProbeSecret : SecretText
    {
        public string? AtRelease;
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { AtRelease = SelectedText; base.OnPointerReleased(e); }
    }

    private static void Drag(Window w, Control c)
    {
        w.Show();
        Dispatcher.UIThread.RunJobs();
        var y = c.Bounds.Height / 2;
        var from = c.TranslatePoint(new Point(14, y), w)!.Value;
        var to = c.TranslatePoint(new Point(120, y), w)!.Value;
        w.MouseDown(from, MouseButton.Left);
        w.MouseMove(to, RawInputModifiers.LeftMouseButton);
        w.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Selecionar_senha_revelada_com_o_mouse_nao_a_publica_e_mantem_a_selecao()
    {
        var secret = new ProbeSecret { Secret = "segredo-de-teste-bem-comprido", Width = 300, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        Drag(new Window { Width = 400, Height = 100, Content = secret }, secret);
        Assert.Equal("", secret.AtRelease ?? "");
        Assert.False(string.IsNullOrEmpty(secret.SelectedText));

        var box = new ProbeBox { Text = "segredo-de-teste-bem-comprido", Width = 300, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        Drag(new Window { Width = 400, Height = 100, Content = box }, box);
        Assert.Equal("", box.AtRelease ?? "");
        Assert.False(string.IsNullOrEmpty(box.SelectedText));
    }
}
