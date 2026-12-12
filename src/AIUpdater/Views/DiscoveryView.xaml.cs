using AIUpdater.ViewModels.Discovery;
using KeepShell.Bootstrap;
using System.Windows;
using System.Windows.Controls;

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
            if (ComponentList.SelectedItem is { } item) ComponentList.ScrollIntoView(item);
        };
    }

    private void LoadVisiblePage()
    {
        if (IsVisible && DataContext is DiscoveryViewModel page) _ = page.EnsureLoadedAsync();
    }
}
