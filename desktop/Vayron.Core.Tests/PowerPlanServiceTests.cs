using Vayron.Core.Services;

namespace Vayron.Core.Tests;

[TestClass]
public sealed class PowerPlanServiceTests
{
    private static readonly Guid Balanced = Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid HighPerformance = Guid.Parse("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Guid PowerSaver = Guid.Parse("a1841308-3541-4fab-bc81-f71556f20b4a");

    [TestMethod]
    public void ApplyAndUndo_VerifyTheActiveSchemeAndRestoreThePreviousOne()
    {
        using var fixture = new TemporaryDirectory();
        var runner = new FakePowerCfgRunner();
        var service = new PowerPlanService(runner, fixture.Path);

        var operation = service.Apply(HighPerformance);
        Assert.IsTrue(operation.Changed);
        Assert.AreEqual(Balanced, operation.Before.Id);
        Assert.AreEqual(HighPerformance, operation.After.Id);
        Assert.IsTrue(operation.HistoryWritten);
        Assert.IsTrue(service.ReadSnapshot().CanUndo);

        var undo = service.UndoLastChange();
        Assert.AreEqual(HighPerformance, undo.Before.Id);
        Assert.AreEqual(Balanced, undo.After.Id);
        Assert.AreEqual(Balanced, runner.ActivePlanId);
        Assert.IsFalse(service.ReadSnapshot().CanUndo);
    }

    [TestMethod]
    public void Apply_RejectsPlansThatWindowsDidNotReturn()
    {
        using var fixture = new TemporaryDirectory();
        var runner = new FakePowerCfgRunner();
        var service = new PowerPlanService(runner, fixture.Path);

        Assert.Throws<InvalidOperationException>(() => service.Apply(Guid.NewGuid()));
        Assert.AreEqual(Balanced, runner.ActivePlanId);
        Assert.AreEqual(0, runner.SetActiveCalls);
    }

    [TestMethod]
    public void Undo_IsDisabledWhenWindowsPlanWasChangedOutsideVayron()
    {
        using var fixture = new TemporaryDirectory();
        var runner = new FakePowerCfgRunner();
        var service = new PowerPlanService(runner, fixture.Path);
        service.Apply(HighPerformance);
        runner.ActivePlanId = PowerSaver;

        Assert.IsFalse(service.ReadSnapshot().CanUndo);
        Assert.Throws<InvalidOperationException>(() => service.UndoLastChange());
        Assert.AreEqual(PowerSaver, runner.ActivePlanId);
    }

    [TestMethod]
    public void Apply_AlreadyActivePlanDoesNotCreateAnUndoOperation()
    {
        using var fixture = new TemporaryDirectory();
        var service = new PowerPlanService(new FakePowerCfgRunner(), fixture.Path);

        var operation = service.Apply(Balanced);

        Assert.IsFalse(operation.Changed);
        Assert.IsFalse(service.ReadSnapshot().CanUndo);
    }

    private sealed class FakePowerCfgRunner : IPowerCfgRunner
    {
        private readonly (Guid Id, string Name)[] _plans =
        [
            (Balanced, "Balanced"),
            (HighPerformance, "High performance"),
            (PowerSaver, "Power saver"),
        ];

        public Guid ActivePlanId { get; set; } = Balanced;
        public int SetActiveCalls { get; private set; }

        public PowerCfgResult Run(params string[] arguments)
        {
            if (arguments.SequenceEqual(["/list"], StringComparer.OrdinalIgnoreCase))
            {
                var output = string.Join(Environment.NewLine, _plans.Select(plan =>
                    $"Power Scheme GUID: {plan.Id:D}  ({plan.Name}){(plan.Id == ActivePlanId ? " *" : "")}"));
                return new PowerCfgResult(0, output, "");
            }
            if (arguments.SequenceEqual(["/getactivescheme"], StringComparer.OrdinalIgnoreCase))
            {
                var name = _plans.First(plan => plan.Id == ActivePlanId).Name;
                return new PowerCfgResult(0, $"Power Scheme GUID: {ActivePlanId:D}  ({name})", "");
            }
            if (arguments.Length == 2 && arguments[0].Equals("/setactive", StringComparison.OrdinalIgnoreCase))
            {
                SetActiveCalls++;
                if (!Guid.TryParse(arguments[1], out var id) || _plans.All(plan => plan.Id != id))
                    return new PowerCfgResult(1, "", "Unknown scheme");
                ActivePlanId = id;
                return new PowerCfgResult(0, "", "");
            }
            return new PowerCfgResult(1, "", "Unsupported command");
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vayron-power-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }
        public string Path { get; }
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true); }
    }
}
