using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using Vayron_Desktop.ViewModels;

namespace Vayron_Desktop;

public sealed partial class LicensePage : Page
{
    public LicenseViewModel ViewModel { get; } = new();
    public LicensePage()
    {
        InitializeComponent();
        DataContext = ViewModel;
        _ = ViewModel.RefreshAccountAsync();
    }

    private void OnKeyChanged(object sender, RoutedEventArgs e) => ViewModel.LicenseKey = LicenseKeyBox.Password;
    private async void OnCheck(object sender, RoutedEventArgs e) => await ViewModel.ActivateAsync();

    private async void OnConnectDiscord(object sender, RoutedEventArgs e)
    {
        var url = await ViewModel.BeginDiscordLoginAsync();
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri)) await Launcher.LaunchUriAsync(uri);
    }

    private async void OnOpenTicketServer(object sender, RoutedEventArgs e)
    {
        if (Uri.TryCreate("https://discord.com/channels/1576729627114741881", UriKind.Absolute, out var uri))
            await Launcher.LaunchUriAsync(uri);
    }
}
