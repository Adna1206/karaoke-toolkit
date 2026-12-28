using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace KaraokeToolkit.App.Features.ZipRepack;

public sealed partial class ZipRepackPreviewView : UserControl
{
    private ZipRepackViewModel Model => (ZipRepackViewModel)DataContext!;
    private readonly Func<bool, bool, Task<bool>>? confirmBack;
    private readonly TaskCompletionSource<ZipRepackSubmission?> decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ZipRepackPreviewView() => InitializeComponent();

    internal ZipRepackPreviewView(ZipRepackViewModel model, Func<bool, bool, Task<bool>> confirmBack) : this()
    {
        this.confirmBack = confirmBack;
        DataContext = model;
    }

    internal void CancelPreview() => decision.TrySetResult(null);

    internal async Task<ZipRepackSubmission?> ReviewAsync()
    {
        var preview = Model.RefreshAsync();
        try
        {
            if (await Task.WhenAny(preview, decision.Task) == preview)
                await preview;
            return await decision.Task;
        }
        finally { Model.StopPreview(); }
    }

    private async void Back_Click(object? sender, RoutedEventArgs args)
    {
        if (confirmBack == null ? !Model.HasEdits : await confirmBack(Model.IsBusy, Model.HasEdits))
            CancelPreview();
    }

    private async void Apply_Click(object? sender, RoutedEventArgs args)
    {
        if (await Model.BuildSubmissionAsync() is { } submission) decision.TrySetResult(submission);
    }
}
