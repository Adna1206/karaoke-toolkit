using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Tests.App.Shared;

public class PreviewRowsTests
{
    [Fact]
    public void LargeScanPublishesOneOrderedRangeAndIgnoresLateResults()
    {
        var progress = new PreviewProgress();
        var rows = progress.StartRows();
        int notifications = 0;
        rows.Items.CollectionChanged += (_, _) => notifications++;
        for (int i = 0; i < 10000; i++) rows.Folder($"ABC-{i}", i);
        Assert.False(rows.HasRows);
        rows.Flush();
        Assert.True(rows.HasRows);
        Assert.Equal(1, notifications);
        Assert.Equal(10000, rows.Items.Count);
        Assert.Equal("ABC-9999", rows.Items[^1].Name);
        var replacement = progress.StartRows();
        rows.Add("late", "old scan");
        rows.Flush();
        Assert.Empty(rows.Items);
        Assert.False(replacement.HasRows);
        replacement.Add("pending", "new scan");
        progress.Finish();
        replacement.Flush();
        Assert.Empty(replacement.Items);
    }

    [Fact]
    public void MeasurementsCanFinishBeforeOrAfterTheirFirstBatch()
    {
        var rows = new PreviewRows();
        IProgress<AudioScanUpdate> scan = rows;
        scan.Report(new(0, "ABC.wav"));
        rows.Flush();
        var first = Assert.Single(rows.Items);
        Assert.Equal("Measuring…", first.Detail);
        scan.Report(new(0, "ABC.wav", true, TimeSpan.FromSeconds(62)));
        scan.Report(new(1, "DEF.zip"));
        scan.Report(new(1, "DEF.zip", true, Error: "Unreadable"));
        rows.Flush();
        Assert.Equal("WAV · 00:01:02", first.Detail);
        Assert.Equal("Unreadable", rows.Items[1].Detail);
        rows.Stop();
    }

    [Fact]
    public async Task EditingReusesTheLiveScanWhileRefreshDiscardsIt()
    {
        var work = new PreviewWork<int>();
        var progress = new PreviewProgress();
        var result = new TaskCompletionSource<int>();
        using var first = work.Begin(true, default)!;
        var reading = work.ReadAsync(progress, (_, rows) =>
        {
            rows.Add("ABC", "Reading");
            return result.Task;
        }, first.Token);
        var original = progress.Rows;
        using var edit = work.Begin(false, default)!;
        progress.Begin(_ => { });
        original.Flush();
        Assert.True(original.HasRows);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
        var reused = work.ReadAsync(progress, (_, _) => throw new InvalidOperationException(), edit.Token);
        Assert.Same(original, progress.Rows);
        result.SetResult(1);
        Assert.Equal(1, await reused);
        using var refresh = work.Begin(true, default)!;
        Assert.Equal(2, await work.ReadAsync(progress, (_, _) => Task.FromResult(2), refresh.Token));
        Assert.NotSame(original, progress.Rows);
        original.Flush();
        Assert.Empty(original.Items);
        var plan = progress.StartRows();
        plan.Add("old", "Proposed destination");
        progress.Begin(_ => { });
        plan.Flush();
        Assert.Empty(plan.Items);
        work.Stop();
        progress.Finish();
    }
}
