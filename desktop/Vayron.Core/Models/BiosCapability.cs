namespace Vayron.Core.Models;

public sealed record BiosCapability(
    string Name,
    string DetectedState,
    string Compatibility,
    string Explanation,
    bool CanChangeFromWindows);
