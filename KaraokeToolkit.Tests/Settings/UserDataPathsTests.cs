using KaraokeToolkit.Core.Settings;

namespace KaraokeToolkit.Tests.Settings;

public class UserDataPathsTests
{
    [Fact]
    public void FailedImportRetriesAndRecordsItsIdOnlyAfterSuccess()
    {
        var paths = UserDataPaths.Maintenance(TestMediaFixture.NewFolder(), windows: true);
        string former = Directory.CreateDirectory(Path.Combine(paths.Former!, "Recipes")).FullName;
        File.WriteAllText(Path.Combine(former, "copy.json"), "recipe");
        Directory.CreateDirectory(paths.Current);
        string blocked = Path.Combine(paths.Current, "Recipes");
        File.WriteAllText(blocked, "keep");
        string settings = Path.Combine(paths.Current, "settings.xml");
        var store = new SettingsStore(settings, applyReleaseMigrations: true) { Maintenance = paths };
        store.UpdateDocument();
        Assert.DoesNotContain("2026-12-import-windows-recipes-recovery", File.ReadAllText(settings));
        Assert.Equal("keep", File.ReadAllText(blocked));
        File.Delete(blocked);
        store.UpdateDocument();
        Assert.Contains("2026-12-import-windows-recipes-recovery", File.ReadAllText(settings));
        Assert.Equal("recipe", File.ReadAllText(Path.Combine(blocked, "copy.json")));
    }

    [Fact]
    public void MaintenanceHonoursPriorImportsAndNeverOverwritesCurrentFiles()
    {
        var paths = UserDataPaths.Maintenance(TestMediaFixture.NewFolder(), windows: true);
        foreach (string section in new[] { "Recipes", "Recovery" })
        {
            Directory.CreateDirectory(Path.Combine(paths.Current, section));
            Directory.CreateDirectory(Path.Combine(paths.Former!, section));
            File.WriteAllText(Path.Combine(paths.Former!, section, "old.json"), "old");
        }
        File.WriteAllText(Path.Combine(paths.Current, ".desktop-migrated"), "");
        string existing = Path.Combine(paths.Current, "Recovery", "old.json");
        File.WriteAllText(existing, "current");
        var store = new SettingsStore(Path.Combine(paths.Current, "settings.xml"), applyReleaseMigrations: true)
            { Maintenance = paths };
        store.UpdateDocument();
        Assert.False(File.Exists(Path.Combine(paths.Current, "Recipes", "old.json")));
        Assert.Equal("current", File.ReadAllText(existing));
        Assert.False(File.Exists(Path.Combine(paths.Current, "Recovery", ".migrated")));
    }

    [Fact]
    public void WindowsCopiesRecipesAndRecoveryWithoutReplacingSettings()
    {
        string localData = TestMediaFixture.NewFolder();
        string legacy = Path.Combine(localData, "KaraokeToolkit");
        string data = Path.Combine(localData, "KaraokeToolkitData");
        Directory.CreateDirectory(Path.Combine(legacy, "Recipes"));
        Directory.CreateDirectory(Path.Combine(legacy, "Recovery"));
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(legacy, "options.xmls"), "legacy options");
        File.WriteAllText(Path.Combine(data, "settings.xml"), "<KaraokeToolkit schemaVersion='1'/>");
        File.WriteAllText(Path.Combine(legacy, "Recipes", "recipe.json"), "recipe");
        File.WriteAllText(Path.Combine(legacy, "Recovery", "job.json"), "index");

        string settings = UserDataPaths.SettingsPath(localData, windows: true);
        string recovery = UserDataPaths.RecoveryDirectory(localData, windows: true);

        Assert.Equal(Path.Combine(data, "settings.xml"), settings);
        Assert.False(Directory.Exists(recovery));
        Assert.False(Directory.Exists(Path.Combine(data, "Recipes")));
        Assert.Equal("legacy options", File.ReadAllText(Path.Combine(legacy, "options.xmls")));
        var store = new SettingsStore(settings, applyReleaseMigrations: true)
        {
            Maintenance = UserDataPaths.Maintenance(localData, windows: true)
        };
        store.UpdateDocument();
        Assert.Contains("2026-12-import-windows-recipes-recovery", File.ReadAllText(settings));
        Assert.Equal("recipe", File.ReadAllText(Path.Combine(data, "Recipes", "recipe.json")));
        string migratedIndex = Path.Combine(recovery, "job.json");
        Assert.Equal("index", File.ReadAllText(migratedIndex));
        File.Delete(migratedIndex);
        store.UpdateDocument();
        Assert.False(File.Exists(migratedIndex));
    }

    [Theory]
    [InlineData(true, "KaraokeToolkitData")]
    [InlineData(false, "KaraokeToolkit")]
    public void ResolvingTheNewProfileDoesNotImportLegacyOptions(bool windows, string folder)
    {
        string localData = TestMediaFixture.NewFolder();
        string legacy = Path.Combine(localData, "KaraokeToolkit");
        Directory.CreateDirectory(legacy);
        File.WriteAllText(Path.Combine(legacy, "options.xmls"), "existing preferences");

        string path = UserDataPaths.SettingsPath(localData, windows);

        Assert.Equal(Path.Combine(localData, folder, "settings.xml"), path);
        Assert.False(File.Exists(path));
        Assert.Equal("existing preferences", File.ReadAllText(Path.Combine(legacy, "options.xmls")));
    }
}
