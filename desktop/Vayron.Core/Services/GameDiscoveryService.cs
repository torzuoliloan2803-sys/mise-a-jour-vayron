using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Enumerates launcher manifests only; it never scans whole drives or edits game files.</summary>
public sealed class GameDiscoveryService
{
    private static readonly Regex SteamPathPattern = new(@"(?i)""path""\s*""(?<path>[^""]+)""", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex NamePattern = new(@"(?i)""name""\s*""(?<value>[^""]+)""", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex InstallDirectoryPattern = new(@"(?i)""installdir""\s*""(?<value>[^""]+)""", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly IReadOnlyList<string> _steamRoots;
    private readonly string _epicManifestDirectory;
    private readonly Func<string, IReadOnlyList<string>> _processesInPath;

    public GameDiscoveryService(IEnumerable<string>? steamRoots = null, string? epicManifestDirectory = null, Func<string, IReadOnlyList<string>>? processesInPath = null)
    {
        _steamRoots = steamRoots?.ToArray() ?? DiscoverSteamRoots();
        _epicManifestDirectory = epicManifestDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        _processesInPath = processesInPath ?? ReadProcessesInPath;
    }

    public GameInventorySnapshot Read()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("La découverte des jeux VAYRON nécessite Windows.");
        var games = new Dictionary<string, GameInstallation>(StringComparer.OrdinalIgnoreCase);
        var sources = new List<string>();
        foreach (var root in _steamRoots)
        {
            if (!Directory.Exists(root)) continue;
            sources.Add("Steam");
            ReadSteam(root, games);
        }
        if (Directory.Exists(_epicManifestDirectory))
        {
            sources.Add("Epic Games");
            ReadEpic(games);
        }

        var inaccessible = 0;
        var discovered = new List<GameInstallation>();
        foreach (var game in games.Values)
        {
            IReadOnlyList<string> processes;
            try { processes = _processesInPath(game.InstallPath); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.ComponentModel.Win32Exception or IOException) { processes = Array.Empty<string>(); inaccessible++; }
            discovered.Add(game with { IsRunning = processes.Count > 0, RunningProcesses = processes });
        }
        return new GameInventorySnapshot(DateTimeOffset.Now, discovered.OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(), inaccessible, sources.Distinct().OrderBy(source => source).ToArray());
    }

    private void ReadSteam(string root, IDictionary<string, GameInstallation> games)
    {
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(root) };
        var foldersFile = Path.Combine(root, "steamapps", "libraryfolders.vdf");
        if (File.Exists(foldersFile) && new FileInfo(foldersFile).Length <= 2 * 1024 * 1024)
        {
            var text = File.ReadAllText(foldersFile);
            foreach (Match match in SteamPathPattern.Matches(text))
            {
                try { libraries.Add(Path.GetFullPath(match.Groups["path"].Value.Replace("\\\\", "\\", StringComparison.Ordinal))); }
                catch (ArgumentException) { }
            }
        }
        foreach (var library in libraries)
        {
            var steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps)) continue;
            foreach (var file in Directory.EnumerateFiles(steamApps, "appmanifest_*.acf", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (new FileInfo(file).Length > 256 * 1024) continue;
                    var text = File.ReadAllText(file);
                    var name = Capture(NamePattern, text);
                    var installDir = Capture(InstallDirectoryPattern, text);
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(installDir) || installDir.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                    var path = Path.GetFullPath(Path.Combine(steamApps, "common", installDir));
                    if (!IsWithin(path, Path.Combine(steamApps, "common")) || !Directory.Exists(path)) continue;
                    games.TryAdd(path, new GameInstallation(name, "Steam", path, false, Array.Empty<string>()));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
            }
        }
    }

    private void ReadEpic(IDictionary<string, GameInstallation> games)
    {
        foreach (var file in Directory.EnumerateFiles(_epicManifestDirectory, "*.item", SearchOption.TopDirectoryOnly))
        {
            try
            {
                if (new FileInfo(file).Length > 2 * 1024 * 1024) continue;
                using var document = JsonDocument.Parse(File.ReadAllText(file));
                var root = document.RootElement;
                var name = ReadProperty(root, "DisplayName") ?? ReadProperty(root, "AppName");
                var install = ReadProperty(root, "InstallLocation");
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(install) || !Directory.Exists(install)) continue;
                var path = Path.GetFullPath(install);
                games.TryAdd(path, new GameInstallation(name, "Epic Games", path, false, Array.Empty<string>()));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or System.Security.SecurityException) { }
        }
    }

    private static IReadOnlyList<string> DiscoverSteamRoots()
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var candidates = new[] { Path.Combine(programFilesX86, "Steam"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam") };
        foreach (var path in candidates) if (Directory.Exists(Path.Combine(path, "steamapps"))) roots.Add(path);
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string steamPath && Directory.Exists(Path.Combine(steamPath, "steamapps"))) roots.Add(steamPath);
        }
        catch (UnauthorizedAccessException) { }
        return roots.ToArray();
    }

    private static IReadOnlyList<string> ReadProcessesInPath(string installPath)
    {
        var processes = new List<string>();
        var normalizedRoot = Path.GetFullPath(installPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (path is not null && Path.GetFullPath(path).StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)) processes.Add(process.ProcessName);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException) { }
            }
        }
        return processes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string? ReadProperty(JsonElement element, string property)
        => element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static string? Capture(Regex regex, string text)
    { var match = regex.Match(text); return match.Success ? match.Groups["value"].Success ? match.Groups["value"].Value.Trim() : match.Groups["path"].Value.Trim() : null; }
    private static bool IsWithin(string path, string parent)
    {
        var root = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }
}
