using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class MemoryPage : Page
{
    public MemoryViewModel PageViewModel { get; } = new();

    public MemoryPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await PageViewModel.RefreshAsync();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await PageViewModel.RefreshAsync();
}
