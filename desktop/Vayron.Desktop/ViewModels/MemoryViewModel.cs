using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public sealed class MemoryViewModel : ObservableObject
{
    private readonly MemoryInventoryService _inventoryService = new();
    private readonly SystemSnapshotService _snapshotService = new();
    private string _totalDisplay = "Lecture en cours";
    private string _usageDisplay = "";
    private string _availableDisplay = "";
    private string _moduleSummary = "Recherche des barrettes physiques…";
    private string _sourceNote = "";
    private string _statusMessage = "";
    private double _memoryPercent;
    private bool _isLoading;

    public ObservableCollection<MemoryModule> Modules { get; } = [];
    public string TotalDisplay { get => _totalDisplay; private set => SetProperty(ref _totalDisplay, value); }
    public string UsageDisplay { get => _usageDisplay; private set => SetProperty(ref _usageDisplay, value); }
    public string AvailableDisplay { get => _availableDisplay; private set => SetProperty(ref _availableDisplay, value); }
    public string ModuleSummary { get => _moduleSummary; private set => SetProperty(ref _moduleSummary, value); }
    public string SourceNote { get => _sourceNote; private set => SetProperty(ref _sourceNote, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public double MemoryPercent { get => _memoryPercent; private set => SetProperty(ref _memoryPercent, value); }
    public bool IsLoading { get => _isLoading; private set => SetProperty(ref _isLoading, value); }

    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var memoryTask = Task.Run(_inventoryService.Read);
            var snapshotTask = Task.Run(_snapshotService.Read);
            await Task.WhenAll(memoryTask, snapshotTask);
            var inventory = await memoryTask;
            var snapshot = await snapshotTask;

            Modules.Clear();
            foreach (var module in inventory.Modules) Modules.Add(module);
            var installed = inventory.InstalledCapacityBytes;
            TotalDisplay = installed > 0 ? FormatCapacity(installed) : snapshot.MemoryTotalBytes > 0 ? FormatCapacity((ulong)snapshot.MemoryTotalBytes) : "Indisponible";
            var used = snapshot.MemoryTotalBytes > 0 ? snapshot.MemoryTotalBytes - snapshot.MemoryAvailableBytes : 0;
            MemoryPercent = snapshot.MemoryTotalBytes > 0 ? Math.Clamp(Math.Max(used, 0) * 100d / snapshot.MemoryTotalBytes, 0d, 100d) : 0;
            UsageDisplay = snapshot.MemoryTotalBytes > 0 ? $"Utilisée par Windows : {FormatCapacity((ulong)Math.Max(used, 0))}" : "Utilisation non communiquée";
            AvailableDisplay = snapshot.MemoryTotalBytes > 0
                ? $"Disponible : {FormatCapacity((ulong)Math.Max(snapshot.MemoryAvailableBytes, 0))} · détectée par Windows : {FormatCapacity((ulong)snapshot.MemoryTotalBytes)}"
                : "Windows n’a pas fourni l’état de la mémoire système.";
            ModuleSummary = inventory.Modules.Count == 0
                ? inventory.UnavailableReason ?? "Aucun module physique détecté."
                : $"{inventory.Modules.Count} module(s) physique(s) communiqué(s) par Windows · {FormatCapacity(installed)} au total.";
            SourceNote = "Capacité système et disponibilité : compteurs Windows. Détails de barrettes : Win32_PhysicalMemory (WMI). Les valeurs absentes dépendent du BIOS et du pilote ; aucune fréquence n’est déduite.";
            StatusMessage = $"Lecture terminée à {snapshot.CapturedAt.ToLocalTime():HH:mm:ss}. Aucune modification ni test au redémarrage n’a été lancé.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Diagnostic incomplet : {ex.Message}";
            SourceNote = "Aucune donnée indisponible n’est remplacée par une estimation.";
        }
        finally { IsLoading = false; }
    }

    private static string FormatCapacity(ulong bytes) => bytes >= 1024UL * 1024 * 1024
        ? $"{bytes / 1024d / 1024 / 1024:N1} Go"
        : $"{bytes / 1024d / 1024:N0} Mo";
}
