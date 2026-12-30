using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;

namespace KaraokeToolkit.App.Shared.Previews;

public sealed partial class DestinationPreviewTable : UserControl
{
    public static readonly StyledProperty<double> DestinationWidthProperty =
        AvaloniaProperty.Register<DestinationPreviewTable, double>(nameof(DestinationWidth));
    public double DestinationWidth => GetValue(DestinationWidthProperty);

    // Tree indentation varies by depth. Anchor every destination to the right edge.
    private void DestinationSizeChanged(object? sender, SizeChangedEventArgs args) =>
        SetValue(DestinationWidthProperty, args.NewSize.Width);

    public static readonly StyledProperty<PreviewSelection?> SelectionProperty =
        AvaloniaProperty.Register<DestinationPreviewTable, PreviewSelection?>(nameof(Selection));
    public static readonly StyledProperty<IReadOnlyList<DestinationPreviewNode>?> NodesProperty =
        AvaloniaProperty.Register<DestinationPreviewTable, IReadOnlyList<DestinationPreviewNode>?>(nameof(Nodes));
    public static readonly StyledProperty<bool> ShowSourceColumnProperty =
        AvaloniaProperty.Register<DestinationPreviewTable, bool>(nameof(ShowSourceColumn));

    public PreviewSelection? Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }
    public IReadOnlyList<DestinationPreviewNode>? Nodes { get => GetValue(NodesProperty); set => SetValue(NodesProperty, value); }
    public bool ShowSourceColumn { get => GetValue(ShowSourceColumnProperty); set => SetValue(ShowSourceColumnProperty, value); }

    public DestinationPreviewTable() => InitializeComponent();
}
