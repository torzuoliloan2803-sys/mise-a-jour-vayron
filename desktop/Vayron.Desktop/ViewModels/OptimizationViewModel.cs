using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public sealed partial class OptimizationCardViewModel : ObservableObject
{
    private readonly OptimizationItem _item;
    private OptimizationStatus _status;
    private bool _isSelected;

    public OptimizationCardViewModel(OptimizationItem item, OptimizationStatus status) { _item = item; _status = status; }
    public string Id => _item.Id;
    public string Name => _item.Name;
    public string Category => _item.Category;
    public string Subcategory => _item.Subcategory;
    public string Description => _item.Description;
    public string Purpose => _item.Purpose;
    public string Compatibility => _item.Compatibility;
    public string Risk => _item.Risk.ToString();
    public string Verification => _item.Verification;
    public string Restore => _item.Restore;
    public string? Recommendation => _item.Recommendation;
    public bool IsExecutable => _item.IsExecutable;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    public bool CanApply => _item.IsExecutable && _status.State == OptimizationApplicationState.Available;
    public bool CanUndo => _item.IsExecutable && _status.State == OptimizationApplicationState.Applied;
    public string StateLabel => _status.Description;
    public string ActionLabel => _status.State switch
    {
        OptimizationApplicationState.Applied => "APPLIQUÉ",
        OptimizationApplicationState.ChangedOutsideVayron => "CHANGEMENT EXTERNE",
        OptimizationApplicationState.Guide => "GUIDE",
        _ => "DISPONIBLE",
    };

    public void UpdateStatus(OptimizationStatus status)
    {
        _status = status;
        OnPropertyChanged(nameof(CanApply)); OnPropertyChanged(nameof(CanUndo)); OnPropertyChanged(nameof(StateLabel)); OnPropertyChanged(nameof(ActionLabel));
    }
}

public sealed class OptimizationViewModel : ObservableObject
{
    private readonly OptimizationService _service = new();
    private string _searchText = "";
    private string _selectedCategory = "Toutes les catégories";
    private string _selectedRisk = "Tous les risques";
    private string _statusMessage = "Les actions exécutables sont limitées à des réglages utilisateur documentés et réversibles.";

    public ObservableCollection<OptimizationCardViewModel> Items { get; } = [];
    public ObservableCollection<OptimizationCardViewModel> VisibleItems { get; } = [];
    public ObservableCollection<string> Categories { get; } = ["Toutes les catégories"];
    public ObservableCollection<string> Risks { get; } = ["Tous les risques", "Faible", "Modéré", "Avancé", "Expert"];
    public string SearchText { get => _searchText; set { if (SetProperty(ref _searchText, value)) Filter(); } }
    public string SelectedCategory { get => _selectedCategory; set { if (SetProperty(ref _selectedCategory, value)) Filter(); } }
    public string SelectedRisk { get => _selectedRisk; set { if (SetProperty(ref _selectedRisk, value)) Filter(); } }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public string CatalogSummary => $"{Items.Count} fiches documentées · {Items.Count(item => item.IsExecutable)} actions réversibles · aucun objectif de volume artificiel";
    public int SelectedCount => Items.Count(item => item.IsSelected && item.CanApply);
    public bool HasSelection => SelectedCount > 0;

    public OptimizationViewModel()
    {
        foreach (var item in _service.Catalog.Where(item => !Vayron_Desktop.LicenseGate.DisabledOptimizationIds.Contains(item.Id)))
        {
            var row = new OptimizationCardViewModel(item, _service.ReadStatus(item.Id));
            row.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(OptimizationCardViewModel.IsSelected)) { OnPropertyChanged(nameof(SelectedCount)); OnPropertyChanged(nameof(HasSelection)); } };
            Items.Add(row);
        }
        foreach (var category in Items.Select(item => item.Category).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(value => value)) Categories.Add(category);
        foreach (var item in Items) VisibleItems.Add(item);
        OnPropertyChanged(nameof(CatalogSummary));
    }

    public void RefreshStatuses()
    {
        foreach (var item in Items) item.UpdateStatus(_service.ReadStatus(item.Id));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        Filter();
    }

    public void ApplySelected()
    {
        var selected = Items.Where(item => item.IsSelected && item.CanApply).ToArray();
        if (selected.Length == 0) { StatusMessage = "Sélectionne au moins une action disponible."; return; }
        var completed = new List<OptimizationCardViewModel>();
        try
        {
            foreach (var item in selected) { _service.Apply(item.Id); completed.Add(item); }
            foreach (var item in completed) { item.IsSelected = false; item.UpdateStatus(_service.ReadStatus(item.Id)); }
            StatusMessage = $"{completed.Count} action(s) appliquée(s), vérifiée(s) et sauvegardée(s).";
        }
        catch (Exception exception)
        {
            var rollbackErrors = new List<string>();
            foreach (var item in completed.AsEnumerable().Reverse())
            {
                try { _service.Undo(item.Id); }
                catch (Exception rollback) { rollbackErrors.Add($"{item.Name}: {rollback.Message}"); }
                item.UpdateStatus(_service.ReadStatus(item.Id));
            }
            StatusMessage = rollbackErrors.Count == 0
                ? $"Opération interrompue ; les actions précédentes ont été annulées. Détail : {exception.Message}"
                : $"Opération interrompue. Vérifie les états suivants : {string.Join(" · ", rollbackErrors)}. Détail : {exception.Message}";
        }
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        Filter();
    }

    public void Undo(OptimizationCardViewModel? item)
    {
        if (item is null || !item.CanUndo) return;
        try { var result = _service.Undo(item.Id); item.UpdateStatus(_service.ReadStatus(item.Id)); StatusMessage = result.Detail; }
        catch (Exception ex) { item.UpdateStatus(_service.ReadStatus(item.Id)); StatusMessage = $"Annulation bloquée : {ex.Message}"; }
    }

    public OptimizationCardViewModel? Find(string? id) => Items.FirstOrDefault(item => item.Id == id);

    private void Filter()
    {
        var query = SearchText.Trim();
        var filtered = Items.Where(item =>
            (SelectedCategory == "Toutes les catégories" || item.Category == SelectedCategory)
            && (SelectedRisk == "Tous les risques" || item.Risk == SelectedRisk)
            && (query.Length == 0 || $"{item.Name} {item.Category} {item.Description} {item.Purpose}".Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .ToArray();
        VisibleItems.Clear();
        foreach (var item in filtered) VisibleItems.Add(item);
    }
}
