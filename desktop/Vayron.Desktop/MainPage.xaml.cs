using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron.Core.Services;

namespace Vayron_Desktop;

public sealed partial class MainPage : Page
{
    private readonly Microsoft.UI.Xaml.DispatcherTimer _licenseTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly AppApiClient _api = new();
    private readonly HardwareIdService _hardware = new();

    public MainPage()
    {
        InitializeComponent();

        var licenseItem = FindItem("license");
        AppNavigation.SelectedItem = licenseItem;
        ContentFrame.Navigate(typeof(LicensePage));

        LicenseGate.AccessGranted += OnAccessGranted;
        LicenseGate.AccessRevoked += OnAccessRevoked;

        _licenseTimer.Tick += async (_, _) => await CheckCurrentLicenseAsync();
        _licenseTimer.Start();

        _ = RestoreSessionAsync();
    }

    private NavigationViewItem FindItem(string tag)
        => AppNavigation.MenuItems.OfType<NavigationViewItem>()
            .First(item => Equals(item.Tag, tag));

    private void OnSelectionChanged(
        NavigationView sender,
        NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is not string destination)
            return;

        if (LicenseGate.IsActive)
        {
            var accountItem = AppNavigation.MenuItems
                .OfType<NavigationViewItem>()
                .FirstOrDefault(item =>
                    Equals(item.Tag, "license") ||
                    Equals(item.Tag, "account"));

            if (accountItem is not null)
            {
                accountItem.Content = "Compte";
                accountItem.Tag = "account";
            }

            if (destination == "license")
            {
                if (accountItem is not null)
                    AppNavigation.SelectedItem = accountItem;

                ContentFrame.Navigate(typeof(AccountPage));
                return;
            }
        }

        if (destination is not "license" && !LicenseGate.IsActive)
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
            "account" => typeof(AccountPage),
            "staff" => typeof(StaffPage),
            _ => null,
        };

        if (page is not null &&
            ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page);
        }
    }

    private void OnAccessGranted()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(OnAccessGranted);
            return;
        }

        var accountItem = FindItem("license");
        accountItem.Content = "Compte";
        accountItem.Tag = "account";

        var dashboard = FindItem("dashboard");
        AppNavigation.SelectedItem = dashboard;
        ContentFrame.Navigate(typeof(DashboardPage));

        _ = UpdateStaffAccessAsync();
    }

    private void OnAccessRevoked()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            DispatcherQueue.TryEnqueue(OnAccessRevoked);
            return;
        }

        var accountItem = AppNavigation.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(item =>
                Equals(item.Tag, "account") ||
                Equals(item.Tag, "license"));

        if (accountItem is not null)
        {
            accountItem.Content = "Licence VAYRON";
            accountItem.Tag = "license";
        }

        var staff = FindItem("staff");
        staff.Visibility = Visibility.Collapsed;

        ShowLicenseGate();
    }

    private async Task RestoreSessionAsync()
    {
        var token = AppSession.Token;

        if (string.IsNullOrWhiteSpace(token))
            return;

        try
        {
            var hardware = await Task.Run(_hardware.Read);

            using var check = await _api.CheckLicenseAsync(
                token, hardware.Sha256);

            using var doc = await _api.GetMeAsync(token);

            var root = doc.RootElement;

            if (root.TryGetProperty("blacklisted", out var blocked) &&
                blocked.ValueKind == System.Text.Json.JsonValueKind.True)
            {
                AppSession.SignOut();
                LicenseGate.Revoke();
                return;
            }

            if (!root.TryGetProperty("license", out var license))
                return;

            var status = license.TryGetProperty("status", out var st)
                ? st.GetString()
                : null;

            if (status != "active")
                return;

            DateTimeOffset? expiry = null;

            if (license.TryGetProperty("expires_at", out var ex) &&
                DateTimeOffset.TryParse(ex.GetString(), out var parsed))
            {
                expiry = parsed;
            }

            LicenseGate.Activate(expiry);
        }
        catch (AppApiException ex)
            when (ex.ErrorCode == "unauthorized")
        {
            AppSession.SignOut();
        }
        catch
        {
        }
    }

    private async Task CheckCurrentLicenseAsync()
    {
        if (!LicenseGate.IsActive)
        {
            ShowLicenseGate();
            return;
        }

        var token = AppSession.Token;

        if (string.IsNullOrWhiteSpace(token))
        {
            LicenseGate.Revoke();
            return;
        }

        try
        {
            var hardware = await Task.Run(_hardware.Read);

            using var check = await _api.CheckLicenseAsync(
                token, hardware.Sha256);
        }
        catch (AppApiException ex)
            when (ex.ErrorCode is
                "blacklisted" or
                "device_mismatch" or
                "device_binding_required" or
                "unauthorized" or
                "not_activated" or
                "license_required")
        {
            if (ex.ErrorCode == "unauthorized")
                AppSession.SignOut();

            LicenseGate.Revoke();
        }
        catch
        {
            // Une panne réseau temporaire ne coupe pas la session locale.
        }
    }

    private async Task UpdateStaffAccessAsync()
    {
        var token = AppSession.Token;
        var item = FindItem("staff");

        if (string.IsNullOrWhiteSpace(token))
        {
            item.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            using var response = await _api.StaffGetAsync(
                token, "/staff/access");

            if (DispatcherQueue.HasThreadAccess)
                item.Visibility = Visibility.Visible;
            else
                DispatcherQueue.TryEnqueue(
                    () => item.Visibility = Visibility.Visible);
        }
        catch
        {
            if (DispatcherQueue.HasThreadAccess)
                item.Visibility = Visibility.Collapsed;
            else
                DispatcherQueue.TryEnqueue(
                    () => item.Visibility = Visibility.Collapsed);
        }
    }

    private void ShowLicenseGate()
    {
        var item = AppNavigation.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(entry =>
                Equals(entry.Tag, "license") ||
                Equals(entry.Tag, "account"));

        if (item is null)
            return;

        item.Content = "Licence VAYRON";
        item.Tag = "license";

        AppNavigation.SelectedItem = item;

        if (ContentFrame.CurrentSourcePageType != typeof(LicensePage))
            ContentFrame.Navigate(typeof(LicensePage));
    }
}