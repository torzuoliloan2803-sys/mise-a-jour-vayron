using Vayron.Core.Services;

namespace Vayron.Core.Tests;

[TestClass]
public sealed class ProcessMonitorServiceTests
{
    [TestMethod]
    public void CalculateCpuPercent_NormalizesAcrossTimeAndLogicalProcessors()
    {
        var result = ProcessMonitorService.CalculateCpuPercent(TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), 2);

        Assert.AreEqual(25d, result ?? double.NaN, 0.001d);
    }

    [TestMethod]
    public void CalculateCpuPercent_ClampsValuesToOneHundred()
    {
        var result = ProcessMonitorService.CalculateCpuPercent(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), 2);

        Assert.AreEqual(100d, result);
    }

    [TestMethod]
    public void CalculateCpuPercent_RejectsInvalidSamples()
    {
        Assert.IsNull(ProcessMonitorService.CalculateCpuPercent(TimeSpan.FromMilliseconds(10), TimeSpan.Zero, 4));
        Assert.IsNull(ProcessMonitorService.CalculateCpuPercent(TimeSpan.FromMilliseconds(-10), TimeSpan.FromSeconds(1), 4));
        Assert.IsNull(ProcessMonitorService.CalculateCpuPercent(TimeSpan.FromMilliseconds(10), TimeSpan.FromSeconds(1), 0));
    }
}
