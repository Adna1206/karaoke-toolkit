using Avalonia.Controls;
using KaraokeToolkit.App.Features.Main;
using KaraokeToolkit.App.Features.Settings;

namespace KaraokeToolkit.Tests.App.Settings;

public class AppearanceTests
{
    [Fact]
    public void AccentPreviewTracksOnlyAppliedColoursAndResetRemovesTheOverride()
    {
        string path = Path.Combine(TestMediaFixture.NewFolder(), "settings.xml");
        var main = new MainViewModel(path);
        Assert.Null(main.Accent.Custom);
        var draft = new SettingsViewModel(main.Options);
        bool Apply() => draft.Apply((options, policy, theme, validate, ignoreThe, bitrates, material) =>
            main.SaveOptions(options, policy, theme, validate, ignoreThe, bitrates, material, false, accent: draft.Accent));

        draft.AccentMode = 1;
        draft.CustomColour = Avalonia.Media.Color.FromRgb(0, 0x91, 0xAE);
        Assert.True(draft.HasChanges);
        Assert.Null(draft.AppliedAccent.Custom);
        Assert.True(Apply(), draft.Error);
        Assert.False(draft.HasChanges);
        Assert.Equal("#0091AE", draft.AppliedAccent.Hex);
        main.SaveOptions(main.Options);
        Assert.Equal(draft.Accent, new MainViewModel(path).Accent);

        draft.CustomColour = Avalonia.Media.Colors.Purple;
        Assert.False(draft.Apply((_, _, _, _) => throw new IOException()));
        Assert.Equal(main.Accent, draft.AppliedAccent);
        draft.ResetToDefaults();
        Assert.True(draft.HasChanges);
        Assert.Null(draft.Accent.Custom);
        Assert.True(Apply(), draft.Error);
        Assert.DoesNotContain("AccentColour", File.ReadAllText(path));
        Assert.Null(new MainViewModel(path).Accent.Custom);
    }

    [Theory]
    [InlineData("#FFFF00", true)]
    [InlineData("#FFFFFF", true)]
    [InlineData("#0000FF", false)]
    [InlineData("#000000", false)]
    public void AccentContentContrastsWithTheCustomFill(string value, bool useDarkContent) =>
        Assert.Equal(useDarkContent, AccentPreference.Parse(value).UseDarkContent);

    [Theory]
    [InlineData("red")]
    [InlineData("#00555555")]
    [InlineData("#12XXXX")]
    public void InvalidAccentUsesSystem(string value) =>
        Assert.Null(AccentPreference.Parse(value).Custom);

    [Theory]
    [InlineData(ApplicationBackdrop.Automatic)]
    [InlineData(ApplicationBackdrop.Solid)]
    [InlineData(ApplicationBackdrop.Mica)]
    public void ApplyPersistsBothPreferencesAndNotifiesOnlyAfterSaving(ApplicationBackdrop backdrop)
    {
        string path = Path.Combine(TestMediaFixture.NewFolder(), "settings.xml");
        var main = new MainViewModel(path);
        var draft = new SettingsViewModel(main.Options) { Backdrop = (int)backdrop, Theme = (int)ApplicationTheme.Dark };
        ApplicationBackdrop? notified = null;
        main.BackdropChanged += value => notified = value;
        Assert.Null(notified);
        Assert.True(draft.Apply((options, policy, theme, validate, ignoreThe, bitrates, material) =>
            main.SaveOptions(options, policy, theme, validate, ignoreThe, bitrates, material)));
        Assert.Equal(backdrop, notified);
        Assert.False(draft.HasChanges);
        // Other presentation writes must preserve the applied material.
        main.RememberOptionsWindow(new(900, 700), 0);
        main.SaveOptions(main.Options);
        var reopened = new MainViewModel(path);
        Assert.Equal(backdrop, reopened.Backdrop);
        Assert.Equal(ApplicationTheme.Dark, reopened.Theme);
    }

