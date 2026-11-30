using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace KaraokeToolkit.App.Features.Flattening;

public sealed partial class FlattenPreviewView : UserControl
{
    private FlattenViewModel Model => (FlattenViewModel)DataContext!;
    private readonly Func<bool, bool, Task<bool>>? confirmBack;
    private readonly TaskCompletionSource<FlattenSubmission?> decision = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FlattenPreviewView() => InitializeComponent();

    internal FlattenPreviewView(FlattenViewModel model, Func<bool, bool, Task<bool>> confirmBack) : this()
    {
        this.confirmBack = confirmBack;
        DataContext = model;
    }

    internal void CancelPreview() => decision.TrySetResult(null);

    internal async Task<FlattenSubmission?> ReviewAsync()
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

    private void Apply_Click(object? sender, RoutedEventArgs args)
    {
        if (Model.BuildSubmission() is { } submission) decision.TrySetResult(submission);
    }
}
