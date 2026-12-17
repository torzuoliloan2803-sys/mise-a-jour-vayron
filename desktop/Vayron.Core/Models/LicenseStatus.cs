namespace Vayron.Core.Models;

public sealed record LicenseStatus(bool IsValid, string? Type, DateTimeOffset? ExpiresAt, bool FirstActivation, string? ErrorCode, DateTimeOffset CheckedAt, string? TicketUrl = null);
public sealed record HardwareIdResult(string Sha256, string SourceDescription);
