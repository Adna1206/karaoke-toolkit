using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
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
    public static readonly StyledProperty<bool> ReserveSelectionSpaceProperty =
        AvaloniaProperty.Register<TableView, bool>(nameof(ReserveSelectionSpace));

    public Control? Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Control? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }
    public PreviewSelection? Selection { get => GetValue(SelectionProperty); set => SetValue(SelectionProperty, value); }
    public bool ReserveSelectionSpace { get => GetValue(ReserveSelectionSpaceProperty); set => SetValue(ReserveSelectionSpaceProperty, value); }

    private IDisposable? headerWidth;

    public TableView() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        // Match both the animated overlay inset and the permanent column when auto-hide is off.
        if (Rows?.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault() is { } viewport)
            headerWidth = HeaderColumns.Bind(WidthProperty, new Binding("Bounds.Width") { Source = viewport });
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        headerWidth?.Dispose();
        headerWidth = null;
        base.OnUnloaded(e);
    }
}
