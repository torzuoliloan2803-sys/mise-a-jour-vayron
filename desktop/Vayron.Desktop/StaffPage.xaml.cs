using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Vayron.Core.Services;

namespace Vayron_Desktop;

public sealed partial class StaffPage : Page
{
    private readonly AppApiClient _api = new();
    private readonly DispatcherTimer _chatTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private long _lastMessageId;
    private bool _isOwner;

    public StaffPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _chatTimer.Tick += async (_, _) => await LoadChatAsync();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await LoadAccessAsync();
        await LoadChatAsync();
        _chatTimer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => _chatTimer.Stop();

    private string? Token => AppSession.Token;

    private async Task LoadAccessAsync()
    {
        if (string.IsNullOrWhiteSpace(Token))
        {
            StaffStatus.Text = "Session Discord absente. Reconnecte-toi.";
            return;
        }
        try
        {
            using var doc = await _api.StaffGetAsync(Token!, "/staff/access");
            var root = doc.RootElement;
            _isOwner = root.TryGetProperty("owner", out var owner) && owner.ValueKind == System.Text.Json.JsonValueKind.True;
            var canManageRoles = root.TryGetProperty("permissions", out var permissions)
                && permissions.EnumerateArray().Any(permission => permission.GetString() == "members.roles");
            RoleControlsPanel.Visibility = canManageRoles ? Visibility.Visible : Visibility.Collapsed;
            OwnerPanel.Visibility = _isOwner ? Visibility.Visible : Visibility.Collapsed;
            StaffStatus.Text = _isOwner ? "Accès Owner / Co-owner confirmé." : "Accès staff confirmé. Les actions Owner sont masquées.";
            if (_isOwner) { await LoadBlacklistAsync(); await LoadStaffRolesAsync(); }
        }
        catch (Exception ex)
        {
            StaffStatus.Text = "Accès refusé ou API indisponible : " + ex.Message;
        }
    }

    private async void OnSearchMember(object sender, RoutedEventArgs e)
    {
        var id = TargetUserId.Text.Trim();
        if (string.IsNullOrWhiteSpace(Token) || id.Length < 15) return;
        try
        {
            using var doc = await _api.StaffGetAsync(Token!, "/staff/users/" + Uri.EscapeDataString(id));
            var root = doc.RootElement;
            var user = root.GetProperty("user");
            var name = user.GetProperty("username").GetString();
            var roles = root.GetProperty("roles").EnumerateArray()
                .Select(role => role.TryGetProperty("name", out var n) ? n.GetString() : null)
                .Where(name => !string.IsNullOrWhiteSpace(name));
            TargetUserInfo.Text = name + " · " + id + Environment.NewLine + "Rôles : " + (string.Join(", ", roles));
        }
        catch (Exception ex) { TargetUserInfo.Text = "Recherche impossible : " + ex.Message; }
    }

    private async void OnAddRole(object sender, RoutedEventArgs e) => await ChangeRoleAsync("add");
    private async void OnRemoveRole(object sender, RoutedEventArgs e) => await ChangeRoleAsync("remove");

    private async Task ChangeRoleAsync(string action)
    {
        if (string.IsNullOrWhiteSpace(Token)) return;
        var id = TargetUserId.Text.Trim();
        var roleId = TargetRoleId.Text.Trim();
        try
        {
            using var doc = await _api.StaffPostAsync(Token!, "/staff/users/" + Uri.EscapeDataString(id) + "/roles",
                new { role_id = roleId, action });
            TargetUserInfo.Text = "Rôle " + (action == "add" ? "ajouté" : "retiré") + ".";
        }
        catch (Exception ex) { TargetUserInfo.Text = "Modification refusée : " + ex.Message; }
    }

    private async Task LoadStaffRolesAsync()
    {
        if (!_isOwner || string.IsNullOrWhiteSpace(Token)) return;
        try
        {
            using var doc = await _api.StaffGetAsync(Token!, "/staff/permissions/roles");
            var roles = doc.RootElement.GetProperty("roles").EnumerateArray()
                .Where(role => role.TryGetProperty("app_staff", out var enabled) && enabled.ValueKind == System.Text.Json.JsonValueKind.True)
                .Select(role => (role.TryGetProperty("title", out var title) ? title.GetString() : "Rôle") + " · " + role.GetProperty("role_id").GetString());
            StaffRolesText.Text = string.Join(Environment.NewLine, roles);
            if (string.IsNullOrWhiteSpace(StaffRolesText.Text)) StaffRolesText.Text = "Aucun rôle supplémentaire autorisé.";
        }
        catch (Exception ex) { StaffRolesText.Text = "Impossible de charger les rôles : " + ex.Message; }
    }

