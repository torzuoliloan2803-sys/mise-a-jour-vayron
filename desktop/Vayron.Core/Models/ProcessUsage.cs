namespace Vayron.Core.Models;

public sealed record ProcessUsage(int ProcessId, string Name, double? CpuPercent, long WorkingSetBytes)
{
    public string CpuDisplay => CpuPercent is { } cpu ? $"{cpu:N1} %" : "Mesure indisponible";
    public string MemoryDisplay => WorkingSetBytes >= 1024L * 1024 * 1024
        ? $"{WorkingSetBytes / 1024d / 1024 / 1024:N2} Go"
        : $"{WorkingSetBytes / 1024d / 1024:N0} Mo";
}

public sealed record ProcessSnapshot(DateTimeOffset CapturedAt, TimeSpan SamplingInterval, IReadOnlyList<ProcessUsage> Processes, int InaccessibleProcessCount);
