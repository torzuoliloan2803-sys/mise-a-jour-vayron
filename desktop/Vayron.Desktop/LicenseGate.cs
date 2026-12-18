namespace Vayron_Desktop;

/// <summary>In-memory access gate and server-authorized optimization catalog for this app session.</summary>
public static class LicenseGate
{
    private static DateTimeOffset? _expiresAt;
    private static bool _activated;
    private static HashSet<string> _disabledOptimizationIds = new(StringComparer.OrdinalIgnoreCase);
    private static HashSet<string> _staffPermissions = new(StringComparer.OrdinalIgnoreCase);
    public static event Action? AccessGranted;
    public static bool IsActive
    {
        get
        {
            if (_expiresAt is { } expiry && expiry <= DateTimeOffset.UtcNow) _activated = false;
            return _activated;
        }
    }
    public static IReadOnlySet<string> DisabledOptimizationIds => _disabledOptimizationIds;
    public static IReadOnlySet<string> StaffPermissions => _staffPermissions;

    public static void Activate(DateTimeOffset? expiresAt, IEnumerable<string>? disabledOptimizationIds = null, IEnumerable<string>? staffPermissions = null)
    {
        _expiresAt = expiresAt;
        _activated = !expiresAt.HasValue || expiresAt.Value > DateTimeOffset.UtcNow;
        _disabledOptimizationIds = new HashSet<string>(
            disabledOptimizationIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        _staffPermissions = new HashSet<string>(staffPermissions ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        if (_activated) AccessGranted?.Invoke();
    }
    public static void Revoke()
    {
        _activated = false;
        _expiresAt = null;
        _disabledOptimizationIds.Clear();
        _staffPermissions.Clear();
    }
}
