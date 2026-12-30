using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using KaraokeToolkit.App.Shared.Previews;

namespace KaraokeToolkit.App.Features.AudioTempo;

public sealed partial class TempoPreviewTable : UserControl
{
    public static readonly StyledProperty<IReadOnlyList<TempoPreviewRow>?> ItemsProperty =
        AvaloniaProperty.Register<TempoPreviewTable, IReadOnlyList<TempoPreviewRow>?>(nameof(Items));
    public static readonly StyledProperty<PreviewSelection?> SelectionProperty =
        AvaloniaProperty.Register<TempoPreviewTable, PreviewSelection?>(nameof(Selection));
    public static readonly StyledProperty<string> TableNameProperty =
        AvaloniaProperty.Register<TempoPreviewTable, string>(nameof(TableName), "");
    public static readonly StyledProperty<bool> HasAudioGraphicsProperty =
        AvaloniaProperty.Register<TempoPreviewTable, bool>(nameof(HasAudioGraphics));
    public bool HasAudioGraphics { get => GetValue(HasAudioGraphicsProperty); set => SetValue(HasAudioGraphicsProperty, value); }
    public static readonly StyledProperty<bool> ShowTimingDetailsProperty =
        AvaloniaProperty.Register<TempoPreviewTable, bool>(nameof(ShowTimingDetails));

    public IReadOnlyList<TempoPreviewRow>? Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public PreviewSelection? Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }
    public string TableName { get => GetValue(TableNameProperty); set => SetValue(TableNameProperty, value); }
    public bool ShowTimingDetails { get => GetValue(ShowTimingDetailsProperty); set => SetValue(ShowTimingDetailsProperty, value); }

    public TempoPreviewTable() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == HasAudioGraphicsProperty)
            Columns.SetOptionalWidth(4, HasAudioGraphics ? 52 : 0);
        if (change.Property == ShowTimingDetailsProperty)
        {
            Columns.SetOptionalWidth(5, ShowTimingDetails ? 60 : 0);
            Columns.SetOptionalWidth(6, ShowTimingDetails ? 60 : 0);
        }
    }
}
