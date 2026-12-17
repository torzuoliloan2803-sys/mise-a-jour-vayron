using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

public sealed record PowerCfgResult(int ExitCode, string StandardOutput, string StandardError);

public interface IPowerCfgRunner
{
    PowerCfgResult Run(params string[] arguments);
}

public sealed class PowerCfgRunner : IPowerCfgRunner
{
    public PowerCfgResult Run(params string[] arguments)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("La gestion des plans d’alimentation nécessite Windows.");

        var startInfo = new ProcessStartInfo("powercfg.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Windows n’a pas pu démarrer powercfg.exe.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(10_000))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException("powercfg.exe n’a pas répondu dans le délai de 10 secondes.");
        }
        Task.WaitAll(stdoutTask, stderrTask);
        return new PowerCfgResult(process.ExitCode, stdoutTask.Result, stderrTask.Result);
    }
}

/// <summary>Reads and changes only the active Windows power scheme, with a durable one-step undo.</summary>
public sealed class PowerPlanService
{
    private static readonly Guid UltimatePerformanceSource = Guid.Parse("e9a42b02-d5df-448d-aa00-03f14749eb61");
    private static readonly Guid HighPerformanceSource = Guid.Parse("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private const string VayronPlanName = "VAYRON OPTIMIZER | Performance";
    private static readonly Mutex OperationMutex = new(initiallyOwned: false, name: @"Local\VAYRON-PowerPlan-Change");
    private static readonly Regex PlanPattern = new(
        @"(?<id>[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12})\s+\((?<name>[^)\r\n]+)\)(?<active>\s*\*)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex GuidPattern = new(
        @"[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IPowerCfgRunner _runner;
    private readonly string _stateDirectory;

    public PowerPlanService(IPowerCfgRunner? runner = null, string? stateDirectory = null)
    {
        _runner = runner ?? new PowerCfgRunner();
        _stateDirectory = Path.GetFullPath(stateDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VAYRON", "Optimizer"));
    }

    public PowerPlanSnapshot ReadSnapshot()
    {
        var plans = ReadPlans();
        var activeId = ReadActivePlanId();
        var active = plans.FirstOrDefault(plan => plan.Id == activeId)
            ?? throw new InvalidOperationException("Le plan actif n’apparaît pas dans la liste renvoyée par Windows.");
        var undo = ReadUndoState();
        var previous = undo is null ? null : plans.FirstOrDefault(plan => plan.Id == undo.PreviousPlanId);
        var canUndo = undo is not null && previous is not null && undo.AppliedPlanId == active.Id;
        var description = canUndo
            ? $"Restaurer « {previous!.Name} », le plan actif avant le dernier changement VAYRON."
            : undo is null
                ? "Aucun changement VAYRON à annuler."
                : "Le plan actuel a changé depuis la dernière opération VAYRON ; l’annulation est désactivée pour éviter d’écraser ce choix.";
        return new PowerPlanSnapshot(plans, active, canUndo, description);
    }

    public IReadOnlyList<PowerPlanHistoryEntry> ReadHistory(int maximumEntries = 25)
    {
        if (maximumEntries is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(maximumEntries));
        if (!File.Exists(HistoryPath)) return Array.Empty<PowerPlanHistoryEntry>();
        if (new FileInfo(HistoryPath).Length > 2 * 1024 * 1024) return Array.Empty<PowerPlanHistoryEntry>();
        var entries = new Queue<PowerPlanHistoryEntry>();
        foreach (var line in File.ReadLines(HistoryPath, Encoding.UTF8))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<PowerPlanHistoryEntry>(line, JsonOptions);
                if (entry is null) continue;
                entries.Enqueue(entry);
                if (entries.Count > maximumEntries) entries.Dequeue();
            }
            catch (JsonException) { }
        }
        return entries.Reverse().ToArray();
    }

    public PowerPlanOperation Apply(Guid planId)
        => WithOperationLock(() => ApplyCore(planId));

    /// <summary>Creates (once) a branded plan from a Windows performance scheme, tunes supported AC settings, and activates it reversibly.</summary>
    public PowerPlanOperation CreateAndActivateVayronPerformancePlan()
        => WithOperationLock(CreateAndActivateVayronPerformancePlanCore);

    private PowerPlanOperation CreateAndActivateVayronPerformancePlanCore()
    {
        var existing = ReadPlans().FirstOrDefault(plan => string.Equals(plan.Name, VayronPlanName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return ApplyCore(existing.Id);

        Guid createdId = Guid.Empty;
        var errors = new List<string>();
        foreach (var source in new[] { UltimatePerformanceSource, HighPerformanceSource })
        {
            var duplicate = _runner.Run("/duplicatescheme", source.ToString("D"));
            var match = GuidPattern.Match(duplicate.StandardOutput);
            if (duplicate.ExitCode == 0 && match.Success && Guid.TryParse(match.Value, out createdId)) break;
            var reason = string.IsNullOrWhiteSpace(duplicate.StandardError) ? duplicate.StandardOutput : duplicate.StandardError;
            if (!string.IsNullOrWhiteSpace(reason)) errors.Add(reason.Trim());
        }
        if (createdId == Guid.Empty)
            throw new InvalidOperationException($"Windows n’a pas pu créer le plan depuis ses schémas de performance. {string.Join(" · ", errors.Take(2))}".Trim());

        try
        {
            EnsureCommandSucceeded(_runner.Run("/changename", createdId.ToString("D"), VayronPlanName, "Plan gaming VAYRON, dérivé d’un plan de performance Windows."), "nommer le plan VAYRON");

            // Favor rapid response on AC without pinning the CPU at full clock while idle.
            EnsureCommandSucceeded(_runner.Run("/setacvalueindex", createdId.ToString("D"), "SUB_PROCESSOR", "PROCTHROTTLEMIN", "5"), "régler le minimum CPU sur secteur");
            EnsureCommandSucceeded(_runner.Run("/setacvalueindex", createdId.ToString("D"), "SUB_PROCESSOR", "PROCTHROTTLEMAX", "100"), "régler le maximum CPU sur secteur");

            // These are optional on some OEM platforms. Keep the Windows baseline when unsupported.
            _runner.Run("/setacvalueindex", createdId.ToString("D"), "SUB_PROCESSOR", "PERFBOOSTMODE", "2");
            _runner.Run("/setacvalueindex", createdId.ToString("D"), "SUB_PCIEXPRESS", "ASPM", "0");

            if (ReadPlans().All(plan => plan.Id != createdId))
                throw new InvalidOperationException("Windows a créé le plan, mais ne l’a pas retourné dans sa liste.");
            return ApplyCore(createdId);
        }
        catch
        {
            try
            {
                if (ReadActivePlanId() != createdId)
                {
                    if (ReadUndoState()?.AppliedPlanId == createdId) DeleteUndoState();
                    _runner.Run("/delete", createdId.ToString("D"));
                }
            }
            catch (Exception cleanupError) when (cleanupError is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception) { }
            throw;
        }
    }

    private PowerPlanOperation ApplyCore(Guid planId)
    {
        var plans = ReadPlans();
        var target = plans.FirstOrDefault(plan => plan.Id == planId)
            ?? throw new InvalidOperationException("Ce plan n’est plus disponible dans Windows. Actualisez la liste.");
        var beforeId = ReadActivePlanId();
        var before = plans.FirstOrDefault(plan => plan.Id == beforeId)
            ?? throw new InvalidOperationException("Le plan d’alimentation actif est inconnu.");
        if (before.Id == target.Id) return new PowerPlanOperation(before, target, Changed: false, HistoryWritten: true);

        // Persist the rollback point before changing Windows so it survives an interrupted session.
        WriteUndoState(new UndoState(before.Id, target.Id, DateTimeOffset.UtcNow));
        var command = _runner.Run("/setactive", target.Id.ToString("D"));
        var afterId = ReadActivePlanId();
        if (afterId != target.Id)
        {
            if (afterId != before.Id) TryRestore(before.Id);
            var detail = string.IsNullOrWhiteSpace(command.StandardError) ? "" : $" Détail Windows : {command.StandardError.Trim()}";
            throw new InvalidOperationException($"Windows n’a pas confirmé le plan « {target.Name} » (code {command.ExitCode}).{detail}");
        }

        var after = plans.First(plan => plan.Id == afterId);
        var historyWritten = TryAppendHistory("apply", before, after);
        return new PowerPlanOperation(before, after, Changed: true, HistoryWritten: historyWritten);
    }

    public PowerPlanOperation UndoLastChange()
        => WithOperationLock(UndoLastChangeCore);

    private PowerPlanOperation UndoLastChangeCore()
    {
        var undo = ReadUndoState() ?? throw new InvalidOperationException("Aucun changement VAYRON à annuler.");
        var plans = ReadPlans();
        var before = plans.FirstOrDefault(plan => plan.Id == undo.PreviousPlanId)
            ?? throw new InvalidOperationException("Le plan précédent n’existe plus dans Windows.");
        var currentId = ReadActivePlanId();
        var after = plans.FirstOrDefault(plan => plan.Id == currentId)
            ?? throw new InvalidOperationException("Le plan d’alimentation actif est inconnu.");
        if (after.Id != undo.AppliedPlanId)
            throw new InvalidOperationException("Le plan actif a été changé depuis la dernière opération VAYRON. Actualisez avant de continuer.");

        var command = _runner.Run("/setactive", before.Id.ToString("D"));
        var restoredId = ReadActivePlanId();
        if (restoredId != before.Id)
        {
            var detail = string.IsNullOrWhiteSpace(command.StandardError) ? "" : $" Détail Windows : {command.StandardError.Trim()}";
            throw new InvalidOperationException($"Windows n’a pas confirmé le retour au plan « {before.Name} » (code {command.ExitCode}).{detail}");
        }

        DeleteUndoState();
        var historyWritten = TryAppendHistory("undo", after, before);
        return new PowerPlanOperation(after, before, Changed: true, HistoryWritten: historyWritten);
    }

    private IReadOnlyList<PowerPlan> ReadPlans()
    {
        var result = _runner.Run("/list");
        EnsureCommandSucceeded(result, "lire les plans d’alimentation");
        var plans = new List<PowerPlan>();
        foreach (Match match in PlanPattern.Matches(result.StandardOutput))
        {
            if (!Guid.TryParse(match.Groups["id"].Value, out var id)) continue;
            var name = match.Groups["name"].Value.Trim();
            if (name.Length == 0) continue;
            plans.Add(new PowerPlan(id, name, match.Groups["active"].Success));
        }
        return plans.DistinctBy(plan => plan.Id).ToArray();
    }

    private Guid ReadActivePlanId()
    {
        var result = _runner.Run("/getactivescheme");
        EnsureCommandSucceeded(result, "lire le plan d’alimentation actif");
        var match = GuidPattern.Match(result.StandardOutput);
        if (!match.Success || !Guid.TryParse(match.Value, out var id))
            throw new InvalidOperationException("Windows n’a pas renvoyé un identifiant de plan d’alimentation valide.");
        return id;
    }

    private void TryRestore(Guid planId)
    {
        try
        {
            _runner.Run("/setactive", planId.ToString("D"));
            if (ReadActivePlanId() != planId)
                throw new InvalidOperationException("Windows n’a pas confirmé le rétablissement du plan précédent.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception)
        {
            throw new InvalidOperationException("L’application du nouveau plan a échoué et le rétablissement automatique du plan précédent a également échoué. Vérifie le plan Windows actif avant toute nouvelle action.", ex);
        }
    }

    private UndoState? ReadUndoState()
    {
        var path = UndoStatePath;
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<UndoState>(File.ReadAllText(path, Encoding.UTF8), JsonOptions); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("Le point d’annulation du plan d’alimentation est illisible. Il n’a pas été modifié.", ex);
        }
    }

    private void WriteUndoState(UndoState state)
    {
        Directory.CreateDirectory(_stateDirectory);
        var temp = Path.Combine(_stateDirectory, $".power-plan-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(state, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, UndoStatePath, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private void DeleteUndoState()
    {
        if (File.Exists(UndoStatePath)) File.Delete(UndoStatePath);
    }

    private bool TryAppendHistory(string action, PowerPlan before, PowerPlan after)
    {
        try
        {
            Directory.CreateDirectory(_stateDirectory);
            if (File.Exists(HistoryPath) && new FileInfo(HistoryPath).Length > 256 * 1024)
            {
                var retained = ReadHistory(maximumEntries: 24).Reverse().ToArray();
                var rotated = Path.Combine(_stateDirectory, $".power-plan-history-{Guid.NewGuid():N}.tmp");
                try
                {
                    var content = string.Concat(retained.Select(entry => JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine));
                    File.WriteAllText(rotated, content, new UTF8Encoding(false));
                    File.Move(rotated, HistoryPath, overwrite: true);
                }
                finally { if (File.Exists(rotated)) File.Delete(rotated); }
            }
            var entry = new PowerPlanHistoryEntry(DateTimeOffset.UtcNow, action, before.Id, before.Name, after.Id, after.Name);
            File.AppendAllText(HistoryPath, JsonSerializer.Serialize(entry, JsonOptions) + Environment.NewLine, new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void EnsureCommandSucceeded(PowerCfgResult result, string operation)
    {
        if (result.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(result.StandardError) ? "" : $" {result.StandardError.Trim()}";
            throw new InvalidOperationException($"Impossible de {operation} (code {result.ExitCode}).{detail}");
        }
    }

    private static T WithOperationLock<T>(Func<T> operation)
    {
        bool acquired;
        try { acquired = OperationMutex.WaitOne(TimeSpan.FromSeconds(15)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new TimeoutException("Une autre opération VAYRON modifie actuellement le plan d’alimentation.");
        try { return operation(); }
        finally { OperationMutex.ReleaseMutex(); }
    }

    private string UndoStatePath => Path.Combine(_stateDirectory, "power-plan-undo.json");
    private string HistoryPath => Path.Combine(_stateDirectory, "power-plan-history.jsonl");

    private sealed record UndoState(Guid PreviousPlanId, Guid AppliedPlanId, DateTimeOffset ChangedAt);
}
