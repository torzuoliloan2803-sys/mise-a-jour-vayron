namespace Vayron.Core.Models;

public sealed record GameInstallation(string Name, string Launcher, string InstallPath, bool IsRunning, IReadOnlyList<string> RunningProcesses)
{
    public string StateLabel => IsRunning ? "EN COURS" : "INSTALLÉ";
    public string LocationLabel => InstallPath;
    public string ProcessLabel => RunningProcesses.Count == 0 ? "Aucun processus de jeu détecté" : string.Join(", ", RunningProcesses);
}

public sealed record GameInventorySnapshot(DateTimeOffset CapturedAt, IReadOnlyList<GameInstallation> Games, int InaccessibleProcessCount, IReadOnlyList<string> Sources);
