using System.Globalization;
using System.Management;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

public sealed record MemoryModuleData(
    string DeviceLocator,
    string BankLabel,
    ulong? CapacityBytes,
    string Manufacturer,
    int? ConfiguredSpeedMhz,
    int? RatedSpeedMhz,
    int? SmbiosMemoryType,
    int? FormFactorCode);

public interface IMemoryModuleSource
{
    IReadOnlyList<MemoryModuleData> Read();
}

/// <summary>Reads physical module properties from WMI; the query intentionally omits serial numbers.</summary>
public sealed class WmiMemoryModuleSource : IMemoryModuleSource
{
    public IReadOnlyList<MemoryModuleData> Read()
    {
        using var searcher = new ManagementObjectSearcher(
            "SELECT DeviceLocator, BankLabel, Capacity, Manufacturer, ConfiguredClockSpeed, Speed, SMBIOSMemoryType, FormFactor FROM Win32_PhysicalMemory");
        using var collection = searcher.Get();
        var modules = new List<MemoryModuleData>();
        foreach (ManagementObject item in collection)
        {
            using (item)
            {
                modules.Add(new MemoryModuleData(
                    ReadString(item["DeviceLocator"]),
                    ReadString(item["BankLabel"]),
                    ReadUInt64(item["Capacity"]),
                    ReadString(item["Manufacturer"]),
                    ReadPositiveInt(item["ConfiguredClockSpeed"]),
                    ReadPositiveInt(item["Speed"]),
                    ReadPositiveInt(item["SMBIOSMemoryType"]),
                    ReadPositiveInt(item["FormFactor"])));
            }
        }
        return modules;
    }

    private static string ReadString(object? value) => (value as string)?.Trim() ?? "";

    private static int? ReadPositiveInt(object? value)
    {
        try
        {
            var number = Convert.ToInt32(value, CultureInfo.InvariantCulture);
            return number > 0 ? number : null;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentNullException) { return null; }
    }

    private static ulong? ReadUInt64(object? value)
    {
        try { return Convert.ToUInt64(value, CultureInfo.InvariantCulture); }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentNullException) { return null; }
    }
}

public sealed class MemoryInventoryService
{
    private readonly IMemoryModuleSource _source;

    public MemoryInventoryService(IMemoryModuleSource? source = null) => _source = source ?? new WmiMemoryModuleSource();

    public MemoryInventory Read()
    {
        if (!OperatingSystem.IsWindows())
            return new MemoryInventory(Array.Empty<MemoryModule>(), "La détection des modules RAM nécessite Windows.");

        try
        {
            var modules = new List<MemoryModule>();
            foreach (var data in _source.Read())
            {
                if (data.CapacityBytes is not > 0) continue;
                var location = string.Join(" · ", new[] { data.DeviceLocator.Trim(), data.BankLabel.Trim() }.Where(value => value.Length > 0));
                if (location.Length == 0) location = "Emplacement non communiqué";
                var identity = $"memory:{location}:{modules.Count}";
                modules.Add(new MemoryModule(
                    identity,
                    location,
                    data.CapacityBytes.Value,
                    string.IsNullOrWhiteSpace(data.Manufacturer) ? "Fabricant non communiqué" : data.Manufacturer.Trim(),
                    PositiveOrNull(data.ConfiguredSpeedMhz),
                    PositiveOrNull(data.RatedSpeedMhz),
                    DescribeMemoryType(data.SmbiosMemoryType),
                    DescribeFormFactor(data.FormFactorCode)));
            }

            var ordered = modules.OrderBy(module => module.Location, StringComparer.CurrentCultureIgnoreCase).ToArray();
            return new MemoryInventory(ordered, ordered.Length == 0 ? "Windows n’a communiqué aucun module physique. La mémoire totale du système reste mesurée séparément." : null);
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new MemoryInventory(Array.Empty<MemoryModule>(), "Windows n’a pas rendu les informations détaillées des modules RAM disponibles.");
        }
    }

    private static int? PositiveOrNull(int? value) => value is > 0 ? value : null;

    private static string DescribeMemoryType(int? type) => type switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        null => "Type non exposé",
        _ => $"Type mémoire SMBIOS {type}",
    };

    private static string DescribeFormFactor(int? formFactor) => formFactor switch
    {
        8 => "DIMM",
        12 => "SO-DIMM",
        13 => "Micro-DIMM",
        15 => "FB-DIMM",
        null => "Format non exposé",
        _ => $"Format SMBIOS {formFactor}",
    };
}
