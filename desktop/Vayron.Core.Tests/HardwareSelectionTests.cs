using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron.Core.Tests;

[TestClass]
public sealed class HardwareSelectionTests
{
    [TestMethod]
    public void ResolveGpu_PreservesTheUsersChoiceWhenTheDeviceStillExists()
    {
        var devices = new[]
        {
            new GpuDevice("gpu-a", "Integrated", "1.0", null),
            new GpuDevice("gpu-b", "Discrete", "2.0", null),
        };

        Assert.AreEqual("gpu-b", HardwareSelection.ResolveGpu(devices, "GPU-B")?.DeviceId);
    }

    [TestMethod]
    public void ResolveGpu_UsesTheFirstAvailableDeviceWhenThereIsNoSavedChoice()
    {
        var devices = new[] { new GpuDevice("gpu-a", "Integrated", "1.0", null) };

        Assert.AreEqual("gpu-a", HardwareSelection.ResolveGpu(devices, null)?.DeviceId);
        Assert.IsNull(HardwareSelection.ResolveGpu(Array.Empty<GpuDevice>(), null));
    }

    [TestMethod]
    public void ResolveVolume_DefaultsToSystemVolumeAndCalculatesRealUsage()
    {
        var volumes = new[]
        {
            new StorageVolume("D:", "Games", "NTFS", 2_000, 1_500, false),
            new StorageVolume("C:", "Windows", "NTFS", 1_000, 250, true),
        };

        var selected = HardwareSelection.ResolveVolume(volumes, null);
        Assert.AreEqual("C:", selected?.DeviceId);
        Assert.AreEqual(75d, selected!.UsagePercent, 0.001);
        Assert.AreEqual("C: · Windows", selected.DisplayName);
    }

    [TestMethod]
    public void ResolveVolume_PreservesTheSelectedVolumeWhenItStillExists()
    {
        var volumes = new[]
        {
            new StorageVolume("C:", "Windows", "NTFS", 1_000, 250, true),
            new StorageVolume("D:", "Games", "NTFS", 2_000, 1_500, false),
        };

        Assert.AreEqual("D:", HardwareSelection.ResolveVolume(volumes, "d:")?.DeviceId);
    }
}
