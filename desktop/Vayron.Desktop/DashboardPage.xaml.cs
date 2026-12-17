using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class DashboardPage : Page
{
    private readonly DispatcherQueueTimer _timer;
    public DashboardViewModel PageViewModel { get; } = new();

    public DashboardPage()
    {
        InitializeComponent();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(2);
        _timer.Tick += async (_, _) => await PageViewModel.RefreshAsync();
        Loaded += async (_, _) => { await PageViewModel.RefreshAsync(refreshInventory: true); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private async void OnRefresh(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => await PageViewModel.RefreshAsync(refreshInventory: true);
}
