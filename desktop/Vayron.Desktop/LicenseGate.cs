namespace Vayron_Desktop;

public static class LicenseGate
{
    private static DateTimeOffset? _expiresAt;
    private static bool _activated;
    public static event Action? AccessGranted;
    public static event Action? AccessRevoked;

    public static bool IsActive
    {
        get
        {
            if (_expiresAt is { } expiry && expiry <= DateTimeOffset.UtcNow)
            {
                _activated = false;
                _expiresAt = null;
                AccessRevoked?.Invoke();
            }
            return _activated;
        }
    }

    public static void Activate(DateTimeOffset? expiresAt)
    {
        var wasActive = _activated;
        _expiresAt = expiresAt;
        _activated = !expiresAt.HasValue || expiresAt.Value > DateTimeOffset.UtcNow;
        if (_activated && !wasActive) AccessGranted?.Invoke();
        else if (!_activated && wasActive) AccessRevoked?.Invoke();
    }

    public static void Revoke()
    {
        var wasActive = _activated;
        _activated = false;
        _expiresAt = null;
        if (wasActive) AccessRevoked?.Invoke();
    }
}
