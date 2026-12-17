namespace Vayron.Core.Models;

public sealed record GpuDevice(
    string DeviceId,
    string Name,
    string DriverVersion,
    ulong? DedicatedMemoryBytes)
{
    public string DisplayName => DedicatedMemoryBytes is > 0
        ? $"{Name} · {FormatBytes(DedicatedMemoryBytes.Value)}"
        : Name;

    public string MemoryDescription => DedicatedMemoryBytes is > 0
        ? $"Mémoire vidéo dédiée déclarée par Windows : {FormatBytes(DedicatedMemoryBytes.Value)}"
        : "La mémoire vidéo dédiée n’est pas exposée de façon fiable par ce pilote.";

    private static string FormatBytes(ulong bytes) => bytes >= 1024UL * 1024 * 1024
        ? $"{bytes / 1024d / 1024 / 1024:N1} Go"
        : $"{bytes / 1024d / 1024:N0} Mo";
}

public sealed record StorageVolume(
    string DeviceId,
    string VolumeLabel,
    string FileSystem,
    long TotalBytes,
    long AvailableBytes,
    bool IsSystemVolume)
{
    public string DisplayName => string.IsNullOrWhiteSpace(VolumeLabel)
        ? $"{DeviceId} · {FileSystem}"
        : $"{DeviceId} · {VolumeLabel}";

    public double UsagePercent => TotalBytes > 0
        ? Math.Clamp((TotalBytes - AvailableBytes) * 100d / TotalBytes, 0d, 100d)
        : 0;
}

public sealed record HardwareInventory(
    IReadOnlyList<GpuDevice> Gpus,
    IReadOnlyList<StorageVolume> Volumes,
    string? GpuError = null);
