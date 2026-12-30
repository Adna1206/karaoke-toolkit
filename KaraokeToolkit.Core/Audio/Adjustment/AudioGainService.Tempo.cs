using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Video;

namespace KaraokeToolkit.Core.Audio.Adjustment;

public sealed partial class AudioGainService
{
    private static async Task StageTempoAsync(string workspace, string staged, string? graphics,
        AudioGainItem item, AudioGainRow row, AudioTempoOptions options, string suffix, CancellationToken token, Action<int> progress)
    {
        (ZipMemberReplacement Audio, ZipMemberReplacement Graphics)? pair = IsZip(staged)
            ? await AudioGainArchive.ExtractPairAsync(staged, workspace, token) : null;
        string audio = pair?.Audio.Path ?? staged;
        string cdg = pair?.Graphics.Path ?? graphics ?? throw new InvalidDataException("The approved CDG is missing.");
        byte[] source = await File.ReadAllBytesAsync(cdg, token);
        var schedule = Schedule(CdgTempoScheduler.Read(source, token), options, token);
        var (stream, _) = await AudioGainMedia.GetEncodingAsync(audio, token, verifyContainer: true);
        string format = $"{Path.GetExtension(audio)[1..].ToUpperInvariant()} ({stream.CodecName})";
        var measured = item.Measurement!;
        var timing = Timing(schedule, options, measured, format);
        if (row.ExportVideo)
        {
            if (schedule.CanApply || row.Timing != timing || options.VideoFallback == null)
                throw new InvalidDataException("The CDG limits differ from the approved video export.");
            string output = Path.Combine(workspace, Path.GetFileName(row.Output!));
            await VideoEncoderService.EncodeAsync(cdg, audio, output, options.VideoFallback, token, progress, timing, measured);
            return;
        }
        if (!schedule.CanApply || row.Timing != timing || SlotHash(schedule) != item.SlotHash)
            throw new InvalidDataException("The graphics schedule or audio format differs from the approved tempo preview.");

        byte[] retimed = schedule.Render(source, token);
        await File.WriteAllBytesAsync(cdg, retimed, token);
        if (!await GraphicsMatchesAsync(cdg, retimed, token))
            throw new InvalidDataException("The staged graphics differ from the approved CDG schedule.");
        string encoded = Path.Combine(workspace, Guid.NewGuid().ToString("N") + Path.GetExtension(audio));
        await AudioGainMedia.EncodeAsync(audio, encoded, 0, token, sourceSamples: measured.Samples, tempoPercent: options.TempoPercent, progress: progress);
        var actual = await AudioGainMedia.MeasureLengthAsync(encoded, stream.SampleRateHz, token);
        if (measured.HasSignal == true && actual.HasSignal != true)
            throw new InvalidDataException("The tempo change produced silent audio from a track with a signal.");
        VerifyTempoDuration(timing, measured, actual, stream, Path.GetExtension(encoded));

        if (pair == null) File.Move(encoded, staged, overwrite: true);
        else
        {
            string rebuilt = Path.Combine(workspace, Guid.NewGuid().ToString("N") + ".zip");
            await ArchiveZipConverter.ConvertAsync(staged, rebuilt, new(), token, repackZip: true, verification: Verification,
                replacements: [
                    AudioAdjustmentNames.Rename(pair.Value.Audio with { Path = encoded }, suffix),
                    AudioAdjustmentNames.Rename(pair.Value.Graphics, suffix, pair.Value.Audio.Name)
                ]);
            File.Move(rebuilt, staged, overwrite: true);
        }
    }

    private static async Task<bool> GraphicsMatchesAsync(string path, byte[] expected, CancellationToken token)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        if (file.Length != expected.Length) return false;
        byte[] buffer = new byte[65536];
        for (int offset = 0; offset < expected.Length;)
        {
            int length = Math.Min(buffer.Length, expected.Length - offset);
            await file.ReadExactlyAsync(buffer.AsMemory(0, length), token);
            if (!buffer.AsSpan(0, length).SequenceEqual(expected.AsSpan(offset, length))) return false;
            offset += length;
        }
        return true;
    }

    private static void VerifyTempoDuration(AudioTempoTiming timing, AudioGainMeasurement source, AudioGainMeasurement actual,
        MediaStreamInfo stream, string extension)
    {
        // Encoder padding and atempo windows can change decoded length slightly. CDG is quantized to
        // one 300 Hz packet. Scale the existing audio/graphics end offset, including intentional tails.
        // PCM, FLAC, ALAC and gapless MP3 have exact sample counts. Packetized lossy formats can
        // retain a final frame, and raw AAC also lacks metadata to remove encoder priming.
        int allowedSamples = stream.CodecName switch
        {
            "aac" => extension.Equals(".aac", StringComparison.OrdinalIgnoreCase) ? 2048 : 1024,
            "wmav1" or "wmav2" => stream.SampleRateHz <= 16000 ? 512 : stream.SampleRateHz <= 22050 ? 1024 : 2048,
            "vorbis" => 1024,
            _ => 0
        };
        long expectedSamples = AudioGainMedia.TempoSampleCount(source.Samples, timing.TempoPercent);
        if (Math.Abs(actual.Samples - expectedSamples) > allowedSamples)
            throw new InvalidDataException("The decoded audio length differs from the scaled sample count beyond the codec padding allowance.");
        decimal audioAllowanceUs = (allowedSamples + 1) * 1_000_000m / stream.SampleRateHz + 2;
        const decimal packetUs = 1_000_000m / 300;
        decimal factor = 100m / timing.TempoPercent;
        decimal expectedOffsetUs = (source.DurationUs - timing.InputPacketCount * packetUs) * factor;
        decimal actualOffsetUs = actual.DurationUs - timing.OutputPacketCount * packetUs;
        if (Math.Abs(actualOffsetUs - expectedOffsetUs) > audioAllowanceUs + packetUs)
            throw new InvalidDataException("The staged audio and graphics do not retain the scaled source timing offset.");
    }
}
