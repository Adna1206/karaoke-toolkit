using Avalonia.Controls;
using KaraokeToolkit.App.Shared.Controls;

namespace KaraokeToolkit.Tests.App.Shared;

public class PopupAppearanceTests
{
    [Fact]
    public void MenusFollowActualBlurAndReturnToFluentWhenItIsLost()
    {
        foreach (Control surface in new Control[] { new ContextMenu(), new MenuFlyoutPresenter() })
        {
            foreach (var fallback in new[] { WindowTransparencyLevel.Transparent, WindowTransparencyLevel.None })
            {
                PopupAppearance.UpdateTint(surface, WindowTransparencyLevel.AcrylicBlur, enabled: true);
                Assert.Contains("acrylicPopup", surface.Classes);
                PopupAppearance.UpdateTint(surface, fallback, enabled: true);
                Assert.DoesNotContain("acrylicPopup", surface.Classes);
            }
        }
    }

    [Fact]
    public void UnrelatedPopupContentAndClosedControlsKeepTheirOwnStyles()
    {
        foreach (Control control in new Control[] { new Border(), new ToolTip(), new MenuItem(), new ComboBox() })
        {
            PopupAppearance.UpdateTint(control, WindowTransparencyLevel.AcrylicBlur, enabled: true);
            Assert.DoesNotContain("acrylicPopup", control.Classes);
        }
    }

    [Fact]
    public void DisablingEffectsRemovesTintEvenBeforeTheHostDropsBlur()
    {
        var menu = new ContextMenu();
        Assert.Equal(WindowTransparencyLevel.AcrylicBlur, PopupAppearance.Levels(true).First());
        PopupAppearance.UpdateTint(menu, WindowTransparencyLevel.AcrylicBlur, enabled: true);
        Assert.Contains("acrylicPopup", menu.Classes);

        Assert.DoesNotContain(WindowTransparencyLevel.AcrylicBlur, PopupAppearance.Levels(false));
        PopupAppearance.UpdateTint(menu, WindowTransparencyLevel.AcrylicBlur, enabled: false);
        Assert.DoesNotContain("acrylicPopup", menu.Classes);
    }
}
