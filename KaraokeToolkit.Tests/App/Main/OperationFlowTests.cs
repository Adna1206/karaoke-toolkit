using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.App.Features.TrackGrouping;
using KaraokeToolkit.App.Shared.Previews;
using KaraokeToolkit.App.Shared.Processing;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Settings;
using KaraokeToolkit.Core;
using Action = KaraokeToolkit.Core.Execution.OperationId;

namespace KaraokeToolkit.Tests.App.Main;

public class OperationFlowTests
{
    private static string Settings() => Path.Combine(TestMediaFixture.NewFolder(), "options.xmls");

    [Theory]
    [InlineData(613.5, "00:10:14")]
    [InlineData(86400.1, "24:00:01")]
    public void RemainingTimeUsesTheElapsedClockFormat(double seconds, string expected)
    {
        var model = new MainViewModel(Settings());

        model.ActivityLog.UpdateEstimate(new ProcessingEstimate(seconds, 2));
        Assert.Equal(expected, model.ActivityLog.RemainingTime);
        model.ActivityLog.UpdateEstimate(null);
        Assert.Equal("—", model.ActivityLog.RemainingTime);
    }

    [Fact]
    public void ActivityCountShowsDiscoveryThenCompletedItemsWithoutAddingRows()
    {
        var model = new MainViewModel(Settings());
        var progress = new ConversionProgress(0, 0, 1234, 0, "Finding items", "00:00:00")
            { ShowInActivity = false, IsIndeterminate = true };

        model.RunProgress.Report(progress);
        Assert.Equal($"{1234:N0} items found", model.ActivityLog.ItemCount);
        model.RunProgress.Report(progress with { IsIndeterminate = false });
        Assert.Equal($"0 of {1234:N0} items", model.ActivityLog.ItemCount);
        model.RunProgress.Report(progress with { IsIndeterminate = false, Completed = 7 });
        Assert.Equal($"7 of {1234:N0} items", model.ActivityLog.ItemCount);
        Assert.Empty(model.ActivityLog.Entries);
    }

    [Fact]
    public async Task CancelledConversionKeepsTheCompletedCountAndOriginalTotal()
    {
        string folder = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(folder, Action.ZipToBin, "keep");
        string first = Path.Combine(folder, "ABC-01.zip");
        File.Move(Path.Combine(folder, "song.zip"), first);
        File.Copy(first, Path.Combine(folder, "ABC-02.zip"));
        string conflict = Path.Combine(folder, "ABC-02.wav");
        File.WriteAllText(conflict, "existing");
        var model = new MainViewModel(Settings());
        model.SelectedOperation = model.Operations.Single(operation => operation.Action == Action.ZipToAudioG);
        model.SaveOptions(model.Options with { AutoCreateCueText = false, DeleteOldFiles = false }, OverwritePolicy.Ask, model.Theme);
        model.ResolveConflictAsync = (_, _) => Task.FromResult(ConflictDecision.Cancel);
        model.SetInputs([folder]);

        await model.StartCommand.ExecuteAsync(null);

        Assert.True(model.LastReport!.Cancelled);
        Assert.StartsWith("Stopped", model.Status);
        Assert.True(model.ShowNeutralProgress);
        Assert.Equal("1 of 2 items", model.ActivityLog.ItemCount);
        Assert.Equal("existing", File.ReadAllText(conflict));
    }

    [Theory]
    [InlineData(false, "2 of 2 items")]
    [InlineData(true, "1 of 1 item")]
    public async Task ValidationCountsSelectedFilesOnceEvenWhenTheFindingIsAPair(bool selectAudioOnly, string expected)
    {
        string folder = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(folder, Action.AudioGToBin, "keep");
        var model = new MainViewModel(Settings());
        model.SetInputs([selectAudioOnly ? Path.Combine(folder, "song.wav") : folder]);

        await model.ValidateCommand.ExecuteAsync(null);

        Assert.Single(model.LastReport!.Entries);
        Assert.Equal(expected, model.ActivityLog.ItemCount);
    }
    [Fact]
    public async Task RestoreOperationOpensPickerWithoutSourceAndDoesNotRunValidation()
    {
        var model = new MainViewModel(Settings());
        model.SelectedOperation = model.Operations.Single(x => x.IsRestore);
        model.FolderPath = "";
        int opened = 0;
        model.RestoreQuarantinedFilesAsync = () => { opened++; return Task.CompletedTask; };
        Assert.True(model.CanStart);
        Assert.False(model.CanChooseSource);
        Assert.False(model.SelectedOperation.IsValidation);
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(1, opened);
        Assert.False(model.IsBusy);
        model.SelectedOperation = model.Operations.Single(x => x.IsValidation);
        Assert.False(model.CanStart);
        Assert.True(model.CanChooseSource);
    }

