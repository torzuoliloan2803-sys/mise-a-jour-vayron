using System.Globalization;
using Microsoft.Win32;
using System.Management;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>
/// Détecte les états firmware exposés de façon fiable par Windows.
/// Ne prétend pas pouvoir modifier le firmware : les capacités de modification
/// dépendent du constructeur et sont évaluées séparément.
/// </summary>
public sealed class BiosCapabilityService
{
    public IReadOnlyList<BiosCapability> Detect()
    {
        EnsureWindows();
        var results = new List<BiosCapability>
        {
            DetectFirmwareMode(),
            DetectSecureBoot(),
            DetectTpm(),
            DetectVirtualization()
        };

        // Windows ne fournit pas d'interface standard fiable pour lire l'état
        // XMP/EXPO ou ReBAR de toutes les cartes mères.
        results.Add(new BiosCapability(
            "Profil mémoire XMP / EXPO",
            "Non détectable de façon fiable depuis Windows",
            "À vérifier dans le BIOS/UEFI du fabricant",
            "Les fréquences mémoire rapportées par Windows ne prouvent pas qu'un profil XMP/EXPO est activé. VAYRON ne doit pas deviner cet état.",
            false));

        results.Add(new BiosCapability(
            "Resizable BAR",
            "État non confirmé",
            "Détection matérielle spécifique nécessaire",
            "La prise en charge dépend du GPU, du pilote, du VBIOS, du processeur et de la carte mère. Une lecture générique Windows ne suffit pas à confirmer tous les prérequis.",
            false));

        return results;
    }

    private static BiosCapability DetectFirmwareMode()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control");
            var value = Convert.ToInt32(key?.GetValue("PEFirmwareType", 0), CultureInfo.InvariantCulture);
            return value switch
            {
                2 => new("Mode firmware", "UEFI", "Détection réussie", "Le PC a démarré en mode UEFI.", false),
                1 => new("Mode firmware", "Legacy BIOS", "UEFI non actif pour ce démarrage", "Le PC a démarré en mode BIOS hérité. Certaines fonctions comme Secure Boot ne sont pas disponibles dans ce mode.", false),
                _ => new("Mode firmware", "Inconnu", "Impossible à déterminer", "Windows n'a pas fourni le type de firmware.", false)
            };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return Unknown("Mode firmware", "Lecture du mode firmware impossible.");
        }
    }

    private static BiosCapability DetectSecureBoot()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            var value = key?.GetValue("UEFISecureBootEnabled");
            if (value is null)
                return new("Secure Boot", "Non disponible / non exposé", "À vérifier dans le BIOS/UEFI", "Cette valeur est absente. Le PC peut être en mode Legacy ou le firmware peut ne pas exposer l'état à Windows.", false);
            var enabled = Convert.ToInt32(value, CultureInfo.InvariantCulture) == 1;
            return new("Secure Boot", enabled ? "Activé" : "Désactivé", "État détecté", enabled ? "Windows indique que Secure Boot est activé." : "Windows indique que Secure Boot est désactivé.", false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return Unknown("Secure Boot", "Impossible de lire l'état Secure Boot.");
        }
    }

    private static BiosCapability DetectTpm()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\CIMv2\Security\MicrosoftTpm", "SELECT IsEnabled_InitialValue, IsActivated_InitialValue, SpecVersion FROM Win32_Tpm");
            using var collection = searcher.Get();
            var tpm = collection.Cast<ManagementObject>().FirstOrDefault();
            if (tpm is null)
                return new("TPM", "Aucun TPM détecté par Windows", "À vérifier dans le BIOS/UEFI", "Windows ne voit aucun TPM via WMI. Cela ne permet pas de conclure si le firmware propose fTPM/PTT désactivé.", false);
            using (tpm)
            {
                var spec = Convert.ToString(tpm["SpecVersion"], CultureInfo.InvariantCulture) ?? "Version non communiquée";
                var enabled = tpm["IsEnabled_InitialValue"] is bool b && b;
                var activated = tpm["IsActivated_InitialValue"] is bool a && a;
                var state = enabled && activated ? "Présent et activé" : "Présent, état à vérifier";
                return new("TPM", $"{state} · {spec}", "Détection réussie", "État initial exposé par le fournisseur TPM Windows. Pour l'état courant, vérifier également Sécurité Windows > Sécurité de l'appareil.", false);
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Unknown("TPM", "Le fournisseur WMI TPM n'a pas répondu. Vérifie l'état avec tpm.msc.");
        }
    }

    private static BiosCapability DetectVirtualization()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT VirtualizationFirmwareEnabled, VMMonitorModeExtensions, SecondLevelAddressTranslationExtensions FROM Win32_Processor");
            using var collection = searcher.Get();
            var processors = collection.Cast<ManagementObject>().ToArray();
            if (processors.Length == 0)
                return Unknown("Virtualisation CPU", "Informations processeur indisponibles.");
            try
            {
                var firmwareEnabled = processors.All(p => p["VirtualizationFirmwareEnabled"] is bool b && b);
                var hardwareSupported = processors.All(p => p["VMMonitorModeExtensions"] is bool b && b);
                var state = firmwareEnabled ? "Activée dans le firmware" : "Désactivée ou non exposée";
                var support = hardwareSupported ? "CPU compatible" : "Compatibilité CPU non confirmée";
                return new("Virtualisation CPU", state, support, "Lecture des indicateurs Windows du processeur. Si désactivée, l'activation doit généralement se faire dans le BIOS/UEFI.", false);
            }
            finally
            {
                foreach (var processor in processors) processor.Dispose();
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Unknown("Virtualisation CPU", "Impossible de lire les indicateurs de virtualisation.");
        }
    }

    private static BiosCapability Unknown(string name, string explanation)
        => new(name, "Inconnu", "Détection indisponible", explanation, false);

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("La détection BIOS/UEFI nécessite Windows.");
    }
}
