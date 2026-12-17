using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public partial class DashboardViewModel : ObservableObject
{
    private readonly SystemSnapshotService _service = new();
    private readonly HardwareInventoryService _inventoryService = new();
    private readonly Queue<double> _cpuHistory = new();
    private bool _refreshing;
    private DateTime _lastInventoryRefresh;

    [ObservableProperty] private string processorName = "Détection en cours";
    [ObservableProperty] private string cpuUsage = "Mesure en cours";
    private string _cpuClock = "Fréquence non exposée par Windows";
    public string CpuClock { get => _cpuClock; private set => SetProperty(ref _cpuClock, value); }
    [ObservableProperty] private string memoryUsage = "Lecture en cours";
    [ObservableProperty] private string memoryDetail = "";
    [ObservableProperty] private double memoryPercent;
    [ObservableProperty] private string diskUsage = "Lecture en cours";
    [ObservableProperty] private string diskDetail = "";
    [ObservableProperty] private double diskPercent;
    [ObservableProperty] private string networkUsage = "Mesure en cours";
    [ObservableProperty] private string networkDetail = "";
    [ObservableProperty] private string gpuName = "Détection en cours";
    [ObservableProperty] private string gpuDetail = "";
    [ObservableProperty] private string gpuTelemetryStatus = "";
    [ObservableProperty] private ObservableCollection<GpuDevice> graphicsAdapters = [];
    [ObservableProperty] private GpuDevice? selectedGpu;
    [ObservableProperty] private ObservableCollection<StorageVolume> storageVolumes = [];
    [ObservableProperty] private StorageVolume? selectedVolume;
    [ObservableProperty] private string uptime = "—";
    [ObservableProperty] private string lastUpdated = "Démarrage du diagnostic local…";
    [ObservableProperty] private string systemStatus = "Connexion aux compteurs Windows";

    public PointCollection CpuChartPoints { get; } = [];

    partial void OnSelectedGpuChanged(GpuDevice? value)
    {
        GpuName = value?.Name ?? "Aucun GPU détecté";
        GpuDetail = value is null
            ? "Windows n’a rendu aucun adaptateur graphique disponible."
            : string.IsNullOrWhiteSpace(value.DriverVersion) ? "Version du pilote indisponible" : $"Pilote {value.DriverVersion}";
        GpuTelemetryStatus = value is null
            ? "Le système n’a pas exposé de GPU."
            : "Utilisation, fréquence, VRAM et température non exposées de façon fiable par la source système actuelle.";
    }

    partial void OnSelectedVolumeChanged(StorageVolume? value)
    {
        DiskUsage = value is null ? "Aucun volume disponible" : $"{FormatBytes(value.TotalBytes - value.AvailableBytes)} utilisés";
        DiskDetail = value is null ? "Aucun volume local fixe prêt à lire." : $"{FormatBytes(value.AvailableBytes)} libres sur {FormatBytes(value.TotalBytes)} · {value.DeviceId}";
        DiskPercent = value?.UsagePercent ?? 0;
    }

    public async Task RefreshAsync(bool refreshInventory = false)
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            if (refreshInventory || DateTime.UtcNow - _lastInventoryRefresh > TimeSpan.FromSeconds(30))
                await RefreshInventoryAsync();

            var data = await Task.Run(_service.Read);
            ProcessorName = data.ProcessorName;
            CpuUsage = data.CpuUsagePercent is { } cpu ? $"{cpu:N0} %" : "Mesure en cours";
            CpuClock = data.CpuCurrentClockMHz is { } currentMHz
                ? data.CpuMaxClockMHz is { } maxMHz
                    ? $"{currentMHz / 1000d:N2} GHz en cours · maximum déclaré {maxMHz / 1000d:N2} GHz"
                    : $"{currentMHz / 1000d:N2} GHz · fréquence maximale indisponible"
                : "Fréquence non exposée par Windows";
            if (data.CpuUsagePercent is { } cpuPercent) UpdateCpuChart(cpuPercent);

            var usedMemory = data.MemoryTotalBytes > 0 ? data.MemoryTotalBytes - data.MemoryAvailableBytes : 0;
            MemoryUsage = data.MemoryTotalBytes > 0 ? $"{usedMemory / 1024d / 1024 / 1024:N1} Go" : "Indisponible";
            MemoryDetail = data.MemoryTotalBytes > 0
                ? $"{data.MemoryAvailableBytes / 1024d / 1024 / 1024:N1} Go disponibles sur {data.MemoryTotalBytes / 1024d / 1024 / 1024:N1} Go"
                : "Windows n’a pas fourni les informations mémoire.";
            MemoryPercent = data.MemoryTotalBytes > 0 ? Math.Clamp(usedMemory * 100d / data.MemoryTotalBytes, 0d, 100d) : 0;

            NetworkUsage = data.NetworkReceiveBytesPerSecond is { } down
                ? $"↓ {FormatRate(down)} / ↑ {FormatRate(data.NetworkSendBytesPerSecond ?? 0)}"
                : "Mesure en cours";
            NetworkDetail = "Débit agrégé des interfaces réseau actives";
            Uptime = FormatUptime(data.Uptime);
            LastUpdated = $"Actualisé à {data.CapturedAt.ToLocalTime():HH:mm:ss}";
            SystemStatus = "Mesures locales actives · aucune modification système";
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            SystemStatus = $"Diagnostic indisponible : {ex.Message}";
        }
        finally { _refreshing = false; }
    }

    private async Task RefreshInventoryAsync()
    {
        try
        {
            var inventory = await Task.Run(_inventoryService.Read);
            var selectedGpuId = SelectedGpu?.DeviceId;
            var selectedVolumeId = SelectedVolume?.DeviceId;
            GraphicsAdapters.Clear();
            foreach (var adapter in inventory.Gpus) GraphicsAdapters.Add(adapter);
            StorageVolumes.Clear();
            foreach (var volume in inventory.Volumes) StorageVolumes.Add(volume);
            SelectedGpu = HardwareSelection.ResolveGpu(GraphicsAdapters, selectedGpuId);
            SelectedVolume = HardwareSelection.ResolveVolume(StorageVolumes, selectedVolumeId);
            if (inventory.GpuError is not null) GpuTelemetryStatus = inventory.GpuError;
            _lastInventoryRefresh = DateTime.UtcNow;
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or System.Runtime.InteropServices.COMException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            GraphicsAdapters.Clear();
            SelectedGpu = null;
            GpuName = "Inventaire indisponible";
            GpuDetail = "Windows n’a pas rendu l’inventaire matériel disponible.";
            GpuTelemetryStatus = "Aucune donnée GPU ne sera simulée.";
        }
    }

    private void UpdateCpuChart(double value)
    {
        _cpuHistory.Enqueue(value);
        while (_cpuHistory.Count > 36) _cpuHistory.Dequeue();
        const double width = 176;
        const double height = 48;
        var values = _cpuHistory.ToArray();
        CpuChartPoints.Clear();
        for (var index = 0; index < values.Length; index++)
        {
            var x = values.Length <= 1 ? width : index * width / (values.Length - 1);
            var y = height - Math.Clamp(values[index], 0, 100) * height / 100;
            CpuChartPoints.Add(new Point(x, y));
        }
    }

    private static string FormatRate(double bytesPerSecond) => bytesPerSecond >= 1024 * 1024
        ? $"{bytesPerSecond / 1024 / 1024:N1} Mo/s"
        : $"{bytesPerSecond / 1024:N0} Ko/s";

    private static string FormatUptime(TimeSpan span) => span.TotalDays >= 1
        ? $"{(int)span.TotalDays} j {span.Hours:D2} h"
        : $"{span.Hours:D2} h {span.Minutes:D2} min";

    private static string FormatBytes(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / 1024d / 1024 / 1024:N0} Go"
        : $"{bytes / 1024d / 1024:N0} Mo";
}
