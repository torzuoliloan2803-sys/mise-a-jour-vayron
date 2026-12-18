using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Vayron.Core.Services;

namespace Vayron_Desktop;

public sealed partial class AccountPage : Page
{
    private readonly AppApiClient _api = new();

    public AccountPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAccountAsync();
    }

    private async Task LoadAccountAsync()
    {
        var token = AppSession.Token;
        if (string.IsNullOrWhiteSpace(token))
        {
            StatusText.Text = "Connecte ton compte Discord depuis la section Licence.";
            LicenseGate.Revoke();
            return;
        }

        StatusText.Text = "Actualisation des informations…";
        try
        {
            var hardware = await Task.Run(() => new HardwareIdService().Read());
            using var licenseCheck = await _api.CheckLicenseAsync(token, hardware.Sha256);
            using var doc = await _api.GetMeAsync(token);
            var root = doc.RootElement;
            var user = root.GetProperty("user");
            var id = user.GetProperty("id").GetString() ?? "";
            var username = user.GetProperty("username").GetString() ?? "Discord";
            var avatar = user.TryGetProperty("avatar", out var av) ? av.GetString() : null;
            DiscordNameText.Text = username;
            DiscordIdText.Text = "ID : " + id;

            if (!string.IsNullOrWhiteSpace(avatar) && !string.IsNullOrWhiteSpace(id))
            {
                var image = new BitmapImage(new Uri("https://cdn.discordapp.com/avatars/" + id + "/" + avatar + ".png?size=128"));
                DiscordAvatar.Source = image;
            }

            var roles = new List<string>();
            if (root.TryGetProperty("roles", out var roleArray) && roleArray.ValueKind == System.Text.Json.JsonValueKind.Array)
            {
                foreach (var role in roleArray.EnumerateArray())
                {
                    if (role.TryGetProperty("name", out var roleName) && roleName.GetString() is { Length: > 0 } name)
                        roles.Add("• " + name);
                }
            }
            RolesList.ItemsSource = roles.Count > 0 ? roles : new[] { "Aucun rôle récupéré (ou bot non disponible)." };
            var connected = root.TryGetProperty("discord_connected", out var dc) && dc.ValueKind == System.Text.Json.JsonValueKind.True;
            ConnectionText.Text = connected ? "● Discord connecté" : "● Membre Discord introuvable";
            ConnectionText.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                Windows.UI.Color.FromArgb(255, connected ? (byte)84 : (byte)255, connected ? (byte)214 : (byte)120, connected ? (byte)160 : (byte)120));

            var blocked = root.TryGetProperty("blacklisted", out var bl) && bl.ValueKind == System.Text.Json.JsonValueKind.True;
            if (blocked)
            {
                LicenseStatusText.Text = "Accès bloqué";
                LicenseExpiryText.Text = "Contacte le support VAYRON si tu penses qu’il s’agit d’une erreur.";
                LicenseGate.Revoke();
            }
            else if (root.TryGetProperty("license", out var license))
            {
                var status = license.TryGetProperty("status", out var st) ? st.GetString() : "inactive";
                var type = license.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                LicenseStatusText.Text = status == "active" ? "● Active · " + (type ?? "licence") : "● " + (status ?? "Inactive");
                var expiry = license.TryGetProperty("expires_at", out var ex) ? ex.GetString() : null;
                if (DateTimeOffset.TryParse(expiry, out var date))
                {
                    LicenseExpiryText.Text = "Expiration : " + date.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
                    if (status == "active") LicenseGate.Activate(date);
                }
                else
                {
                    LicenseExpiryText.Text = status == "active" ? "Aucune date d’expiration" : "Aucune licence active.";
                    if (status == "active") LicenseGate.Activate(null);
                    else LicenseGate.Revoke();
                }
            }
            StatusText.Text = "Compte actualisé.";
        }
        catch (AppApiException ex) when (ex.ErrorCode == "unauthorized")
        {
            AppSession.SignOut();
            LicenseGate.Revoke();
            StatusText.Text = "Session expirée. Reconnecte Discord depuis la section Licence.";
        }
        catch (AppApiException ex) when (ex.ErrorCode is "blacklisted" or "device_mismatch" or "device_binding_required" or "not_activated" or "license_required")
        {
            LicenseGate.Revoke();
            LicenseStatusText.Text = "Accès refusé · " + ex.ErrorCode;
            StatusText.Text = "La licence ou cet appareil n’est plus autorisé.";
        }
        catch (Exception ex) { StatusText.Text = "Impossible d’actualiser le compte : " + ex.Message; }
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await LoadAccountAsync();

    private async void OnSignOut(object sender, RoutedEventArgs e)
    {
        var token = AppSession.Token;
        if (!string.IsNullOrWhiteSpace(token))
        {
            try { await _api.LogoutAsync(token); } catch { }
        }
        AppSession.SignOut();
        LicenseGate.Revoke();
        StatusText.Text = "Compte Discord déconnecté.";
        if (Frame is not null) Frame.Navigate(typeof(LicensePage));
    }
}
