using System.Buffers.Binary;
using System.IO.Compression;
using FFMpegCore;
using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Audio.Adjustment;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Video;
using KaraokeToolkit.Tests.Benchmarks;

namespace KaraokeToolkit.Tests.Audio;

public class AudioTempoTests
{
    [Fact]
    public async Task ScanReportsOneMeasurementPerPairBeforeTimingIsPlanned()
    {
        string audio = WritePair(TestMediaFixture.NewFolder(), "ABC-001");
        var updates = new List<AudioScanUpdate>();
        await new AudioGainService().ScanTempoAsync([audio, Path.ChangeExtension(audio, ".cdg")], false,
            preview: new SynchronousProgress<AudioScanUpdate>(updates.Add));
        Assert.Equal(2, updates.Count);
        Assert.Equal(new AudioScanUpdate(0, audio), updates[0]);
        Assert.True(updates[1].Completed);
        Assert.Equal(TimeSpan.FromSeconds(2), updates[1].Duration);
        Assert.StartsWith("WAV", updates[1].Format);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InterruptedReviewAsksAgainAndProtectsChangedOutputs(bool cancel)
    {
        string folder = TestMediaFixture.NewFolder();
        string audio = WritePair(folder, "ABC-001");
        string next = WritePair(folder, "ABC-002");
        string destination = TestMediaFixture.NewFolder();
        string existing = Path.Combine(destination, "ABC-001 (Tempo 125%).wav");
        string other = Path.Combine(destination, "ABC-002 (Tempo 125%).wav");
        File.WriteAllText(other, "another");
        File.WriteAllText(existing, "existing");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new AudioGainService(store);
        var scan = await service.ScanTempoAsync([audio, next], false);
        var plan = await service.PlanTempoAsync(scan, new() { TempoPercent = 125 }, destination, OverwritePolicy.Ask, deleteOriginals: true);
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(plan,
            resolveConflicts: (_, _) => throw new IOException("Review interrupted.")));
        var result = await service.ResumeAsync(Assert.Single(store.Find()), resolveConflicts: (groups, _) =>
        {
            Assert.Equal(new[] { existing, other }, groups.SelectMany(group => group.ExistingFiles));
            if (!cancel) File.WriteAllText(existing, "changed");
            return Task.FromResult<IReadOnlyList<ConflictDecision>?>(cancel ? null : [ConflictDecision.Replace, ConflictDecision.Replace]);
        });
        Assert.Equal(cancel, result.Cancelled);
        Assert.Equal(cancel ? 0 : 1, result.Failed);
        Assert.Equal(cancel ? 0 : 1, result.Succeeded);
        Assert.Equal(cancel, File.Exists(next));
        Assert.Equal(!cancel, File.Exists(Path.ChangeExtension(other, ".cdg")));
        Assert.Equal(cancel ? "existing" : "changed", File.ReadAllText(existing));
        Assert.True(File.Exists(audio));
        Assert.False(File.Exists(Path.ChangeExtension(existing, ".cdg")));
        Assert.Empty(store.Find());
        Assert.Empty(Directory.GetDirectories(destination, ".karaoke-job-*"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplaceProtectsEverySelectedMemberOfAnAmbiguousTrack(bool selectFolder)
    {
        string folder = TestMediaFixture.NewFolder();
        string source = WritePair(folder, "ABC-001");
        string existing = WritePair(folder, "ABC-001 (Tempo 125%)");
        string graphics = Path.ChangeExtension(existing, ".cdg");
        string extra = Path.ChangeExtension(existing, ".mp3");
        File.WriteAllBytes(extra, [1]);
        byte[] original = File.ReadAllBytes(graphics);
        var service = new AudioGainService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var scan = await service.ScanTempoAsync(selectFolder ? [folder] : [source, extra, graphics], false);
        var plan = await service.PlanTempoAsync(scan, new() { TempoPercent = 125 }, null, OverwritePolicy.Replace);
        var row = Assert.Single(plan.Rows, row => row.Source == source);
        Assert.Equal(AudioGainStatus.Blocked, row.Status);
        Assert.Contains("selected original", row.Message);
        await service.ApplyAsync(plan);
        Assert.Equal(original, File.ReadAllBytes(graphics));
    }

    [Theory]
    [InlineData(75, false)]
    [InlineData(125, true)]
    public async Task RetimesAudioCuesAndCdgTogetherWhileKeepingPitchAndFormat(int percent, bool zipped)
    {
        const int rate = 44100;
        string folder = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string wav = Path.Combine(folder, "ABC-001.wav");
        AudioKeyTests.WriteCueTrack(wav);
        // The CDG intentionally ends half a second before the audio.
        byte[] originalCdg = new byte[2250 * 24];
        double[] cues = [0.5, 3.2, 6.0];
        for (int i = 0; i < cues.Length; i++)
        {
            var packet = originalCdg.AsSpan((int)(cues[i] * 300) * 24, 24);
            packet[0] = 9;
            packet[1] = 6;
            packet[10] = (byte)(i + 1);
        }
        string source = wav, cdg = Path.ChangeExtension(wav, ".cdg");
        string format = "WAV (pcm_s16le)";
        if (zipped)
        {
            string mp3 = Path.ChangeExtension(wav, ".mp3");
            await FFMpegArguments.FromFileInput(wav)
                .OutputToFile(mp3, false, args => args.WithCustomArgument("-c:a libmp3lame -b:a 192k"))
                .ProcessAsynchronously(true, FFmpegRuntime.Options(folder));
            source = Path.ChangeExtension(wav, ".zip");
            format = "MP3 (mp3)";
            using var archive = ZipFile.Open(source, ZipArchiveMode.Create);
            archive.CreateEntryFromFile(mp3, "tracks/ABC-001.mp3");
            using (var graphics = archive.CreateEntry("graphics/abc-001.cdg").Open()) graphics.Write(originalCdg);
            using var notes = archive.CreateEntry("extra/notes.txt").Open();
            notes.Write("ABC notes"u8);
        }
        else File.WriteAllBytes(cdg, originalCdg);
        byte[] original = File.ReadAllBytes(source);
        var service = new AudioGainService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var scan = await service.ScanTempoAsync(zipped ? [source] : [cdg, source], false);
        var plan = await service.PlanTempoAsync(scan, new() { TempoPercent = percent }, output, OverwritePolicy.Fail);
        var row = Assert.Single(plan.Rows);
        Assert.True(row.Status == AudioGainStatus.Ready, row.Message);
        Assert.Equal(format, row.AudioFormat);
        Assert.Equal(0, row.MinimumWorstShiftMilliseconds);
        string stem = FormattableString.Invariant($"ABC-001 (Tempo {percent}%)");
        Assert.Equal(Path.Combine(output, stem + Path.GetExtension(source)), row.Output);
        Assert.Empty(Directory.EnumerateFileSystemEntries(output));
        var file = Assert.Single((await service.ApplyAsync(plan)).Files);
        Assert.True(file.Status == ConversionStatus.Succeeded, file.Message);
        Assert.Equal(original, File.ReadAllBytes(source));
        string adjusted = file.Outputs[0], adjustedCdg;
        Assert.Equal(row.Output, adjusted);
        if (zipped)
        {
            Assert.Single(file.Outputs);
            using var archive = ZipFile.OpenRead(adjusted);
            Assert.Equal(new[] { "extra/notes.txt", $"graphics/{stem}.cdg", $"tracks/{stem}.mp3" },
                archive.Entries.Select(entry => entry.FullName).Order().ToArray());
            using var reader = new StreamReader(archive.GetEntry("extra/notes.txt")!.Open());
            Assert.Equal("ABC notes", reader.ReadToEnd());
            var pair = await AudioGainArchive.ExtractPairAsync(adjusted, TestMediaFixture.NewFolder(), default);
            adjusted = pair.Audio.Path;
            adjustedCdg = pair.Graphics.Path;
        }
        else
        {
            adjustedCdg = file.Outputs[1];
            Assert.Equal(Path.Combine(output, stem + ".cdg"), adjustedCdg);
            Assert.Equal(originalCdg, File.ReadAllBytes(cdg));
        }
        byte[] graphicsOutput = File.ReadAllBytes(adjustedCdg);
        Assert.Equal(originalCdg.Length * 100 / percent, graphicsOutput.Length);
        byte[] expected = new byte[graphicsOutput.Length];
        foreach (double cue in cues)
        {
            int packet = (int)(cue * 300);
            originalCdg.AsSpan(packet * 24, 24).CopyTo(expected.AsSpan(packet * 100 / percent * 24));
        }
        Assert.Equal(expected, graphicsOutput);

        string pcm = Path.Combine(TestMediaFixture.NewFolder(), "tempo.pcm");
        await AudioDecoderService.DecodeAsync(adjusted, pcm, default);
        byte[] audio = File.ReadAllBytes(pcm);
        double factor = percent / 100d;
        Assert.Equal((int)Math.Round(8 * rate / factor) * 4, audio.Length);
        short Sample(int frame) => BinaryPrimitives.ReadInt16LittleEndian(audio.AsSpan(frame * 4, 2));
        foreach (double cue in cues)
        {
            double time = cue / factor;
            int onset = Enumerable.Range((int)((time - 0.15) * rate), (int)(0.3 * rate))
                .First(frame => Math.Abs((int)Sample(frame)) > 2000);
            Assert.InRange((double)onset / rate, time - 0.045, time + 0.045);
        }
        int start = (int)((3.2 / factor + 0.12) * rate);
        int cycles = Enumerable.Range(start, rate / 4).Count(frame => Sample(frame - 1) <= 0 && Sample(frame) > 0);
        Assert.InRange(cycles * 4, 436, 444);
    }

    [Theory]
    [InlineData(".m4a", "aac")]
    [InlineData(".aac", "aac")]
    [InlineData(".m4a", "alac")]
    [InlineData(".flac", "flac")]
    [InlineData(".ogg", "libvorbis")]
    [InlineData(".wma", "wmav1")]
    [InlineData(".wma", "wmav2")]
    public async Task RetainsOtherSupportedCodecsAndContainerAtChangedTempo(string extension, string encoder)
    {
        string folder = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string wav = WritePair(TestMediaFixture.NewFolder(), "reference");
        string audio = Path.Combine(folder, "ABC-001" + extension);
        await FFMpegArguments.FromFileInput(wav)
            .OutputToFile(audio, false, args => args.WithCustomArgument("-c:a " + encoder))
            .ProcessAsynchronously(true, FFmpegRuntime.Options(folder));
        File.Copy(Path.ChangeExtension(wav, ".cdg"), Path.ChangeExtension(audio, ".cdg"));
        var service = new AudioGainService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var plan = await service.PlanTempoAsync(await service.ScanTempoAsync([audio], false),
            new() { TempoPercent = 133.3m }, output, OverwritePolicy.Fail);
        var row = Assert.Single(plan.Rows);
        Assert.True(row.Status == AudioGainStatus.Ready, row.Message);
        var result = Assert.Single((await service.ApplyAsync(plan)).Files);
        Assert.True(result.Status == ConversionStatus.Succeeded, result.Message);
        var sourceInfo = await MediaProbe.AnalyseAsync(audio, FFmpegRuntime.Options(folder));
        var outputInfo = await MediaProbe.AnalyseAsync(result.Outputs[0], FFmpegRuntime.Options(output));
        Assert.Equal(sourceInfo.PrimaryAudioStream!.CodecName, outputInfo.PrimaryAudioStream!.CodecName);
        Assert.Equal(sourceInfo.Format, outputInfo.Format);
    }

    [Fact]
    public async Task ShortInputCannotTurnIntoAnAllPaddingPair()
    {
        string folder = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string wav = WritePair(TestMediaFixture.NewFolder(), "reference");
        string audio = Path.Combine(folder, "ABC-001.wav");
        await FFMpegArguments.FromFileInput(wav)
            .OutputToFile(audio, false, args => args.WithCustomArgument("-t 0.001 -c:a pcm_s16le"))
            .ProcessAsynchronously(true, FFmpegRuntime.Options(folder));
        File.WriteAllBytes(Path.ChangeExtension(audio, ".cdg"), new byte[24]);
        var service = new AudioGainService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var plan = await service.PlanTempoAsync(await service.ScanTempoAsync([audio], false),
            new() { TempoPercent = 200 }, output, OverwritePolicy.Fail);
        var result = Assert.Single((await service.ApplyAsync(plan)).Files);
        Assert.Equal(ConversionStatus.Failed, result.Status);
        Assert.Empty(Directory.EnumerateFileSystemEntries(output));
    }

    [Fact]
    public async Task RejectsChangedSourceGraphicsAndUnapprovedReplacementsAndContinues()
    {
        string folder = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string[] tracks = Enumerable.Range(1, 3).Select(n => WritePair(folder, $"ABC-00{n}")).ToArray();
        string replaced = Path.Combine(output, "ABC-002 (Tempo 125%).wav");
        File.WriteAllText(replaced, "approved contents");
        var service = new AudioGainService(new RecoveryStore(TestMediaFixture.NewFolder()));
        var scan = await service.ScanTempoAsync([folder], false);
        var plan = await service.PlanTempoAsync(scan, new() { TempoPercent = 125 }, output, OverwritePolicy.Replace);
        Assert.All(plan.Rows, row => Assert.Equal(AudioGainStatus.Ready, row.Status));
        File.WriteAllBytes(Path.ChangeExtension(tracks[0], ".cdg"), new byte[48]);
        File.WriteAllText(replaced, "new contents");
        var result = await service.ApplyAsync(plan);
        Assert.Equal(2, result.Failed);
        Assert.Equal(1, result.Succeeded);
        Assert.Equal("new contents", File.ReadAllText(replaced));
        Assert.False(File.Exists(Path.ChangeExtension(replaced, ".cdg")));
        Assert.False(File.Exists(Path.Combine(output, "ABC-001 (Tempo 125%).wav")));
        Assert.False(File.Exists(Path.Combine(output, "ABC-001 (Tempo 125%).cdg")));
    }

    [Fact]
    public async Task BlocksUnpairedAmbiguousAndInvalidInputsAndCancellationLeavesDestinationEmpty()
    {
        string folder = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string good = WritePair(folder, "ABC-001");
        string bad = WritePair(folder, "ABC-002");
        File.WriteAllBytes(Path.ChangeExtension(bad, ".cdg"), [9]);
        string ambiguous = WritePair(folder, "ABC-003");
        File.WriteAllBytes(Path.ChangeExtension(ambiguous, ".mp3"), [1]);
        File.WriteAllBytes(Path.Combine(folder, "ABC-004.cdg"), new byte[24]);
        string missing = Path.Combine(folder, "ABC-005.wav");
        File.Copy(good, missing);
        string impostor = WritePair(folder, "ABC-006");
        File.Move(impostor, Path.ChangeExtension(impostor, ".mp3"));
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new AudioGainService(store);
        var scan = await service.ScanTempoAsync([folder], false);
        var plan = await service.PlanTempoAsync(scan, new() { TempoPercent = 125 }, output, OverwritePolicy.Fail);
        Assert.Equal(5, plan.Rows.Count(row => row.Status == AudioGainStatus.Blocked));
        Assert.Equal(good, Assert.Single(plan.Rows, row => row.Status == AudioGainStatus.Ready).Source);
        Assert.Contains(plan.Rows, row => row.Message.Contains("container", StringComparison.OrdinalIgnoreCase));
        using var stop = new CancellationTokenSource();
        var progress = new SynchronousProgress<ConversionProgress>(value =>
        {
            if (value.ActivityLabel == "Processing") stop.Cancel();
        });
        Assert.True((await service.ApplyAsync(plan, progress, stop.Token)).Cancelled);
        Assert.Empty(Directory.EnumerateFileSystemEntries(output));
        Assert.Empty(store.Find());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterruptedPairResumesWithApprovedCatchUpAndReplacementHashes(bool deleteOriginals)
    {
        string folder = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string secondFolder = deleteOriginals ? Directory.CreateDirectory(Path.Combine(folder, "second")).FullName : folder;
        string first = WritePair(folder, "ABC-001"), second = WritePair(secondFolder, "ABC-002");
        if (deleteOriginals) output = Path.GetDirectoryName(second)!;
        foreach (string track in new[] { first, second })
        {
            byte[] cdg = new byte[600 * 24];
            for (int i = 60; i < 65; i++) cdg[i * 24] = 9;
            File.WriteAllBytes(Path.ChangeExtension(track, ".cdg"), cdg);
        }
        string secondOut = Path.Combine(output, "ABC-002 (Tempo 200%).wav"), secondCdg = Path.ChangeExtension(secondOut, ".cdg");
        File.WriteAllText(secondCdg, "previous CDG");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new AudioGainService(store);
        var scan = await service.ScanTempoAsync([first, second], false);
        // The exact one-slot minimum is fractionally above its decimal display value.
        var strict = new AudioTempoOptions { TempoPercent = 200, ToleranceMilliseconds = 10m / 3, MaximumDelayMilliseconds = 20 };
        var blocked = await service.PlanTempoAsync(scan, strict, output, OverwritePolicy.Replace);
        Assert.All(blocked.Rows, row => Assert.Equal(AudioGainStatus.Blocked, row.Status));
        var plan = await service.PlanTempoAsync(scan, strict with { AllowCatchUp = true }, deleteOriginals ? null : output,
            OverwritePolicy.Replace, deleteOriginals: deleteOriginals);
        Assert.All(plan.Rows, row => Assert.True(row.UsedCatchUp && row.Status == AudioGainStatus.Limited, row.Message));
        var interrupt = new SynchronousProgress<ConversionProgress>(item =>
        {
            if (item.ActivityLabel == "Processing" && item.ActivitySource == second) throw new IOException("Interrupted.");
        });
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(plan, interrupt));
        var job = Assert.Single(store.Find());
        Assert.Equal(OperationId.ChangeAudioTempo, job.OperationId);
        var unattended = new OperationExecutionService(store);
        Assert.Empty(unattended.FindRecovery([output]));
        await Assert.ThrowsAsync<NotSupportedException>(() => unattended.ResumeAsync(job.JournalPath));

        // Reconstruct a process exit after the first member of the second, identical pair was moved.
        var saved = WorkflowSession.Read(job.JournalPath);
        Assert.Equal(plan.Tempo, saved.TempoOptions);
        string workspace = Directory.CreateDirectory(Path.Combine(output, ".karaoke-job-" + Guid.NewGuid().ToString("N"))).FullName;
        string backups = Directory.CreateDirectory(Path.Combine(workspace, "backups")).FullName;
        var completed = Assert.Single(saved.GainResults);
        var firstOutputs = completed.Value.Outputs;
        if (deleteOriginals)
        {
            Assert.False(File.Exists(completed.Key));
            Assert.False(File.Exists(Path.ChangeExtension(completed.Key, ".cdg")));
            Assert.True(File.Exists(second));
        }
        string stagedCdg = Path.Combine(workspace, Path.GetFileName(secondCdg));
        File.Copy(firstOutputs[0], secondOut);
        File.Copy(firstOutputs[1], stagedCdg);
        File.Move(secondCdg, Path.Combine(backups, "0"));
        string Hash(string path) => RecoveryFingerprint.Hash(path, saved.VerificationMode);
        var journal = new TransactionJournal
        {
            VerificationMode = saved.VerificationMode.ToString(),
            Outputs = [new(Path.GetFileName(secondOut), Hash(secondOut)), new(Path.GetFileName(secondCdg), Hash(stagedCdg))],
            Backups = [new(Path.GetFileName(secondCdg), "0", Hash(Path.Combine(backups, "0")))]
        };
        if (deleteOriginals)
        {
            string originalCdg = Path.ChangeExtension(second, ".cdg");
            journal.Backups =
            [
                ..journal.Backups,
                new(Path.GetFileName(second), "1", Hash(second)),
                new(Path.GetFileName(originalCdg), "2", Hash(originalCdg))
            ];
            File.Move(second, Path.Combine(backups, "1"));
            File.Move(originalCdg, Path.Combine(backups, "2"));
        }
        saved.Workspace = workspace;
        DurableJson.Write(job.JournalPath, saved);
        string transactionJournal = Path.Combine(workspace, "recovery.json");
        var approvedBackups = journal.Backups;
        journal.Backups = [approvedBackups[0] with { Hash = Hash(firstOutputs[0]) }, ..approvedBackups.Skip(1)];
        DurableJson.Write(transactionJournal, journal);
        await Assert.ThrowsAsync<IOException>(() => service.ResumeAsync(job));
        Assert.False(File.Exists(secondCdg));
        Assert.True(File.Exists(stagedCdg));
        journal.Backups = approvedBackups;
        DurableJson.Write(transactionJournal, journal);
        var result = await service.ResumeAsync(job);
        Assert.Equal(2, result.Succeeded);
        Assert.All(result.Files, file => Assert.Contains("Catch-up", file.Message));
        Assert.Equal(File.ReadAllBytes(firstOutputs[1]), File.ReadAllBytes(secondCdg));
        Assert.Equal(!deleteOriginals, File.Exists(second));
        Assert.Equal(!deleteOriginals, File.Exists(Path.ChangeExtension(second, ".cdg")));
        Assert.Empty(store.Find());
        Assert.False(Directory.Exists(workspace));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomDestinationRetirementResumesOnlyWithVerifiedOutputs(bool partialRetirement)
    {
        string sourceFolder = TestMediaFixture.NewFolder(), output = TestMediaFixture.NewFolder();
        string audio = WritePair(sourceFolder, "ABC-001"), graphics = Path.ChangeExtension(audio, ".cdg");
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new AudioGainService(store);
        var scan = await service.ScanTempoAsync([audio], false);
        var plan = await service.PlanTempoAsync(scan, new() { TempoPercent = 125 }, output, OverwritePolicy.Fail,
            deleteOriginals: true);
        var row = Assert.Single(plan.Rows);
        var interrupt = new SynchronousProgress<ConversionProgress>(value =>
        {
            if (value.ActivityLabel == "Removing originals") throw new IOException("Interrupted after publication.");
        });
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(plan, interrupt));
        Assert.True(File.Exists(audio));
        Assert.True(File.Exists(graphics));
        var job = Assert.Single(store.Find());
        var saved = WorkflowSession.Read(job.JournalPath);
        Assert.True(saved.GainPendingDeletion);
        Assert.Empty(saved.GainResults);
        Assert.Equal(2, saved.Expected.Count);

        if (partialRetirement)
        {
            // Simulate a process exit after moving the audio to its source-side backup.
            string workspace = Path.Combine(sourceFolder, ".karaoke-job-" + Guid.NewGuid().ToString("N"));
            string backups = Directory.CreateDirectory(Path.Combine(workspace, "backups")).FullName;
            File.Move(audio, Path.Combine(backups, "0"));
            var item = Assert.Single(saved.GainItems!);
            DurableJson.Write(Path.Combine(workspace, "recovery.json"), new TransactionJournal
            {
                VerificationMode = saved.VerificationMode.ToString(),
                Backups = [new(Path.GetFileName(audio), "0", item.SourceHash!), new(Path.GetFileName(graphics), "1", item.GraphicsHash!)]
            });
            saved.Workspace = workspace;
            DurableJson.Write(job.JournalPath, saved);
        }

        byte[] approved = File.ReadAllBytes(row.GraphicsOutput!);
        File.WriteAllBytes(row.GraphicsOutput!, [1]);
        await Assert.ThrowsAsync<IOException>(() => service.ResumeAsync(job));
        Assert.Equal(!partialRetirement, File.Exists(audio));
        Assert.True(File.Exists(graphics));
        File.WriteAllBytes(row.GraphicsOutput!, approved);
        var result = Assert.Single((await service.ResumeAsync(job)).Files);
        Assert.Equal(ConversionStatus.Succeeded, result.Status);
        Assert.Equal(new[] { row.Output!, row.GraphicsOutput! }, result.Outputs);
        Assert.Contains("Originals deleted", result.Message);
        Assert.False(File.Exists(audio));
        Assert.False(File.Exists(graphics));
        Assert.Empty(store.Find());
    }

    [Theory]
    [InlineData(false, VideoContainer.MP4)]
    [InlineData(true, VideoContainer.MKV)]
    [InlineData(false, VideoContainer.AVI)]
    public async Task DenseGraphicsCanResumeAsVideoWithoutRemovingOriginals(bool zip, VideoContainer container)
    {
        string folder = TestMediaFixture.NewFolder();
        string source = WritePair(folder, "ABC-001");
        string graphics = Path.ChangeExtension(source, ".cdg");
        byte[] packets = new byte[600 * 24];
        for (int i = 0; i < packets.Length; i += 24)
        {
            packets[i] = 9;
            packets[i + 1] = 1;
        }
        File.WriteAllBytes(graphics, packets);
        if (zip)
        {
            string archive = Path.ChangeExtension(source, ".zip");
            using var writer = ZipFile.Open(archive, ZipArchiveMode.Create);
            writer.CreateEntryFromFile(source, "track.wav");
            writer.CreateEntryFromFile(graphics, "track.cdg");
            source = archive;
        }
        var store = new RecoveryStore(TestMediaFixture.NewFolder());
        var service = new AudioGainService(store);
        var scan = await service.ScanTempoAsync([source], false);
        var options = new AudioTempoOptions { TempoPercent = 150 };
        var blocked = await service.PlanTempoAsync(scan, options, null, OverwritePolicy.Fail);
        Assert.Equal(AudioGainStatus.Blocked, Assert.Single(blocked.Rows).Status);
        var video = new ConversionOptions { VideoContainer = container, VideoResolution = VideoResolution.SD, VideoFrameRate = 25 };
        var plan = await service.PlanTempoAsync(scan, options with { VideoFallback = video }, null,
            OverwritePolicy.Fail, deleteOriginals: true);
        var row = Assert.Single(plan.Rows);
        Assert.True(row.ExportVideo, row.Message);
        Assert.Null(row.GraphicsOutput);
        Assert.Equal(Path.Combine(folder, "ABC-001 (Tempo 150%)" + VideoOptions.Extension(container)), row.Output);
        await Assert.ThrowsAsync<IOException>(() => service.ApplyAsync(plan, new SynchronousProgress<ConversionProgress>(p =>
        {
            if (p.ActivityLabel == "Processing") throw new IOException("Interrupted");
        })));
        var reports = new List<ConversionProgress>();
        var result = Assert.Single((await service.ResumeAsync(Assert.Single(store.Find()),
            new SynchronousProgress<ConversionProgress>(reports.Add))).Files);
        Assert.True(result.Status == ConversionStatus.Succeeded, result.Message);
        Assert.Equal(row.Output, Assert.Single(result.Outputs));
        var info = await MediaProbe.AnalyseAsync(row.Output!, FFmpegRuntime.Options(folder), default);
        Assert.Equal(640, info.PrimaryVideoStream!.Width);
        Assert.Equal(25, info.PrimaryVideoStream.FrameRate);
        Assert.Equal(reports.Select(p => p.FilePercent).Order(), reports.Select(p => p.FilePercent));
        Assert.InRange(info.Duration.TotalSeconds, 1.24, 1.43);
        Assert.True(File.Exists(source));
        Assert.Equal(packets, File.ReadAllBytes(graphics));
        Assert.Contains(reports, p => p.FilePercent is > 15 and <= 80 && !p.ShowInActivity);
        Assert.Equal(100, reports.Last().FilePercent);
        Assert.Empty(store.Find());
    }

    private static string WritePair(string folder, string stem)
    {
        string source = Path.Combine(folder, stem + ".wav");
        AudioBenchmarks.WriteWave(source, 2);
        byte[] graphics = new byte[600 * 24];
        graphics[30 * 24] = 9;
        File.WriteAllBytes(Path.ChangeExtension(source, ".cdg"), graphics);
        return source;
    }
}
