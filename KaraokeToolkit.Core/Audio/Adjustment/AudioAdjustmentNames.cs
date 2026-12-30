using System.Globalization;
using KaraokeToolkit.Core.Archives;

namespace KaraokeToolkit.Core.Audio.Adjustment;

internal static class AudioAdjustmentNames
{
    internal static string Suffix(AudioKeyOptions? key, AudioTempoOptions? tempo, bool labelKey = true) =>
        key is { Semitones: not 0 }
            ? (labelKey ? " (Key " : " (") + key.Semitones.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " st)"
            : tempo is { TempoPercent: not 100 }
                ? " (Tempo " + tempo.TempoPercent.ToString("0.#", CultureInfo.InvariantCulture) + "%)"
                : "";

    internal static string GainSuffix(double gain) =>
        " (Gain " + gain.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture) + " dB)";

    internal static string FileName(string path, string suffix, string? audio = null) =>
        suffix.Length == 0 ? Path.GetFileName(path) :
            Path.GetFileNameWithoutExtension(audio ?? path) + suffix + Path.GetExtension(path);

    internal static ZipMemberReplacement Rename(ZipMemberReplacement member, string suffix, string? audio = null) =>
        suffix.Length == 0 ? member : member with
        {
            OutputName = member.Name[..(member.Name.LastIndexOf('/') + 1)] + FileName(member.Name, suffix, audio)
        };
}
