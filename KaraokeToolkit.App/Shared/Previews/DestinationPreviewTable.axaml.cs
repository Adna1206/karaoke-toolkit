using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace KaraokeToolkit.App.Shared.Previews;

public sealed partial class DestinationPreviewTable : UserControl
{
    public static FuncValueConverter<double, double> DestinationWidth { get; } = new(width => width * 0.42);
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
