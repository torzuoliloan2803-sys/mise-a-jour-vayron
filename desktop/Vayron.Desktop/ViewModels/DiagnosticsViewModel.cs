using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public sealed partial class BiosGuideRowViewModel : ObservableObject
{
    private readonly BiosGuideChecklistService _store;
    private readonly BiosGuideItem _item;
    private bool _isCompleted;
    public BiosGuideRowViewModel(BiosGuideItem item, BiosGuideChecklistService store) { _item = item; _store = store; _isCompleted = item.Completed; }
    public string Id => _item.Id;
    public string Title => _item.Title;
    public string Compatibility => _item.Compatibility;
    public string Benefit => _item.Benefit;
    public string Risks => _item.Risks;
    public bool IsCompleted { get => _isCompleted; set { if (!SetProperty(ref _isCompleted, value)) return; try { _store.SetCompleted(Id, value); } catch { _isCompleted = !value; OnPropertyChanged(); throw; } } }
}

public sealed class DiagnosticsViewModel : ObservableObject
{
    private readonly WindowsToolsService _tools = new();
    private readonly BiosGuideChecklistService _checklist = new();
    private readonly BiosCapabilityService _biosCapabilities = new();
    private SystemFacts? _facts;
    private string _statusMessage = "Diagnostic matériel local prêt.";
    private string _actionMessage = "Aucune action système lancée.";
    private bool _isBusy;
    public ObservableCollection<BiosGuideRowViewModel> BiosGuides { get; } = [];
    public ObservableCollection<BiosCapability> BiosCapabilities { get; } = [];
    public ObservableCollection<MemoryDiagnosticEvent> MemoryResults { get; } = [];
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }
    public string ActionMessage { get => _actionMessage; private set => SetProperty(ref _actionMessage, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public string OperatingSystem => _facts?.OperatingSystem ?? "Lecture en cours…";
    public string Processor => _facts?.Processor ?? "—";
    public string ProcessorDetails => _facts is null ? "" : $"{_facts.ProcessorVendor} · {_facts.CoreCount}";
    public string Motherboard => _facts is null ? "Lecture en cours…" : $"{_facts.BoardManufacturer} {_facts.BoardModel}";
    public string BiosVersion => _facts is null ? "—" : $"{_facts.BiosManufacturer} · {_facts.BiosVersion}";
    public string BiosDate => _facts?.BiosDate ?? "";
    public string LastRead => _facts?.ReadAt is { Length: > 0 } value ? $"Inventaire lu le {value}" : "";
    public string MemoryResultsSummary => MemoryResults.Count == 0 ? "Aucun résultat Windows Memory Diagnostic n’est accessible dans le journal système." : $"{MemoryResults.Count} résultat(s) trouvé(s).";
    public string AdministratorStatus => _tools.IsAdministrator() ? "Exécution avec droits administrateur" : "Exécution sans élévation administrateur";
    public DiagnosticsViewModel() { foreach (var guide in _checklist.ReadAll()) BiosGuides.Add(new BiosGuideRowViewModel(guide, _checklist)); }

    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var results = await Task.Run(() => (_tools.ReadFacts(), _tools.ReadMemoryDiagnosticEvents(), _biosCapabilities.Detect()));
            _facts = results.Item1;
            MemoryResults.Clear(); foreach (var item in results.Item2) MemoryResults.Add(item);
            BiosCapabilities.Clear(); foreach (var item in results.Item3) BiosCapabilities.Add(item);
            StatusMessage = "Détection actualisée. Les réglages firmware nécessitent une confirmation et un redémarrage ; aucune option BIOS n'est modifiée directement.";
            OnPropertyChanged(nameof(OperatingSystem)); OnPropertyChanged(nameof(Processor)); OnPropertyChanged(nameof(ProcessorDetails));
            OnPropertyChanged(nameof(Motherboard)); OnPropertyChanged(nameof(BiosVersion)); OnPropertyChanged(nameof(BiosDate));
            OnPropertyChanged(nameof(LastRead)); OnPropertyChanged(nameof(MemoryResultsSummary)); OnPropertyChanged(nameof(AdministratorStatus));
        }
        catch (Exception ex) { StatusMessage = $"Lecture partielle : {ex.Message}"; }
        finally { IsBusy = false; }
    }

    public void OpenFirmwareSettings()
    {
        try { _biosCapabilities.RequestFirmwareSettings(); ActionMessage = "Demande de redémarrage vers l'UEFI envoyée à Windows. Après redémarrage, modifie uniquement le réglage souhaité puis enregistre."; }
        catch (Exception ex) { ActionMessage = $"Impossible de demander l'ouverture de l'UEFI : {ex.Message}"; }
    }
    public void OpenMemoryDiagnostic() { try { _tools.OpenMemoryDiagnostic(); ActionMessage = "L’outil Diagnostic de mémoire Windows a été ouvert. Choisis l’option voulue dans sa fenêtre ; le test et son éventuel redémarrage ne sont pas lancés automatiquement."; } catch (Exception ex) { ActionMessage = $"Impossible d’ouvrir mdsched.exe : {ex.Message}"; } }
    public void OpenSystemProtection() { try { _tools.OpenSystemProtection(); ActionMessage = "La fenêtre Protection du système est ouverte. Vérifie le lecteur et l’espace disponible, puis crée le point dans Windows si l’option est disponible."; } catch (Exception ex) { ActionMessage = $"Impossible d’ouvrir la Protection du système : {ex.Message}"; } }
    public void ExportBiosReport()
    {
        if (_facts is null) { ActionMessage = "Actualise d’abord l’inventaire BIOS."; return; }
        try
        {
            var guides = BiosGuides.Select(item => new BiosGuideItem(item.Id, item.Title, item.Compatibility, item.Benefit, item.Risks, item.IsCompleted)).ToArray();
            var path = _tools.WriteBiosReport(_facts, guides);
            var start = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add("/select,"); start.ArgumentList.Add(path); System.Diagnostics.Process.Start(start);
            ActionMessage = "Rapport de compatibilité BIOS créé sans numéro de série. Son emplacement est affiché dans l’Explorateur.";
        }
        catch (Exception ex) { ActionMessage = $"Impossible de créer le rapport : {ex.Message}"; }
    }
}