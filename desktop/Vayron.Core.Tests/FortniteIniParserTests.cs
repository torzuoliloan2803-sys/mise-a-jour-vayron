using Vayron.Core.Services;

namespace Vayron.Core.Tests;

[TestClass]
public sealed class FortniteIniParserTests
{
    private const string Sample = """
        [OtherSection]
        bShowFPS=True

        [/Script/FortniteGame.FortGameUserSettings]
        SettingsId=private-profile-id
        bShowFPS=True
        FrameRateLimit=144.000000
        ResolutionSizeX=1920
        ResolutionSizeY=1080
        UnknownFutureSetting=KeepMe
        """;

    [TestMethod]
    public void DisplaySettings_OnlyReturnsAllowlistedKeysFromFortniteSection()
    {
        var settings = FortniteIniParser.ReadDisplaySettings(Sample);

        Assert.AreEqual(4, settings.Count);
        Assert.IsTrue(settings.Any(item => item.Name == "Afficher les FPS" && item.Value == "True"));
        Assert.IsFalse(settings.Any(item => item.Value.Contains("private-profile-id", StringComparison.Ordinal)));
        Assert.IsFalse(settings.Any(item => item.Value == "KeepMe"));
    }

    [TestMethod]
    public void ReadAndValidate_RejectsMissingFortniteSection()
    {
        using var fixture = new TemporaryDirectory();
        var path = Path.Combine(fixture.Path, "not-fortnite.ini");
        File.WriteAllText(path, "[Unrelated]\nFrameRateLimit=60");

        Assert.Throws<InvalidDataException>(() => FortniteIniParser.ReadAndValidate(path));
    }

    [TestMethod]
    public void ReadAndValidate_RejectsOversizedFiles()
    {
        using var fixture = new TemporaryDirectory();
        var path = Path.Combine(fixture.Path, "large.ini");
        File.WriteAllText(path, $"[{FortniteIniParser.RequiredSection}]\n" + new string('x', FortniteIniParser.MaximumFileSizeBytes));

        Assert.Throws<InvalidDataException>(() => FortniteIniParser.ReadAndValidate(path));
    }

    [TestMethod]
    public void Import_CreatesVerifiedBackup_AndRestorePreservesTheCurrentState()
    {
        using var fixture = new TemporaryDirectory();
        var target = Path.Combine(fixture.Path, "active", "GameUserSettings.ini");
        var source = Path.Combine(fixture.Path, "incoming.ini");
        var backupDirectory = Path.Combine(fixture.Path, "backups");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, Sample);
        File.WriteAllText(source, Sample.Replace("144.000000", "165.000000", StringComparison.Ordinal));
        var service = new FortniteConfigService(target, backupDirectory, () => false);

        var originalBackup = service.Import(source);
        Assert.IsNotNull(originalBackup);
        Assert.AreEqual(File.ReadAllText(source), File.ReadAllText(target));
        Assert.AreEqual(1, service.ListBackups().Count);

        var safetyBackup = service.Restore(originalBackup!.Path);
        Assert.IsNotNull(safetyBackup);
        Assert.AreEqual(File.ReadAllText(originalBackup.Path), File.ReadAllText(target));
        Assert.AreEqual(2, service.ListBackups().Count);
    }

    [TestMethod]
    public void Import_IsBlockedWhileFortniteIsRunning()
    {
        using var fixture = new TemporaryDirectory();
        var target = Path.Combine(fixture.Path, "active.ini");
        var source = Path.Combine(fixture.Path, "incoming.ini");
        File.WriteAllText(target, Sample);
        File.WriteAllText(source, Sample.Replace("144.000000", "165.000000", StringComparison.Ordinal));
        var service = new FortniteConfigService(target, Path.Combine(fixture.Path, "backups"), () => true);

        Assert.Throws<InvalidOperationException>(() => service.Import(source));
        Assert.AreEqual(Sample, File.ReadAllText(target));
        Assert.AreEqual(0, service.ListBackups().Count);
    }

    [TestMethod]
    public void Restore_RejectsFilesOutsideTheVayronBackupDirectory()
    {
        using var fixture = new TemporaryDirectory();
        var target = Path.Combine(fixture.Path, "active.ini");
        var outside = Path.Combine(fixture.Path, "outside.ini");
        File.WriteAllText(target, Sample);
        File.WriteAllText(outside, Sample);
        var service = new FortniteConfigService(target, Path.Combine(fixture.Path, "backups"), () => false);

        Assert.Throws<InvalidOperationException>(() => service.Restore(outside));
    }

    [TestMethod]
    public void ResolveLocalDataRoot_PrefersTheRealProfileWhenPackagedLocalAppDataIsRedirected()
    {
        using var fixture = new TemporaryDirectory();
        var redirected = Path.Combine(fixture.Path, "container-local");
        var profile = Path.Combine(fixture.Path, "profile");
        var expectedLocal = Path.Combine(profile, "AppData", "Local");
        var config = Path.Combine(expectedLocal, "FortniteGame", "Saved", "Config", "WindowsClient", "GameUserSettings.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(config)!);
        File.WriteAllText(config, Sample);

        Assert.AreEqual(expectedLocal, FortniteConfigService.ResolveLocalDataRoot(redirected, profile));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vayron-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }
        public string Path { get; }
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true); }
    }
}
