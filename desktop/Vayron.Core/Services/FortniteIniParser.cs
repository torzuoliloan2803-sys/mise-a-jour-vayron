using System.Text;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Reads a Fortnite settings file without changing or normalizing its content.</summary>
public static class FortniteIniParser
{
    public const string RequiredSection = "/Script/FortniteGame.FortGameUserSettings";
    public const int MaximumFileSizeBytes = 1_048_576;

    private static readonly IReadOnlyDictionary<string, string> DisplayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["FullscreenMode"] = "Mode d’affichage",
        ["PreferredFullscreenMode"] = "Mode d’affichage préféré",
        ["ResolutionSizeX"] = "Largeur de résolution",
        ["ResolutionSizeY"] = "Hauteur de résolution",
        ["LastUserConfirmedResolutionSizeX"] = "Largeur confirmée",
        ["LastUserConfirmedResolutionSizeY"] = "Hauteur confirmée",
        ["FrameRateLimit"] = "Limite d’images/s",
        ["FrontendFrameRateLimit"] = "Limite d’images/s (menus)",
        ["bUseVSync"] = "Synchronisation verticale",
        ["bUseDynamicResolution"] = "Résolution dynamique",
        ["bMotionBlur"] = "Flou de mouvement",
        ["bShowFPS"] = "Afficher les FPS",
        ["bShowGrass"] = "Herbe",
        ["sg.ViewDistanceQuality"] = "Distance d’affichage",
        ["sg.ShadowQuality"] = "Ombres",
        ["sg.AntiAliasingQuality"] = "Anticrénelage",
        ["sg.TextureQuality"] = "Textures",
        ["sg.EffectsQuality"] = "Effets",
        ["sg.PostProcessQuality"] = "Post-traitement",
        ["sg.FoliageQuality"] = "Végétation",
        ["sg.ShadingQuality"] = "Ombrage",
        ["sg.ResolutionQuality"] = "Qualité de résolution",
    };

    public static string ReadAndValidate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Fichier GameUserSettings.ini introuvable.", path);
        if (info.Length <= 0 || info.Length > MaximumFileSizeBytes)
            throw new InvalidDataException("Le fichier doit contenir entre 1 octet et 1 Mo.");

        var text = File.ReadAllText(path, Encoding.UTF8);
        if (text.Contains('\0')) throw new InvalidDataException("Le fichier contient des caractères binaires inattendus.");
        if (!text.Contains($"[{RequiredSection}]", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Ce fichier ne contient pas la section de paramètres Fortnite attendue.");
        return text;
    }

    public static IReadOnlyList<FortniteSettingRow> ReadDisplaySettings(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var section = string.Empty;
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith(';') || trimmed.StartsWith('#')) continue;
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                section = trimmed[1..^1].Trim();
                continue;
            }
            if (!section.Equals(RequiredSection, StringComparison.OrdinalIgnoreCase)) continue;
            var separator = trimmed.IndexOf('=');
            if (separator <= 0) continue;
            var key = trimmed[..separator].Trim();
            if (DisplayNames.ContainsKey(key)) values[key] = trimmed[(separator + 1)..].Trim();
        }

        var result = new List<FortniteSettingRow>();
        foreach (var pair in DisplayNames)
            if (values.TryGetValue(pair.Key, out var value)) result.Add(new FortniteSettingRow(pair.Value, value));
        return result;
    }
}
