using System.Management;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Vayron.Core.Models;

namespace Vayron.Core.Services;

/// <summary>Creates a stable SHA-256 device hash without sending a raw machine identifier or serial number.</summary>
public sealed class HardwareIdService
{
    private readonly string _installationIdPath;
    public HardwareIdService(string? stateDirectory = null)
    {
        _installationIdPath = Path.Combine(Path.GetFullPath(stateDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VAYRON", "Optimizer")), "installation-id.txt");
    }

    public HardwareIdResult Read()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("L’identifiant d’appareil de licence nécessite Windows.");
        var source = ReadHardwareIdentifier();
        var description = "Identifiant SMBIOS hashé";
        if (string.IsNullOrWhiteSpace(source))
        {
            source = ReadMachineGuid();
            description = "Identifiant Windows hashé";
        }
        if (string.IsNullOrWhiteSpace(source))
        {
            source = ReadOrCreateInstallationId();
            description = "Identifiant d’installation VAYRON (réinitialisé si le dossier local est effacé)";
        }
        var material = Encoding.UTF8.GetBytes("VAYRON-HWID-v1\0" + source.Trim().ToUpperInvariant());
        var hash = Convert.ToHexString(SHA256.HashData(material)).ToLowerInvariant();
        CryptographicOperations.ZeroMemory(material);
        return new HardwareIdResult(hash, description);
    }

    private static string? ReadHardwareIdentifier()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT UUID FROM Win32_ComputerSystemProduct");
            using var results = searcher.Get();
            var value = results.Cast<ManagementObject>().Select(item =>
            {
                using (item) return item["UUID"] as string;
            }).FirstOrDefault();
            return IsUsable(value) ? value!.Trim() : null;
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        { return null; }
    }

    private static string? ReadMachineGuid()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography", writable: false);
            var value = key?.GetValue("MachineGuid") as string;
            return IsUsable(value) ? value!.Trim() : null;
        }
        catch (UnauthorizedAccessException) { return null; }
    }

    private string ReadOrCreateInstallationId()
    {
        try
        {
            if (File.Exists(_installationIdPath))
            {
                var existing = File.ReadAllText(_installationIdPath, Encoding.UTF8).Trim();
                if (Guid.TryParseExact(existing, "N", out _)) return existing;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_installationIdPath)!);
            var id = Guid.NewGuid().ToString("N");
            var temporary = _installationIdPath + ".tmp";
            try { File.WriteAllText(temporary, id, new UTF8Encoding(false)); File.Move(temporary, _installationIdPath, overwrite: true); }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return id;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { throw new InvalidOperationException("VAYRON n’a pas pu créer un identifiant local d’installation pour la licence.", ex); }
    }

    private static bool IsUsable(string? value)
        => !string.IsNullOrWhiteSpace(value)
           && !value.Equals("FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF", StringComparison.OrdinalIgnoreCase)
           && !value.Equals("00000000-0000-0000-0000-000000000000", StringComparison.OrdinalIgnoreCase);
}
