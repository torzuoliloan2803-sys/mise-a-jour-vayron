using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class LicensePage : Page
{
    public LicenseViewModel ViewModel { get; } = new();
    public LicensePage() { InitializeComponent(); DataContext = ViewModel; }
    private void OnKeyChanged(object sender, RoutedEventArgs e) => ViewModel.LicenseKey = LicenseKeyBox.Password;
    private async void OnCheck(object sender, RoutedEventArgs e) => await ViewModel.CheckAsync();
    private async void OnOpenTicketServer(object sender, RoutedEventArgs e)
    {
        if (Uri.TryCreate(ViewModel.SupportUrl, UriKind.Absolute, out var uri)) await Launcher.LaunchUriAsync(uri);
    }
}
