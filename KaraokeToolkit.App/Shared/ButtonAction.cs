using Avalonia.Media;

namespace KaraokeToolkit.App.Shared;

/// <summary>Shared visual content for native buttons. Commands and shortcuts stay on the button.</summary>
public sealed record ButtonAction(string Label, string Path, double IconSize = 14)
{
    // Only the view needs a renderer. View models can select actions before Avalonia starts.
    public Geometry Icon => Geometry.Parse(Path);

    // The native button automation peer uses this unless the view supplies a more specific name.
    public override string ToString() => Label;

    public static ButtonAction Back { get; } = new("Back", "M 8,0 L 9.4,1.4 3.8,7 H 16 V 9 H 3.8 L 9.4,14.6 8,16 0,8 Z");
    public static ButtonAction Cancel { get; } = new("Cancel", "M 1.4,0 L 6,4.6 10.6,0 12,1.4 7.4,6 12,10.6 10.6,12 6,7.4 1.4,12 0,10.6 4.6,6 0,1.4 Z", 12);
    public static ButtonAction Clear { get; } = Cancel with { Label = "Clear" };
    public static ButtonAction CancelDownload { get; } = Cancel with { Label = "Cancel download" };
    public static ButtonAction CancelScan { get; } = Cancel with { Label = "Cancel scan" };
    public static ButtonAction Close { get; } = new("Close",
        "M 0,0 H 18 V 16 H 0 Z M 2,4 V 14 H 16 V 4 Z M 6.7,5.3 L 9,7.6 11.3,5.3 12.7,6.7 10.4,9 12.7,11.3 11.3,12.7 9,10.4 6.7,12.7 5.3,11.3 7.6,9 5.3,6.7 Z", 16);

    public static ButtonAction Start { get; } = new("Start", "M 0,0 L 11,6 0,12 Z", 12);
    public static ButtonAction Resume { get; } = Start with { Label = "Resume" };
    public static ButtonAction Pause { get; } = new("Pause", "M 1,0 H 4.5 V 12 H 1 Z M 7.5,0 H 11 V 12 H 7.5 Z", 12);
    public static ButtonAction Stop { get; } = new("Stop", "M 0,0 H 10 V 10 H 0 Z", 10);
    public const string StopHint = "End this run. Completed changes are kept and unpublished work is discarded.";
    public static ButtonAction StopOperation { get; } = Stop with { Label = "Stop operation" };
    public static ButtonAction Recover { get; } = new("Recover…", DialogArtwork.Recovery);
    public static ButtonAction Report { get; } = new("View Last Run Report…", DialogArtwork.Report, 16);

    public static ButtonAction Refresh { get; } = new("Refresh",
        "M 0.57,7 A 7.5,7.5 0 0 1 13.3,2.7 L 16,0 V 6.4 H 9.6 L 11.89,4.11 A 5.5,5.5 0 0 0 2.59,7 Z " +
        "M 15.43,9 A 7.5,7.5 0 0 1 2.7,13.3 L 0,16 V 9.6 H 6.4 L 4.11,11.89 A 5.5,5.5 0 0 0 13.41,9 Z", 16);
    public static ButtonAction ExpandAll { get; } = new("Expand all", "M 0,0 L 6,5 12,0 V 2.6 L 6,7.6 0,2.6 Z M 0,6 L 6,11 12,6 V 8.6 L 6,13.6 0,8.6 Z");
    public static ButtonAction CollapseAll { get; } = new("Collapse all", "M 0,7.6 L 6,2.6 12,7.6 V 5 L 6,0 0,5 Z M 0,13.6 L 6,8.6 12,13.6 V 11 L 6,6 0,11 Z");

    private const string CheckMark = "M 0,6 L 1.6,4.4 5.5,8.3 14.4,0 16,1.6 5.5,11.5 Z";
    public static ButtonAction OK { get; } = new("OK", CheckMark);
    public static ButtonAction ApplyChanges { get; } = new("Apply Changes", CheckMark);
    public static ButtonAction ApplyChoices { get; } = new("Apply choices", CheckMark);
    public static ButtonAction ApplyStep { get; } = new("Apply to step", CheckMark);
    public static ButtonAction MoveItems { get; } = new("Move items", CheckMark);
    public static ButtonAction CopyItems { get; } = new("Copy items", CheckMark);
    public static ButtonAction Repack { get; } = new("Repack ZIPs", CheckMark);
    public static ButtonAction Flatten { get; } = new("Flatten Folders", CheckMark);
    public static ButtonAction Rename { get; } = new("Rename Files", CheckMark);
    public static ButtonAction Cleanup { get; } = new("Clean Up Files", CheckMark);

