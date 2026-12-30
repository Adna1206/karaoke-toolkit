using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Tests.Benchmarks;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Tests.App.AudioGain;

public class AudioGainViewModelTests
{
    [Theory]
    [InlineData(true, OverwritePolicy.Skip, AudioGainStatus.Skipped)]
    [InlineData(false, OverwritePolicy.Fail, AudioGainStatus.Blocked)]
    [InlineData(true, OverwritePolicy.Replace, AudioGainStatus.Ready)]
    [InlineData(false, OverwritePolicy.Ask, AudioGainStatus.Ready)]
    public async Task AudioPreviewUsesTheGeneralPolicy(bool key, OverwritePolicy policy, AudioGainStatus expected)
    {
        string source = Path.Combine(TestMediaFixture.NewFolder(), "ABC-001.wav");
        AudioBenchmarks.WriteWave(source, 2);
        string output = TestMediaFixture.NewFolder();
        string target = Path.Combine(output, key ? "ABC-001 (Key +1 st).wav" : "ABC-001.wav");
        File.WriteAllText(target, "existing");
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        model.SaveOptions(model.Options, policy);
        model.SelectedOperation = model.Operations.Single(operation => key ? operation.IsAudioKey : operation.IsAudioGain);
        model.SetInputs([source]);
        AudioGainStatus? actual = null;
        model.ConfigureAudioGainAsync = async preview =>
        {
            preview.OutputFolder = output;
            await preview.ScanAsync(default);
            if (key) preview.Semitones = 1;
            else
            {
                preview.SelectedMode = preview.Modes.Single(mode => mode.Mode == AudioGainMode.Offset);
                preview.OffsetDb = -6;
            }
            actual = Assert.Single(preview.Plan!.Rows).Status;
            return preview.BuildPlan();
        };
        int prompts = 0;
        model.ResolveConflictsAsync = (groups, _) =>
        {
            prompts++;
            return Task.FromResult<IReadOnlyList<ConflictDecision>?>([ConflictDecision.Skip]);
        };
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(expected, actual);
        Assert.Equal(policy == OverwritePolicy.Ask ? 1 : 0, prompts);
        Assert.Equal(policy == OverwritePolicy.Replace, new FileInfo(target).Length > 8);
    }

    [Fact]
    public async Task AudioPreviewReservesSourceAndChecksTheFinalDestinationBeforeApplying()
    {
        string input = TestMediaFixture.NewFolder(), initial = TestMediaFixture.NewFolder(), final = TestMediaFixture.NewFolder();
        string source = Path.Combine(input, "ABC-001.wav");
        AudioBenchmarks.WriteWave(source, 2);
        var original = File.ReadAllBytes(source);
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        model.SelectedOperation = model.Operations.Single(operation => operation.IsAudioGain);
        model.SetInputs([source]);
        model.ConfigureAudioGainAsync = async preview =>
        {
            Assert.Throws<OperationFolderInUseException>(() => OperationFolderLease.Acquire([input]));
            Assert.Null(preview.OutputFolder);
            preview.OutputFolder = initial;
            preview.OutputFolder = final;
            await preview.ScanAsync(default);
            preview.SelectedMode = preview.Modes.Single(mode => mode.Mode == AudioGainMode.Offset);
            preview.OffsetDb = -6;
            var plan = Assert.IsType<AudioGainPlan>(preview.BuildPlan());
            Assert.Equal(final, plan.OutputFolder);
            return plan;
        };
        using var busy = OperationFolderLease.Acquire([final]);
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(RunStatus.Warning, model.StatusOutcome);
        Assert.Contains(final, model.Status);
        Assert.Null(model.LastReport);
        Assert.Empty(Directory.GetFileSystemEntries(final));
        Assert.Empty(Directory.GetFileSystemEntries(initial));
        Assert.Equal(original, File.ReadAllBytes(source));
        using var released = OperationFolderLease.Acquire([input]);
    }

