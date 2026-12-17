using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace Vayron.Core.Services;

public interface ISystemRestorePointService
{
    bool CreateBeforeElevatedRiskChange();
}

/// <summary>Creates a Windows restore point before moderate or higher impact changes; a refusal or failure blocks the change.</summary>
public sealed class SystemRestorePointService : ISystemRestorePointService
{
    private static readonly object CacheLock = new();
    private static DateTimeOffset _lastConfirmedUtc;

    public bool CreateBeforeElevatedRiskChange()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Les points de restauration nécessitent Windows.");
        lock (CacheLock) if (_lastConfirmedUtc > DateTimeOffset.UtcNow.AddHours(-24)) return true;
        var scriptPath = Path.Combine(Path.GetTempPath(), $"vayron-restore-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(scriptPath,
            "try { $recent = Get-ComputerRestorePoint -ErrorAction Stop | Where-Object { $_.Description -eq 'VAYRON Optimizer' -and [Management.ManagementDateTimeConverter]::ToDateTime($_.CreationTime) -gt (Get-Date).AddHours(-24) }; if (-not $recent) { Checkpoint-Computer -Description 'VAYRON Optimizer' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop }; exit 0 } catch { exit 1 }",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell\\v1.0\\powershell.exe"))
                {
                    Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                },
            };
            process.Start();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                return false;
            }
            if (process.ExitCode != 0) return false;
            lock (CacheLock) _lastConfirmedUtc = DateTimeOffset.UtcNow;
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("La création du point de restauration a été annulée dans la demande Windows. Aucune optimisation n’a été appliquée.", ex);
        }
        finally { try { File.Delete(scriptPath); } catch { } }
    }
}
