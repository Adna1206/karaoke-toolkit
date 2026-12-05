using System.Text.Json.Serialization;

namespace KaraokeToolkit.Core.FileOperations.FilenameRenaming;

[JsonConverter(typeof(JsonStringEnumConverter<TrackIdSeparatorMode>))]
public enum TrackIdSeparatorMode
{
    Add,
    Remove
}
