using Vayron.Core.Services;

namespace Vayron.Core.Tests;

[TestClass]
public sealed class MemoryInventoryServiceTests
{
    [TestMethod]
    public void Read_MapsOnlyValuesProvidedByWindowsAndTotalsPhysicalModules()
    {
        var source = new FakeMemorySource(
        [
            new MemoryModuleData("DIMM_A1", "BANK 0", 16UL * 1024 * 1024 * 1024, "Maker A", 3200, 3200, 26, 8),
            new MemoryModuleData("DIMM_B1", "BANK 2", 8UL * 1024 * 1024 * 1024, "Maker B", null, 2666, 24, 12),
        ]);

        var result = new MemoryInventoryService(source).Read();

        Assert.AreEqual(2, result.Modules.Count);
        Assert.AreEqual(24UL * 1024 * 1024 * 1024, result.InstalledCapacityBytes);
        Assert.AreEqual("DDR4", result.Modules[0].MemoryType);
        Assert.AreEqual("DIMM", result.Modules[0].FormFactor);
        Assert.AreEqual(3200, result.Modules[0].ConfiguredSpeedMhz);
        Assert.AreEqual("DIMM_A1 · BANK 0", result.Modules[0].Location);
        Assert.IsNull(result.UnavailableReason);
    }

    [TestMethod]
    public void Read_DoesNotInventMissingModuleDetails()
    {
        var source = new FakeMemorySource(
        [
            new MemoryModuleData("", "", 8UL * 1024 * 1024 * 1024, "", null, null, null, null),
        ]);

        var result = new MemoryInventoryService(source).Read();

        Assert.AreEqual("Emplacement non communiqué", result.Modules.Single().Location);
        Assert.AreEqual("Fabricant non communiqué", result.Modules.Single().Manufacturer);
        Assert.AreEqual("Type non exposé", result.Modules.Single().MemoryType);
        Assert.AreEqual("Fréquence non exposée par Windows", result.Modules.Single().SpeedDisplay);
    }

    [TestMethod]
    public void Read_ReportsSourceFailureWithoutFabricatingModules()
    {
        var result = new MemoryInventoryService(new ThrowingMemorySource()).Read();

        Assert.AreEqual(0, result.Modules.Count);
        Assert.IsNotNull(result.UnavailableReason);
        Assert.AreEqual(0UL, result.InstalledCapacityBytes);
    }

    private sealed class FakeMemorySource(IReadOnlyList<MemoryModuleData> modules) : IMemoryModuleSource
    {
        public IReadOnlyList<MemoryModuleData> Read() => modules;
    }

    private sealed class ThrowingMemorySource : IMemoryModuleSource
    {
        public IReadOnlyList<MemoryModuleData> Read() => throw new InvalidOperationException("synthetic failure");
    }
}