    [Fact]
    public async Task TrackGroupingKeepsItsSelectionAndMovesToTheApprovedDestinationByDefault()
    {
        string folder = TestMediaFixture.NewFolder();
        string source = Path.Combine(folder, "BKD33601 - Artist - Title.zip");
        File.WriteAllText(source, "content");
        string destination = folder;
        var model = new MainViewModel(Settings());
        var operation = model.Operations.Single(x => x.Definition.Operation == Action.GroupByTrackId);
        model.SelectedOperation = operation;
        model.AddInputs([folder]);
        Assert.Same(operation, model.SelectedOperation);
        Assert.True(model.CanChooseFiles);
        Assert.True(model.CanStart);
        model.ConfigureTrackGroupingAsync = async dialog =>
        {
            Assert.True(dialog.Move);
            Assert.False(dialog.HasEdits);
            Assert.Equal("Move items", dialog.ApplyAction.Label);
            dialog.GroupingMode = 1;
            Assert.True(dialog.HasEdits);
            dialog.RangeSeparatorStyle = 1;
            Assert.Equal(destination, dialog.OutputFolder);
            await dialog.PreviewAsync();
            Assert.False(dialog.HasIssues);
            var group = Assert.Single(dialog.Tree);
            Assert.Equal("Expand all", dialog.TreeExpansionAction.Label);
            dialog.ToggleTreeExpansionCommand.Execute(null);
            Assert.True(group.IsExpanded);
            Assert.Equal("Collapse all", dialog.TreeExpansionAction.Label);
            dialog.ToggleTreeExpansionCommand.Execute(null);
            Assert.False(group.IsExpanded);
            Assert.Equal("BKD-33601 to BKD-33650", group.Detail);
            Assert.Equal("BKD33601 - Artist - Title.zip", Assert.Single(group.Children).Label);
            Assert.False(Directory.Exists(Path.Combine(destination, "BKD-33601 to BKD-33650")));
            return dialog.GetSubmission();
        };

        await model.StartCommand.ExecuteAsync(null);

        Assert.False(model.IsBusy);
        Assert.Contains(model.ActivityLog.Entries, row => row.Message == "Processing: BKD33601 - Artist - Title.zip");
        Assert.Equal("Succeeded", Assert.Single(model.LastReport!.Entries).Status);
        Assert.False(File.Exists(source));
        Assert.Equal("content", File.ReadAllText(Path.Combine(destination, "BKD-33601 to BKD-33650", Path.GetFileName(source))));
    }

