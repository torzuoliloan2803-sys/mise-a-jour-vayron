using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

public sealed record RegistryEntry(bool Exists, string? Value, RegistryValueKind Kind);

public interface IRegistryValueStore
{
    RegistryEntry Read(string path, string name);
    void Write(string path, string name, string value, RegistryValueKind kind);
    void Delete(string path, string name);
}

public sealed class CurrentUserRegistryStore : IRegistryValueStore
{
    public RegistryEntry Read(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path, writable: false);
        if (key is null || key.GetValueNames().All(value => !string.Equals(value, name, StringComparison.OrdinalIgnoreCase)))
            return new RegistryEntry(false, null, RegistryValueKind.Unknown);
        var kind = key.GetValueKind(name);
        var raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return new RegistryEntry(true, Convert.ToString(raw, CultureInfo.InvariantCulture), kind);
    }

    public void Write(string path, string name, string value, RegistryValueKind kind)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path, writable: true)
            ?? throw new InvalidOperationException("Windows n’a pas pu ouvrir le réglage utilisateur à modifier.");
        object parsed = kind switch
        {
            RegistryValueKind.DWord when int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) => number,
            RegistryValueKind.String => value,
            _ => throw new InvalidOperationException("Le type de valeur de registre demandé n’est pas pris en charge."),
        };
        key.SetValue(name, parsed, kind);
    }

    public void Delete(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <summary>Curated, user-scoped Windows changes with a durable snapshot, verification and guarded undo.</summary>
public sealed class OptimizationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly IReadOnlyDictionary<string, OptimizationDefinition> Definitions = CreateDefinitions();
    private static readonly Mutex OperationMutex = new(false, @"Local\VAYRON-Optimization-Change");
    private readonly IRegistryValueStore _registry;
    private readonly string _stateDirectory;
    private readonly ISystemRestorePointService _restorePoints;

    public OptimizationService(IRegistryValueStore? registry = null, string? stateDirectory = null, ISystemRestorePointService? restorePoints = null)
    {
        _registry = registry ?? new CurrentUserRegistryStore();
        _restorePoints = restorePoints ?? new SystemRestorePointService();
        _stateDirectory = Path.GetFullPath(stateDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VAYRON", "Optimizer", "optimizations"));
    }

    public IReadOnlyList<OptimizationItem> Catalog => Definitions.Values.Select(definition => definition.Item)
        .OrderBy(item => item.Category, StringComparer.CurrentCultureIgnoreCase)
        .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    public bool IsApplied(string id)
    {
        return ReadStatus(id).State == OptimizationApplicationState.Applied;
    }

    public OptimizationStatus ReadStatus(string id)
    {
        var definition = GetDefinition(id);
        if (!definition.Item.IsExecutable) return new(id, OptimizationApplicationState.Guide, "Guide uniquement — aucune action système exécutable.");
        var state = ReadState(id);
        if (state is null) return new(id, OptimizationApplicationState.Available, "Prêt à appliquer — une sauvegarde sera créée avant modification.");
        if (state.Applied.All(applied => Matches(_registry.Read(applied.RegistryPath, applied.ValueName), applied)))
            return new(id, OptimizationApplicationState.Applied, $"Appliqué et vérifié le {state.AppliedAt.ToLocalTime():dd/MM/yyyy HH:mm}.");
        return new(id, OptimizationApplicationState.ChangedOutsideVayron, "Une valeur a changé après l’application. L’annulation automatique est bloquée pour préserver le réglage externe.");
    }

    public IReadOnlyList<OptimizationHistoryEntry> ReadHistory(int maximumEntries = 100)
    {
        if (maximumEntries is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(maximumEntries));
        var path = HistoryPath;
        if (!File.Exists(path) || new FileInfo(path).Length > 2 * 1024 * 1024) return Array.Empty<OptimizationHistoryEntry>();
        var entries = new Queue<OptimizationHistoryEntry>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<OptimizationHistoryEntry>(line, JsonOptions);
                if (entry is null) continue;
                entries.Enqueue(entry);
                if (entries.Count > maximumEntries) entries.Dequeue();
            }
            catch (JsonException) { }
        }
        return entries.Reverse().ToArray();
    }

    public OptimizationHistoryEntry Apply(string id) => WithLock(() => ApplyCore(GetDefinition(id)));

    public IReadOnlyList<OptimizationItem> LowRiskActions => Catalog.Where(item => item.IsExecutable && item.Risk == OptimizationRisk.Faible).ToArray();

    public OptimizationHistoryEntry ApplyLowRiskActions()
    {
        var actions = LowRiskActions.Where(item => ReadStatus(item.Id).State == OptimizationApplicationState.Available).ToArray();
        OptimizationHistoryEntry? last = null;
        var completed = new List<string>();
        try
        {
            foreach (var item in actions) { last = Apply(item.Id); completed.Add(item.Id); }
            return last ?? new(DateTimeOffset.UtcNow, "all-in-one", "apply", "Aucun réglage à faible risque disponible.");
        }
        catch
        {
            foreach (var id in completed.AsEnumerable().Reverse())
                try { Undo(id); } catch { /* Preserve the original failure; individual status explains a guarded rollback. */ }
            throw;
        }
    }

    public OptimizationHistoryEntry Undo(string id) => WithLock(() => UndoCore(GetDefinition(id)));

    private OptimizationHistoryEntry ApplyCore(OptimizationDefinition definition)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Les optimisations locales nécessitent Windows.");
        if (!definition.Item.IsExecutable || definition.Targets.Count == 0)
            throw new InvalidOperationException("Cette fiche est un guide de diagnostic ; elle ne contient aucune action système exécutable par VAYRON.");
        if (ReadState(definition.Item.Id) is not null)
            throw new InvalidOperationException("Une sauvegarde existe déjà pour ce réglage. Annulez d’abord l’application VAYRON avant de le réappliquer.");
        if (definition.Item.Risk > OptimizationRisk.Faible && !_restorePoints.CreateBeforeElevatedRiskChange())
            throw new InvalidOperationException("Aucun point de restauration Windows n’a été confirmé. L’optimisation est bloquée.");

        var previous = definition.Targets.Select(target => Snapshot(_registry.Read(target.Path, target.Name), target)).ToArray();
        var applied = definition.Targets.Select(target => new OptimizationValue(target.Path, target.Name, true, target.Value, target.Kind)).ToArray();
        var state = new OptimizationState(definition.Item.Id, previous, applied, DateTimeOffset.UtcNow);
        WriteState(state); // Keep the rollback point durable before the first Windows write.
        var written = new List<OptimizationValue>();
        try
        {
            foreach (var value in applied)
            {
                _registry.Write(value.RegistryPath, value.ValueName, value.Value!, value.Kind);
                written.Add(value);
                if (!Matches(_registry.Read(value.RegistryPath, value.ValueName), value))
                    throw new InvalidOperationException($"Windows n’a pas confirmé le réglage {value.ValueName}.");
            }
        }
        catch
        {
            RestoreValues(previous.Where(old => written.Any(current => SameTarget(old, current))));
            DeleteState(definition.Item.Id);
            throw;
        }

        return AppendHistory(definition.Item.Id, "apply", $"Réglage appliqué et vérifié : {definition.Item.Name}.");
    }

    private OptimizationHistoryEntry UndoCore(OptimizationDefinition definition)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Les optimisations locales nécessitent Windows.");
        var state = ReadState(definition.Item.Id) ?? throw new InvalidOperationException("Aucune sauvegarde VAYRON n’existe pour ce réglage.");
        foreach (var applied in state.Applied)
            if (!Matches(_registry.Read(applied.RegistryPath, applied.ValueName), applied))
                throw new InvalidOperationException($"Le réglage {applied.ValueName} a changé depuis l’action VAYRON. L’annulation est bloquée pour préserver le changement externe.");

        RestoreValues(state.Previous);
        foreach (var old in state.Previous)
        {
            var actual = _registry.Read(old.RegistryPath, old.ValueName);
            if (actual.Exists != old.Exists || (old.Exists && (actual.Value != old.Value || actual.Kind != old.Kind)))
                throw new InvalidOperationException($"La restauration de {old.ValueName} n’a pas pu être vérifiée. Le point de sauvegarde est conservé.");
        }
        DeleteState(definition.Item.Id);
        return AppendHistory(definition.Item.Id, "undo", $"Valeurs précédentes restaurées et vérifiées : {definition.Item.Name}.");
    }

    private void RestoreValues(IEnumerable<OptimizationValue> values)
    {
        foreach (var value in values.Reverse())
        {
            if (value.Exists) _registry.Write(value.RegistryPath, value.ValueName, value.Value!, value.Kind);
            else _registry.Delete(value.RegistryPath, value.ValueName);
        }
    }

    private OptimizationState? ReadState(string id)
    {
        var path = StatePath(id);
        if (!File.Exists(path)) return null;
        try
        {
            var state = JsonSerializer.Deserialize<OptimizationState>(File.ReadAllText(path, Encoding.UTF8), JsonOptions);
            if (state is null || state.Id != id) throw new InvalidDataException();
            return state;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("La sauvegarde locale de ce réglage est illisible. Aucun changement n’a été appliqué.", ex);
        }
    }

    private void WriteState(OptimizationState state)
    {
        Directory.CreateDirectory(_stateDirectory);
        var path = StatePath(state.Id);
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions), new UTF8Encoding(false));
            File.Move(temporary, path, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private void DeleteState(string id) { var path = StatePath(id); if (File.Exists(path)) File.Delete(path); }

    private OptimizationHistoryEntry AppendHistory(string id, string action, string detail)
    {
        Directory.CreateDirectory(_stateDirectory);
        if (File.Exists(HistoryPath) && new FileInfo(HistoryPath).Length > 512 * 1024)
        {
            var retained = ReadHistory(90).Reverse().ToArray();
            File.WriteAllLines(HistoryPath, retained.Select(entry => JsonSerializer.Serialize(entry, JsonOptions)), new UTF8Encoding(false));
        }
        var entry = new OptimizationHistoryEntry(DateTimeOffset.UtcNow, id, action, detail);
        File.AppendAllText(HistoryPath, JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine, new UTF8Encoding(false));
        return entry;
    }

    private string StatePath(string id) => Path.Combine(_stateDirectory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))) + ".json");
    private string HistoryPath => Path.Combine(_stateDirectory, "history.jsonl");
    private static OptimizationValue Snapshot(RegistryEntry entry, RegistryTarget target)
        => new(target.Path, target.Name, entry.Exists, entry.Value, entry.Kind);
    private static bool Matches(RegistryEntry entry, OptimizationValue expected)
        => entry.Exists == expected.Exists && (!expected.Exists || (entry.Value == expected.Value && entry.Kind == expected.Kind));
    private static bool SameTarget(OptimizationValue left, OptimizationValue right)
        => string.Equals(left.RegistryPath, right.RegistryPath, StringComparison.OrdinalIgnoreCase)
           && string.Equals(left.ValueName, right.ValueName, StringComparison.OrdinalIgnoreCase);
    private static OptimizationDefinition GetDefinition(string id)
        => Definitions.TryGetValue(id, out var definition) ? definition : throw new ArgumentOutOfRangeException(nameof(id), "Cette action n’existe pas dans le catalogue VAYRON.");

    private static T WithLock<T>(Func<T> callback)
    {
        bool acquired;
        try { acquired = OperationMutex.WaitOne(TimeSpan.FromSeconds(15)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new TimeoutException("Une autre opération VAYRON modifie actuellement les réglages.");
        try { return callback(); }
        finally { OperationMutex.ReleaseMutex(); }
    }

    private static IReadOnlyDictionary<string, OptimizationDefinition> CreateDefinitions()
    {
        const string gameBar = @"Software\Microsoft\GameBar";
        const string gameConfig = @"System\GameConfigStore";
        const string visualEffects = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects";
        const string mouse = @"Control Panel\Mouse";
        const string personalization = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        const string windowMetrics = @"Control Panel\Desktop\WindowMetrics";
        const string explorerAdvanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        var entries = new[]
        {
            new OptimizationDefinition(new OptimizationItem("win-game-mode", "Mode Jeu Windows", "Windows", "Jeux", "Autorise la gestion automatique du Mode Jeu par Windows.", "Laisse Windows prioriser certains jeux compatibles. Le bénéfice dépend du jeu et de la configuration.", "Windows 10/11 ; réglage utilisateur. Peut nécessiter le redémarrage du jeu.", OptimizationRisk.Faible, false, "Relire AutoGameModeEnabled sous HKCU\\Software\\Microsoft\\GameBar.", "Restaurer la valeur et le type préalablement sauvegardés ; si la valeur était absente, la supprimer.", true), [new RegistryTarget(gameBar, "AutoGameModeEnabled", "1", RegistryValueKind.DWord)]),
            new OptimizationDefinition(new OptimizationItem("win-capture-off", "Désactiver les captures en arrière-plan", "Windows", "Jeux", "Désactive l’enregistrement de captures d’écran/clips en arrière-plan pour l’utilisateur actuel.", "Évite l’activité de capture si tu n’utilises pas Xbox Game Bar pour enregistrer. N’augmente pas nécessairement les FPS.", "Windows 10/11 ; affecte la capture Xbox/Game Bar de cet utilisateur.", OptimizationRisk.Modéré, false, "Relire les valeurs GameDVR_Enabled et AppCaptureEnabled.", "Rétablir exactement les deux valeurs précédentes, y compris leur absence.", true), [new RegistryTarget(gameConfig, "GameDVR_Enabled", "0", RegistryValueKind.DWord), new RegistryTarget(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", "0", RegistryValueKind.DWord)]),
            new OptimizationDefinition(new OptimizationItem("win-visual-effects-performance", "Effets visuels Windows : priorité aux performances", "Windows", "Interface", "Demande à Windows d’utiliser le préréglage d’effets visuels axé sur les performances pour l’utilisateur actuel.", "Peut réduire certaines animations et effets de bureau ; ne change pas directement les performances 3D d’un jeu.", "Windows 10/11 ; personnalisation visuelle globale de l’utilisateur.", OptimizationRisk.Modéré, false, "Relire VisualFXSetting sous la clé utilisateur Explorer\\VisualEffects.", "Restaurer l’ancienne valeur DWORD, ou supprimer la valeur si elle n’existait pas.", true), [new RegistryTarget(visualEffects, "VisualFXSetting", "2", RegistryValueKind.DWord)]),
            new OptimizationDefinition(new OptimizationItem("win-mouse-acceleration-off", "Désactiver l’accélération de la souris", "Périphériques", "Souris", "Désactive la courbe d’accélération du pointeur Windows pour l’utilisateur actuel.", "Rend le déplacement du pointeur plus directement proportionnel au mouvement physique. Cela peut améliorer la régularité de la visée, selon les préférences et le jeu ; aucun gain de FPS.", "Windows 10/11 ; les jeux utilisant une entrée brute peuvent ignorer ces paramètres Windows.", OptimizationRisk.Faible, false, "Vérifier Améliorer la précision du pointeur dans Paramètres souris Windows.", "Restaurer les valeurs MouseSpeed, MouseThreshold1 et MouseThreshold2 sauvegardées par VAYRON.", true), [new RegistryTarget(mouse, "MouseSpeed", "0", RegistryValueKind.String), new RegistryTarget(mouse, "MouseThreshold1", "0", RegistryValueKind.String), new RegistryTarget(mouse, "MouseThreshold2", "0", RegistryValueKind.String)]),
            new OptimizationDefinition(new OptimizationItem("win-transparency-off", "Désactiver la transparence Windows", "Windows", "Interface", "Désactive les effets de transparence du thème pour l’utilisateur actuel.", "Réduit certains effets visuels du bureau. L’impact sur un jeu moderne est généralement faible ou nul ; l’apparence de Windows change.", "Windows 10/11 ; réglage utilisateur accessible dans Accessibilité > Effets visuels.", OptimizationRisk.Faible, false, "Relire EnableTransparency dans la clé Personalize de l’utilisateur.", "Restaurer l’ancienne valeur sauvegardée, ou supprimer la valeur si elle n’existait pas.", true), [new RegistryTarget(personalization, "EnableTransparency", "0", RegistryValueKind.DWord)]),
            new OptimizationDefinition(new OptimizationItem("win-window-animation-off", "Désactiver l’animation de réduction des fenêtres", "Windows", "Interface", "Désactive l’animation de réduction et d’agrandissement des fenêtres de l’utilisateur actuel.", "Rend ces transitions visuelles immédiates. Cela n’augmente pas les performances 3D d’un jeu.", "Windows 10/11 ; personnalisation visuelle utilisateur.", OptimizationRisk.Faible, false, "Relire MinAnimate dans la clé WindowMetrics de l’utilisateur.", "Restaurer la valeur REG_SZ précédente, ou supprimer la valeur si elle n’existait pas.", true), [new RegistryTarget(windowMetrics, "MinAnimate", "0", RegistryValueKind.String)]),
            new OptimizationDefinition(new OptimizationItem("win-disable-menu-animation", "Désactiver l’animation des menus", "Windows", "Interface", "Désactive les animations de menu pour la session utilisateur.", "Réduit une animation de bureau. N’augmente pas le rendu 3D du jeu.", "Windows 10/11 ; réglage utilisateur et effet visuel uniquement.", OptimizationRisk.Faible, false, "Vérifier MenuShowDelay sous la clé Desktop.", "Rétablir l’ancienne valeur enregistrée ou supprimer la valeur si elle n’existait pas.", true), [new RegistryTarget(@"Control Panel\Desktop", "MenuShowDelay", "0", RegistryValueKind.String)]),
            new OptimizationDefinition(new OptimizationItem("win-disable-thumbnails-cache", "Garder les miniatures Windows", "Windows", "Explorateur", "Désactive la suppression automatique du cache des miniatures à la fermeture de session.", "Évite leur reconstruction répétée dans l’Explorateur ; sans impact attendu sur les FPS en jeu.", "Windows 10/11 ; valeur utilisateur susceptible d’être ignorée selon la version.", OptimizationRisk.Modéré, false, "Vérifier DisableThumbnailCache dans Explorer\\Advanced.", "Restaurer la valeur DWORD précédente ou la supprimer si elle n’existait pas.", true), [new RegistryTarget(explorerAdvanced, "DisableThumbnailCache", "0", RegistryValueKind.DWord)]),
            new OptimizationDefinition(new OptimizationItem("guide-storage-health", "Contrôler la santé du stockage", "Stockage", "Diagnostic", "Vérifier l’état SMART et les alertes constructeur avant un nettoyage ou un benchmark.", "Détecter un disque en difficulté et protéger les données avant toute maintenance.", "État SMART disponible selon le disque, le pilote et les permissions.", OptimizationRisk.Faible, false, "Consulter les compteurs du fabricant du SSD/HDD.", "Sans objet : contrôle en lecture seule.", false, "Aucun benchmark ni accès SMART avancé lancé par cette fiche."), []),
        };
        static OptimizationDefinition Guide(string id, string name, string category, string subcategory, string description, string purpose, string compatibility, OptimizationRisk risk, string verification, string restore, string recommendation)
            => new(new OptimizationItem(id, name, category, subcategory, description, purpose, compatibility, risk, false, verification, restore, false, recommendation), []);
        var guides = new[]
        {
            Guide("guide-cpu-usage", "Repérer une charge CPU anormale", "CPU", "Diagnostic", "Comparer les processus actifs à leurs usages habituels avant de fermer une application.", "Identifier une tâche qui monopolise le processeur sans interrompre les processus système.", "CPU Intel/AMD ; mesures limitées par les permissions Windows.", OptimizationRisk.Faible, "Comparer plusieurs relevés dans Processus et dans le Gestionnaire des tâches.", "Sans objet : observation en lecture seule.", "Ne change pas la priorité d’un processus critique pour corriger une pointe passagère."),
            Guide("guide-cpu-driver", "Mettre à jour le pilote du chipset", "CPU", "Pilotes", "Vérifier les pilotes chipset du fabricant de la carte mère ou du processeur.", "Un pilote peut corriger des problèmes de stabilité ou de compatibilité ; il ne garantit pas une hausse de fréquence.", "Intel/AMD ; vérifier la carte mère et la version de Windows.", OptimizationRisk.Modéré, "Contrôler la version dans le Gestionnaire de périphériques et les notes de version officielles.", "Utiliser la restauration de pilote Windows ou l’installateur officiel précédent.", "VAYRON ne télécharge ni n’installe de pilote."),
            Guide("guide-gpu-settings", "Vérifier le profil graphique du jeu", "GPU", "Gaming", "Contrôler le profil par jeu dans AMD Software, NVIDIA App ou Intel Graphics Software.", "Les profils peuvent changer la qualité, la latence et la consommation selon le jeu.", "AMD, NVIDIA ou Intel selon l’adaptateur sélectionné.", OptimizationRisk.Modéré, "Relever chaque option avant/après dans l’outil officiel du fabricant.", "Restaurer le profil par défaut du jeu dans le panneau du fabricant.", "Aucune valeur pilote n’est modifiée par VAYRON."),
            Guide("guide-gpu-driver", "Vérifier le pilote graphique", "GPU", "Pilotes", "Guide pour vérifier le fournisseur et la date du pilote installé avant toute mise à jour.", "Un pilote à jour peut corriger des incompatibilités ; une version récente n’est pas toujours meilleure pour chaque jeu.", "AMD, NVIDIA et Intel ; télécharger depuis le fabricant officiel uniquement.", OptimizationRisk.Faible, "Contrôler la version affichée dans le Gestionnaire de périphériques ou l’application fabricant.", "Utiliser la fonction de retour de pilote de Windows ou l’installateur officiel précédent si disponible.", "Aucune mise à jour ni aucun téléchargement n’est lancé par VAYRON."),
            Guide("guide-gpu-shader-cache", "Ne pas effacer le cache shader sans raison", "GPU", "Cache graphique", "Le cache shader réduit le travail de compilation après sa première création.", "L’effacer peut provoquer une recompilation et des saccades temporaires ; ne le faire que pour dépanner un cache corrompu.", "Les chemins et l’effet dépendent du pilote et du jeu.", OptimizationRisk.Modéré, "Consulter les notes du pilote et comparer les saccades après plusieurs lancements.", "Le cache est généralement régénéré par le jeu ou le pilote, avec des ralentissements initiaux possibles.", "VAYRON n’efface aucun cache graphique."),
            Guide("guide-ram-profile", "Vérifier la fréquence RAM dans le BIOS", "RAM", "Fréquence et profils", "Comparer la fréquence configurée au profil JEDEC/XMP/EXPO indiqué sur la fiche du kit mémoire.", "Les profils XMP/EXPO sont des réglages d’overclocking mémoire et ne sont pas garantis sur toutes les combinaisons CPU/carte mère.", "Consulter la QVL de la carte mère, la génération CPU et les références des modules.", OptimizationRisk.Avancé, "Vérifier la fréquence rapportée par l’UEFI et par un outil système fiable après redémarrage.", "Désactiver le profil et revenir aux valeurs JEDEC si erreurs ou démarrages instables.", "VAYRON ne modifie pas le BIOS."),
            Guide("guide-ram-channel", "Vérifier les canaux mémoire", "RAM", "Configuration", "Consulter la documentation des slots recommandés par le fabricant de la carte mère.", "Des modules installés dans les bons slots peuvent activer le mode mémoire prévu par la plateforme.", "La topologie et l’ordre des slots varient selon chaque carte mère.", OptimizationRisk.Modéré, "Vérifier le manuel et l’indication de canal dans l’UEFI ; WMI seul ne prouve pas le dual channel.", "Replacer les modules dans les slots documentés, PC éteint et débranché.", "Ne jamais déduire le dual channel du nombre de barrettes uniquement."),
            Guide("guide-storage-space", "Garder de l’espace libre sur le volume système", "Stockage", "Capacité", "Surveiller l’espace disponible avant les mises à jour Windows, jeux et caches.", "Le manque d’espace peut bloquer les mises à jour ou les installations ; libérer de l’espace n’augmente pas automatiquement les FPS.", "Volumes locaux affichés sur le tableau de bord.", OptimizationRisk.Faible, "Comparer la capacité libre du volume sélectionné dans l’Explorateur et dans Windows Storage.", "Restaurer les fichiers supprimés depuis la Corbeille ou une sauvegarde.", "Utilise l’outil Stockage Windows pour choisir les fichiers à nettoyer."),
            Guide("guide-network-latency", "Diagnostiquer la latence réseau", "Réseau", "Latence", "Comparer un test par câble et Wi-Fi et vérifier les pertes vers le routeur et le serveur du jeu.", "La latence dépend du routage, du serveur, de la congestion et de la liaison locale.", "Les pings ICMP peuvent être filtrés par certains serveurs.", OptimizationRisk.Faible, "Faire plusieurs mesures pendant la même plage horaire et distinguer ping, jitter et perte.", "Sans objet : mesure uniquement.", "Changer le DNS ne réduit pas la latence d’un serveur déjà connecté."),
            Guide("guide-network-adapter", "Vérifier le lien Ethernet/Wi-Fi", "Réseau", "Adaptateurs", "Contrôler le débit de lien, la qualité du signal, le câble et les pilotes avant de modifier TCP.", "Éliminer une limitation physique ou radio observable avant tout changement logiciel.", "Selon l’adaptateur, le routeur, le câble et le point d’accès.", OptimizationRisk.Faible, "Vérifier l’état et le débit dans Paramètres Windows et comparer avec un test local.", "Rétablir les paramètres du pilote ou du routeur documentés.", "VAYRON n’applique aucun tweak TCP ou DNS."),
            Guide("guide-energy-plan", "Choisir le plan d’alimentation adapté", "Énergie", "Plans Windows", "Comparer les plans Windows existants selon l’usage sur secteur ou sur batterie.", "Les plans peuvent modifier veille, réactivité et consommation ; ils ne garantissent pas plus de FPS.", "Plans fournis par Windows ou le fabricant.", OptimizationRisk.Modéré, "Relire le plan actif dans Windows et vérifier la veille après changement.", "Réactiver le plan précédent depuis Énergie dans VAYRON.", "L’action réversible de sélection se trouve sur la page Énergie."),
            Guide("guide-windows-gaming", "Vérifier les options de jeu Windows", "Windows", "Gaming", "Contrôler le Mode Jeu, la Xbox Game Bar et la capture en fonction de tes usages.", "Ces options ont des effets différents selon le matériel et les fonctions d’enregistrement utilisées.", "Windows 10/11 et comptes utilisateur locaux.", OptimizationRisk.Faible, "Relire chaque option dans Paramètres > Jeux.", "Rétablir les options précédentes dans Paramètres ou annuler l’action VAYRON correspondante.", "Les réglages VAYRON disponibles sont limités et peuvent être annulés."),
            Guide("guide-windows-security", "Ne pas désactiver Defender ou le pare-feu", "Sécurité", "Protection", "Conserver les protections Windows et examiner les alertes avant d’installer un outil d’optimisation.", "Les services de sécurité protègent le système et les comptes, indépendamment du gain de performance supposé.", "Toutes les versions Windows prises en charge.", OptimizationRisk.Expert, "Vérifier l’état dans Sécurité Windows et la politique de l’organisation.", "Réactiver immédiatement toute protection désactivée par erreur.", "VAYRON ne désactive ni antivirus, ni pare-feu, ni protections essentielles."),
            Guide("guide-privacy-permissions", "Examiner les autorisations des applications", "Confidentialité", "Autorisations", "Parcourir les autorisations Windows par application et révoquer seulement celles que tu ne souhaites pas accorder.", "Réduit l’accès d’une application à des données ou périphériques selon ton besoin.", "Les catégories et réglages disponibles varient selon la version Windows.", OptimizationRisk.Modéré, "Relire Paramètres > Confidentialité et sécurité après chaque choix.", "Réactiver l’autorisation dans les paramètres Windows si une fonction cesse de marcher.", "VAYRON ouvre les paramètres Windows uniquement sur demande."),
            Guide("guide-audio-latency", "Vérifier la latence et le périphérique audio", "Audio", "Diagnostic", "Vérifier le périphérique sélectionné, le format et les pilotes audio avant de changer la taille de tampon d’un logiciel.", "Les réglages audio influent sur latence et stabilité selon le périphérique et l’application.", "Pilote fabricant, interface USB et moteur audio du logiciel.", OptimizationRisk.Modéré, "Comparer enregistrement/lecture dans le panneau du fabricant et les paramètres Windows.", "Restaurer le format précédent ou le pilote précédent.", "Aucun périphérique audio n’est reconfiguré par VAYRON."),
            Guide("guide-input-polling", "Vérifier le polling rate des périphériques", "Périphériques", "Souris et clavier", "Consulter l’outil officiel du fabricant pour connaître la fréquence de rapport et le profil actif.", "Un polling rate plus élevé peut accroître la charge CPU et n’améliore pas chaque jeu ou périphérique.", "Souris, clavier, firmware et USB pris en charge.", OptimizationRisk.Modéré, "Vérifier la valeur dans l’application fabricant et mesurer avec son outil officiel.", "Restaurer le profil précédent dans le logiciel fabricant.", "Aucun périphérique n’est overclocké ni reprogrammé par VAYRON."),
            Guide("guide-startup", "Examiner les applications au démarrage", "Applications", "Démarrage", "Identifier les applications non nécessaires au démarrage avant de modifier leur lancement automatique.", "Retirer une application du démarrage peut accélérer la connexion, mais n’améliore pas nécessairement les FPS en jeu.", "Entrées Run et dossiers de démarrage accessibles à l’utilisateur.", OptimizationRisk.Modéré, "Vérifier les effets dans Gestionnaire des tâches > Applications de démarrage après redémarrage.", "Réactiver l’entrée ou lancer l’application à la main.", "VAYRON n’efface aucune entrée de démarrage inconnue."),
            Guide("guide-maintenance", "Utiliser le nettoyage Stockage Windows", "Maintenance", "Fichiers temporaires", "Choisir les catégories temporaires dans les paramètres de stockage natifs au lieu de supprimer des dossiers sans analyse.", "Évite d’effacer des fichiers de jeu ou des caches utiles ; examine le contenu avant validation.", "Windows 10/11 ; les catégories varient selon la version.", OptimizationRisk.Modéré, "Contrôler l’espace libéré dans Stockage Windows après le nettoyage.", "Les fichiers supprimés ne sont récupérables que s’ils restent dans la Corbeille ou une sauvegarde.", "VAYRON ne supprime pas automatiquement les fichiers temporaires."),
            Guide("guide-registry", "Éviter les nettoyeurs de registre", "Registre Windows", "Stabilité", "Ne modifier que les paramètres documentés, vérifiés et sauvegardés ; ignorer les listes génériques de clés prétendument inutiles.", "Un nettoyage de registre ne garantit pas d’amélioration de performance et peut casser des applications.", "Toute modification du registre utilisateur ou système peut affecter Windows.", OptimizationRisk.Expert, "Vérifier la valeur avec son éditeur et une documentation officielle.", "Restaurer une exportation préalable de la clé si Windows et l’application le permettent.", "Le catalogue VAYRON n’exécute que les valeurs explicites documentées."),
            Guide("guide-debloat", "Identifier les composants Windows avant désinstallation", "Debloat", "Applications", "Vérifier l’éditeur, la dépendance et le rôle d’une application avant d’utiliser Désinstaller dans Paramètres.", "Certaines applications visibles soutiennent des composants, pilotes ou services que d’autres applications utilisent.", "Les applications facultatives et les composants intégrés diffèrent selon l’édition Windows.", OptimizationRisk.Avancé, "Vérifier la liste des fonctions Windows et les dépendances officielles avant toute suppression.", "Réinstaller depuis Microsoft Store ou le support officiel, si le paquet est toujours disponible.", "Aucun script de debloat aveugle n’est exécuté."),
            Guide("guide-gameconfig", "Comparer GameUserSettings Fortnite", "Gaming", "Profils Fortnite", "Sauvegarder le fichier Fortnite avant toute édition et vérifier les clés réellement documentées.", "Des réglages de qualité et de rendu peuvent changer la charge et la lisibilité sans promettre un nombre de FPS.", "Le format et le comportement dépendent de la version actuelle de Fortnite.", OptimizationRisk.Modéré, "Relire le fichier après fermeture du jeu et vérifier les options dans Fortnite.", "Restaurer une copie VAYRON vérifiée depuis la page Fortnite.", "Aucune injection, modification mémoire ou technique de contournement anti-cheat."),
        };
        return entries.Concat(guides).ToDictionary(definition => definition.Item.Id, StringComparer.OrdinalIgnoreCase);
    }

    private sealed record RegistryTarget(string Path, string Name, string Value, RegistryValueKind Kind);
    private sealed record OptimizationDefinition(OptimizationItem Item, IReadOnlyList<RegistryTarget> Targets);
}
