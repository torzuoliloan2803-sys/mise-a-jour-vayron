using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Management;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Détecte les états firmware exposés par Windows et fournit un accès guidé à l'UEFI.</summary>
public sealed class BiosCapabilityService
{
    private const uint FirmwareTypeBios = 1;
    private const uint FirmwareTypeUefi = 2;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFirmwareType(out uint firmwareType);
    public IReadOnlyList<BiosCapability> Detect()
    {
        EnsureWindows();
        return
        [
            DetectFirmwareMode(),
            DetectSecureBoot(),
            DetectTpm(),
            DetectVirtualization(),
            new("Profil mémoire XMP / EXPO", "Non détectable de façon fiable depuis Windows",
                "À vérifier dans le BIOS/UEFI du fabricant",
                "Les fréquences mémoire rapportées par Windows ne prouvent pas qu'un profil XMP/EXPO est activé. Vérifie le profil et la stabilité mémoire dans le manuel de la carte mère.", false),
            new("Resizable BAR", "État non confirmé", "Détection matérielle spécifique nécessaire",
                "La prise en charge dépend du GPU, du pilote, du VBIOS, du processeur et de la carte mère. VAYRON ne doit pas deviner les prérequis.", false)
        ];
    }

    /// <summary>Demande un redémarrage vers l'interface firmware. À appeler uniquement après confirmation explicite.</summary>
    public void RequestFirmwareSettings()
    {
        EnsureWindows();
        var start = new ProcessStartInfo
        {
            FileName = "shutdown.exe",
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("/r");
        start.ArgumentList.Add("/fw");
        start.ArgumentList.Add("/t");
        start.ArgumentList.Add("0");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Windows n'a pas pu démarrer le redémarrage vers l'UEFI.");
    }

    private static BiosCapability DetectFirmwareMode()
    {
        try
        {
            // GetFirmwareType is the documented Windows API. The registry value is only a fallback
            // because PEFirmwareType is not populated consistently on every Windows installation.
            uint value;
            if (!GetFirmwareType(out value))
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control");
                value = Convert.ToUInt32(key?.GetValue("PEFirmwareType", 0), CultureInfo.InvariantCulture);
            }

            return value switch
            {
                FirmwareTypeUefi => new("Mode firmware", "UEFI", "Détection réussie", "Windows indique que le PC a démarré en mode UEFI.", false),
                FirmwareTypeBios => new("Mode firmware", "Legacy BIOS", "UEFI non actif pour ce démarrage", "Windows indique que le PC a démarré en mode BIOS hérité. Certaines fonctions comme Secure Boot ne sont pas disponibles dans ce mode.", false),
                _ => Unknown("Mode firmware", "Windows n'a pas fourni le type de firmware.")
            };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or DllNotFoundException or EntryPointNotFoundException)
        { return Unknown("Mode firmware", "Lecture du mode firmware impossible."); }
    }

    private static BiosCapability DetectSecureBoot()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            var value = key?.GetValue("UEFISecureBootEnabled");
            if (value is null) return new("Secure Boot", "Non disponible / non exposé", "À vérifier dans le BIOS/UEFI", "Cette valeur est absente. Le PC peut être en mode Legacy ou le firmware peut ne pas exposer l'état à Windows.", false);
            var enabled = Convert.ToInt32(value, CultureInfo.InvariantCulture) == 1;
            return new("Secure Boot", enabled ? "Activé" : "Désactivé", "État détecté", enabled ? "Windows indique que Secure Boot est activé." : "Windows indique que Secure Boot est désactivé.", false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        { return Unknown("Secure Boot", "Impossible de lire l'état Secure Boot."); }
    }

    private static BiosCapability DetectTpm()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\CIMv2\Security\MicrosoftTpm", "SELECT IsEnabled_InitialValue, IsActivated_InitialValue, SpecVersion FROM Win32_Tpm");
            using var collection = searcher.Get();
            var tpm = collection.Cast<ManagementObject>().FirstOrDefault();
            if (tpm is null)
                return new("TPM", "Aucun TPM exposé à Windows", "fTPM potentiellement désactivé dans le firmware",
                    "L'absence de résultat WMI ne prouve pas que la carte mère est dépourvue de TPM. Si fTPM est désactivé dans l'UEFI, Windows peut ne rien détecter. Vérifie le réglage sans effacer les clés TPM.", false);
            using (tpm)
            {
                var spec = Convert.ToString(tpm["SpecVersion"], CultureInfo.InvariantCulture) ?? "Version non communiquée";
                var enabled = tpm["IsEnabled_InitialValue"] is bool b && b;
                var activated = tpm["IsActivated_InitialValue"] is bool a && a;
                var state = enabled && activated ? "Présent et activé" : "Présent, état à vérifier";
                return new("TPM", $"{state} · {spec}", "Détection réussie", "État initial exposé par le fournisseur TPM Windows. Ne pas utiliser Effacer/Réinitialiser le TPM pour l'activer.", false);
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new("TPM", "Non exposé à Windows", "Détection WMI indisponible",
                "Le fournisseur WMI TPM n'a pas répondu. Cela ne prouve pas que le matériel TPM est absent : un fTPM désactivé dans l'UEFI peut ne pas être exposé. Vérifie tpm.msc et Get-Tpm ; n'utilise pas Effacer/Réinitialiser le TPM.", false);
        }
    }

    private static BiosCapability DetectVirtualization()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT VirtualizationFirmwareEnabled, VMMonitorModeExtensions, SecondLevelAddressTranslationExtensions FROM Win32_Processor");
            using var collection = searcher.Get();
            var processors = collection.Cast<ManagementObject>().ToArray();
            if (processors.Length == 0) return Unknown("Virtualisation CPU", "Informations processeur indisponibles.");
            try
            {
                var firmwareValues = processors.Select(p => p["VirtualizationFirmwareEnabled"] as bool?).ToArray();
                var hardwareSupported = processors.All(p => p["VMMonitorModeExtensions"] is bool b && b && p["SecondLevelAddressTranslationExtensions"] is bool s && s);
                var state = firmwareValues.All(v => v == true) ? "Activée dans le firmware"
                    : firmwareValues.Any(v => v == false) ? "Désactivée dans le firmware"
                    : "État non exposé par Windows";
                var support = hardwareSupported ? "CPU compatible" : "Compatibilité CPU non confirmée";
                return new("Virtualisation CPU (AMD SVM / Intel VT-x)", state, support,
                    "La compatibilité du processeur et l'activation firmware sont deux informations distinctes. Si désactivée, active SVM/VT-x dans l'UEFI puis redémarre pour vérifier.", false);
            }
            finally { foreach (var processor in processors) processor.Dispose(); }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        { return Unknown("Virtualisation CPU", "Impossible de lire les indicateurs de virtualisation."); }
    }

    private static BiosCapability Unknown(string name, string explanation)
        => new(name, "Inconnu", "Détection indisponible", explanation, false);

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("La détection BIOS/UEFI nécessite Windows.");
    }
}