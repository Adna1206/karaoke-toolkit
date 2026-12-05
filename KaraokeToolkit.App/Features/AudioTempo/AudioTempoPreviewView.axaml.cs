using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.App.Features.AudioTempo;

public sealed partial class AudioTempoPreviewView : UserControl
{
    private readonly TaskCompletionSource<AudioGainPlan?> decision = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Func<bool, bool, Task<bool>>? confirmBack;
    private readonly Func<Task<string?>>? chooseFolder;
    private AudioTempoViewModel Model => (AudioTempoViewModel)DataContext!;

    public AudioTempoPreviewView() => InitializeComponent();

    internal AudioTempoPreviewView(AudioTempoViewModel model, Func<bool, bool, Task<bool>> confirmBack,
        Func<Task<string?>> chooseFolder) : this()
    {
        DataContext = model;
        this.confirmBack = confirmBack;
        this.chooseFolder = chooseFolder;
    }

    internal void CancelPreview() => decision.TrySetResult(null);

    internal async Task<AudioGainPlan?> ReviewAsync()
    {
        var preview = Model.RefreshAsync();
        try
        {
            if (await Task.WhenAny(preview, decision.Task) == preview) await preview;
            return await decision.Task;
        }
        finally { Model.StopPreview(); }
    }

    private async void Back_Click(object? sender, RoutedEventArgs args)
    {
        if (confirmBack == null || await confirmBack(Model.IsBusy, Model.HasEdits)) CancelPreview();
    }

    private async void Browse_Click(object? sender, RoutedEventArgs args)
    {
        if (chooseFolder != null && await chooseFolder() is { } path) Model.OutputFolder = path;
    }

    private void Apply_Click(object? sender, RoutedEventArgs args)
    {
        if (Model.BuildPlan() is { } plan) decision.TrySetResult(plan);
    }

    private void UseInputFolders_Click(object? sender, RoutedEventArgs args) => Model.OutputFolder = null;
}
