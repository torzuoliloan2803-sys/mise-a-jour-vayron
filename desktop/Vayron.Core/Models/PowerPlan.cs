namespace Vayron.Core.Models;

public sealed record PowerPlan(Guid Id, string Name, bool IsActive);

public sealed record PowerPlanSnapshot(
    IReadOnlyList<PowerPlan> Plans,
    PowerPlan? ActivePlan,
    bool CanUndo,
    string UndoDescription);

public sealed record PowerPlanOperation(
    PowerPlan Before,
    PowerPlan After,
    bool Changed,
    bool HistoryWritten);

public sealed record PowerPlanHistoryEntry(
    DateTimeOffset Timestamp,
    string Action,
    Guid BeforePlanId,
    string BeforePlanName,
    Guid AfterPlanId,
    string AfterPlanName)
{
    public string ActionLabel => Action == "undo" ? "RESTAURATION" : "CHANGEMENT";
    public string DisplaySummary => $"{BeforePlanName} → {AfterPlanName}";
    public string DisplayTime => Timestamp.ToLocalTime().ToString("dd/MM/yyyy · HH:mm");
}
