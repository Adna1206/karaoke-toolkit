using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace KaraokeToolkit.App.Shared.Controls;

/// <summary>Requests desktop blur only for native menu and dropdown hosts.</summary>
internal static class PopupAppearance
{
    public static void Initialize(Func<bool> effectsEnabled)
    {
        if (!OperatingSystem.IsWindows()) return;
        PopupRoot.ContentProperty.Changed.AddClassHandler<PopupRoot>((root, change) =>
        {
            if (change.OldValue is Control previous)
                previous.Classes.Remove("acrylicPopup");
            if (IsMenuSurface(root.Content)) Apply(root, effectsEnabled());
        });
        TopLevel.ActualTransparencyLevelProperty.Changed.AddClassHandler<PopupRoot>(
            (root, _) => UpdateTint(root.Content, root.ActualTransparencyLevel,
                root.TransparencyLevelHint.Contains(WindowTransparencyLevel.AcrylicBlur)));
    }

    // Fluent hosts the menu and combo popup borders directly. Context menus and
    // menu flyouts supply their own controls with a template-bound background.
    private static bool IsMenuSurface(object? content) => content is
        ContextMenu or MenuFlyoutPresenter or Border { TemplatedParent: MenuItem or ComboBox };

    public static void Refresh(IEnumerable<Popup> popups, bool enabled)
    {
        foreach (var popup in popups)
        {
            if (popup.Child is { } child && IsMenuSurface(child) && TopLevel.GetTopLevel(child) is PopupRoot root)
                Apply(root, enabled);
            Refresh(popup.OpenedPopups, enabled);
        }
    }

    // Transparent preserves Fluent's rounded corners around the opaque fallback.
    internal static IReadOnlyList<WindowTransparencyLevel> Levels(bool enabled) => enabled
        ? [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Transparent, WindowTransparencyLevel.None]
        : [WindowTransparencyLevel.Transparent, WindowTransparencyLevel.None];

    private static void Apply(PopupRoot root, bool enabled)
    {
        root.TransparencyLevelHint = Levels(enabled);
        UpdateTint(root.Content, root.ActualTransparencyLevel, enabled);
    }

    internal static void UpdateTint(object? content, WindowTransparencyLevel actual, bool enabled)
    {
        if (content is Control surface && IsMenuSurface(surface))
            surface.Classes.Set("acrylicPopup", enabled && actual == WindowTransparencyLevel.AcrylicBlur);
    }
}