    [Fact]
    public async Task DesktopOpensTheSharedPreviewWithSemitoneControls()
    {
        string source = Path.Combine(TestMediaFixture.NewFolder(), "ABC-001.wav");
        AudioBenchmarks.WriteWave(source, 2);
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "options.xmls"));
        model.SelectedOperation = model.Operations.Single(operation => operation.IsAudioKey);
        model.SetInputs([source]);
        Assert.True(model.SelectedOperation.IsAudioKey);
        model.ConfigureAudioGainAsync = async preview =>
        {
            Assert.True(preview.IsKeyChange);
            Assert.Null(preview.OutputFolder);
            Assert.False(preview.DeleteOriginals);
            Assert.False(preview.IsLoudness);
            await preview.ScanAsync(default);
            Assert.False(preview.CanApply);
            var unshifted = Assert.Single(preview.Rows);
            Assert.Equal("00:00:02", unshifted.Current);
            Assert.Null(unshifted.Approval);
            Assert.Empty(preview.Issues);
            preview.Semitones = -2;
            Assert.True(preview.CanApply);
            Assert.Equal("-2 st", Assert.Single(preview.Rows).Change);
            return preview.BuildPlan();
        };
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal("Audio Key Report", model.LastReport!.ReportType);
        Assert.Equal("Succeeded", Assert.Single(model.LastReport.Entries).Status);
        Assert.True(File.Exists(source));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(source)!, "ABC-001 (Key -2 st).wav")));
    }

    [Fact]
    public async Task DesktopReusesMeasurementsAcrossModeChangesAndAppliesTheApprovedPlan()
    {
        string source = Path.Combine(TestMediaFixture.NewFolder(), "ABC-001.wav");
        AudioBenchmarks.WriteWave(source, 2);
        string excluded = Path.Combine(Path.GetDirectoryName(source)!, "ABC-002.wav");
        File.Copy(source, excluded);
        string output = TestMediaFixture.NewFolder();
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "options.xmls"));
        model.SelectedOperation = model.Operations.Single(operation => operation.IsAudioGain);
        Assert.False(model.SelectedOperation.IsValidation);
        Assert.Contains(".zip", model.SelectedOperation.SourceFileExtensions!);
        model.SetInputs([source, excluded]);
        Assert.True(model.SelectedOperation.IsAudioGain);
        model.ConfigureAudioGainAsync = async preview =>
        {
            await preview.ScanAsync(default);
            Assert.Null(preview.OutputFolder);
            preview.OutputFolder = output;
            Assert.True(preview.CanUseInputFolders);
            preview.OutputFolder = null;
            var measurement = Assert.Single(preview.Rows, row => row.Row.Source == source).Row;
            Assert.True(preview.Selection.AllIncluded);
            Assert.Single(preview.Rows, row => row.Row.Source == excluded).Approval!.Included = false;
            preview.SelectedMode = preview.Modes.Single(mode => mode.Mode == AudioGainMode.Offset);
            preview.OffsetDb = -8;
            var row = Assert.Single(preview.Rows, item => item.Row.Source == source).Row;
            Assert.Equal(measurement.CurrentLufs, row.CurrentLufs);
            Assert.Equal(-8, row.GainDb);
            Assert.True(preview.CanApply);
            Assert.Null(preview.Selection.AllIncluded);
            return preview.BuildPlan();
        };
        await model.StartCommand.ExecuteAsync(null);
        var applied = Assert.Single(model.LastReport!.Entries);
        Assert.Equal("Succeeded", applied.Status);
        Assert.Contains("-8.00 dB", applied.Message);
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(source)!, "ABC-001 (Gain -8.00 dB).wav")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(source)!, "ABC-002 (Gain -8.00 dB).wav")));
        Assert.Equal(File.ReadAllBytes(excluded), File.ReadAllBytes(source));
    }
}
