namespace Vayron.Core.Models;

public sealed record OptimizerProfile(
    string Id,
    string Name,
    string Description,
    bool IsBuiltIn,
    IReadOnlyList<string> OptimizationIds,
    Guid? PowerPlanId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record AppliedProfileState(string ProfileId, IReadOnlyList<string> OptimizationIds, Guid? PowerPlanId, DateTimeOffset AppliedAt);
