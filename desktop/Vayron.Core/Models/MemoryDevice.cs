namespace Vayron.Core.Models;

public sealed record MemoryModule(
    string DeviceId,
    string Location,
    ulong CapacityBytes,
    string Manufacturer,
    int? ConfiguredSpeedMhz,
    int? RatedSpeedMhz,
    string MemoryType,
    string FormFactor)
{
    public string CapacityDisplay => CapacityBytes >= 1024UL * 1024 * 1024
        ? $"{CapacityBytes / 1024d / 1024 / 1024:N1} Go"
        : $"{CapacityBytes / 1024d / 1024:N0} Mo";

    public string SpeedDisplay => ConfiguredSpeedMhz is > 0
        ? $"{ConfiguredSpeedMhz} MHz configurés{(RatedSpeedMhz is > 0 ? $" · {RatedSpeedMhz} MHz déclarés" : "")}"
        : RatedSpeedMhz is > 0 ? $"{RatedSpeedMhz} MHz déclarés · vitesse configurée indisponible" : "Fréquence non exposée par Windows";

    public string DetailDisplay => string.Join(" · ", new[] { Manufacturer, MemoryType, FormFactor }.Where(value => !string.IsNullOrWhiteSpace(value)));
}

public sealed record MemoryInventory(IReadOnlyList<MemoryModule> Modules, string? UnavailableReason)
{
    public ulong InstalledCapacityBytes => Modules.Aggregate(0UL, (total, module) => total + module.CapacityBytes);
}
