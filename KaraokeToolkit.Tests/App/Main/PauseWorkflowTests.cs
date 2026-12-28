using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Processing;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Tests.App.Main;

public class PauseWorkflowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondWindowCanRunIndependentlyWhileRecoveryIsPaused(bool cancelSecond)
    {
        string profile = TestMediaFixture.NewFolder();
        string settings = Path.Combine(profile, "settings.xml");
        var store = new RecoveryStore(Path.Combine(profile, "Recovery"));
        string folder = TestMediaFixture.NewFolder(), other = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(folder, OperationId.ZipToBin, "keep");
        TestMediaFixture.Seed(other, OperationId.ZipToBin, "keep");
        using (new RunSession(store, new(OperationId.ZipToAudioG, folder,
            new() { DeleteOldFiles = false, AutoCreateCueText = false }), OverwritePolicy.Fail,
            [Path.Combine(folder, "song.zip")])) { }
        var stalePrompt = Assert.Single(store.Find());
        var first = new MainViewModel(settings)
        {
            ConfirmRecoveryAsync = _ => Task.FromResult(MainViewModel.RecoveryChoice.Resume)
        };
        var second = new MainViewModel(settings);
        first.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(first.ShowRecoveryCheckProgress) && first.ShowRecoveryCheckProgress)
                Assert.False(first.CancelCommand.CanExecute(null));
        };
        var timeout = TimeSpan.FromSeconds(15);
        var firstPaused = PauseAtStart(first);
        var recovery = first.CheckForRecoveryAsync();
        try
        {
            await firstPaused.WaitAsync(timeout);
            Assert.True(first.IsRecoveryMode);
            Assert.True(first.IsPaused);
            Assert.False(first.ShowRecoverButton);
            Assert.True(first.ShowOperationButtons);
            Assert.False(await second.CheckForRecoveryAsync());
            Assert.False(await second.CheckForRecoveryAsync(folder));
            string? conflict = null;
            second.ShowFolderInUseAsync = blocked => { conflict = blocked; return Task.CompletedTask; };
            second.SelectedOperation = second.Operations.Single(operation => operation.IsValidation);
            second.SetInputs([Path.Combine(folder, "song.zip")], suggestOperation: false);
            await second.StartCommand.ExecuteAsync(null).WaitAsync(timeout);
            Assert.Equal(folder, conflict);
            Assert.False(second.ShowProgress);
            Assert.False(second.IsBusy);
            Assert.Null(second.LastReport);
            Assert.Equal(RunStatus.Warning, second.StatusOutcome);
            Assert.True(first.IsPaused);
            // A prompt opened just before the first window resumed must also be harmless.
            Assert.ThrowsAny<IOException>(() => store.Abandon(stalePrompt));
            await Assert.ThrowsAnyAsync<IOException>(() => new ConversionService(store).ResumeAsync(stalePrompt));

            second.SetInputs([other]);
            var secondPaused = PauseAtStart(second);
            var validation = second.StartCommand.ExecuteAsync(null);
            await secondPaused.WaitAsync(timeout);
            Assert.True(second.IsPaused);
            if (cancelSecond) second.CancelCommand.Execute(null);
            else await second.RunProgress.TogglePauseCommand.ExecuteAsync(null);
            await validation.WaitAsync(timeout);
            Assert.Equal(cancelSecond, second.LastReport!.Cancelled);
            Assert.True(first.IsPaused);
            Assert.False(recovery.IsCompleted);
            Assert.False(File.Exists(Path.Combine(folder, "song.cdg")));

            await first.RunProgress.TogglePauseCommand.ExecuteAsync(null);
            Assert.True(await recovery.WaitAsync(timeout));
            Assert.Equal(RunStatus.Success, first.StatusOutcome);
            Assert.False(first.ShowOperationButtons);
            Assert.True(first.CanViewReport);
            Assert.True(File.Exists(Path.Combine(folder, "song.cdg")));
            Assert.Empty(store.Find());
        }
        finally
        {
            if (second.IsBusy) second.CancelCommand.Execute(null);
            if (first.IsBusy) first.CancelCommand.Execute(null);
        }
    }

    internal static Task PauseAtStart(MainViewModel model)
    {
        var started = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(model.ShowProgress) && model.ShowProgress && !started.Task.IsCompleted)
                started.TrySetResult(model.RunProgress.TogglePauseCommand.ExecuteAsync(null));
        };
        return started.Task.Unwrap();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingPauseCanBeWithdrawnOrCancelledBeforeTheWorkerStarts(bool cancel)
    {
        string folder = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(folder, OperationId.ZipToBin, "keep");
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        model.SelectedOperation = model.Operations.Single(operation => operation.IsValidation);
        model.SetInputs([folder]);
        Task? pending = null;
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName != nameof(model.ShowProgress) || !model.ShowProgress) return;
            Assert.Equal(StatusKind.Processing, model.FooterStatusKind);
            Assert.False(model.ShowNeutralProgress);
            pending = model.RunProgress.TogglePauseCommand.ExecuteAsync(null);
            Assert.Equal(RunPauseState.Pausing, model.RunProgress.PauseState);
            if (cancel) model.CancelCommand.Execute(null);
            else model.RunProgress.TogglePauseCommand.Execute(null);
            Assert.Equal(cancel ? RunPauseState.Inactive : RunPauseState.Running, model.RunProgress.PauseState);
            Assert.Equal(cancel ? StatusKind.Info : StatusKind.Processing, model.FooterStatusKind);
            Assert.Equal(cancel, model.ShowNeutralProgress);
        };

        await model.StartCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotNull(pending);
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(cancel, model.LastReport!.Cancelled);
        Assert.Equal(RunPauseState.Inactive, model.RunProgress.PauseState);
        Assert.False(model.IsBusy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PauseDuringDiscoveryCanResumeOrCancelAndDoesNotLeakIntoNextRun(bool cancel)
    {
        string folder = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(folder, OperationId.ZipToBin, "keep");
        var model = new MainViewModel(Path.Combine(TestMediaFixture.NewFolder(), "settings.xml"));
        model.SelectedOperation = model.Operations.Single(operation => operation.IsValidation);
        model.SetInputs([folder]);
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var states = new List<RunPauseState>();
        model.RunProgress.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(model.RunProgress.PauseState))
                states.Add(model.RunProgress.PauseState);
        };
        model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(model.ShowProgress) && model.ShowProgress && !paused.Task.IsCompleted)
            {
                model.RunProgress.TogglePauseCommand.Execute(null);
                Assert.Equal(StatusKind.Paused, model.FooterStatusKind);
                Assert.Contains("Pausing", model.FooterStatusMessage);
                Assert.Equal("Resume", model.RunProgress.PauseAction.Label);
                Assert.True(model.RunProgress.TogglePauseCommand.CanExecute(null));
            }
            if (change.PropertyName == nameof(model.IsPaused) && model.IsPaused) paused.TrySetResult();
        };

        Assert.False(model.RunProgress.ShowPauseButton);
        Assert.False(model.RunProgress.TogglePauseCommand.CanExecute(null));
        var execution = model.StartCommand.ExecuteAsync(null);
        await paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await model.RunProgress.TogglePauseCommand.ExecutionTask!;
        Assert.False(execution.IsCompleted);
        Assert.True(model.IsBusy);
        Assert.True(model.RunProgress.ShowPauseButton);
        Assert.True(model.CancelCommand.CanExecute(null));
        Assert.False(model.ShowFooterProgress);
        Assert.Equal("Resume", model.RunProgress.PauseAction.Label);
        Assert.Equal("Processing paused.", model.FooterStatusMessage);
        Assert.Equal(StatusKind.Paused, model.FooterStatusKind);
        Assert.Null(model.LastReport);
        if (cancel) model.CancelCommand.Execute(null);
        else await model.RunProgress.TogglePauseCommand.ExecuteAsync(null);
        await execution.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(cancel, model.LastReport!.Cancelled);
        Assert.False(model.RunProgress.ShowPauseButton);
        Assert.False(model.RunProgress.TogglePauseCommand.CanExecute(null));
        Assert.False(model.IsBusy);
        Assert.NotEqual(StatusKind.Paused, model.FooterStatusKind);
        Assert.Equal([RunPauseState.Running, RunPauseState.Pausing, RunPauseState.Paused], states.Take(3));
        Assert.Equal(RunPauseState.Inactive, states.Last());

        model.ShowProgress = false;
        Assert.True(model.ShowOperationButtons);
        await model.StartCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(RunStatus.Success, model.StatusOutcome);
        Assert.False(model.CancelRequested);
        Assert.False(model.RunProgress.ShowPauseButton);
    }
}
