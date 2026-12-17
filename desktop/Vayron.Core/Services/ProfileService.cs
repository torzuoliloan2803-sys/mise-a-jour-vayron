using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Persists portable user profiles; imported actions remain restricted to the built-in catalog.</summary>
public sealed class ProfileService
{
    private const int MaximumProfileCount = 100;
    private const int MaximumNameLength = 48;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly IReadOnlySet<string> SupportedOptimizationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    { "win-game-mode", "win-capture-off", "win-visual-effects-performance", "win-mouse-acceleration-off", "win-transparency-off", "win-window-animation-off", "win-disable-menu-animation", "win-disable-thumbnails-cache" };
    private readonly string _profilePath;
    private readonly string _stateDirectory;

    public ProfileService(string? stateDirectory = null)
    {
        var directory = Path.GetFullPath(stateDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VAYRON", "Optimizer"));
        _profilePath = Path.Combine(directory, "profiles.json");
        _stateDirectory = directory;
    }

    public IReadOnlyList<OptimizerProfile> ReadAll()
    {
        var profiles = DefaultProfiles().Concat(ReadCustom()).OrderBy(profile => profile.IsBuiltIn ? 0 : 1)
            .ThenBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return profiles;
    }

    public AppliedProfileState? ReadAppliedState()
    {
        var path = AppliedStatePath;
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 16 * 1024) throw new InvalidDataException("L’état local du profil appliqué est illisible.");
        try
        {
            var state = JsonSerializer.Deserialize<AppliedProfileState>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
            if (state is null || state.OptimizationIds.Count > 50 || state.OptimizationIds.Any(id => !SupportedOptimizationIds.Contains(id)))
                throw new InvalidDataException("L’état local du profil contient des actions inconnues.");
            return state;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        { throw new InvalidDataException("Impossible de lire l’état du profil appliqué.", ex); }
    }

    public void WriteAppliedState(AppliedProfileState state)
    {
        if (state.OptimizationIds.Count > 50 || state.OptimizationIds.Any(id => !SupportedOptimizationIds.Contains(id)))
            throw new InvalidDataException("Le profil appliqué contient une action inconnue.");
        var directory = Path.GetDirectoryName(AppliedStatePath)!;
        Directory.CreateDirectory(directory);
        var temporary = AppliedStatePath + ".tmp";
        try { File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions), new UTF8Encoding(false)); File.Move(temporary, AppliedStatePath, overwrite: true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private string AppliedStatePath => Path.Combine(Path.GetDirectoryName(_profilePath)!, "applied-profile.json");

    public OptimizerProfile Create(string name, string description = "", IEnumerable<string>? optimizationIds = null, Guid? powerPlanId = null)
    {
        EnsureCapacity();
        var normalizedName = ValidateName(name);
        EnsureUniqueName(normalizedName, null);
        var now = DateTimeOffset.UtcNow;
        var profile = new OptimizerProfile(Guid.NewGuid().ToString("N"), normalizedName, ValidateDescription(description), false,
            ValidateOptimizationIds(optimizationIds ?? Array.Empty<string>()), powerPlanId, now, now);
        SaveCustom(ReadCustom().Append(profile));
        return profile;
    }

    public OptimizerProfile Update(string id, string name, string description, IEnumerable<string> optimizationIds, Guid? powerPlanId)
    {
        var existing = FindCustom(id);
        var normalizedName = ValidateName(name);
        EnsureUniqueName(normalizedName, id);
        var updated = existing with { Name = normalizedName, Description = ValidateDescription(description), OptimizationIds = ValidateOptimizationIds(optimizationIds), PowerPlanId = powerPlanId, UpdatedAt = DateTimeOffset.UtcNow };
        SaveCustom(ReadCustom().Select(profile => profile.Id == id ? updated : profile));
        return updated;
    }

    public OptimizerProfile Duplicate(string id, string name)
    {
        var source = ReadAll().FirstOrDefault(profile => profile.Id == id) ?? throw new KeyNotFoundException("Ce profil n’existe plus.");
        return Create(name, $"Copie de « {source.Name} ». {source.Description}".Trim(), source.OptimizationIds, source.PowerPlanId);
    }

    public void Delete(string id)
    {
        _ = FindCustom(id); // Built-in profiles cannot be deleted.
        SaveCustom(ReadCustom().Where(profile => profile.Id != id));
    }

    public void Export(string id, string path)
    {
        var profile = ReadAll().FirstOrDefault(item => item.Id == id) ?? throw new KeyNotFoundException("Ce profil n’existe plus.");
        ValidateTransferPath(path);
        File.WriteAllText(path, JsonSerializer.Serialize(profile with { Id = Guid.NewGuid().ToString("N"), IsBuiltIn = false }, JsonOptions), new UTF8Encoding(false));
    }

    public OptimizerProfile Import(string path)
    {
        ValidateTransferPath(path);
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is < 2 or > 128 * 1024) throw new InvalidDataException("Le fichier de profil doit faire entre 2 octets et 128 Ko.");
        OptimizerProfile imported;
        try { imported = JsonSerializer.Deserialize<OptimizerProfile>(File.ReadAllText(path, Encoding.UTF8), JsonOptions) ?? throw new InvalidDataException("Le profil est vide."); }
        catch (JsonException ex) { throw new InvalidDataException("Le fichier n’est pas un profil VAYRON JSON valide.", ex); }
        EnsureCapacity();
        var name = ValidateName(imported.Name);
        EnsureUniqueName(name, null);
        var now = DateTimeOffset.UtcNow;
        var profile = new OptimizerProfile(Guid.NewGuid().ToString("N"), name, ValidateDescription(imported.Description), false,
            ValidateOptimizationIds(imported.OptimizationIds), imported.PowerPlanId, now, now);
        SaveCustom(ReadCustom().Append(profile));
        return profile;
    }

    private IReadOnlyList<OptimizerProfile> ReadCustom()
    {
        if (!File.Exists(_profilePath)) return Array.Empty<OptimizerProfile>();
        if (new FileInfo(_profilePath).Length > 1024 * 1024) throw new InvalidDataException("La base locale des profils dépasse la taille autorisée.");
        try
        {
            var stored = JsonSerializer.Deserialize<List<OptimizerProfile>>(File.ReadAllText(_profilePath, Encoding.UTF8), JsonOptions) ?? [];
            return stored.Where(profile => !profile.IsBuiltIn && Guid.TryParseExact(profile.Id, "N", out _) && ValidateNameOrFalse(profile.Name))
                .Select(profile => profile with { OptimizationIds = ValidateOptimizationIds(profile.OptimizationIds) })
                .Take(MaximumProfileCount).ToArray();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        { throw new InvalidDataException("La base locale des profils est illisible. Aucun profil n’a été modifié.", ex); }
    }

    private void SaveCustom(IEnumerable<OptimizerProfile> profiles)
    {
        var materialized = profiles.ToArray();
        if (materialized.Length > MaximumProfileCount) throw new InvalidOperationException($"VAYRON limite le nombre de profils à {MaximumProfileCount}.");
        var directory = Path.GetDirectoryName(_profilePath)!;
        Directory.CreateDirectory(directory);
        var temp = _profilePath + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(materialized, JsonOptions), new UTF8Encoding(false)); File.Move(temp, _profilePath, overwrite: true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private OptimizerProfile FindCustom(string id) => ReadCustom().FirstOrDefault(profile => profile.Id == id) ?? throw new InvalidOperationException("Seuls les profils utilisateur peuvent être modifiés ou supprimés.");
    private void EnsureCapacity() { if (ReadAll().Count >= MaximumProfileCount) throw new InvalidOperationException($"VAYRON limite le nombre de profils à {MaximumProfileCount}."); }
    private void EnsureUniqueName(string name, string? exceptId)
    {
        if (ReadAll().Any(profile => profile.Id != exceptId && string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Un profil porte déjà ce nom.");
    }

    private static string ValidateName(string value)
    {
        var name = value?.Trim() ?? "";
        if (name.Length is < 2 or > MaximumNameLength || name.Any(char.IsControl) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException($"Le nom doit contenir 2 à {MaximumNameLength} caractères sans caractère de contrôle.", nameof(value));
        return name;
    }

    private static string ValidateDescription(string? value)
    {
        var description = (value ?? "").Trim();
        if (description.Length > 300 || description.Any(char.IsControl) && description.Any(character => char.IsControl(character) && character is not '\r' and not '\n' and not '\t'))
            throw new ArgumentException("La description est trop longue ou contient des caractères de contrôle.", nameof(value));
        return description;
    }

    private static IReadOnlyList<string> ValidateOptimizationIds(IEnumerable<string> ids)
    {
        var result = ids.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (result.Length > 50 || result.Any(id => !SupportedOptimizationIds.Contains(id))) throw new InvalidDataException("Le profil contient une action absente du catalogue sûr de cette version.");
        return result;
    }

    private static bool ValidateNameOrFalse(string name) { try { _ = ValidateName(name); return true; } catch (ArgumentException) { return false; } }
    private void ValidateTransferPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Choisis un fichier JSON de profil.", nameof(path));
        var full = Path.GetFullPath(path);
        var root = _stateDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Choisis un emplacement de transfert distinct du dossier interne VAYRON.", nameof(path));
    }

    private static IReadOnlyList<OptimizerProfile> DefaultProfiles()
    {
        var now = DateTimeOffset.UnixEpoch;
        return new OptimizerProfile[]
        {
            new("default-balanced", "Équilibré", "Aucun tweak forcé. Garde tes paramètres Windows actuels.", true, Array.Empty<string>(), null, now, now),
            new("default-gaming", "Gaming", "Mode Jeu activé après confirmation ; aucun gain de FPS garanti.", true, ["win-game-mode"], null, now, now),
            new("default-competitive", "Gaming compétitif", "Mode Jeu activé et captures en arrière-plan désactivées. Réactive les captures si tu en as besoin.", true, ["win-game-mode", "win-capture-off"], null, now, now),
            new("default-performance", "Performances visuelles", "Préréglage d’effets visuels Windows axé performances ; l’apparence du bureau peut changer.", true, ["win-visual-effects-performance"], null, now, now),
            new("default-energy", "Économie d’énergie", "Choisis le plan d’alimentation adapté depuis la page Énergie avant d’appliquer un profil personnalisé.", true, Array.Empty<string>(), null, now, now),
            new("default-work", "Travail", "Profil neutre sans modification forcée des paramètres du compte.", true, Array.Empty<string>(), null, now, now),
        };
    }
}
