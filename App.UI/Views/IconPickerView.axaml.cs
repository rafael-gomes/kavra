using System;
using Avalonia.Controls;
using Kavra.ViewModels;

namespace Kavra.Views;

public partial class IconPickerView : UserControl
{
    private MainViewModel? _vm;

    public IconPickerView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_vm is not null) _vm.FaviconDownloaded -= OnFaviconDownloaded;
            _vm = DataContext as MainViewModel;
            if (_vm is not null) _vm.FaviconDownloaded += OnFaviconDownloaded;
        };
    }

    /// <summary>O ícone do site chegou: volta ao topo, onde está a prévia.</summary>
    private void OnFaviconDownloaded(object? sender, EventArgs e) => this.FindControl<ScrollViewer>("Scroller")?.ScrollToHome();
}