    [Fact]
    public async Task TrackGroupingStartRequiresExistingInputsAndLetsPreviewReportUnrecognizedNames()
    {
        string folder = TestMediaFixture.NewFolder();
        string unsupported = Path.Combine(folder, "Unrecognized.zip");
        string supported = Path.Combine(folder, "ABC-123A.zip");
        File.WriteAllText(unsupported, "other");
        File.WriteAllText(supported, "track");
        var model = new MainViewModel(Settings());
        model.SelectedOperation = model.Operations.Single(operation => operation.IsTrackGrouping);
        int previews = 0;
        model.ConfigureTrackGroupingAsync = async dialog =>
        {
            previews++;
            Assert.Equal(folder, dialog.OutputFolder);
            try
            {
                await dialog.PreviewAsync();
                var issue = Assert.Single(dialog.Issues, issue => issue.Source == unsupported);
                Assert.Equal("Unrecognized.zip", issue.SourceName);
                Assert.Contains("No track ID", issue.Reason);
                Assert.False(dialog.CanApply);
                return null;
            }
            finally { dialog.StopPreview(); }
        };
        model.PickTrackGroupingDestinationAsync = () => throw new InvalidOperationException("A single input folder implies the destination.");

        Assert.False(model.StartCommand.CanExecute(null));
        model.FolderPath = Path.Combine(folder, "Missing.zip");
        Assert.False(model.StartCommand.CanExecute(null));
        Assert.Contains("existing file or folder", model.SourceSummary);
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(0, previews);

        model.FolderPath = unsupported;
        Assert.True(model.StartCommand.CanExecute(null));
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(1, previews);
        model.FolderPath = supported;
        Assert.True(model.StartCommand.CanExecute(null));
        model.FolderPath = folder;
        Assert.True(model.StartCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TrackGroupingUsesEachSelectedFolderAsItsOwnDestination(bool move)
    {
        string first = TestMediaFixture.NewFolder();
        string second = Directory.CreateDirectory(Path.Combine(first, "Selected child")).FullName;
        string deeper = Directory.CreateDirectory(Path.Combine(second, "Other folder")).FullName;
        const string name = "ABC-29123.zip";
        string firstTrack = Path.Combine(first, name);
        string secondTrack = Path.Combine(deeper, name);
        File.WriteAllText(firstTrack, "first");
        File.WriteAllText(secondTrack, "second");

        var model = new MainViewModel(Settings());
        model.SelectedOperation = model.Operations.Single(operation => operation.IsTrackGrouping);
        model.AddInputs([first, second]);
        bool picked = false;
        model.PickTrackGroupingDestinationAsync = () =>
        {
            picked = true;
            return Task.FromResult<string?>(null);
        };
        model.ConfigureTrackGroupingAsync = async dialog =>
        {
            try
            {
                await dialog.PreviewAsync();
                Assert.Equal(firstTrack, Assert.Single(dialog.GetSubmission()!.Plan.Items).Source);
                dialog.Recurse = true;
                dialog.Move = move;
                dialog.TrailingDigits = 1;
                dialog.CreateParents = true;
                dialog.MaxParentLevels = 1;
                dialog.SkipSingleChildParents = false;
                await dialog.PreviewAsync();
                Assert.Equal(2, dialog.Tree.Count);
                return dialog.GetSubmission();
            }
            finally { dialog.StopPreview(); }
        };

        await model.StartCommand.ExecuteAsync(null);

        Assert.False(picked);
        Assert.Equal(2, model.LastReport!.Entries.Count(entry => entry.Status == "Succeeded"));
        Assert.Equal("first", File.ReadAllText(Path.Combine(first, "ABC-291xx", "ABC-2912x", name)));
        Assert.Equal("second", File.ReadAllText(Path.Combine(second, "ABC-291xx", "ABC-2912x", name)));
        Assert.Equal(!move, File.Exists(firstTrack));
        Assert.Equal(!move, File.Exists(secondTrack));
        Assert.Empty(Directory.EnumerateDirectories(second, ".karaoke-job-workflow-*"));
    }

    [Fact]
    public async Task TrackGroupingShowsSiblingDestinationsInOnePreviewBranch()
    {
        string parent = Directory.CreateDirectory(Path.Combine(TestMediaFixture.NewFolder(), "ABC-2xxxx")).FullName;
        string first = Directory.CreateDirectory(Path.Combine(parent, "ABC-20xxx")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(parent, "ABC-21xxx")).FullName;
        string separate = Directory.CreateDirectory(Path.Combine(TestMediaFixture.NewFolder(), "ABC-29xxx")).FullName;
        File.WriteAllText(Path.Combine(first, "ABC-20123.zip"), "first");
        File.WriteAllText(Path.Combine(second, "ABC-21123.zip"), "second");
        File.WriteAllText(Path.Combine(separate, "ABC-29123.zip"), "separate");

        await CheckPreview([first, second], tree => Assert.Equal(["ABC-20xxx", "ABC-21xxx"], tree.Select(node => node.Detail)));
        await CheckPreview([first, second, separate], tree =>
        {
            Assert.Equal(2, tree.Count);
            var siblings = Assert.Single(tree, node => node.Detail == parent);
            Assert.Equal(["ABC-20xxx", "ABC-21xxx"], siblings.Children.Select(node => node.Detail));
            var other = Assert.Single(tree, node => node.Detail == separate);
            Assert.Equal("ABC-291xx", Assert.Single(other.Children).Detail);
        });

        async Task CheckPreview(string[] folders, System.Action<IReadOnlyList<DestinationPreviewNode>> checkTree)
        {
            var dialog = new TrackGroupingViewModel(folders)
            {
                TrailingDigits = 1, CreateParents = true, SkipSingleChildParents = false
            };
            try
            {
                await dialog.PreviewAsync();
                checkTree(dialog.Tree);
                var item = Assert.Single(dialog.GetSubmission()!.Plan.Items, item => item.DestinationRoot == first);
                Assert.Equal(Path.Combine(first, "ABC-201xx", "ABC-2012x", "ABC-20123.zip"), item.Destination);
            }
            finally { dialog.StopPreview(); }
        }
    }

    [Fact]
    public async Task TrackGroupingCanChooseASharedDestinationForWholeFolders()
    {
        string first = Directory.CreateDirectory(Path.Combine(TestMediaFixture.NewFolder(), "ABC-1234")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(TestMediaFixture.NewFolder(), "ABC-1244")).FullName;
        string output = TestMediaFixture.NewFolder();
        var dialog = new TrackGroupingViewModel([first, second]) { FolderHandling = 1 };
        try
        {
            Assert.True(dialog.NeedsWholeFolderDestination);
            await dialog.PreviewAsync();
            Assert.False(dialog.CanApply);

            dialog.SetSelectedDestination(output);
            await dialog.PreviewAsync(refresh: true);
            Assert.All(dialog.GetSubmission()!.Plan.Items, item =>
            {
                Assert.True(item.IsDirectory);
                Assert.StartsWith(output + Path.DirectorySeparatorChar, item.Destination);
            });
            Assert.False(dialog.NeedsWholeFolderDestination);

            dialog.FolderHandling = 0;
            Assert.True(dialog.UsesSelectedFolderRoots);
            Assert.Null(dialog.OutputFolder);
            dialog.FolderHandling = 1;
            Assert.Equal(output, dialog.OutputFolder);
        }
        finally { dialog.StopPreview(); }
    }

    [Fact]
    public async Task TrackGroupingAsksForAnAmbiguousDestinationBeforeOpeningPreview()
    {
        string first = Path.Combine(TestMediaFixture.NewFolder(), "ABC-12345.zip");
        string second = Path.Combine(TestMediaFixture.NewFolder(), "ABC-12346.zip");
        File.WriteAllText(first, "first");
        File.WriteAllText(second, "second");
        string destination = TestMediaFixture.NewFolder();
        var model = new MainViewModel(Settings());
        model.SelectedOperation = model.Operations.Single(operation => operation.IsTrackGrouping);
        model.AddInputs([first, second]);
        var steps = new List<string>();
        model.PickTrackGroupingDestinationAsync = () =>
        {
            steps.Add("destination");
            return Task.FromResult<string?>(destination);
        };
        model.ConfigureTrackGroupingAsync = dialog =>
        {
            steps.Add("preview");
            Assert.Equal(destination, dialog.OutputFolder);
            dialog.FolderHandling = 1;
            Assert.Equal(destination, dialog.OutputFolder);
            return Task.FromResult<TrackGroupingSubmission?>(null);
        };

        Assert.True(model.StartCommand.CanExecute(null));
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "destination", "preview" }, steps);
    }

