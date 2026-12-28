using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using KaraokeToolkit.App.Metadata;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.App.Features.Main.Dialogs;

internal static class InterruptedRunDialog
{
    public static async Task<(RecoveryJob Job, MainViewModel.RecoveryChoice Choice)> ShowAsync(
        Window owner, IReadOnlyList<RecoveryJob> jobs)
    {
        var selected = jobs[0];
        var choice = MainViewModel.RecoveryChoice.Later;
        var recover = new Button { Classes = { "processing" } };
        var later = new Button { Content = "Later" };
        var abandon = new Button { Content = "Abandon interrupted run…", Classes = { "destructive" } };
        var body = new StackPanel { Spacing = 10 };
        var detail = PromptDialog.Message("");
        var explanation = PromptDialog.Message("");
        if (jobs.Count > 1)
        {
            body.Children.Add(PromptDialog.Message("Choose a run to recover. You can return to the others later."));
            var list = new ListBox
            {
                MaxHeight = 216,
                SelectionMode = SelectionMode.AlwaysSelected,
                ItemsSource = jobs,
                // Virtualized rows briefly have no item while the list recycles them.
                ItemTemplate = new FuncDataTemplate<RecoveryJob>((job, _) => job == null ? null : RunRow(job)),
                SelectedIndex = 0
            };
            AutomationProperties.SetName(list, "Interrupted runs");
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedItem is RecoveryJob job)
                {
                    selected = job;
                    UpdateSelection();
                }
            };
            body.Children.Add(list);
        }
        body.Children.Add(new ScrollViewer
        {
            MaxHeight = 180,
            Content = new StackPanel { Spacing = 8, Children = { detail, explanation } }
        });
        UpdateSelection();
        var dialog = PromptDialog.Create(jobs.Count == 1 ? "Interrupted run found" : $"{jobs.Count} interrupted runs",
            body, jobs.Count == 1 ? 610 : 700, DialogArtwork.Recovery, false, later, abandon, recover);
        recover.Click += (_, _) => { choice = MainViewModel.RecoveryChoice.Resume; dialog.Close(); };
        later.Click += (_, _) => dialog.Close();
        abandon.Click += async (_, _) =>
        {
            if (await AbandonInterruptedRunDialog.ShowAsync(dialog, SelectedDetails()))
            {
                choice = MainViewModel.RecoveryChoice.Abandon;
                dialog.Close();
            }
        };
        dialog.Opened += (_, _) => later.Focus();
        await ModalDialog.ShowAsync(dialog, owner);
        return (selected, choice);

        string SelectedDetails() => $"{Title(selected)} · {Progress(selected)}\n{selected.Folder}" +
            (SameFolder() ? "\n" + selected.JournalPath : "");

        bool SameFolder() => jobs.Any(job => job != selected && string.Equals(job.Folder, selected.Folder,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

        void UpdateSelection()
        {
            recover.Content = ButtonAction.Recover with
            {
                Label = selected.ContinueBatchAfterRecovery ? "Recover and resume" : "Recover interrupted item"
            };
            recover.IsEnabled = selected.Problem == null;
            detail.IsVisible = jobs.Count == 1 || SameFolder();
            detail.Text = jobs.Count == 1 ? SelectedDetails() : selected.JournalPath;
            explanation.Text = selected.Problem ?? (selected.ContinueBatchAfterRecovery
                ? "Recovery checks your files before resuming and keeps completed work."
                : "Recovery handles the interrupted item if there is one. You can start a new run for the remaining items.");
        }
    }

    private static Grid RunRow(RecoveryJob job)
    {
        var title = new TextBlock { Text = Title(job), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        var folder = new TextBlock { Text = job.Folder, TextWrapping = TextWrapping.Wrap };
        var status = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (job.Problem != null)
            status.Children.Add(new PathIcon { Data = Geometry.Parse(DialogArtwork.Warning), Width = 16, Height = 16 });
        status.Children.Add(new TextBlock { Text = Progress(job) });
        Grid.SetColumn(status, 1);
        Grid.SetRow(folder, 1);
        Grid.SetColumnSpan(folder, 2);
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12,
            RowDefinitions = new RowDefinitions("Auto,Auto"), RowSpacing = 3,
            Children = { title, status, folder }
        };
        AutomationProperties.SetName(row, $"{title.Text}, {folder.Text}, {Progress(job)}");
        ToolTip.SetTip(row, job.JournalPath);
        return row;
    }

    private static string Title(RecoveryJob job) => job.Problem != null && job.Total == 0
        ? job.Kind == RecoveryKind.Conversion ? "Interrupted conversion" : "Interrupted workflow"
        : OperationDefinitions.All.FirstOrDefault(operation => operation.Id == job.Action)?.Label ?? job.Action;

    private static string Progress(RecoveryJob job)
    {
        if (job.Problem != null) return "Needs attention";
        string unit = job.Kind switch
        {
            RecoveryKind.Recipe => "recipe step",
            RecoveryKind.Tagging or RecoveryKind.AudioGain => "file",
            _ => "group"
        };
        return $"{job.Completed} of {job.Total} {unit}{(job.Total == 1 ? "" : "s")} recorded";
    }
}
