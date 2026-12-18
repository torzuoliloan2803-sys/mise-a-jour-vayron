using CommunityToolkit.Mvvm.ComponentModel;
using System.Text.Json;
using Vayron_Desktop;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public sealed partial class LicenseViewModel : ObservableObject
{
    private readonly AppApiClient _api = new();
    private readonly HardwareIdService _hardware = new();
    private string _licenseKey = "";
    private string _status = "Connecte ton compte Discord pour continuer.";
    private string _discordStatus = "Discord non connecté.";
    private string _userCode = "";
    private string _verificationUrl = "";
    private string _device = "Identifiant de l’appareil non lu.";
    private string _discordName = "";
    private string _licenseText = "Aucune licence active.";
    private bool _privacyAccepted;
    private bool _isBusy;
    private bool _isDiscordConnected;

    public string LicenseKey { get => _licenseKey; set => SetProperty(ref _licenseKey, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string DiscordStatus { get => _discordStatus; private set => SetProperty(ref _discordStatus, value); }
    public string UserCode { get => _userCode; private set => SetProperty(ref _userCode, value); }
    public string VerificationUrl { get => _verificationUrl; private set => SetProperty(ref _verificationUrl, value); }
    public string Device { get => _device; private set => SetProperty(ref _device, value); }
    public string DiscordName { get => _discordName; private set => SetProperty(ref _discordName, value); }
    public string LicenseText { get => _licenseText; private set => SetProperty(ref _licenseText, value); }
    public bool PrivacyAccepted { get => _privacyAccepted; set => SetProperty(ref _privacyAccepted, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public bool IsDiscordConnected { get => _isDiscordConnected; private set => SetProperty(ref _isDiscordConnected, value); }

    public async Task<string?> BeginDiscordLoginAsync()
    {
        if (IsBusy) return null;
        if (!PrivacyAccepted) { Status = "Coche d’abord l’accord de confidentialité : l’empreinte SHA-256 sera envoyée pour lier la session à cet appareil."; return null; }
        IsBusy = true;
        try
        {
            Status = "Lecture de l’empreinte de l’appareil…";
            var hardware = await Task.Run(_hardware.Read);
            _boundHwid = hardware.Sha256;
            Device = hardware.SourceDescription;
            Status = "Préparation de la connexion Discord…";
            var start = await _api.StartDiscordLoginAsync(_boundHwid!);
            _deviceCode = start.DeviceCode;
            UserCode = start.UserCode;
            VerificationUrl = start.VerificationUrl;
            DiscordStatus = "En attente de l’autorisation Discord.";
            Status = "Ouvre la page Discord, vérifie le code affiché puis autorise VAYRON.";
            _ = CompleteDiscordLoginAsync(start.Interval, start.ExpiresIn);
            return start.VerificationUrl;
        }
        catch (Exception ex)
        {
            Status = FriendlyException(ex);
            return null;
        }
        finally { IsBusy = false; }
    }

    private string? _deviceCode;
    private string? _boundHwid;
    private DateTimeOffset? _licenseExpiry;

    private async Task CompleteDiscordLoginAsync(int interval, int expiresIn)
    {
        var end = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(expiresIn, 30, 900));
        while (DateTimeOffset.UtcNow < end && !string.IsNullOrWhiteSpace(_deviceCode))
        {
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(interval, 2, 10)));
            try
            {
                var poll = await _api.PollDiscordLoginAsync(_deviceCode);
                if (poll.Status == "pending") continue;
                if (poll.Status == "blacklisted")
                {
                    DiscordStatus = "Compte bloqué par le staff VAYRON.";
                    Status = "Ce compte ne peut pas utiliser l’application.";
                    _deviceCode = null;
                    return;
                }
                if (poll.Status != "ok" || string.IsNullOrWhiteSpace(poll.Token))
                {
                    DiscordStatus = "Connexion annulée ou expirée.";
                    Status = "Relance la connexion Discord pour réessayer.";
                    _deviceCode = null;
                    return;
                }
                AppSession.Token = poll.Token;
                DiscordName = poll.Username ?? "Compte Discord connecté";
                IsDiscordConnected = true;
                DiscordStatus = "Connecté : " + DiscordName;
                Status = "Compte Discord connecté. Tu peux maintenant activer ta licence.";
                _deviceCode = null;
                await RefreshAccountAsync();
                return;
            }
            catch (Exception ex)
            {
                DiscordStatus = "Connexion en cours…";
                Status = FriendlyException(ex);
            }
        }
        if (!string.IsNullOrWhiteSpace(_deviceCode))
        {
            _deviceCode = null;
            DiscordStatus = "Code expiré.";
            Status = "Le code de connexion a expiré. Recommence.";
        }
    }

    public async Task RefreshAccountAsync()
    {
        var token = AppSession.Token;
        if (string.IsNullOrWhiteSpace(token)) return;
        try
        {
            using var doc = await _api.GetMeAsync(token);
            var root = doc.RootElement;
            if (root.TryGetProperty("user", out var user))
            {
                var username = user.TryGetProperty("username", out var name) ? name.GetString() : null;
                var id = user.TryGetProperty("id", out var idValue) ? idValue.GetString() : null;
                DiscordName = (username ?? "Discord") + (string.IsNullOrWhiteSpace(id) ? "" : " · " + id);
                IsDiscordConnected = true;
                DiscordStatus = "Compte Discord connecté.";
            }
            if (root.TryGetProperty("blacklisted", out var blacklisted) && blacklisted.ValueKind == JsonValueKind.True)
            {
                LicenseGate.Revoke();
                LicenseText = "Compte ou appareil blacklisté.";
                Status = "Accès refusé par le staff VAYRON.";
                return;
            }
            if (root.TryGetProperty("license", out var license))
            {
                var status = license.TryGetProperty("status", out var st) ? st.GetString() : "inactive";
                var type = license.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                DateTimeOffset? expiry = null;
                if (license.TryGetProperty("expires_at", out var ex) && DateTimeOffset.TryParse(ex.GetString(), out var parsed)) expiry = parsed;
                LicenseText = status == "active"
                    ? "Licence active · " + (type ?? "type inconnu") + (expiry.HasValue ? " · expire le " + expiry.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : " · sans expiration")
                    : "Licence : " + (status ?? "inactive");
                _licenseExpiry = expiry;
                if (status == "active")
                {
                    var hardware = await Task.Run(_hardware.Read);
                    using var check = await _api.CheckLicenseAsync(token, hardware.Sha256);
                    LicenseGate.Activate(expiry);
                }
                else { LicenseGate.Revoke(); }
            }
        }
        catch (AppApiException ex) when (ex.ErrorCode == "unauthorized")
        {
            AppSession.SignOut();
            IsDiscordConnected = false;
            DiscordName = "";
            DiscordStatus = "Session expirée. Reconnecte Discord.";
        }
        catch (AppApiException ex) when (ex.ErrorCode is "blacklisted" or "device_mismatch" or "device_binding_required")
        {
            LicenseGate.Revoke();
            Status = FriendlyException(ex);
            LicenseText = "Accès refusé.";
        }
        catch (Exception ex) { Status = FriendlyException(ex); }
    }

    public async Task ActivateAsync()
    {
        if (IsBusy) return;
        if (string.IsNullOrWhiteSpace(AppSession.Token))
        {
            Status = "Connecte d’abord ton compte Discord.";
            return;
        }
        if (!PrivacyAccepted)
        {
            Status = "Confirme l’envoi de la clé et de l’empreinte hashée.";
            return;
        }
        IsBusy = true;
        try
        {
            Status = "Lecture de l’empreinte de l’appareil…";
            var device = await Task.Run(_hardware.Read);
            Device = device.SourceDescription;
            Status = "Activation de la licence sur VAYRON…";
            using var result = await _api.ActivateLicenseAsync(AppSession.Token!, LicenseKey, device.Sha256, Environment.MachineName);
            await RefreshAccountAsync();
            if (!LicenseGate.IsActive)
            {
                Status = "Le serveur n’a pas confirmé une licence active.";
                return;
            }
            Status = "Licence activée avec succès. Bienvenue sur VAYRON.";
        }
        catch (AppApiException ex)
        {
            Status = ex.ErrorCode switch
            {
                "invalid_key" => "Clé de licence inconnue.",
                "not_owner" => "Cette clé est déjà liée à un autre compte Discord.",
                "hwid_mismatch" => "Cette licence est liée à un autre appareil.",
                "expired" => "Cette licence a expiré.",
                "revoked" => "Cette licence a été révoquée.",
                "blacklisted" => "Ce compte ou cet appareil est blacklisté.",
                "device_mismatch" => "Cette session Discord est liée à un autre appareil. Reconnecte Discord sur ce PC.",
                "device_binding_required" => "Reconnecte Discord pour lier la session à cet appareil.",
                _ => "Activation refusée : " + ex.ErrorCode
            };
        }
        catch (Exception ex) { Status = FriendlyException(ex); }
        finally { IsBusy = false; }
    }

    private static string FriendlyException(Exception ex) => ex switch
    {
        HttpRequestException => "Le serveur VAYRON est inaccessible. Vérifie la connexion puis réessaie.",
        TaskCanceledException => "Le serveur VAYRON ne répond pas. Réessaie dans un instant.",
        AppApiException api => api.ErrorCode switch
        {
            "blacklisted" => "Ce compte ou cet appareil est blacklisté.",
            "device_binding_required" => "Reconnecte Discord pour lier la session à cet appareil.",
            "device_mismatch" => "Cette session est liée à un autre appareil. Reconnecte Discord ici.",
            _ => "Erreur API VAYRON : " + api.ErrorCode
        },
        _ => ex.Message
    };
}