    [Fact]
    public async Task GroupingEditsReuseTheScanUntilRefresh()
    {
        string source = TestMediaFixture.NewFolder();
        string first = Path.Combine(source, "ABC-123.zip");
        string second = Path.Combine(source, "ABC-456.zip");
        File.WriteAllText(first, "first");
        var dialog = new TrackGroupingViewModel([source]);
        try
        {
            await dialog.PreviewAsync();
            Assert.Single(dialog.GetSubmission()!.Plan.Items);
            var previousTree = dialog.Tree;
            File.WriteAllText(second, "second");
            dialog.MinimumIdDigits = 5;
            Assert.Null(dialog.GetSubmission());
            Assert.Same(previousTree, dialog.Tree);
            await dialog.PreviewAsync();
            var item = Assert.Single(dialog.GetSubmission()!.Plan.Items);
            Assert.Equal(Path.Combine(source, "ABC-001xx", "ABC-123.zip"), item.Destination);

            await dialog.PreviewAsync(refresh: true);
            Assert.Equal(2, dialog.GetSubmission()!.Plan.Items.Count);

            string output = TestMediaFixture.NewFolder();
            dialog.OutputFolder = output;
            await dialog.PreviewAsync();
            Assert.NotEmpty(dialog.Tree);
            Assert.Null(dialog.GetSubmission());
            await dialog.PreviewAsync(refresh: true);
            Assert.Equal(2, dialog.GetSubmission()!.Plan.Items.Count);
        }
        finally { dialog.StopPreview(); }
    }

    [Fact]
    public async Task SuccessfulRunDisablesStartUntilBackAndCannotRunTwice()
    {
        string folder = TestMediaFixture.NewFolder();
        TestMediaFixture.Seed(folder, Action.ZipToBin, "keep");
        var model = new MainViewModel(Settings());
        model.SetInputs([Path.Combine(folder, "song.zip")]);
        model.SaveOptions(model.Options with
        {
            DeleteOldFiles = false,
            AutoCreateCueText = false
        });
        await model.StartCommand.ExecuteAsync(null);
        var report = model.LastReport;
        Assert.Equal("Succeeded", Assert.Single(report!.Entries).Status);
        Assert.False(model.StartCommand.CanExecute(null));
        await model.StartCommand.ExecuteAsync(null);
        Assert.Same(report, model.LastReport);
        model.ShowProgress = false;
        Assert.True(model.StartCommand.CanExecute(null));
    }

    [Fact]
    public async Task ValidationIsAReadOnlyOperationStartedWithStart()
    {
        string folder = TestMediaFixture.NewFolder();
        File.WriteAllText(Path.Combine(folder, "bad.bin"), "bad");
        var model = new MainViewModel(Settings()) { FolderPath = folder };
        model.SelectedOperation = model.Operations.Single(x => x.IsValidation);
        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal("Validate Karaoke Files", model.LastReport!.Operation);
        Assert.Equal("Damaged", Assert.Single(model.LastReport.Entries).Status);
        Assert.Equal("bad", File.ReadAllText(Path.Combine(folder, "bad.bin")));
        Assert.False(model.StartCommand.CanExecute(null));
    }

}
