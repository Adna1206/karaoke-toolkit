using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Processing;
using KaraokeToolkit.Core.Execution;

namespace KaraokeToolkit.Tests.App.Shared.Processing;

public class OperationProgressTests
{
    [Fact]
    public async Task StandaloneProgressCanPausePreparationAndStopWithoutAWindow()
    {
        var messages = new List<string>();
        var progress = new OperationProgress(messages.Add);
        Assert.False(progress.StopCommand.CanExecute(null));
        var run = progress.Begin("Validate", "ABC", isIndeterminate: true);
        try
        {
            Assert.True(progress.StopCommand.CanExecute(null));
            var request = progress.TogglePauseCommand.ExecuteAsync(null);
            Assert.True(progress.ShowPreparation);
            Assert.Equal("Resume", progress.PauseAction.Label);
            Assert.Equal(ButtonAction.Start.Path, progress.PauseAction.Path);
            var wait = OperationPause.WaitAsync(run.Token);
            await request.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(wait.IsCompleted);
            Assert.True(progress.IsPaused);
            Assert.False(progress.ShowPreparation);

            progress.StopCommand.Execute(null);
            await wait.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(run.Token.IsCancellationRequested);
            Assert.False(progress.ShowPreparation);
            Assert.False(progress.StopCommand.CanExecute(null));
            Assert.False(progress.TogglePauseCommand.CanExecute(null));
            Assert.Contains("Completed changes are kept", Assert.Single(messages));
        }
        finally { progress.End(run); }

        var next = progress.Begin("Repack ZIP", "ABC");
        try
        {
            progress.End(run);
            Assert.True(progress.IsActive);
            Assert.False(progress.CancelRequested);
            Assert.Equal("Pause", progress.PauseAction.Label);
            Assert.Same(ButtonAction.Pause, progress.PauseAction);
            Assert.True(progress.StopCommand.CanExecute(null));
        }
        finally { progress.End(next); }
        Assert.False(progress.IsActive);
        Assert.False(progress.StopCommand.CanExecute(null));
    }
}
