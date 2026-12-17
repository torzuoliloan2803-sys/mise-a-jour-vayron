using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class GamesPage : Page
{
    public GamesViewModel PageViewModel { get; } = new();
    public GamesPage() { InitializeComponent(); Loaded += async (_, _) => await PageViewModel.RefreshAsync(); }
    private async void OnRefresh(object sender, RoutedEventArgs e) => await PageViewModel.RefreshAsync();
}
