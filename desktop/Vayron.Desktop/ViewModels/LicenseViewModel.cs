using CommunityToolkit.Mvvm.ComponentModel;
using Vayron_Desktop;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public sealed partial class LicenseViewModel : ObservableObject
{
    private readonly LicenseApiClient _client = new();
    private readonly HardwareIdService _hardware = new();
    private string _siteAddress = LicenseApiClient.DefaultServiceAddress;
    private string _licenseKey = "";
    private string _status = "Entre ta clé. VAYRON vérifiera la licence et le rôle client Discord lié à son compte.";
    private string _device = "Identifiant de l’appareil non lu.";
    private string _supportUrl = "https://discord.com/channels/1576729627114741881";
    private bool _privacyAccepted;
    private bool _isBusy;
    private LicenseStatus? _result;

    public string SiteAddress { get => _siteAddress; set => SetProperty(ref _siteAddress, value); }
    public string LicenseKey { get => _licenseKey; set => SetProperty(ref _licenseKey, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public string Device { get => _device; private set => SetProperty(ref _device, value); }
    public string SupportUrl { get => _supportUrl; private set => SetProperty(ref _supportUrl, value); }
    public bool PrivacyAccepted { get => _privacyAccepted; set => SetProperty(ref _privacyAccepted, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public LicenseStatus? Result { get => _result; private set { if (SetProperty(ref _result, value)) { OnPropertyChanged(nameof(ResultText)); OnPropertyChanged(nameof(ExpiryText)); } } }
    public string ResultText => Result is null ? "Aucun résultat" : Result.IsValid ? $"Licence active · {Result.Type ?? "type non communiqué"}" : $"Licence refusée · {FriendlyError(Result.ErrorCode)}";
    public string ExpiryText => Result?.ExpiresAt is { } expiry ? $"Expire le {expiry.ToLocalTime():dd/MM/yyyy HH:mm}" : Result?.IsValid == true ? "Aucune date d’expiration communiquée" : "";

    public async Task CheckAsync()
    {
        if (IsBusy) return;
        if (!PrivacyAccepted) { Status = "Confirme d’abord l’envoi de la clé et de l’empreinte hashée de l’appareil."; return; }
        IsBusy = true;
        try
        {
            var device = await Task.Run(_hardware.Read);
            Device = device.SourceDescription;
            Status = "Connexion au service de licence VAYRON…";
            var result = await _client.RedeemAsync(SiteAddress, LicenseKey, device.Sha256);
            if (result.IsValid && result.ExpiresAt is { } expiry && expiry <= DateTimeOffset.UtcNow)
                result = result with { IsValid = false, ErrorCode = "expired" };
            Result = result;
            if (result.TicketUrl is not null) SupportUrl = result.TicketUrl;
            if (result.IsValid) LicenseGate.Activate(result.ExpiresAt);
            else LicenseGate.Revoke();
            Status = result.IsValid
                ? "Vérification terminée. La clé reste uniquement dans le champ de cette session."
                : $"Le serveur a refusé la vérification : {FriendlyError(result.ErrorCode)}.";
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or TaskCanceledException or InvalidDataException or InvalidOperationException or PlatformNotSupportedException)
        {
            LicenseGate.Revoke();
            Result = null;
            Status = ex switch
            {
                HttpRequestException => "Le serveur sécurisé VAYRON est inaccessible. Vérifie ta connexion ou réessaie plus tard.",
                TaskCanceledException => "Délai dépassé. Le serveur de licence n’a pas répondu à temps.",
                _ => ex.Message,
            };
        }
        finally { IsBusy = false; }
    }

    private static string FriendlyError(string? code) => code switch
    {
        "invalid_key" => "clé inconnue", "revoked" => "clé révoquée", "hwid_mismatch" => "clé liée à un autre appareil",
        "already_used" => "clé déjà activée", "expired" => "clé expirée", "license_service_unavailable" => "service indisponible",
        "missing_client_role" => "rôle client Discord manquant ou compte non lié à cette clé",
        "invalid_request" => "requête refusée", _ => "motif non communiqué",
    };
}
