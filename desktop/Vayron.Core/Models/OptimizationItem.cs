namespace Vayron.Core.Models;

public enum OptimizationRisk { Faible, Modéré, Avancé, Expert }

public sealed record OptimizationItem(
    string Id,
    string Name,
    string Category,
    string Subcategory,
    string Description,
    string Purpose,
    string Compatibility,
    OptimizationRisk Risk,
    bool RequiresRestart,
    string Verification,
    string Restore,
    bool IsExecutable,
    string? Recommendation = null);

public enum OptimizationApplicationState { Guide, Available, Applied, ChangedOutsideVayron }
public sealed record OptimizationStatus(string Id, OptimizationApplicationState State, string Description);

public sealed record OptimizationValue(string RegistryPath, string ValueName, bool Exists, string? Value, Microsoft.Win32.RegistryValueKind Kind);
public sealed record OptimizationState(string Id, IReadOnlyList<OptimizationValue> Previous, IReadOnlyList<OptimizationValue> Applied, DateTimeOffset AppliedAt);
public sealed record OptimizationHistoryEntry(DateTimeOffset At, string Id, string Action, string Detail);
