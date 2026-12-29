using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Data.Converters;

namespace KaraokeToolkit.App.Shared.Controls;

internal static class ScrollInset
{
    // Fluent reserves its own column when auto-hide is disabled.
    public static readonly FuncMultiValueConverter<object, Thickness> RightMargin =
        new((IReadOnlyList<object?> values) => values switch
        {
            [double range, bool expanded, true, ScrollBarVisibility.Auto] when range > 0 => Margin(expanded),
            [_, bool expanded, true, ScrollBarVisibility.Visible] => Margin(expanded),
            _ => default
        });

    private static Thickness Margin(bool expanded) => new(0, 0, expanded ? 16 : 4, 0);
}
