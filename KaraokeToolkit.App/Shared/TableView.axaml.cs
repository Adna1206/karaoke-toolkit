using Avalonia;
using Avalonia.Controls;
using KaraokeToolkit.App.Shared.Previews;

namespace KaraokeToolkit.App.Shared;

/// <summary>Shared table frame and row styling for lists and trees.</summary>
public sealed partial class TableView : UserControl
{
    public static readonly StyledProperty<Control?> HeaderProperty =
        AvaloniaProperty.Register<TableView, Control?>(nameof(Header));
    public static readonly StyledProperty<Control?> RowsProperty =
        AvaloniaProperty.Register<TableView, Control?>(nameof(Rows));
    public static readonly StyledProperty<PreviewSelection?> SelectionProperty =
        AvaloniaProperty.Register<TableView, PreviewSelection?>(nameof(Selection));

    public Control? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Control? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public PreviewSelection? Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }

    public TableView() => InitializeComponent();
}
