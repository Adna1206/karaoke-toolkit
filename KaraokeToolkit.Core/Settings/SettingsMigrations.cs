using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

namespace KaraokeToolkit.Core.Settings;

internal static class SettingsMigrations
{
    private const string History = "AppliedSettingsMigrations";
    private static readonly Lazy<Migration[]> Bundled = new(ReadManifest);

    private sealed record Manifest(Migration[] Migrations);
    private sealed record Migration(string Id, Dictionary<string, JsonElement>? Set = null, string? DeleteAppDataFile = null, bool ImportWindowsData = false);

    internal static bool ApplyValues(XElement root, bool existingProfile)
    {
        var pending = Pending(root).Where(migration => migration.Set != null)
            .Select(migration => (migration.Id, Updates: migration.Set!.Select(pair =>
                (Id: pair.Key, Value: SharedSettingCatalog.All.TryGetValue(pair.Key, out var setting) ? setting.Parse(pair.Value) :
                    throw new InvalidDataException($"Unknown setting in migration {migration.Id}: {pair.Key}"))).ToArray()))
            .ToArray();

        foreach (var migration in pending)
        {
            if (existingProfile)
                foreach (var (id, value) in migration.Updates) SettingsXml.Write(root, id, value);
            Record(root, migration.Id);
        }
        return pending.Length > 0;
    }

    internal static void ApplyMaintenance(XElement root, MigrationPaths? paths, Action publish)
    {
        var pending = Pending(root).Where(migration => migration.Set == null).ToArray();
        foreach (var migration in pending)
        {
            if (migration.ImportWindowsData && paths?.Former is { } former)
            {
                // Respect completed imports so deleted recipes and resolved jobs stay gone.
                if (!File.Exists(Path.Combine(paths.Current, ".desktop-migrated")))
                    CopyDirectory(Path.Combine(former, "Recipes"), Path.Combine(paths.Current, "Recipes"));
                if (!File.Exists(Path.Combine(paths.Current, "Recovery", ".migrated")))
                    CopyDirectory(Path.Combine(former, "Recovery"), Path.Combine(paths.Current, "Recovery"));
            }
            if (migration.DeleteAppDataFile == UserDataPaths.RetiredOptionsFileName && paths != null)
            {
                foreach (string path in paths.RetiredOptionsFiles())
                {
                    try { File.Delete(path); }
                    catch (DirectoryNotFoundException) { /* A missing former data directory is already clean. */ }
                }
            }
            Record(root, migration.Id);
            // A later cleanup failure must not replay an already completed import.
            publish();
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        if (Recovery.RunSession.CheckPlainPath(source) == null) return;
        Recovery.RunSession.CheckPlainPath(destination);
        foreach (string file in Directory.EnumerateFiles(source, "*.json"))
        {
            Recovery.RunSession.CheckPlainEntry(file);
            CopyIfMissing(file, Path.Combine(destination, Path.GetFileName(file)));
        }
    }

    private static void CopyIfMissing(string source, string destination)
    {
        if (!File.Exists(source) || File.Exists(destination)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(temporary, FileMode.CreateNew))
            {
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }
            try { File.Move(temporary, destination); }
            catch (IOException) when (File.Exists(destination)) { /* Another process migrated or saved it. */ }
        }
        finally { File.Delete(temporary); }
    }

    private static IEnumerable<Migration> Pending(XElement root)
    {
        var applied = (root.Element(History)?.Elements("Id").Select(element => element.Value) ?? [])
            .ToHashSet(StringComparer.Ordinal);
        return Bundled.Value.Where(migration => !applied.Contains(migration.Id));
    }

    private static void Record(XElement root, string id) =>
        SettingsXml.Section(root, History).Add(new XElement("Id", id));

    private static Migration[] ReadManifest()
    {
        using var stream = typeof(SettingsMigrations).Assembly.GetManifestResourceStream("KaraokeToolkit.settings-migrations.json")
            ?? throw new InvalidDataException("The settings migration manifest is missing.");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            RespectRequiredConstructorParameters = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var migrations = JsonSerializer.Deserialize<Manifest>(stream, options)?.Migrations
            ?? throw new InvalidDataException("The settings migration manifest is empty.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var migration in migrations)
        {
            if (migration == null || string.IsNullOrWhiteSpace(migration.Id) || !ids.Add(migration.Id))
                throw new InvalidDataException("Each settings migration needs a unique ID.");
            if (migration is not (
                { Set.Count: > 0, DeleteAppDataFile: null, ImportWindowsData: false } or
                { Set: null, DeleteAppDataFile: UserDataPaths.RetiredOptionsFileName, ImportWindowsData: false } or
                { Set: null, DeleteAppDataFile: null, ImportWindowsData: true }))
                throw new InvalidDataException($"Invalid command in settings migration {migration.Id}.");
        }
        return migrations;
    }
}
