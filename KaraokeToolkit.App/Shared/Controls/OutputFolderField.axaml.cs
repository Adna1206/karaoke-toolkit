using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace KaraokeToolkit.App.Shared.Controls;

public sealed partial class OutputFolderField : UserControl
{
    public static readonly StyledProperty<string?> FolderLabelProperty =
        AvaloniaProperty.Register<OutputFolderField, string?>(nameof(FolderLabel));
    public static readonly StyledProperty<bool> CanResetProperty =
        AvaloniaProperty.Register<OutputFolderField, bool>(nameof(CanReset));

    public string? FolderLabel { get => GetValue(FolderLabelProperty); set => SetValue(FolderLabelProperty, value); }
    public bool CanReset { get => GetValue(CanResetProperty); set => SetValue(CanResetProperty, value); }

    public event EventHandler<RoutedEventArgs>? Browse;
    public event EventHandler<RoutedEventArgs>? Reset;

    public OutputFolderField() => InitializeComponent();

    private void OnBrowse(object? sender, RoutedEventArgs args) => Browse?.Invoke(this, args);
    private void OnReset(object? sender, RoutedEventArgs args) => Reset?.Invoke(this, args);
}
