using System.Text.Json;
using Ets2ControlKeeper.Core.Backups;
using Ets2ControlKeeper.Core.Game;
using Ets2ControlKeeper.Core.Models;
using Ets2ControlKeeper.Core.Services;

namespace Ets2ControlKeeper.Core.Tests;

public class BackupStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 21, 0, 0, TimeSpan.Zero);

    [Fact]
    public void List_TamperedManifestOutsideProfileRoot_IsIgnored()
    {
        using var fake = new FakeEts2Home();
        string dir = fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        using var appData = new TempFolder();
        var store = new BackupStore(appData.Combine("Backups"));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        BackupManifest manifest = store.CreateBackup(
            "Teste",
            null,
            "Preset",
            "Teste",
            profile,
            [new BackupTarget(BackupScope.Profile, "controls.sii", Path.Combine(dir, "controls.sii"))],
            T0);
        Assert.Single(store.List());

        string manifestPath = Path.Combine(store.RootDirectory, manifest.Id, "manifest.json");
        string json = File.ReadAllText(manifestPath);
        string tampered = json.Replace(
            JsonSerializer.Serialize(manifest.TargetProfileDirectory).Trim('"'),
            JsonSerializer.Serialize(Path.Combine(fake.Home, "fora")).Trim('"'));
        File.WriteAllText(manifestPath, tampered);

        Assert.Empty(store.List());
        Assert.Single(store.LastErrors);
        Assert.Contains("pasta de perfil válida", store.LastErrors[0]);
    }

    [Fact]
    public void RestoreBackup_TamperedManifest_ThrowsInvalidData()
    {
        using var fake = new FakeEts2Home();
        string dir = fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        using var appData = new TempFolder();
        var store = new BackupStore(appData.Combine("Backups"));
        var service = new ApplyService(store, new FixedGameProcessProbe(false));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();
        BackupManifest manifest = store.CreateBackup(
            "Teste",
            null,
            "Preset",
            "Teste",
            profile,
            [new BackupTarget(BackupScope.Profile, "controls.sii", Path.Combine(dir, "controls.sii"))],
            T0);

        manifest.Files[0].FileName = "..\\save\\game.sii";

        Assert.Throws<InvalidDataException>(() => service.RestoreBackup(manifest, T0.AddMinutes(1)));
    }

    [Fact]
    public void CreateBackup_RejectsFileOutsideAllowedDestination()
    {
        using var fake = new FakeEts2Home();
        string dir = fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        using var appData = new TempFolder();
        var store = new BackupStore(appData.Combine("Backups"));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        Assert.Throws<InvalidOperationException>(() => store.CreateBackup(
            "Teste",
            null,
            "Preset",
            "Teste",
            profile,
            [new BackupTarget(BackupScope.Profile, "controls.sii", Path.Combine(fake.Home, "fora.sii"))],
            T0));
    }

    [Fact]
    public void CreateBackup_RejectsDisallowedFileNames()
    {
        using var fake = new FakeEts2Home();
        string dir = fake.AddSteamProfile(FakeEts2Home.DragoulHex, withControls: true);
        using var appData = new TempFolder();
        var store = new BackupStore(appData.Combine("Backups"));
        Ets2Profile profile = Ets2ProfileScanner.Scan(fake.Home).Profiles.Single();

        Assert.Throws<InvalidDataException>(() => store.CreateBackup(
            "Teste",
            null,
            "Preset",
            "Teste",
            profile,
            [new BackupTarget(BackupScope.Profile, "profile.sii", Path.Combine(dir, "profile.sii"))],
            T0));
    }
}
