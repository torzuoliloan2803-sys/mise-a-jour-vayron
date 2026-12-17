using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public sealed class ProcessMonitorViewModel : ObservableObject
{
    private readonly ProcessMonitorService _service = new();
    private IReadOnlyList<ProcessUsage> _latestProcesses = Array.Empty<ProcessUsage>();
    private string _sortMode = "Mémoire";
    private string _summary = "Les valeurs sont mesurées pendant un court échantillon.";
    private string _statusMessage = "";
    private bool _isBusy;

    public ObservableCollection<ProcessUsage> Processes { get; } = [];
    public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public string SortMode
    {
        get => _sortMode;
        set
        {
            if (SetProperty(ref _sortMode, value)) SortProcesses();
        }
    }

    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var snapshot = await Task.Run(() => _service.Read());
            _latestProcesses = snapshot.Processes;
            SortProcesses();
            Summary = $"{snapshot.Processes.Count} processus · CPU mesuré sur {snapshot.SamplingInterval.TotalMilliseconds:N0} ms · {snapshot.InaccessibleProcessCount} inaccessible(s) ignoré(s).";
            StatusMessage = $"Actualisé à {snapshot.CapturedAt.ToLocalTime():HH:mm:ss}. Seuls l’identifiant, le nom, le CPU mesuré et la mémoire de travail sont collectés.";
        }
        catch (Exception ex) { StatusMessage = $"Lecture impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    private void SortProcesses()
    {
        var sorted = SortMode == "Processeur"
            ? _latestProcesses.OrderByDescending(process => process.CpuPercent ?? -1).ThenByDescending(process => process.WorkingSetBytes)
            : _latestProcesses.OrderByDescending(process => process.WorkingSetBytes);
        Processes.Clear();
        foreach (var process in sorted) Processes.Add(process);
    }
}
