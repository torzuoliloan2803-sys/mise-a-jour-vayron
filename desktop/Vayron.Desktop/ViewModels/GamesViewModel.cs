using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public sealed class GamesViewModel : ObservableObject
{
    private readonly GameDiscoveryService _service = new();
    private string _status = "La découverte lit uniquement les manifestes Steam et Epic. Aucun disque complet n’est analysé.";
    private bool _isBusy;
    public ObservableCollection<GameInstallation> Games { get; } = [];
    public string Status { get => _status; private set => SetProperty(ref _status, value); }
    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }
    public string Summary => $"{Games.Count} jeu(x) localisé(s) · {Games.Count(game => game.IsRunning)} processus de jeu actif(s)";

    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var snapshot = await Task.Run(_service.Read);
            Games.Clear(); foreach (var game in snapshot.Games) Games.Add(game);
            OnPropertyChanged(nameof(Summary));
            var sources = snapshot.Sources.Count == 0 ? "aucun manifeste de launcher disponible" : string.Join(" et ", snapshot.Sources);
            Status = $"Lecture locale à {snapshot.CapturedAt.ToLocalTime():HH:mm:ss} · sources : {sources} · {snapshot.InaccessibleProcessCount} processus inaccessibles.";
        }
        catch (Exception ex) { Status = $"Détection impossible : {ex.Message}"; }
        finally { IsBusy = false; }
    }
}
