using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public partial class PowerPlanViewModel : ObservableObject
{
    private readonly PowerPlanService _service = new();
    private PowerPlan? _activePlan;
    private PowerPlan? _selectedPlan;
    private string _statusMessage = "Lecture des plans d’alimentation Windows…";
    private string _undoDescription = "";
    private bool _canUndo;
    private bool _isBusy;

    public PowerPlan? ActivePlan
    {
        get => _activePlan;
        private set
        {
            if (!SetProperty(ref _activePlan, value)) return;
            OnPropertyChanged(nameof(ActivePlanName));
            OnPropertyChanged(nameof(CanApply));
        }
    }
    public PowerPlan? SelectedPlan
    {
        get => _selectedPlan;
        set
        {
            if (SetProperty(ref _selectedPlan, value)) OnPropertyChanged(nameof(CanApply));
        }
    }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public string UndoDescription { get => _undoDescription; private set => SetProperty(ref _undoDescription, value); }
    public bool CanUndo
    {
        get => _canUndo;
        private set
        {
            if (SetProperty(ref _canUndo, value)) OnPropertyChanged(nameof(CanUndoChange));
        }
    }
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            OnPropertyChanged(nameof(CanApply));
            OnPropertyChanged(nameof(CanUndoChange));
            OnPropertyChanged(nameof(CanCreateVayronPlan));
        }
    }

    public ObservableCollection<PowerPlan> Plans { get; } = [];
    public ObservableCollection<PowerPlanHistoryEntry> History { get; } = [];
    public string ActivePlanName => ActivePlan?.Name ?? "Plan non détecté";
    public string HistorySummary => History.Count == 0 ? "Aucun changement ou retour arrière enregistré." : $"{History.Count} opération(s) récente(s).";
    public bool CanApply => !IsBusy && SelectedPlan is not null && ActivePlan?.Id != SelectedPlan.Id;
    public bool CanUndoChange => !IsBusy && CanUndo;
    public bool CanCreateVayronPlan => !IsBusy;

    public async Task RefreshAsync(bool updateStatus = true)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var selectedId = SelectedPlan?.Id;
            var result = await Task.Run(() => (_service.ReadSnapshot(), _service.ReadHistory()));
            ActivePlan = result.Item1.ActivePlan;
            Plans.Clear();
            foreach (var plan in result.Item1.Plans) Plans.Add(plan);
            SelectedPlan = Plans.FirstOrDefault(plan => plan.Id == selectedId) ?? ActivePlan;
            CanUndo = result.Item1.CanUndo;
            UndoDescription = result.Item1.UndoDescription;
            History.Clear();
            foreach (var entry in result.Item2) History.Add(entry);
            OnPropertyChanged(nameof(HistorySummary));
            if (updateStatus) StatusMessage = $"{Plans.Count} plans Windows détectés. Aucun changement appliqué par l’actualisation.";
        }
        catch (Exception ex)
        {
            if (updateStatus) StatusMessage = $"Lecture impossible : {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    public async Task ApplySelectedAsync()
    {
        if (SelectedPlan is null) return;
        await RunChangeAsync(() => _service.Apply(SelectedPlan.Id), "Plan appliqué et vérifié");
    }

    public async Task CreateAndActivateVayronPlanAsync()
        => await RunChangeAsync(_service.CreateAndActivateVayronPerformancePlan, "Plan VAYRON créé ou retrouvé, puis activé et vérifié", selectAppliedPlan: true);

    public async Task UndoAsync()
    {
        if (!CanUndo) return;
        await RunChangeAsync(_service.UndoLastChange, "Plan précédent restauré et vérifié");
    }

    private async Task RunChangeAsync(Func<PowerPlanOperation> operation, string successMessage, bool selectAppliedPlan = false)
    {
        if (IsBusy) return;
        IsBusy = true;
        var refresh = false;
        try
        {
            var result = await Task.Run(operation);
            StatusMessage = !result.Changed
                ? $"« {result.After.Name} » est déjà actif. Aucun changement n’a été effectué."
                : result.HistoryWritten
                    ? $"{successMessage} : {result.Before.Name} → {result.After.Name}. L’annulation est disponible."
                    : $"{successMessage} : {result.Before.Name} → {result.After.Name}. Attention : le journal local n’a pas pu être écrit.";
            if (selectAppliedPlan) SelectedPlan = result.After;
            refresh = true;
        }
        catch (Exception ex) { StatusMessage = $"Action non effectuée : {ex.Message}"; }
        finally { IsBusy = false; }
        if (refresh) await RefreshAsync(updateStatus: false);
    }
}
