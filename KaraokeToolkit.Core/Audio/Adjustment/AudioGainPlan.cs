using System.Text.Json.Serialization;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;

namespace KaraokeToolkit.Core.Audio.Adjustment;

public sealed class AudioGainPlan
{
    internal AudioGainPlan(string folder, OverwritePolicy policy, AudioGainOptions options, AudioKeyOptions? key,
        AudioGainItem[] items, AudioGainRow[] rows, AudioTempoOptions? tempo = null, bool videoTempo = false)
        => (Folder, Policy, Options, Key, Items, Rows, Tempo, IsVideoTempo) =
            (folder, policy, options, key, items, Array.AsReadOnly(rows), tempo, videoTempo);
    internal bool UseInputFolders { get; init; }
    internal bool DeleteOriginals { get; init; }
    internal string Folder { get; }
    internal OverwritePolicy Policy { get; }
    internal AudioGainOptions Options { get; }
    internal AudioKeyOptions? Key { get; }
    internal AudioTempoOptions? Tempo { get; }
    internal bool IsVideoTempo { get; }
    internal OperationId Operation => IsVideoTempo ? OperationId.ChangeVideoTempo : Tempo != null ? OperationId.ChangeAudioTempo :
        Key != null ? OperationId.ChangeAudioKey : OperationId.NormalizeAudioGain;
    internal AudioGainItem[] Items { get; }
    public IReadOnlyList<AudioGainRow> Rows { get; }
    /// <summary>The approved common destination, or null for copies beside their sources.</summary>
    [JsonIgnore]
    public string? OutputFolder => UseInputFolders ? null : Folder;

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
        return new(Folder, Policy, Options, Key, selectedItems.ToArray(), selectedRows.ToArray(), Tempo, IsVideoTempo)
        {
            UseInputFolders = UseInputFolders, DeleteOriginals = DeleteOriginals
        };
    }
}

public enum AudioGainStatus { Ready, Limited, Skipped, Blocked }

public sealed record AudioGainRow(string Source, string? Output, string? GraphicsOutput, double? CurrentLufs,
    double? CurrentPeakDbtp, double? EstimatedLufs, double? EstimatedPeakDbtp, double? GainDb,
    AudioGainStatus Status, string Message)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Semitones { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TimeSpan? SourceDuration { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AudioTempoTiming? Timing { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VideoTempoTiming? VideoTiming { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExportVideo { get; init; }
    [JsonIgnore] public decimal? TempoPercent => Timing?.TempoPercent ?? VideoTiming?.TempoPercent;
    [JsonIgnore] public decimal? WorstEarlyMilliseconds => Timing?.WorstEarlyMilliseconds;
    [JsonIgnore] public decimal? WorstLateMilliseconds => Timing?.WorstLateMilliseconds;
    [JsonIgnore] public decimal? WorstEarlyAtMilliseconds => Timing?.WorstEarlyAtMilliseconds;
    [JsonIgnore] public decimal? WorstLateAtMilliseconds => Timing?.WorstLateAtMilliseconds;
    [JsonIgnore] public decimal? MinimumWorstShiftMilliseconds => Timing?.MinimumWorstShiftMilliseconds;
    [JsonIgnore] public decimal? MaximumSupportedTempoPercent => Timing?.MaximumSupportedTempoPercent;
    [JsonIgnore] public bool UsedCatchUp => !ExportVideo && Timing?.UsedCatchUp == true;
    [JsonIgnore] public string? AudioFormat => Timing?.AudioFormat;
    [JsonIgnore] public TimeSpan? OutputDuration => Timing?.OutputDuration ?? VideoTiming?.OutputDuration;
    [JsonIgnore] public TimeSpan? WorstTimingPosition => Timing?.WorstTimingPosition;
}

public sealed record VideoTempoTiming(decimal TempoPercent, TimeSpan OutputDuration);

public sealed record AudioTempoTiming(decimal TempoPercent, string AudioFormat, TimeSpan OutputDuration,
    int InputPacketCount, int OutputPacketCount, int CommandCount, decimal? WorstEarlyMilliseconds,
    decimal? WorstLateMilliseconds, decimal? WorstEarlyAtMilliseconds, decimal? WorstLateAtMilliseconds,
    decimal? MinimumWorstShiftMilliseconds, decimal MaximumSupportedTempoPercent, bool UsedCatchUp)
{
    [JsonIgnore]
    public TimeSpan? WorstTimingPosition =>
        (WorstEarlyMilliseconds > WorstLateMilliseconds ? WorstEarlyAtMilliseconds : WorstLateAtMilliseconds) is decimal time
            ? TimeSpan.FromMilliseconds((double)time) : null;
}
