using Vayron.Core.Models;

namespace Vayron.Core.Services;

public static class HardwareSelection
{
    public static GpuDevice? ResolveGpu(IEnumerable<GpuDevice> devices, string? selectedDeviceId) =>
        FindSelected(devices, selectedDeviceId) ?? devices.FirstOrDefault();

    public static StorageVolume? ResolveVolume(IEnumerable<StorageVolume> volumes, string? selectedDeviceId)
    {
        var materialized = volumes as IReadOnlyList<StorageVolume> ?? volumes.ToArray();
        return FindSelected(materialized, selectedDeviceId)
            ?? materialized.FirstOrDefault(volume => volume.IsSystemVolume)
            ?? materialized.FirstOrDefault();
    }

    private static T? FindSelected<T>(IEnumerable<T> items, string? id) where T : class =>
        string.IsNullOrWhiteSpace(id) ? null : items.FirstOrDefault(item => item switch
        {
            GpuDevice gpu => string.Equals(gpu.DeviceId, id, StringComparison.OrdinalIgnoreCase),
            StorageVolume volume => string.Equals(volume.DeviceId, id, StringComparison.OrdinalIgnoreCase),
            _ => false,
        });
}
