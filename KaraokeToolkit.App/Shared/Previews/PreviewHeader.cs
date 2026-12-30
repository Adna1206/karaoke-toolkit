using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace KaraokeToolkit.App.Shared.Previews;

public sealed class PreviewHeader : Grid
{
    private double[]? widths;
    private double start;
    private int left, right;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Children.OfType<Divider>().Any()) return;
        for (int i = 1; i < ColumnDefinitions.Count; i++)
        {
            var divider = new Divider
            {
                Width = ColumnSpacing, Margin = new Thickness(-ColumnSpacing, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeWestEast),
                Child = new Border { Width = 1, Background = Brushes.Gray, Opacity = 0.65 }
            };
            SetColumn(divider, i);
            divider.IsVisible = ColumnDefinitions[i].Width.Value > 0;
            divider.PointerPressed += StartDrag;
            divider.PointerMoved += Drag;
            divider.PointerReleased += (_, args) => args.Pointer.Capture(null);
            divider.PointerCaptureLost += (_, _) => widths = null;
            Children.Add(divider);
        }
    }

    internal void SetOptionalWidth(int index, double width)
    {
        ColumnDefinitions[index].Width = new GridLength(width);
        foreach (var divider in Children.OfType<Divider>().Where(d => GetColumn(d) == index))
            divider.IsVisible = width > 0;
    }

    private sealed class Divider : Border;

    private void StartDrag(object? sender, PointerPressedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var divider = (Divider)sender!;
        right = GetColumn(divider);
        left = right - 1;
        while (left >= 0 && ColumnDefinitions[left].Width.Value == 0) left--;
        if (left < 0) return;
        start = args.GetPosition(this).X;
        // Avalonia includes ColumnSpacing in every ActualWidth, including the last.
        widths = ColumnDefinitions.Select(c => Math.Max(0, c.ActualWidth - ColumnSpacing)).ToArray();
        args.Pointer.Capture(divider);
        args.Handled = true;
    }

    private void Drag(object? sender, PointerEventArgs args)
    {
        if (widths == null || args.Pointer.Captured != sender) return;
        double delta = Math.Clamp(args.GetPosition(this).X - start,
            Math.Min(0, 36 - widths[left]), Math.Max(0, widths[right] - 36));
        // Keep the other columns stationary during the drag and proportional on window resize.
        for (int i = 0; i < widths.Length; i++)
        {
            if (widths[i] == 0) continue;
            double width = widths[i] + (i == left ? delta : i == right ? -delta : 0);
            ColumnDefinitions[i].Width = new GridLength(width, GridUnitType.Star);
        }
    }
}

public sealed class PreviewRowGrid : Grid
{
    private readonly List<IDisposable> bindings = [];

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (this.FindAncestorOfType<TableView>()?.Header is not PreviewHeader header) return;
        // Approval checkboxes occupy a separate fixed column before the data.
        int offset = ColumnDefinitions.Count - header.ColumnDefinitions.Count;
        for (int i = 0; i < header.ColumnDefinitions.Count; i++)
            bindings.Add(ColumnDefinitions[i + offset].Bind(ColumnDefinition.WidthProperty,
                new Binding(nameof(ColumnDefinition.Width)) { Source = header.ColumnDefinitions[i] }));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (var binding in bindings) binding.Dispose();
        bindings.Clear();
        base.OnDetachedFromVisualTree(e);
    }
}