    [Fact]
    public void ResetStagesAutomaticAndInvalidMaterialCannotBeSaved()
    {
        var model = new SettingsViewModel(new()) { Backdrop = (int)ApplicationBackdrop.Solid };
        model.MarkApplied();
        model.ResetToDefaults();
        Assert.Equal((int)ApplicationBackdrop.Automatic, model.Backdrop);
        Assert.True(model.HasChanges);
        model.Backdrop = 99;
        bool called = false;
        Assert.False(model.Apply((_, _, _, _, _, _, _) => called = true));
        Assert.False(called);
    }

    [Fact]
    public void MissingPreferenceDefaultsAndInvalidWriteIsAtomic()
    {
        string path = Path.Combine(TestMediaFixture.NewFolder(), "settings.xml");
        var store = new ApplicationSettingsStore(path);
        Assert.Equal(ApplicationBackdrop.Automatic, store.LoadBackdrop());
        store.Save(new(), theme: ApplicationTheme.Light);
        Assert.Equal(ApplicationBackdrop.Automatic, store.LoadBackdrop());
        string original = File.ReadAllText(path);
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(new(), backdrop: (ApplicationBackdrop)99));
        Assert.Equal(original, File.ReadAllText(path));
    }

    [Theory]
    [InlineData(ApplicationBackdrop.Automatic)]
    [InlineData(ApplicationBackdrop.Solid)]
    [InlineData(ApplicationBackdrop.Mica)]
    public void UnsupportedPlatformsAlwaysUseSolid(ApplicationBackdrop backdrop)
    {
        Assert.Equal([WindowTransparencyLevel.None], WindowAppearance.Levels(backdrop, windows: false, windows11: false));
    }

    [Fact]
    public void AutomaticAndMicaFallBackDirectlyToSolid()
    {
        Assert.Equal([WindowTransparencyLevel.Mica, WindowTransparencyLevel.None],
            WindowAppearance.Levels(ApplicationBackdrop.Automatic, windows: true, windows11: true));
        Assert.Equal([WindowTransparencyLevel.None], WindowAppearance.Levels(ApplicationBackdrop.Automatic, windows: true, windows11: false));
        Assert.Equal([WindowTransparencyLevel.Mica, WindowTransparencyLevel.None],
            WindowAppearance.Levels(ApplicationBackdrop.Mica, windows: true, windows11: true));
        Assert.Equal([WindowTransparencyLevel.None], WindowAppearance.Levels(ApplicationBackdrop.Solid, windows: true, windows11: true));
    }

    [Fact]
    public void BackdropChoicesMatchThePersistedNamesAndSelectionIndices()
    {
        var choices = new SettingsViewModel(new()).Backdrops;
        Assert.Equal(["Automatic", "Solid", "Mica"], choices);
        Assert.Equal(Enum.GetNames<ApplicationBackdrop>(), choices);
    }

    [Theory]
    [InlineData(ApplicationBackdrop.Automatic, true)]
    [InlineData(ApplicationBackdrop.Mica, true)]
    [InlineData(ApplicationBackdrop.Solid, false)]
    public void WindowsAndMenusRespectBothTransparencyPreferences(ApplicationBackdrop backdrop, bool expected)
    {
        Assert.Equal(expected, WindowAppearance.AllowsEffects(backdrop, systemEnabled: true));
        Assert.False(WindowAppearance.AllowsEffects(backdrop, systemEnabled: false));
    }

    [Fact]
    public void RemovedBackdropDefaultsToAutomaticWithoutChangingTheme()
    {
        string path = Path.Combine(TestMediaFixture.NewFolder(), "settings.xml");
        var store = new ApplicationSettingsStore(path);
        store.Save(new(), theme: ApplicationTheme.Light, backdrop: ApplicationBackdrop.Mica);
        var document = System.Xml.Linq.XDocument.Load(path);
        document.Descendants("Backdrop").Single().Value = "Acrylic";
        document.Save(path);

        Assert.Equal(ApplicationBackdrop.Automatic, store.LoadBackdrop());
        Assert.Equal(ApplicationTheme.Light, store.LoadTheme());
        Assert.Throws<ArgumentOutOfRangeException>(() => store.Save(new(), backdrop: (ApplicationBackdrop)3));
    }
}
