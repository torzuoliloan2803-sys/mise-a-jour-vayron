namespace Vayron.Core.Models;

public sealed record LicenseStatus(
    bool IsValid,
    string? Type,
    DateTimeOffset? ExpiresAt,
    bool FirstActivation,
    string? ErrorCode,
    DateTimeOffset CheckedAt,
    string? TicketUrl = null,
    string? DiscordUsername = null,
    IReadOnlyList<string>? DiscordRoles = null,
    IReadOnlyList<string>? DisabledOptimizationIds = null,
    IReadOnlyList<string>? StaffPermissions = null);

public sealed record HardwareIdResult(string Sha256, string SourceDescription);
