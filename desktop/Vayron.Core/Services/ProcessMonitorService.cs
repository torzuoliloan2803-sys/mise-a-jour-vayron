using System.Diagnostics;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Samples process CPU time and working set without suspending or terminating processes.</summary>
public sealed class ProcessMonitorService
{
    private const int MaximumDisplayedProcesses = 100;

    public ProcessSnapshot Read(TimeSpan? sampleInterval = null, CancellationToken cancellationToken = default)
    {
        var interval = sampleInterval ?? TimeSpan.FromMilliseconds(700);
        if (interval < TimeSpan.FromMilliseconds(200) || interval > TimeSpan.FromSeconds(2))
            throw new ArgumentOutOfRangeException(nameof(sampleInterval), "L’échantillon CPU doit être compris entre 200 ms et 2 s.");

        var first = CaptureProcesses();
        var timer = Stopwatch.StartNew();
        if (cancellationToken.WaitHandle.WaitOne(interval)) cancellationToken.ThrowIfCancellationRequested();
        var second = CaptureProcesses();
        timer.Stop();
        var elapsed = timer.Elapsed;
        var samples = second.Processes
            .Select(current =>
            {
                double? cpu = null;
                if (first.Processes.TryGetValue(current.Key, out var previous) && previous.StartTimeUtcTicks == current.Value.StartTimeUtcTicks)
                    cpu = CalculateCpuPercent(current.Value.TotalProcessorTime - previous.TotalProcessorTime, elapsed, Environment.ProcessorCount);
                return new ProcessUsage(current.Key, current.Value.Name, cpu, current.Value.WorkingSetBytes);
            })
            .OrderByDescending(process => process.WorkingSetBytes)
            .Take(MaximumDisplayedProcesses)
            .ToArray();
        return new ProcessSnapshot(DateTimeOffset.Now, elapsed, samples, first.InaccessibleCount + second.InaccessibleCount);
    }

    public static double? CalculateCpuPercent(TimeSpan processorTime, TimeSpan elapsed, int logicalProcessorCount)
    {
        if (processorTime < TimeSpan.Zero || elapsed <= TimeSpan.Zero || logicalProcessorCount <= 0) return null;
        var percent = processorTime.TotalMilliseconds / (elapsed.TotalMilliseconds * logicalProcessorCount) * 100d;
        return double.IsFinite(percent) ? Math.Clamp(percent, 0d, 100d) : null;
    }

    private static ProcessCapture CaptureProcesses()
    {
        var processes = new Dictionary<int, ProcessSample>();
        var inaccessible = 0;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    var id = process.Id;
                    processes[id] = new ProcessSample(
                        process.ProcessName,
                        process.WorkingSet64,
                        process.TotalProcessorTime,
                        process.StartTime.ToUniversalTime().Ticks);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException)
                {
                    inaccessible++;
                }
            }
        }
        return new ProcessCapture(processes, inaccessible);
    }

    private sealed record ProcessSample(string Name, long WorkingSetBytes, TimeSpan TotalProcessorTime, long StartTimeUtcTicks);
    private sealed record ProcessCapture(IReadOnlyDictionary<int, ProcessSample> Processes, int InaccessibleCount);
}
