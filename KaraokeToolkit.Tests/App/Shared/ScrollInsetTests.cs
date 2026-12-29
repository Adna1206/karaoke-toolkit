using System.Globalization;
using Avalonia;
using Avalonia.Controls.Primitives;
using KaraokeToolkit.App.Shared.Controls;

namespace KaraokeToolkit.Tests.App.Shared;

public class ScrollInsetTests
{
    [Theory]
    [InlineData(0, true, true, ScrollBarVisibility.Auto, 0)]
    [InlineData(100, false, true, ScrollBarVisibility.Auto, 4)]
    [InlineData(100, true, true, ScrollBarVisibility.Auto, 16)]
    [InlineData(100, true, false, ScrollBarVisibility.Auto, 0)]
    [InlineData(100, true, true, ScrollBarVisibility.Disabled, 0)]
    [InlineData(100, true, true, ScrollBarVisibility.Hidden, 0)]
    [InlineData(0, true, true, ScrollBarVisibility.Visible, 16)]
    public void ReservesOnlyTheOverlayWidth(double range, bool expanded, bool autoHide,
        ScrollBarVisibility visibility, double expected)
    {
        var margin = ScrollInset.RightMargin.Convert([range, expanded, autoHide, visibility],
            typeof(Thickness), null, CultureInfo.InvariantCulture);
        Assert.Equal(new Thickness(0, 0, expected, 0), Assert.IsType<Thickness>(margin));
    }
}
