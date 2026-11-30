namespace KaraokeToolkit.Core.Tagging;

/// <summary>A proposed tag update with the source hash used to recheck it before publication.</summary>
public sealed record TaggingPlanItem(string Path, KaraokeTags? Tags, KaraokeTags? Existing, string? Error, string? SourceHash)
{
    public bool CanApply => Tags != null && Error == null && SourceHash != null;
}
