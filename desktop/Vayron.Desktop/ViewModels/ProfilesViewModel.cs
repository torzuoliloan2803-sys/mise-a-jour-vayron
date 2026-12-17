using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public sealed partial class ProfileActionRowViewModel : ObservableObject
{
    private readonly OptimizationItem _item;
    [ObservableProperty] private bool isIncluded;
    private bool _canEdit;
    public ProfileActionRowViewModel(OptimizationItem item, bool included) { _item = item; isIncluded = included; }
    public bool CanEdit { get => _canEdit; private set => SetProperty(ref _canEdit, value); }
    public void SetEditable(bool value) => CanEdit = value;
    public string Id => _item.Id;
    public string Name => _item.Name;
    public string Purpose => _item.Purpose;
    public string Risk => _item.Risk.ToString();
}

public sealed class ProfilesViewModel : ObservableObject
{
    private readonly ProfileService _profilesService = new();
    private readonly OptimizationService _optimizationService = new();
    private readonly PowerPlanService _powerService = new();
    private OptimizerProfile? _selectedProfile;
    private PowerPlan? _selectedPowerPlan;
    private string _draftName = "";
    private string _draftDescription = "";
    private string _status = "Les profils appliquent uniquement les actions explicitement listées et choisies.";
    private bool _isBusy;