    private async void OnBlacklist(object sender, RoutedEventArgs e)
    {
        if (!_isOwner || string.IsNullOrWhiteSpace(Token)) return;
        var confirmation = new ContentDialog
        {
            Title = "Confirmer la blacklist",
            Content = "Cette action bloque le compte et/ou le HWID et révoque les licences associées. La suppression de la blacklist ne réactive pas automatiquement les licences.",
            PrimaryButtonText = "Blacklister",
            CloseButtonText = "Annuler",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        if (await confirmation.ShowAsync() != ContentDialogResult.Primary) return;
        try
        {
            using var doc = await _api.StaffPostAsync(Token!, "/staff/blacklist", new
            {
                user_id = BlacklistUserId.Text.Trim(),
                hwid = BlacklistHwid.Text.Trim(),
                reason = BlacklistReason.Text.Trim()
            });
            var root = doc.RootElement;
            var revoked = root.TryGetProperty("revoked_licenses", out var count) ? count.GetInt32() : 0;
            var failures = root.TryGetProperty("revoke_failures", out var fail) ? fail.GetInt32() : 0;
            BlacklistStatus.Text = "Blacklist appliquée. Licences révoquées : " + revoked + (failures > 0 ? " · échecs de révocation : " + failures : "");
            await LoadBlacklistAsync();
        }
        catch (Exception ex) { BlacklistStatus.Text = "Blacklist refusée : " + ex.Message; }
    }

    private async Task LoadBlacklistAsync()
    {
        if (!_isOwner || string.IsNullOrWhiteSpace(Token)) return;
        try
        {
            using var doc = await _api.StaffGetAsync(Token!, "/staff/blacklist");
            var lines = new List<string>();
            foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray())
            {
                var id = item.GetProperty("id").GetInt32();
                var user = item.TryGetProperty("user_id", out var uid) ? uid.GetString() : null;
                var hwid = item.TryGetProperty("hwid", out var h) ? h.GetString() : null;
                var reason = item.TryGetProperty("reason", out var why) ? why.GetString() : null;
                lines.Add("#" + id + " · " + (user ?? "HWID") + (string.IsNullOrWhiteSpace(hwid) ? "" : " · " + hwid[..Math.Min(12, hwid.Length)] + "…") + " · " + reason);
            }
            BlacklistItems.ItemsSource = lines;
        }
        catch (Exception ex) { BlacklistStatus.Text = "Chargement blacklist impossible : " + ex.Message; }
    }

    private async void OnRemoveBlacklist(object sender, RoutedEventArgs e)
    {
        if (!_isOwner || string.IsNullOrWhiteSpace(Token)) return;
        try
        {
            using var doc = await _api.StaffDeleteAsync(Token!, "/staff/blacklist/" + Uri.EscapeDataString(BlacklistEntryId.Text.Trim()));
            BlacklistStatus.Text = "Entrée retirée.";
            await LoadBlacklistAsync();
        }
        catch (Exception ex) { BlacklistStatus.Text = "Suppression refusée : " + ex.Message; }
    }

    private async void OnEnableStaffRole(object sender, RoutedEventArgs e) => await SetStaffRoleAsync(true);
    private async void OnDisableStaffRole(object sender, RoutedEventArgs e) => await SetStaffRoleAsync(false);

    private async Task SetStaffRoleAsync(bool enabled)
    {
        if (!_isOwner || string.IsNullOrWhiteSpace(Token)) return;
        try
        {
            using var doc = await _api.StaffPostAsync(Token!, "/staff/permissions/roles",
                new { role_id = PermissionRoleId.Text.Trim(), enabled });
            BlacklistStatus.Text = enabled ? "Ce rôle peut maintenant ouvrir le panel staff." : "L’accès panel a été retiré à ce rôle.";
            await LoadStaffRolesAsync();
        }
        catch (Exception ex) { BlacklistStatus.Text = "Modification des permissions refusée : " + ex.Message; }
    }

    private async Task LoadChatAsync()
    {
        if (string.IsNullOrWhiteSpace(Token)) return;
        try
        {
            using var doc = await _api.StaffGetAsync(Token!, "/staff/chat?after=" + _lastMessageId);
            foreach (var message in doc.RootElement.GetProperty("messages").EnumerateArray())
            {
                var id = message.GetProperty("id").GetInt64();
                var username = message.TryGetProperty("username", out var user) ? user.GetString() : "Staff";
                var text = message.GetProperty("message").GetString() ?? "";
                ChatItems.Children.Add(new TextBlock
                {
                    Text = "[" + DateTimeOffset.FromUnixTimeMilliseconds(message.GetProperty("created_at").GetInt64()).ToLocalTime().ToString("HH:mm") + "] " + username + " : " + text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 202, 211, 224))
                });
                _lastMessageId = Math.Max(_lastMessageId, id);
            }
        }
        catch { }
    }

    private async void OnSendChat(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Token) || string.IsNullOrWhiteSpace(ChatInput.Text)) return;
        try
        {
            using var doc = await _api.StaffPostAsync(Token!, "/staff/chat", new { message = ChatInput.Text.Trim() });
            ChatInput.Text = "";
            await LoadChatAsync();
        }
        catch (Exception ex) { StaffStatus.Text = "Envoi du message impossible : " + ex.Message; }
    }
}
