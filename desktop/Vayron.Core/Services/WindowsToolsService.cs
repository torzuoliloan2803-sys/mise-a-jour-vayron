using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Reads system firmware facts and opens Windows' own diagnostic dialogs; no BIOS is edited.</summary>
public sealed class WindowsToolsService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _stateDirectory;

    public WindowsToolsService(string? stateDirectory = null)
    {
        _stateDirectory = Path.GetFullPath(stateDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VAYRON", "Optimizer"));
    }

    public SystemFacts ReadFacts()
    {
        EnsureWindows();
        var processor = ReadOne("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
        var board = ReadOne("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard");
        var systemProduct = ReadOne("SELECT Vendor, Name, Version FROM Win32_ComputerSystemProduct");
        var computer = ReadOne("SELECT Manufacturer, Model FROM Win32_ComputerSystem");
        var bios = ReadOne("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS");
        var biosDate = ReadString(bios, "ReleaseDate");
        if (biosDate.Length > 0)
        {
            try { biosDate = ManagementDateTimeConverter.ToDateTime(biosDate).ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("fr-FR")); }
            catch (FormatException) { }
        }

        // SMBIOS data is supplied by the motherboard firmware and is sometimes
        // blank, generic, or corrupted (including numeric IDs presented as names).
        // Prefer valid baseboard fields; use other SMBIOS classes only as cautious fallbacks.
        var boardManufacturer = FirstUsableBoardValue(
            ReadString(board, "Manufacturer"),
            ReadString(systemProduct, "Vendor"),
            ReadString(computer, "Manufacturer"));
        var boardModel = FirstUsableBoardValue(
            ReadString(board, "Product"),
            ReadString(systemProduct, "Name"),
            ReadString(computer, "Model"));

        var coreCount = ReadString(processor, "NumberOfCores");
        var threadCount = ReadString(processor, "NumberOfLogicalProcessors");
        return new SystemFacts(
            Environment.OSVersion.VersionString,
            Fallback(ReadString(processor, "Name"), "Modèle de processeur indisponible"),
            Fallback(ReadString(processor, "Manufacturer"), "Fabricant non communiqué"),
            coreCount.Length == 0 ? "Non communiqué" : $"{coreCount} cœurs · {Fallback(threadCount, "threads non communiqués")}",
            Fallback(boardManufacturer, "Fabricant non communiqué (SMBIOS non fiable)"),
            Fallback(boardModel, "Modèle non communiqué (SMBIOS non fiable)"),
            Fallback(ReadString(bios, "Manufacturer"), "Fabricant BIOS indisponible"),
            Fallback(ReadString(bios, "SMBIOSBIOSVersion"), "Version BIOS indisponible"),
            Fallback(biosDate, "Date BIOS non communiquée"),
            DateTimeOffset.Now.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.GetCultureInfo("fr-FR")));
    }

    private static string FirstUsableBoardValue(params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            var value = candidate.Trim();
            if (IsUsableSmbiosText(value)) return value;
        }
        return "";
    }

    private static bool IsUsableSmbiosText(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var normalized = value.Trim();
        if (normalized.Length < 2 || normalized.Length > 100) return false;
        if (normalized.Equals("Default string", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("To be filled by O.E.M.", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("System Product Name", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("System manufacturer", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Not Applicable", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("None", StringComparison.OrdinalIgnoreCase)) return false;

        // A model/manufacturer field containing only digits is an identifier,
        // not a human-readable hardware name. Do not display it as a model.
        if (normalized.All(char.IsDigit)) return false;
        if (normalized.All(ch => char.IsDigit(ch) || char.IsPunctuation(ch) || char.IsWhiteSpace(ch))) return false;
        return true;
    }

    public IReadOnlyList<MemoryDiagnosticEvent> ReadMemoryDiagnosticEvents()
    {
        EnsureWindows();
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\cimv2", "SELECT TimeGenerated, SourceName, Message FROM Win32_NTLogEvent WHERE Logfile='System' AND SourceName LIKE '%MemoryDiagnostics-Results%'");
            using var collection = searcher.Get();
            return collection.Cast<ManagementObject>().Select(item =>
            {
                using (item)
                {
                    DateTimeOffset? when = null;
                    var stamp = item["TimeGenerated"] as string;
                    if (!string.IsNullOrWhiteSpace(stamp))
                    {
                        try { when = ManagementDateTimeConverter.ToDateTime(stamp).ToLocalTime(); }
                        catch (FormatException) { }
                    }
                    var message = (item["Message"] as string ?? "Résultat du diagnostic mémoire Windows.").Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
                    if (message.Length > 600) message = message[..600] + "…";
                    return new MemoryDiagnosticEvent(when, item["SourceName"] as string ?? "Diagnostic mémoire Windows", message);
                }
            }).Where(item => !string.IsNullOrWhiteSpace(item.Summary)).OrderByDescending(item => item.At).Take(12).ToArray();
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return Array.Empty<MemoryDiagnosticEvent>();
        }
    }

    public void OpenMemoryDiagnostic()
    {
        EnsureWindows();
        Process.Start(new ProcessStartInfo("mdsched.exe") { UseShellExecute = false, CreateNoWindow = true });
    }

    public void OpenSystemProtection()
    {
        EnsureWindows();
        Process.Start(new ProcessStartInfo("SystemPropertiesProtection.exe") { UseShellExecute = false, CreateNoWindow = true });
    }

    public string WriteBiosReport(SystemFacts facts, IEnumerable<BiosGuideItem> checklist)
    {
        Directory.CreateDirectory(Path.Combine(_stateDirectory, "Reports"));
        var text = new StringBuilder()
            .AppendLine("# VAYRON — Rapport de diagnostic BIOS/UEFI")
            .AppendLine()
            .AppendLine($"Généré le : {DateTimeOffset.Now:dd/MM/yyyy HH:mm:ss zzz}")
            .AppendLine("Ce rapport n’inclut aucun numéro de série et ne modifie aucun paramètre système.")
            .AppendLine()
            .AppendLine("## Système détecté")
            .AppendLine($"- Windows : {facts.OperatingSystem}")
            .AppendLine($"- Processeur : {facts.Processor} ({facts.ProcessorVendor})")
            .AppendLine($"- Cœurs / threads : {facts.CoreCount}")
            .AppendLine($"- Carte mère : {facts.BoardManufacturer} {facts.BoardModel}")
            .AppendLine($"- BIOS : {facts.BiosManufacturer} {facts.BiosVersion} ({facts.BiosDate})")
            .AppendLine()
            .AppendLine("## Guide de vérification")
            .ToString();
        foreach (var item in checklist)
            text += $"\n### [{(item.Completed ? "x" : " ")}] {item.Title}\nCompatibilité à vérifier : {item.Compatibility}\nIntérêt : {item.Benefit}\nRisques : {item.Risks}\n";
        var path = Path.Combine(_stateDirectory, "Reports", $"BIOS-{DateTime.Now:yyyyMMdd-HHmmss}.md");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    public bool IsAdministrator()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    private static IReadOnlyDictionary<string, string> ReadOne(string query)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            using var result = searcher.Get();
            var item = result.Cast<ManagementObject>().FirstOrDefault();
            if (item is null) return new Dictionary<string, string>();
            using (item)
            {
                return item.Properties.Cast<PropertyData>().ToDictionary(
                    property => property.Name,
                    property => Convert.ToString(property.Value, CultureInfo.InvariantCulture)?.Trim() ?? "",
                    StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        { return new Dictionary<string, string>(); }
    }

    private static string ReadString(IReadOnlyDictionary<string, string> item, string property)
        => item.TryGetValue(property, out var value) ? value : "";
    private static string Fallback(string value, string fallback) => value.Length > 0 ? value : fallback;
    private static void EnsureWindows() { if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Cet outil nécessite Windows."); }
}

public sealed class BiosGuideChecklistService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly Dictionary<string, bool> _completed;
    public BiosGuideChecklistService(string? stateDirectory = null)
    {
        var directory = Path.GetFullPath(stateDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VAYRON", "Optimizer"));
        _path = Path.Combine(directory, "bios-checklist.json");
        try { _completed = File.Exists(_path) ? JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(_path), JsonOptions) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _completed = new(); }
    }

    public IReadOnlyList<BiosGuideItem> ReadAll()
    {
        var items = new (string Id, string Title, string Compatibility, string Benefit, string Risks)[]
        {
            ("memory-profile", "XMP / EXPO / DOCP", "Profil dépendant de la carte mère, du CPU et des barrettes ; comparer la fréquence réelle et la fiche des modules.", "Applique le profil mémoire déclaré par le fabricant pour atteindre sa fréquence validée.", "L’activation peut rendre un système instable ; revenir au profil JEDEC si erreurs ou échec de démarrage."),
            ("rebar", "Resizable BAR / Smart Access Memory", "GPU, CPU, carte mère, BIOS et VBIOS compatibles ; AMD, NVIDIA ou Intel selon le matériel.", "Permet au processeur d’accéder à une plage BAR plus large sur certaines configurations et certains jeux.", "Les gains varient par jeu ; peut créer des incompatibilités. Vérifier le pilote et le support du GPU."),
            ("above-4g", "Above 4G Decoding", "À étudier avec ReBAR et la configuration PCIe documentée par le fabricant.", "Active le décodage de ressources PCIe au-dessus de 4 Go pour certaines configurations.", "Ne pas activer isolément sans vérifier le support firmware et système."),
            ("virtualization", "Virtualisation matérielle", "AMD SVM ou Intel VT-x ; utile à Hyper-V, WSL2 et machines virtuelles.", "Autorise les fonctions de virtualisation employées par des logiciels compatibles.", "Peut modifier la compatibilité avec certains anti-cheats ou hyperviseurs ; vérifier les exigences du jeu."),
            ("secure-boot-tpm", "Secure Boot et TPM 2.0", "Vérifier le mode UEFI, la clé Secure Boot et le chiffrement BitLocker avant tout changement.", "Contrôle de sécurité exigé par certaines versions de Windows et jeux.", "Ne pas effacer de clés ni changer le mode de démarrage sans clé de récupération BitLocker."),
            ("pcie", "Génération PCIe et options de démarrage", "Laisser Auto sauf diagnostic documenté ; vérifier la carte, le slot et la génération supportée.", "Aide au diagnostic de compatibilité d’un GPU ou périphérique PCIe.", "Forcer une génération peut empêcher le démarrage ou dégrader les performances."),
        };
        return items.Select(item => new BiosGuideItem(item.Id, item.Title, item.Compatibility, item.Benefit, item.Risks, _completed.TryGetValue(item.Id, out var value) && value)).ToArray();
    }

    public void SetCompleted(string id, bool completed)
    {
        var known = ReadAll().Any(item => item.Id == id);
        if (!known) throw new ArgumentOutOfRangeException(nameof(id));
        _completed[id] = completed;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(_completed, JsonOptions), new UTF8Encoding(false)); File.Move(temp, _path, overwrite: true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