    public ObservableCollection<OptimizerProfile> Profiles { get; } = [];
    public ObservableCollection<ProfileActionRowViewModel> Actions { get; } = [];
    public ObservableCollection<PowerPlan> PowerPlans { get; } = [];
    public OptimizerProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (!SetProperty(ref _selectedProfile, value)) return;
            DraftName = value?.Name ?? ""; DraftDescription = value?.Description ?? "";
            var selected = value?.OptimizationIds.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            foreach (var action in Actions) { action.IsIncluded = selected.Contains(action.Id); action.SetEditable(value is { IsBuiltIn: false }); }
            SelectedPowerPlan = value?.PowerPlanId is { } id ? PowerPlans.FirstOrDefault(plan => plan.Id == id) : null;
            OnPropertyChanged(nameof(IsBuiltIn)); OnPropertyChanged(nameof(CanEdit)); OnPropertyChanged(nameof(CanDelete)); OnPropertyChanged(nameof(SelectedProfileSummary)); OnPropertyChanged(nameof(HasActions));
        }
    }
    public PowerPlan? SelectedPowerPlan { get => _selectedPowerPlan; set { if (SetProperty(ref _selectedPowerPlan, value)) OnPropertyChanged(nameof(HasActions)); } }
    public string DraftName { get => _draftName; set => SetProperty(ref _draftName, value); }
    public string DraftDescription { get => _draftDescription; set => SetProperty(ref _draftDescription, value); }
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public bool IsBuiltIn => SelectedProfile?.IsBuiltIn ?? false;
    public bool CanEdit => SelectedProfile is { IsBuiltIn: false };
    public bool CanDelete => SelectedProfile is { IsBuiltIn: false };
    public bool HasActions => Actions.Any(action => action.IsIncluded) || SelectedPowerPlan is not null;
    public string SelectedProfileSummary => SelectedProfile is null ? "Aucun profil sélectionné." : SelectedProfile.IsBuiltIn ? "Profil prédéfini · modifie une copie pour le personnaliser." : "Profil utilisateur · tes modifications restent locales à cet ordinateur.";

    public ProfilesViewModel()
    {
        foreach (var item in _optimizationService.Catalog.Where(item => item.IsExecutable)) Actions.Add(new ProfileActionRowViewModel(item, false));
        foreach (var action in Actions) action.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(ProfileActionRowViewModel.IsIncluded)) OnPropertyChanged(nameof(HasActions)); };
        SelectedProfile = null;
    }

    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var snapshot = await Task.Run(() => _powerService.ReadSnapshot());
            Profiles.Clear(); foreach (var profile in _profilesService.ReadAll()) Profiles.Add(profile);
            PowerPlans.Clear(); foreach (var plan in snapshot.Plans) PowerPlans.Add(plan);
            SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == SelectedProfile?.Id) ?? Profiles.FirstOrDefault(profile => profile.Id == "default-balanced");
            Status = $"{Profiles.Count} profils · {PowerPlans.Count} plans Windows actuellement disponibles.";
        }
        catch (Exception ex) { Status = $"Lecture des plans indisponible : {ex.Message}. Les profils locaux restent consultables."; Profiles.Clear(); foreach (var profile in _profilesService.ReadAll()) Profiles.Add(profile); SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == "default-balanced"); }
        finally { IsBusy = false; }
    }

    public void Create()
    {
        try { var baseName = "Nouveau profil"; var name = baseName; var suffix = 2; while (Profiles.Any(profile => string.Equals(profile.Name, name, StringComparison.OrdinalIgnoreCase))) name = $"{baseName} {suffix++}"; var profile = _profilesService.Create(name); RefreshProfiles(profile.Id); Status = "Profil utilisateur créé. Sélectionne les actions puis enregistre."; }
        catch (Exception ex) { Status = $"Création impossible : {ex.Message}"; }
    }

    public void Save()
    {
        if (SelectedProfile is null || SelectedProfile.IsBuiltIn) { Status = "Duplique un profil prédéfini avant de le personnaliser."; return; }
        try
        {
            var selectedIds = Actions.Where(action => action.IsIncluded).Select(action => action.Id).ToArray();
            var updated = _profilesService.Update(SelectedProfile.Id, DraftName, DraftDescription, selectedIds, SelectedPowerPlan?.Id);
            RefreshProfiles(updated.Id); Status = $"Profil « {updated.Name} » enregistré localement.";
        }
        catch (Exception ex) { Status = $"Enregistrement impossible : {ex.Message}"; }
    }

    public void Duplicate(string name)
    {
        if (SelectedProfile is null) return;
        try { var duplicate = _profilesService.Duplicate(SelectedProfile.Id, name); RefreshProfiles(duplicate.Id); Status = $"Profil « {duplicate.Name} » créé. Tu peux modifier ses actions et son plan."; }
        catch (Exception ex) { Status = $"Duplication impossible : {ex.Message}"; }
    }

    public void DeleteSelected()
    {
        if (!CanDelete || SelectedProfile is null) return;
        try { _profilesService.Delete(SelectedProfile.Id); RefreshProfiles("default-balanced"); Status = "Profil utilisateur supprimé."; }
        catch (Exception ex) { Status = $"Suppression impossible : {ex.Message}"; }
    }

    public void Import(string path)
    {
        try { var profile = _profilesService.Import(path); RefreshProfiles(profile.Id); Status = $"Profil « {profile.Name} » importé. Vérifie ses actions avant application."; }
        catch (Exception ex) { Status = $"Import refusé : {ex.Message}"; }
    }

    public void Export(string path)
    {
        if (SelectedProfile is null) return;
        try { _profilesService.Export(SelectedProfile.Id, path); Status = $"Profil « {SelectedProfile.Name} » exporté."; }
        catch (Exception ex) { Status = $"Export impossible : {ex.Message}"; }
    }

    public void ApplySelected()
    {
        if (SelectedProfile is null) return;
        IsBusy = true;
        var newlyAppliedIds = new List<string>();
        var previouslyUndoneIds = new List<string>();
        var powerPlanChanged = false;
        try
        {
            var profile = SelectedProfile;
            if (!profile.IsBuiltIn)
            {
                profile = _profilesService.Update(profile.Id, DraftName, DraftDescription, Actions.Where(action => action.IsIncluded).Select(action => action.Id), SelectedPowerPlan?.Id);
                RefreshProfiles(profile.Id);
            }

            var previous = _profilesService.ReadAppliedState();
            var previousIds = previous?.OptimizationIds.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            var desiredIds = profile.OptimizationIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var actionsToUndo = previousIds.Except(desiredIds, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var id in actionsToUndo)
            {
                var status = _optimizationService.ReadStatus(id);
                if (status.State == OptimizationApplicationState.ChangedOutsideVayron)
                    throw new InvalidOperationException($"{status.Description} Le profil précédent ne peut pas être remplacé tant que cette valeur n’est pas résolue.");
            }

            PowerPlanSnapshot? powerSnapshot = null;
            if (previous?.PowerPlanId is not null || profile.PowerPlanId is not null)
            {
                powerSnapshot = _powerService.ReadSnapshot();
                if (previous?.PowerPlanId is { } oldPowerPlan && powerSnapshot.ActivePlan.Id != oldPowerPlan)
                    throw new InvalidOperationException("Le plan Windows géré par le profil précédent a été modifié ailleurs. Il reste actif et le nouveau profil est bloqué afin de préserver ce changement.");
                if (previous?.PowerPlanId is not null && profile.PowerPlanId is null && !powerSnapshot.CanUndo)
                    throw new InvalidOperationException("Windows ne permet plus de restaurer le plan antérieur du profil.");
            }

            foreach (var id in profile.OptimizationIds)
            {
                var status = _optimizationService.ReadStatus(id);
                if (status.State == OptimizationApplicationState.Applied) continue;
                if (status.State != OptimizationApplicationState.Available) throw new InvalidOperationException($"{status.Description} Annule les changements externes avant d’appliquer ce profil.");
                _optimizationService.Apply(id); newlyAppliedIds.Add(id);
            }

            if (profile.PowerPlanId is { } planId && powerSnapshot?.ActivePlan.Id != planId)
            {
                _powerService.Apply(planId);
                powerPlanChanged = true;
            }
            else if (profile.PowerPlanId is null && previous?.PowerPlanId is not null)
            {
                _powerService.UndoLastChange();
                powerPlanChanged = true;
            }

            foreach (var id in actionsToUndo)
            {
                if (_optimizationService.ReadStatus(id).State != OptimizationApplicationState.Applied) continue;
                _optimizationService.Undo(id);
                previouslyUndoneIds.Add(id);
            }

            _profilesService.WriteAppliedState(new AppliedProfileState(profile.Id, profile.OptimizationIds, profile.PowerPlanId, DateTimeOffset.UtcNow));
            Status = newlyAppliedIds.Count == 0 && previouslyUndoneIds.Count == 0 && !powerPlanChanged
                ? "Ce profil ne modifie aucun réglage. Choisis au moins une action ou un plan d’alimentation pour le rendre opérationnel."
                : $"Profil « {profile.Name} » appliqué. Les paramètres sélectionnés ont été vérifiés.";
        }
        catch (Exception ex)
        {
            var rollback = new List<string>();
            if (powerPlanChanged)
            {
                try
                {
                    var previous = _profilesService.ReadAppliedState();
                    if (previous?.PowerPlanId is { } oldPlan) _powerService.Apply(oldPlan);
                    else _powerService.UndoLastChange();
                }
                catch (Exception undoError) { rollback.Add($"plan d’alimentation: {undoError.Message}"); }
            }
            foreach (var id in previouslyUndoneIds.AsEnumerable().Reverse())
            {
                try { _optimizationService.Apply(id); }
                catch (Exception reapplyError) { rollback.Add($"{id} (rétablissement): {reapplyError.Message}"); }
            }
            foreach (var id in newlyAppliedIds.AsEnumerable().Reverse())
            {
                try { _optimizationService.Undo(id); }
                catch (Exception undoError) { rollback.Add($"{id}: {undoError.Message}"); }
            }
            Status = rollback.Count == 0 ? $"Application interrompue ; les actions précédentes ont été annulées. {ex.Message}" : $"Application interrompue. Vérifie : {string.Join(" · ", rollback)}. {ex.Message}";
        }
        finally { IsBusy = false; }
    }

    private void RefreshProfiles(string selectedId)
    {
        Profiles.Clear(); foreach (var profile in _profilesService.ReadAll()) Profiles.Add(profile);
        SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == selectedId);
    }
}
