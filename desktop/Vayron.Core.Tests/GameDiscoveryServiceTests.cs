using System.Runtime.Versioning;
using Vayron.Core.Services;

namespace Vayron.Core.Tests;

[TestClass]
[SupportedOSPlatform("windows")]
public sealed class GameDiscoveryServiceTests
{
    [TestMethod]
    public void Read_EnumeratesSteamManifestsWithoutScanningOtherFolders()
    {
        using var temp = new TemporaryDirectory();
        var root = Path.Combine(temp.Path, "Steam");
        var apps = Path.Combine(root, "steamapps");
        var gamePath = Path.Combine(apps, "common", "Sample Game");
        Directory.CreateDirectory(gamePath);
        File.WriteAllText(Path.Combine(apps, "libraryfolders.vdf"), "\"libraryfolders\" { \"0\" { \"path\" \"" + root.Replace("\\", "\\\\") + "\" } }");
        File.WriteAllText(Path.Combine(apps, "appmanifest_100.acf"), "\"AppState\" { \"name\" \"Sample Game\" \"installdir\" \"Sample Game\" }");
        File.WriteAllText(Path.Combine(apps, "appmanifest_101.acf"), "\"AppState\" { \"name\" \"Not Installed\" \"installdir\" \"Missing\" }");
        var service = new GameDiscoveryService([root], Path.Combine(temp.Path, "NoEpic"), path => path == gamePath ? ["SampleGame"] : []);

        var result = service.Read();

        var game = result.Games.Single();
        Assert.AreEqual("Sample Game", game.Name);
        Assert.AreEqual("Steam", game.Launcher);
        Assert.IsTrue(game.IsRunning);
        Assert.AreEqual("SampleGame", game.RunningProcesses.Single());
    }

    [TestMethod]
    public void Read_ParsesEpicManifestAndSkipsMissingInstall()
    {
        using var temp = new TemporaryDirectory();
        var manifestDir = Path.Combine(temp.Path, "Manifests");
        var gamePath = Path.Combine(temp.Path, "EpicGame");
        Directory.CreateDirectory(manifestDir);
        Directory.CreateDirectory(gamePath);
        File.WriteAllText(Path.Combine(manifestDir, "valid.item"), System.Text.Json.JsonSerializer.Serialize(new { DisplayName = "Example", InstallLocation = gamePath }));
        File.WriteAllText(Path.Combine(manifestDir, "missing.item"), System.Text.Json.JsonSerializer.Serialize(new { DisplayName = "Missing", InstallLocation = Path.Combine(temp.Path, "DoesNotExist") }));
        var service = new GameDiscoveryService([], manifestDir, _ => []);

        var result = service.Read();

        Assert.AreEqual("Example", result.Games.Single().Name);
        Assert.AreEqual("Epic Games", result.Games.Single().Launcher);
        Assert.IsFalse(result.Games.Single().IsRunning);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vayron-game-test", Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true); }
    }
}
