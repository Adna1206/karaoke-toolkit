using System;
using Avalonia.Media;

namespace KaraokeToolkit.App.Features.Settings;

/// <summary>An absent colour follows the platform accent in both themes.</summary>
public readonly record struct AccentPreference(Color? Custom)
{
    public string? Hex => Custom is { } c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : null;

    // Choose whichever of black or white has higher contrast against the opaque fill.
    internal bool UseDarkContent => Custom is { } c &&
        0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B) > Math.Sqrt(0.0525) - 0.05;

    private static double Linear(byte channel)
    {
        double value = channel / 255d;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    internal static AccentPreference Parse(string? value) =>
        value is { Length: 7 } && value[0] == '#' && Color.TryParse(value, out var colour)
            ? new(colour) : default;
}
