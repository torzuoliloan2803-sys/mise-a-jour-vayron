using Microsoft.UI.Xaml.Controls;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace Vayron_Desktop;

/// <summary>
/// The main content page displayed inside the application window.
/// </summary>
public sealed partial class MainPage : Page
{
    private readonly Microsoft.UI.Xaml.DispatcherTimer _licenseTimer = new() { Interval = TimeSpan.FromSeconds(30) };

    public MainPage()
    {
        InitializeComponent();
        var licenseItem = AppNavigation.MenuItems.OfType<NavigationViewItem>().First(item => Equals(item.Tag, "license"));
        AppNavigation.SelectedItem = licenseItem;
        ContentFrame.Navigate(typeof(LicensePage));
        LicenseGate.AccessGranted += OnAccessGranted;
        _licenseTimer.Tick += (_, _) => { if (!LicenseGate.IsActive) ShowLicenseGate(); };
        _licenseTimer.Start();
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is not string destination) return;
        if (destination != "license" && !LicenseGate.IsActive)
        {
            ShowLicenseGate();
            return;
        }
        var page = destination switch
        {
            "dashboard" => typeof(DashboardPage),
            "optimizations" => typeof(OptimizationsPage),
            "allinone" => typeof(AllInOnePage),
            "console" => typeof(CommandConsolePage),
            "logs" => typeof(LogsPage),
            "games" => typeof(GamesPage),
            "profiles" => typeof(ProfilesPage),
            "diagnostics" => typeof(DiagnosticsPage),
            "energy" => typeof(EnergyPage),
            "memory" => typeof(MemoryPage),
            "processes" => typeof(ProcessesPage),
            "fortnite" => typeof(FortnitePage),
            "license" => typeof(LicensePage),
            _ => null,
        };
        if (page is not null && ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page);
    }

    private void OnAccessGranted()
    {
        if (!DispatcherQueue.HasThreadAccess) { DispatcherQueue.TryEnqueue(OnAccessGranted); return; }
        var dashboard = AppNavigation.MenuItems.OfType<NavigationViewItem>().First(item => Equals(item.Tag, "dashboard"));
        AppNavigation.SelectedItem = dashboard;
        ContentFrame.Navigate(typeof(DashboardPage));
    }

    private void ShowLicenseGate()
    {
        var item = AppNavigation.MenuItems.OfType<NavigationViewItem>().First(entry => Equals(entry.Tag, "license"));
        AppNavigation.SelectedItem = item;
        if (ContentFrame.CurrentSourcePageType != typeof(LicensePage)) ContentFrame.Navigate(typeof(LicensePage));
    }
}
