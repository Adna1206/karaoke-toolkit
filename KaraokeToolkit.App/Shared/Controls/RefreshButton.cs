using System;
using Avalonia.Controls;

namespace KaraokeToolkit.App.Shared.Controls;

/// <summary>Shared refresh action. The host supplies its command or click handler.</summary>
public sealed class RefreshButton : Button
{
    protected override Type StyleKeyOverride => typeof(Button);

    public RefreshButton() => Content = ButtonAction.Refresh;
}
