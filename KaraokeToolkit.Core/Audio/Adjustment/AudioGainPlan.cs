using KaraokeToolkit.Core.Conversion;

namespace KaraokeToolkit.Core.Audio.Adjustment;

public sealed class AudioGainPlan
{
    internal AudioGainPlan(string folder, OverwritePolicy policy, AudioGainOptions options, AudioKeyOptions? key,
        AudioGainItem[] items, AudioGainRow[] rows)
        => (Folder, Policy, Options, Key, Items, Rows) = (folder, policy, options, key, items, Array.AsReadOnly(rows));
    internal string Folder { get; }
    internal OverwritePolicy Policy { get; }
    internal AudioGainOptions Options { get; }
    internal AudioKeyOptions? Key { get; }
    internal AudioGainItem[] Items { get; }
    public IReadOnlyList<AudioGainRow> Rows { get; }

    public AudioGainPlan SelectSources(IReadOnlySet<string> sources)
    {
        var selectedItems = new List<AudioGainItem>();
        var selectedRows = new List<AudioGainRow>();
        for (int i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            if (AudioGainService.CanApply(row) && !sources.Contains(row.Source)) continue;
            selectedItems.Add(Items[i]);
            selectedRows.Add(row);
        }
        return new(Folder, Policy, Options, Key, selectedItems.ToArray(), selectedRows.ToArray());
    }
}

public enum AudioGainStatus { Ready, Limited, Skipped, Blocked }

public sealed record AudioGainRow(string Source, string? Output, string? GraphicsOutput, double? CurrentLufs,
    double? CurrentPeakDbtp, double? EstimatedLufs, double? EstimatedPeakDbtp, double? GainDb,
    AudioGainStatus Status, string Message)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? Semitones { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TimeSpan? SourceDuration { get; init; }
}
