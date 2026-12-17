using System.Management;
using System.Runtime.InteropServices;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Reads device identities and volume capacity from Windows without changing settings.</summary>
public sealed class HardwareInventoryService
{
    public HardwareInventory Read()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("L’inventaire matériel VAYRON nécessite Windows.");

        var (gpus, gpuError) = ReadGpus();
        if (gpus.Count == 0)
        {
            var displayAdapters = ReadDisplayAdapters();
            if (displayAdapters.Count > 0)
            {
                gpus = displayAdapters;
                gpuError = "Inventaire avancé indisponible ; noms fournis par l’énumération d’affichage Windows.";
            }
        }
        return new HardwareInventory(gpus, ReadVolumes(), gpuError);
    }

    private static (IReadOnlyList<GpuDevice> Devices, string? Error) ReadGpus()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT PNPDeviceID, Name, DriverVersion, Status FROM Win32_VideoController");
            using var collection = searcher.Get();
            var devices = new Dictionary<string, GpuDevice>(StringComparer.OrdinalIgnoreCase);
            foreach (ManagementObject item in collection)
            {
                using (item)
                {
                    var name = (item["Name"] as string)?.Trim();
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var status = (item["Status"] as string)?.Trim();
                    var pnpId = (item["PNPDeviceID"] as string)?.Trim();
                    if (string.Equals(status, "Error", StringComparison.OrdinalIgnoreCase)) continue;
                    var id = string.IsNullOrWhiteSpace(pnpId) ? $"gpu:{name}" : pnpId;
                    devices.TryAdd(id, new GpuDevice(id, name, (item["DriverVersion"] as string)?.Trim() ?? "", null));
                }
            }
            return (devices.Values.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(), null);
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return (Array.Empty<GpuDevice>(), "Windows n’a pas rendu l’inventaire GPU disponible.");
        }
    }

    private static IReadOnlyList<StorageVolume> ReadVolumes()
    {
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
        var volumes = new List<StorageVolume>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed || drive.TotalSize <= 0) continue;
                var label = "";
                var fileSystem = "";
                try { label = drive.VolumeLabel; } catch (IOException) { }
                try { fileSystem = drive.DriveFormat; } catch (IOException) { }
                volumes.Add(new StorageVolume(
                    drive.Name.TrimEnd(Path.DirectorySeparatorChar), label, fileSystem,
                    drive.TotalSize, drive.AvailableFreeSpace,
                    string.Equals(drive.RootDirectory.FullName, systemRoot, StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return volumes.OrderByDescending(volume => volume.IsSystemVolume).ThenBy(volume => volume.DeviceId, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static IReadOnlyList<GpuDevice> ReadDisplayAdapters()
    {
        var devices = new Dictionary<string, GpuDevice>(StringComparer.OrdinalIgnoreCase);
        for (uint index = 0; index < 32; index++)
        {
            var display = new DisplayDevice { Size = Marshal.SizeOf<DisplayDevice>() };
            if (!EnumDisplayDevices(null, index, ref display, 0)) break;
            var name = display.Description?.Trim();
            var id = display.DeviceId?.Trim();
            if (string.IsNullOrWhiteSpace(name)) continue;
            var key = string.IsNullOrWhiteSpace(id) ? display.Name?.Trim() ?? $"display:{index}" : id;
            devices.TryAdd(key, new GpuDevice(key, name, "", null));
        }
        return devices.Values.OrderBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string? Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Description;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? DeviceKey;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? device, uint deviceNumber, ref DisplayDevice displayDevice, uint flags);
}