    private const string ResetIcon = "M 6,0 V 3 H 10 A 6,6 0 0 1 10,15 H 4 V 13 H 10 A 4,4 0 0 0 10,5 H 6 V 8 L 0,4 Z";
    public static ButtonAction ResetDefaults { get; } = new("Reset defaults", ResetIcon);
    public static ButtonAction ResetSettings { get; } = new("Reset to Defaults…", ResetIcon);
    public static ButtonAction ResetNames { get; } = new("Reset output names", ResetIcon);
    public static ButtonAction UseInputFolders { get; } = new("Use input folders", ResetIcon);

    public static ButtonAction Browse { get; } = new("Browse…", "M 0,1 H 6 L 8,3 H 16 V 15 H 0 Z M 2,3 V 5 H 7 L 5,3 Z M 2,7 V 13 H 14 V 7 Z", 16);
    public static ButtonAction AddFolders { get; } = new("Add Folders…", "M 0,1 H 6 L 8,3 H 16 V 15 H 0 Z M 2,3 V 13 H 14 V 5 H 7 L 5,3 Z M 7,6 H 9 V 8 H 11 V 10 H 9 V 12 H 7 V 10 H 5 V 8 H 7 Z", 16);
    public static ButtonAction AddFiles { get; } = new("Add Files…", "M 1,0 H 10 L 15,5 V 16 H 1 Z M 3,2 V 14 H 13 V 6 H 9 V 2 Z M 7,6 H 9 V 8 H 11 V 10 H 9 V 12 H 7 V 10 H 5 V 8 H 7 Z", 16);
    public static ButtonAction Destination { get; } = Browse with { Label = "Choose destination…" };
    public static ButtonAction OpenOutput { get; } = Browse with { Label = "Open Output Folder" };
    public static ButtonAction Retry { get; } = new("Retry Failed", "M 15,0 V 6 H 9 V 4 H 12 A 5.5,5.5 0 1 0 13.4,9 H 15.4 A 7.5,7.5 0 1 1 13,2.4 V 0 Z");

    private const string SaveIcon = "M 0,0 H 12 L 16,4 V 16 H 0 Z M 3,2 V 6 H 11 V 2 Z M 4,10 V 14 H 12 V 10 Z";
    public static ButtonAction SaveReport { get; } = new("Save Report…", SaveIcon);
    public static ButtonAction Apply { get; } = new("Apply", SaveIcon);
    public static ButtonAction SaveRecipe { get; } = new("Save recipe", SaveIcon);

    private const string CopyIcon = "M 0,0 H 11 V 2 H 2 V 12 H 0 Z M 4,4 H 16 V 16 H 4 Z M 6,6 V 14 H 14 V 6 Z";
    public static ButtonAction CopyPath { get; } = new("Copy Path", CopyIcon);
    public static ButtonAction CopyCommand { get; } = new("Copy Command", CopyIcon);
    public static ButtonAction CopySetup { get; } = new("Copy Setup Commands", CopyIcon);
    public static ButtonAction CopyConfiguration { get; } = new("Copy Client Configuration", CopyIcon);

    public static ButtonAction AddStep { get; } = new("Add Step", "M 5,0 H 7 V 5 H 12 V 7 H 7 V 12 H 5 V 7 H 0 V 5 H 5 Z", 12);
    public static ButtonAction StepSettings { get; } = new("Step Settings…", DialogArtwork.Settings);
    public static ButtonAction MoveUp { get; } = new("Move Up", "M 0,8 L 8,0 16,8 14.6,9.4 9,3.8 V 16 H 7 V 3.8 L 1.4,9.4 Z");
    public static ButtonAction MoveDown { get; } = new("Move Down", "M 0,8 L 8,16 16,8 14.6,6.6 9,12.2 V 0 H 7 V 12.2 L 1.4,6.6 Z");
    public static ButtonAction RemoveStep { get; } = new("Remove", "M 0,0 H 12 V 2 H 0 Z", 12);
    public static ButtonAction Update { get; } = new("Update", DialogArtwork.Update, 16);
    public static ButtonAction RestartToUpdate { get; } = new("Restart to update",
        "M 16,0 V 7 H 9 L 11.9,4.1 A 5.5,5.5 0 1 0 13.5,9 H 15.5 A 7.5,7.5 0 1 1 13.3,2.7 Z", 16);
    public static ButtonAction RipTracks { get; } = new("Rip tracks", DialogArtwork.DiscRip, 16);
}
