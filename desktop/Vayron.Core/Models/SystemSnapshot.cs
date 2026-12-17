namespace Vayron.Core.Models;

public sealed record SystemSnapshot(
    string ProcessorName,
    double? CpuUsagePercent,
    ulong MemoryTotalBytes,
    ulong MemoryAvailableBytes,
    long? DiskTotalBytes,
    long? DiskFreeBytes,
    TimeSpan Uptime,
    double? NetworkReceiveBytesPerSecond,
    double? NetworkSendBytesPerSecond,
    DateTime CapturedAt,
    uint? CpuCurrentClockMHz = null,
    uint? CpuMaxClockMHz = null);
