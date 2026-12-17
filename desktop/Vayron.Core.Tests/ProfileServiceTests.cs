using Vayron.Core.Services;

namespace Vayron.Core.Tests;

[TestClass]
public sealed class ProfileServiceTests
{
    [TestMethod]
    public void CreateUpdateDuplicateAndDeleteCustomProfiles()
    {
        using var temp = new TemporaryDirectory();
        var service = new ProfileService(Path.Combine(temp.Path, "state"));

        var profile = service.Create("Mon profil", "Description", ["win-game-mode"]);
        var updated = service.Update(profile.Id, "Gaming perso", "Mis à jour", ["win-game-mode", "win-capture-off"], null);
        var duplicate = service.Duplicate(updated.Id, "Copie perso");
        service.Delete(duplicate.Id);

        Assert.AreEqual("Gaming perso", updated.Name);
        Assert.AreEqual(2, updated.OptimizationIds.Count);
        Assert.IsTrue(service.ReadAll().Any(item => item.Id == updated.Id));
        Assert.IsFalse(service.ReadAll().Any(item => item.Id == duplicate.Id));
        Assert.ThrowsExactly<InvalidOperationException>(() => service.Delete("default-gaming"));
    }

    [TestMethod]
    public void ExportAndImportPreserveSupportedSettingsButCreateNewIdentity()
    {
        using var temp = new TemporaryDirectory();
        var service = new ProfileService(Path.Combine(temp.Path, "state"));
        var source = service.Create("Exportable", "Gaming local", ["win-game-mode"]);
        var path = Path.Combine(temp.Path, "profile.json");

        service.Export(source.Id, path);
        var imported = service.Import(path);

        Assert.AreNotEqual(source.Id, imported.Id);
        Assert.AreEqual("Exportable", imported.Name);
        Assert.AreEqual("win-game-mode", imported.OptimizationIds.Single());
    }

    [TestMethod]
    public void RejectsUnknownActionsDuplicateNamesAndInvalidPayloads()
    {
        using var temp = new TemporaryDirectory();
        var service = new ProfileService(Path.Combine(temp.Path, "state"));
        service.Create("Mon profil");

        Assert.ThrowsExactly<InvalidOperationException>(() => service.Create("mon PROFIL"));
        Assert.ThrowsExactly<InvalidDataException>(() => service.Create("Nouveau", optimizationIds: ["arbitrary-registry-command"]));
        var badPath = Path.Combine(temp.Path, "bad.json");
        File.WriteAllText(badPath, "{\"Name\":\"Unsafe\",\"IsBuiltIn\":false,\"OptimizationIds\":[\"other\"]}");
        Assert.ThrowsExactly<InvalidDataException>(() => service.Import(badPath));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vayron-profile-test", Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true); }
    }
}
