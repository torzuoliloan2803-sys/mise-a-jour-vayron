using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using Vayron.Core.Models;
using Vayron.Core.Services;

namespace Vayron_Desktop.ViewModels;

public partial class FortniteViewModel : ObservableObject
{
    private readonly FortniteConfigService _service = new(isGameRunning: IsFortniteGameProcessRunning);

    [ObservableProperty] private string configPath = "";
    [ObservableProperty] private string fileStatus = "Recherche du fichier Fortnite…";
    [ObservableProperty] private string lastModified = "";
    [ObservableProperty] private string fileSize = "";
    [ObservableProperty] private string operationStatus = "Les actions d’import créent d’abord une sauvegarde vérifiée.";
    [ObservableProperty] private bool configExists;
    [ObservableProperty] private bool configReadable;
    [ObservableProperty] private bool isFortniteRunning;
    [ObservableProperty] private FortniteBackup? selectedBackup;

    public ObservableCollection<FortniteSettingRow> Settings { get; } = [];
    public ObservableCollection<FortniteBackup> Backups { get; } = [];
    public bool CanBackup => ConfigReadable && !IsFortniteRunning;
    public bool CanImport => !IsFortniteRunning;
    public bool CanExport => ConfigReadable && !IsFortniteRunning;
    public bool CanRestore => Backups.Count > 0 && SelectedBackup is not null && !IsFortniteRunning;
    public string GameStatus => IsFortniteRunning ? "FORTNITE EN COURS" : "FORTNITE FERMÉ";
    public string GameSafetyMessage => IsFortniteRunning
        ? "Le jeu est ouvert. Les opérations sur GameUserSettings.ini sont suspendues jusqu’à sa fermeture."
        : "Chaque remplacement est précédé d’une sauvegarde vérifiée.";
    public string SettingsSummary => Settings.Count == 0
        ? "Aucun réglage pris en charge dans cette configuration. Le fichier ne sera pas modifié pendant la lecture."
        : $"{Settings.Count} réglages d’affichage et de qualité pris en charge.";
    public string BackupsSummary => Backups.Count == 0 ? "Aucune sauvegarde VAYRON pour le moment." : $"{Backups.Count} sauvegarde(s) vérifiée(s).";

    partial void OnSelectedBackupChanged(FortniteBackup? value) => RaiseActionStates();
    partial void OnConfigReadableChanged(bool value) => RaiseActionStates();
    partial void OnIsFortniteRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(GameStatus));
        OnPropertyChanged(nameof(GameSafetyMessage));
        RaiseActionStates();
    }

    private void RaiseActionStates()
    {
        OnPropertyChanged(nameof(CanBackup));
        OnPropertyChanged(nameof(CanImport));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanRestore));
    }

    public void SelectBackup(FortniteBackup? backup) => SelectedBackup = backup;

    public void Refresh()
    {
        IsFortniteRunning = _service.IsGameRunning;
        var inspection = _service.Inspect();
        ConfigPath = inspection.Path;
        ConfigExists = inspection.Exists;
        ConfigReadable = inspection.Exists && inspection.Error is null;
        FileStatus = inspection.Error ?? (inspection.Exists ? "Fichier Fortnite détecté" : "Fichier introuvable sur ce PC");
        LastModified = inspection.LastWriteTime is { } updated ? $"Modifié le {updated.ToLocalTime():dd/MM/yyyy à HH:mm}" : "";
        FileSize = inspection.SizeBytes is { } size ? $"{size / 1024d:N0} Ko" : "";
        Settings.Clear();
        foreach (var item in inspection.Settings) Settings.Add(item);
        OnPropertyChanged(nameof(SettingsSummary));
        Backups.Clear();
        foreach (var item in _service.ListBackups()) Backups.Add(item);
        OnPropertyChanged(nameof(BackupsSummary));
        SelectedBackup = Backups.FirstOrDefault();
        if (ConfigReadable && Settings.Count == 0)
            OperationStatus = "Le fichier est valide, mais ne contient aucun réglage d’affichage pris en charge par cette version.";
        else if (!ConfigReadable && inspection.Error is not null)
            OperationStatus = inspection.Error;
    }

    public void CreateBackup()
    {
        var backup = _service.CreateBackup();
        OperationStatus = $"Sauvegarde créée et vérifiée : {backup.FileName}";
        Refresh();
    }

    public void Import(string path)
    {
        var backup = _service.Import(path);
        OperationStatus = backup is null
            ? "Configuration importée. Aucun fichier précédent n’existait à sauvegarder."
            : $"Configuration importée. Copie précédente sauvegardée : {backup.FileName}";
        Refresh();
    }

    public void RestoreSelected()
    {
        if (SelectedBackup is null) throw new InvalidOperationException("Sélectionnez une sauvegarde VAYRON.");
        var backup = _service.Restore(SelectedBackup.Path);
        OperationStatus = backup is null
            ? "Sauvegarde restaurée. Aucun fichier actif précédent n’existait."
            : $"Sauvegarde restaurée. État précédent conservé dans {backup.FileName}.";
        Refresh();
    }

    public void Export(string path)
    {
        _service.Export(path);
        OperationStatus = "Copie exportée et vérifiée. Le fichier actif n’a pas été modifié.";
    }

    private static bool IsFortniteGameProcessRunning()
    {
        var processes = Process.GetProcessesByName("FortniteClient-Win64-Shipping");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }
}
