using System.Security.Cryptography;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

public sealed class FortniteConfigService
{
    private readonly Func<bool> _isGameRunning;

    public FortniteConfigService(string? configPath = null, string? backupDirectory = null, Func<bool>? isGameRunning = null)
    {
        var local = ResolveLocalDataRoot();
        ConfigPath = Path.GetFullPath(configPath ?? Path.Combine(local, "FortniteGame", "Saved", "Config", "WindowsClient", "GameUserSettings.ini"));
        BackupDirectory = Path.GetFullPath(backupDirectory ?? Path.Combine(local, "VAYRON", "Backups", "Fortnite"));
        _isGameRunning = isGameRunning ?? (() => false);
    }

    public static string ResolveLocalDataRoot(string? localAppData = null, string? userProfile = null)
    {
        var local = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profile = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var conventionalLocal = Path.Combine(profile, "AppData", "Local");
        var conventionalFortniteConfig = Path.Combine(conventionalLocal, "FortniteGame", "Saved", "Config", "WindowsClient", "GameUserSettings.ini");

        // Packaged/sandboxed launches can redirect LocalApplicationData into the app container.
        // Prefer the conventional profile folder only when it already contains Fortnite's config.
        return File.Exists(conventionalFortniteConfig) ? conventionalLocal : local;
    }

    public string ConfigPath { get; }
    public string BackupDirectory { get; }
    public bool IsGameRunning => _isGameRunning();

    public FortniteConfigInspection Inspect()
    {
        if (!File.Exists(ConfigPath)) return new(ConfigPath, false, null, null, Array.Empty<FortniteSettingRow>());
        try
        {
            var info = new FileInfo(ConfigPath);
            var text = FortniteIniParser.ReadAndValidate(ConfigPath);
            return new(ConfigPath, true, info.LastWriteTime, info.Length, FortniteIniParser.ReadDisplaySettings(text));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            var info = new FileInfo(ConfigPath);
            return new(ConfigPath, true, info.Exists ? info.LastWriteTime : null, info.Exists ? info.Length : null, Array.Empty<FortniteSettingRow>(), ex.Message);
        }
    }

    public IReadOnlyList<FortniteBackup> ListBackups()
    {
        if (!Directory.Exists(BackupDirectory)) return Array.Empty<FortniteBackup>();
        return Directory.EnumerateFiles(BackupDirectory, "GameUserSettings-*.ini", SearchOption.TopDirectoryOnly)
            .Select(path => new FortniteBackup(Path.GetFullPath(path), File.GetCreationTimeUtc(path), new FileInfo(path).Length))
            .OrderByDescending(item => item.CreatedAt)
            .ToArray();
    }

    public FortniteBackup CreateBackup()
    {
        if (!File.Exists(ConfigPath)) throw new FileNotFoundException("Aucun fichier Fortnite à sauvegarder.", ConfigPath);
        EnsureGameStopped();
        _ = FortniteIniParser.ReadAndValidate(ConfigPath);
        Directory.CreateDirectory(BackupDirectory);
        var destination = NewBackupPath();
        CopyAndVerify(ConfigPath, destination);
        return new FortniteBackup(destination, File.GetCreationTimeUtc(destination), new FileInfo(destination).Length);
    }

    public FortniteBackup? Import(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var source = Path.GetFullPath(sourcePath);
        if (string.Equals(source, ConfigPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Ce fichier est déjà le GameUserSettings.ini actif.");
        _ = FortniteIniParser.ReadAndValidate(source);
        EnsureGameClosed();

        var backup = File.Exists(ConfigPath) ? CreateBackup() : null;
        ApplyFile(source);
        return backup;
    }

    public FortniteBackup? Restore(string backupPath)
    {
        var backup = Path.GetFullPath(backupPath);
        var allowedPrefix = BackupDirectory.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!backup.StartsWith(allowedPrefix, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(backup).StartsWith("GameUserSettings-", StringComparison.OrdinalIgnoreCase) ||
            !Path.GetExtension(backup).Equals(".ini", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La restauration est limitée aux sauvegardes VAYRON.");
        _ = FortniteIniParser.ReadAndValidate(backup);
        EnsureGameClosed();

        var safetyBackup = File.Exists(ConfigPath) ? CreateBackup() : null;
        ApplyFile(backup);
        return safetyBackup;
    }

    public void Export(string destinationPath)
    {
        _ = FortniteIniParser.ReadAndValidate(ConfigPath);
        var destination = Path.GetFullPath(destinationPath);
        if (string.Equals(destination, ConfigPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choisissez un emplacement différent du fichier actif.");
        CopyAndVerify(ConfigPath, destination, overwrite: true);
    }

    private void ApplyFile(string source)
    {
        EnsureGameClosed();
        var directory = Path.GetDirectoryName(ConfigPath)!;
        Directory.CreateDirectory(directory);
        var staged = Path.Combine(directory, $".vayron-{Guid.NewGuid():N}.tmp");
        try
        {
            CopyAndVerify(source, staged);
            File.Move(staged, ConfigPath, overwrite: true);
            _ = FortniteIniParser.ReadAndValidate(ConfigPath);
        }
        finally
        {
            if (File.Exists(staged)) File.Delete(staged);
        }
    }

    private void EnsureGameClosed()
    {
        EnsureGameStopped();
        if (File.Exists(ConfigPath) && File.GetAttributes(ConfigPath).HasFlag(FileAttributes.ReadOnly))
            throw new UnauthorizedAccessException("Le fichier est en lecture seule. Modifiez ses attributs manuellement avant de continuer.");
    }

    private void EnsureGameStopped()
    {
        if (_isGameRunning()) throw new InvalidOperationException("Fermez Fortnite avant de sauvegarder, remplacer ou restaurer sa configuration.");
    }

    private string NewBackupPath()
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");
        return Path.Combine(BackupDirectory, $"GameUserSettings-{stamp}-{Guid.NewGuid():N}.ini");
    }

    private static void CopyAndVerify(string source, string destination, bool overwrite = false)
    {
        var parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        File.Copy(source, destination, overwrite);
        var sourceHash = SHA256.HashData(File.ReadAllBytes(source));
        var destinationHash = SHA256.HashData(File.ReadAllBytes(destination));
        if (!CryptographicOperations.FixedTimeEquals(sourceHash, destinationHash))
        {
            File.Delete(destination);
            throw new IOException("La vérification de la copie a échoué.");
        }
    }
}
