namespace KaraokeToolkit.Core.Settings;

/// <summary>Resolves per-user data independently of the Windows Setup installation directory.</summary>
public static class UserDataPaths
{
    internal const string RetiredOptionsFileName = "options.xmls";

    private static string LocalData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static string SharedSettingsPath() => SettingsPath(LocalData, OperatingSystem.IsWindows());

    internal static MigrationPaths? MaintenanceFor(string profilePath) =>
        string.Equals(Path.GetFullPath(profilePath), SharedSettingsPath(),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            ? Maintenance(LocalData, OperatingSystem.IsWindows()) : null;

    internal static MigrationPaths Maintenance(string localData, bool windows) =>
        new(DataRoot(localData, windows), windows ? DataRoot(localData, windows: false) : null);

    internal static string SettingsPath(string localData, bool windows) =>
        Path.Combine(DataRoot(localData, windows), "settings.xml");

    internal static string RecoveryDirectory() => RecoveryDirectory(LocalData, OperatingSystem.IsWindows());

    internal static string RecoveryDirectory(string localData, bool windows) =>
        Path.Combine(DataRoot(localData, windows), "Recovery");

    private static string DataRoot(string localData, bool windows) =>
        Path.Combine(localData, windows ? "KaraokeToolkitData" : "KaraokeToolkit");
}

internal sealed record MigrationPaths(string Current, string? Former)
{
    public IEnumerable<string> RetiredOptionsFiles()
    {
        yield return Path.Combine(Current, UserDataPaths.RetiredOptionsFileName);
        if (Former != null) yield return Path.Combine(Former, UserDataPaths.RetiredOptionsFileName);
    }
}
