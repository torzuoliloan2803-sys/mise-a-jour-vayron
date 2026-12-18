namespace Vayron.Core.Models;

public sealed record BiosCapability(
    string Name,
    string DetectedState,
    string Compatibility,
    string Explanation,
    bool CanChangeFromWindows)
{
    public bool RequiresFirmwareMenu => !CanChangeFromWindows;
    public string ActionLabel => CanChangeFromWindows ? "Appliquer depuis Windows" : "Accéder au BIOS / UEFI";
}