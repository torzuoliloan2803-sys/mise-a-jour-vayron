using System.Runtime.Versioning;
using Microsoft.Win32;
using Vayron.Core.Services;

namespace Vayron.Core.Tests;

[TestClass]
[SupportedOSPlatform("windows")]
public sealed class OptimizationServiceTests
{
    [TestMethod]
    public void CatalogSeparatesExecutableActionsFromGuides()
    {
        var service = CreateService(new FakeRegistry());

        Assert.AreEqual(30, service.Catalog.Count);
        Assert.AreEqual(8, service.Catalog.Count(item => item.IsExecutable));
        Assert.AreEqual(service.Catalog.Count, service.Catalog.Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.IsTrue(service.Catalog.All(item => !string.IsNullOrWhiteSpace(item.Verification) && !string.IsNullOrWhiteSpace(item.Restore)));
    }

    [TestMethod]
    public void ApplyAndUndoRestoresPreviouslyMissingValue()
    {
        var registry = new FakeRegistry();
        var service = CreateService(registry);

        service.Apply("win-game-mode");

        Assert.AreEqual(new RegistryEntry(true, "1", RegistryValueKind.DWord), registry.Read(@"Software\Microsoft\GameBar", "AutoGameModeEnabled"));
        Assert.IsTrue(service.IsApplied("win-game-mode"));
        service.Undo("win-game-mode");
        Assert.AreEqual(new RegistryEntry(false, null, RegistryValueKind.Unknown), registry.Read(@"Software\Microsoft\GameBar", "AutoGameModeEnabled"));
        Assert.IsFalse(service.IsApplied("win-game-mode"));
    }

    [TestMethod]
    public void UndoRefusesToOverwriteValueChangedOutsideVayron()
    {
        var registry = new FakeRegistry();
        registry.Write(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", "0", RegistryValueKind.DWord);
        var service = CreateService(registry);
        service.Apply("win-game-mode");
        registry.Write(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", "0", RegistryValueKind.DWord);

        Assert.ThrowsExactly<InvalidOperationException>(() => service.Undo("win-game-mode"));
        Assert.AreEqual("0", registry.Read(@"Software\Microsoft\GameBar", "AutoGameModeEnabled").Value);
    }

    [TestMethod]
    public void ApplyFailureRestoresEarlierWrites()
    {
        var registry = new FakeRegistry { FailOnWriteNumber = 2 };
        registry.Write(@"System\GameConfigStore", "GameDVR_Enabled", "1", RegistryValueKind.DWord);
        var service = CreateService(registry);

        Assert.ThrowsExactly<IOException>(() => service.Apply("win-capture-off"));
        Assert.AreEqual("1", registry.Read(@"System\GameConfigStore", "GameDVR_Enabled").Value);
        Assert.AreEqual(new RegistryEntry(false, null, RegistryValueKind.Unknown), registry.Read(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"));
    }

    [TestMethod]
    public void ManualGuidesCannotBeExecuted()
    {
        var service = CreateService(new FakeRegistry());

        Assert.ThrowsExactly<InvalidOperationException>(() => service.Apply("guide-gpu-driver"));
    }

    private static OptimizationService CreateService(FakeRegistry registry)
    {
        var directory = Path.Combine(Path.GetTempPath(), "vayron-optimization-test", Guid.NewGuid().ToString("N"));
        return new OptimizationService(registry, directory, new NoOpRestorePointService());
    }

    private sealed class NoOpRestorePointService : ISystemRestorePointService
    {
        public bool CreateBeforeElevatedRiskChange() => true;
    }

    private sealed class FakeRegistry : IRegistryValueStore
    {
        private readonly Dictionary<(string Path, string Name), RegistryEntry> _values = new();
        private int _writes;
        public int FailOnWriteNumber { get; init; }
        public RegistryEntry Read(string path, string name)
            => _values.TryGetValue((path, name), out var value) ? value : new RegistryEntry(false, null, RegistryValueKind.Unknown);
        public void Write(string path, string name, string value, RegistryValueKind kind)
        {
            _writes++;
            if (_writes == FailOnWriteNumber) throw new IOException("Simulated registry write failure");
            _values[(path, name)] = new RegistryEntry(true, value, kind);
        }
        public void Delete(string path, string name) => _values.Remove((path, name));
    }
}
