namespace Vayron.Core.Models;

public sealed record FortniteSettingRow(string Name, string Value);

public sealed record FortniteBackup(string Path, DateTime CreatedAt, long SizeBytes)
{
    public string FileName => System.IO.Path.GetFileName(Path);
    public string DisplayName => $"{CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm} · {SizeBytes / 1024d:N0} Ko";
}

public sealed record FortniteConfigInspection(
    string Path,
    bool Exists,
    DateTime? LastWriteTime,
    long? SizeBytes,
    IReadOnlyList<FortniteSettingRow> Settings,
    string? Error = null);
