using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class ProcessesPage : Page
{
    private readonly DispatcherQueueTimer _timer;
    public ProcessMonitorViewModel PageViewModel { get; } = new();

    public ProcessesPage()
    {
        InitializeComponent();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(4);
        _timer.Tick += async (_, _) => await PageViewModel.RefreshAsync();
        Loaded += async (_, _) => { await PageViewModel.RefreshAsync(); _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await PageViewModel.RefreshAsync();
}
