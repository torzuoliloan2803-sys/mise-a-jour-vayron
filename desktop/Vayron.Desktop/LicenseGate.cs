namespace Vayron_Desktop;

/// <summary>In-memory access gate: authorization is rechecked with the server at every application launch.</summary>
public static class LicenseGate
{
    private static DateTimeOffset? _expiresAt;
    private static bool _activated;
    public static event Action? AccessGranted;
    public static bool IsActive
    {
        get
        {
            if (_expiresAt is { } expiry && expiry <= DateTimeOffset.UtcNow) _activated = false;
            return _activated;
        }
    }
    public static void Activate(DateTimeOffset? expiresAt)
    {
        _expiresAt = expiresAt;
        _activated = !expiresAt.HasValue || expiresAt.Value > DateTimeOffset.UtcNow;
        if (_activated) AccessGranted?.Invoke();
    }
    public static void Revoke() { _activated = false; _expiresAt = null; }
}
