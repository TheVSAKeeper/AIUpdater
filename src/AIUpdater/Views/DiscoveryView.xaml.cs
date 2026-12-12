using AIUpdater.ViewModels.Discovery;
using KeepShell.Bootstrap;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AIUpdater.Views;

public partial class DiscoveryView : UserControl, IView<DiscoveryViewModel>
{
    public DiscoveryView()
    {
        InitializeComponent();
        Loaded += (_, _) => LoadVisiblePage();
        IsVisibleChanged += (_, _) => LoadVisiblePage();
        ComponentList.SelectionChanged += (_, _) =>
        {
            DetailsScroll.ScrollToTop();
            ShowSelection();
        };
        ComponentList.SizeChanged += (_, _) => ShowSelection();
    }

    private DispatcherOperation? _scroll;

    private void ShowSelection()
    {
        if (_scroll?.Status == DispatcherOperationStatus.Pending) return;
        _scroll = Dispatcher.InvokeAsync(() =>
        {
            if (ComponentList.IsVisible && ComponentList.SelectedItem is { } item)
                ComponentList.ScrollIntoView(item);
        }, DispatcherPriority.Loaded);
    }

    private void LoadVisiblePage()
    {
        if (IsVisible && DataContext is DiscoveryViewModel page) _ = page.EnsureLoadedAsync();
    }
}
