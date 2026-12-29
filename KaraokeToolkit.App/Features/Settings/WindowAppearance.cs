using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using KaraokeToolkit.App.Shared.Controls;

namespace KaraokeToolkit.App.Features.Settings;

/// <summary>Applies desktop materials to existing and newly opened windows, including dialogs.</summary>
internal static class WindowAppearance
{
    private static ApplicationBackdrop current;

    internal static bool EffectsEnabled => AllowsEffects(current, SystemAllowsTransparency());

    internal static bool AllowsEffects(ApplicationBackdrop backdrop, bool systemEnabled) =>
        systemEnabled && backdrop is ApplicationBackdrop.Automatic or ApplicationBackdrop.Mica;

    private static bool SystemAllowsTransparency()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            // A compositor can report support for blur even when the user has opted out.
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            return false;
        }
    }

    public static void Initialize()
    {
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            window.PropertyChanged += OnWindowPropertyChanged;
            window.ActualThemeVariantChanged += (_, _) => UpdateBackground(window);
            Apply(window);
        });
    }

    public static void SetBackdrop(ApplicationBackdrop backdrop)
    {
        current = backdrop;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            foreach (var window in desktop.Windows) Apply(window);
    }

    public static void SetAccent(AccentPreference preference)
    {
        if (Application.Current is not { } app) return;
        var fluent = app.Styles.OfType<FluentTheme>().Single();
        app.Resources["AccentContentBrush"] = preference.UseDarkContent ? Brushes.Black : Brushes.White;
        foreach (var palette in fluent.Palettes.Values)
            palette.Accent = preference.Custom ?? default;
    }

    public static void SetTheme(ApplicationTheme preference)
    {
        if (Application.Current is not { } app) return;
        app.RequestedThemeVariant = preference switch
        {
            ApplicationTheme.Light => ThemeVariant.Light,
            ApplicationTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    internal static IReadOnlyList<WindowTransparencyLevel> Levels(ApplicationBackdrop backdrop, bool windows, bool windows11) =>
        !windows ? [WindowTransparencyLevel.None] : backdrop switch
        {
            ApplicationBackdrop.Automatic when windows11 => [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None],
            ApplicationBackdrop.Mica => [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None],
            _ => [WindowTransparencyLevel.None]
        };

    private static void Apply(Window window)
    {
        bool enabled = EffectsEnabled;
        window.TransparencyLevelHint = Levels(enabled ? current : ApplicationBackdrop.Solid,
            OperatingSystem.IsWindows(), OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000));
        UpdateBackground(window);
        PopupAppearance.Refresh(window.OpenedPopups, enabled);
    }

    private static void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is Window window && e.Property == TopLevel.ActualTransparencyLevelProperty)
            UpdateBackground(window);
    }

    private static void UpdateBackground(Window window)
    {
        // OS policies can suppress an effect even when the requested material is supported.
        window.TransparencyBackgroundFallback = new SolidColorBrush(
            window.ActualThemeVariant == ThemeVariant.Dark ? Color.Parse("#202020") : Color.Parse("#F3F3F3"));
        if (window.ActualTransparencyLevel == WindowTransparencyLevel.None)
            window.ClearValue(Window.BackgroundProperty);
        else if (window.ActualTransparencyLevel == WindowTransparencyLevel.Mica &&
                 window.TryFindResource("MicaTintBrush", window.ActualThemeVariant, out var tint) && tint is IBrush brush)
            window.Background = brush;
        else window.Background = Brushes.Transparent;
    }
}
