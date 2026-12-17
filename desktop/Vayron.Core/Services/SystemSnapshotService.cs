using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using System.Management;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Reads built-in Windows counters only; unavailable sensors stay unavailable.</summary>
public sealed class SystemSnapshotService
{
    private readonly object _gate = new();
    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;
    private long _previousReceived;
    private long _previousSent;
    private DateTime _previousAt;
    private bool _hasPrevious;
    private DateTime _clockReadAt;
    private (uint? Current, uint? Maximum) _cachedClock;

    public SystemSnapshot Read()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Le monitoring système VAYRON nécessite Windows.");
        var now = DateTime.UtcNow;
        var cpu = ReadCpu();
        var memory = ReadMemory();
        var network = ReadNetwork();
        var (diskTotal, diskFree) = ReadSystemDrive();
        var clock = ReadProcessorClock(now);
        return new(
            ReadProcessorName(), cpu,
            memory.Total, memory.Available,
            diskTotal, diskFree,
            TimeSpan.FromMilliseconds(GetTickCount64()),
            network.ReceiveRate, network.SendRate,
            now,
            clock.Current,
            clock.Maximum);
    }

    private double? ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var currentIdle = ToUInt64(idle);
        var currentKernel = ToUInt64(kernel);
        var currentUser = ToUInt64(user);
        lock (_gate)
        {
            if (!_hasPrevious)
            {
                _previousIdle = currentIdle;
                _previousKernel = currentKernel;
                _previousUser = currentUser;
                _hasPrevious = true;
                return null;
            }
            var idleDelta = currentIdle - _previousIdle;
            var totalDelta = (currentKernel - _previousKernel) + (currentUser - _previousUser);
            _previousIdle = currentIdle;
            _previousKernel = currentKernel;
            _previousUser = currentUser;
            if (totalDelta == 0) return null;
            return Math.Clamp((totalDelta - idleDelta) * 100d / totalDelta, 0d, 100d);
        }
    }

    private static (ulong Total, ulong Available) ReadMemory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? (status.TotalPhysical, status.AvailablePhysical) : (0, 0);
    }

    private (double? ReceiveRate, double? SendRate) ReadNetwork()
    {
        long received = 0, sent = 0;
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback || adapter.OperationalStatus != OperationalStatus.Up) continue;
            try
            {
                var stats = adapter.GetIPStatistics();
                received = checked(received + stats.BytesReceived);
                sent = checked(sent + stats.BytesSent);
            }
            catch (NetworkInformationException) { }
        }

        var now = DateTime.UtcNow;
        lock (_gate)
        {
            if (_previousAt == default)
            {
                _previousReceived = received;
                _previousSent = sent;
                _previousAt = now;
                return (null, null);
            }
            var seconds = (now - _previousAt).TotalSeconds;
            var down = Math.Max(0, received - _previousReceived);
            var up = Math.Max(0, sent - _previousSent);
            _previousReceived = received;
            _previousSent = sent;
            _previousAt = now;
            return seconds <= 0 ? (null, null) : (down / seconds, up / seconds);
        }
    }

    private static (long? Total, long? Free) ReadSystemDrive()
    {
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (string.IsNullOrEmpty(root)) return (null, null);
            var drive = new DriveInfo(root);
            return drive.IsReady ? (drive.TotalSize, drive.AvailableFreeSpace) : (null, null);
        }
        catch (IOException) { return (null, null); }
        catch (UnauthorizedAccessException) { return (null, null); }
    }

    private static string ReadProcessorName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("ProcessorNameString") as string ?? "Processeur Windows";
        }
        catch (UnauthorizedAccessException) { return "Processeur Windows"; }
    }

    private (uint? Current, uint? Maximum) ReadProcessorClock(DateTime now)
    {
        lock (_gate)
        {
            if (now - _clockReadAt < TimeSpan.FromSeconds(15)) return _cachedClock;
            _clockReadAt = now;
        }
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT CurrentClockSpeed, MaxClockSpeed FROM Win32_Processor");
            using var processors = searcher.Get();
            var processor = processors.Cast<ManagementObject>().FirstOrDefault();
            if (processor is null) return _cachedClock;
            using (processor)
            {
                var current = processor["CurrentClockSpeed"] is uint currentMHz && currentMHz > 0 ? currentMHz : (uint?)null;
                var maximum = processor["MaxClockSpeed"] is uint maxMHz && maxMHz > 0 ? maxMHz : (uint?)null;
                lock (_gate) _cachedClock = (current, maximum);
                return (current, maximum);
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return _cachedClock;
        }
    }

    private static ulong ToUInt64(FileTime time) => ((ulong)time.High << 32) | time.Low;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime { public uint Low; public uint High; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();
}
