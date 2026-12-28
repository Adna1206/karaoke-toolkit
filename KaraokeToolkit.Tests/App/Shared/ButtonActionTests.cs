using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Shared.Controls;

namespace KaraokeToolkit.Tests.App.Shared;

public class ButtonActionTests
{
    [Fact]
    public void RefreshHasItsOwnIconAndAccessibleName()
    {
        var button = new RefreshButton();
        Assert.Same(ButtonAction.Refresh, button.Content);
        Assert.Equal("Refresh", ControlAutomationPeer.CreatePeerForElement(button)!.GetName());
        Assert.NotEqual(ButtonAction.Retry.Path, ButtonAction.Refresh.Path);
    }

    [Fact]
    public void AccessibleNameFollowsTheCurrentActionUnlessTheButtonHasMoreSpecificText()
    {
        var button = new Button { Content = ButtonAction.Pause };
        var peer = ControlAutomationPeer.CreatePeerForElement(button)!;
        Assert.Equal("Pause", peer.GetName());
        button.Content = ButtonAction.Resume;
        Assert.Equal("Resume", peer.GetName());

        button.Content = ButtonAction.Browse;
        AutomationProperties.SetName(button, "Browse for output folder");
        Assert.Equal("Browse for output folder", peer.GetName());
    }

    [Fact]
    public void UpdateAndRipReuseMenuArtworkAndRestartHasItsOwnAction()
    {
        Assert.Equal(DialogArtwork.Update, ButtonAction.Update.Path);
        Assert.Equal(DialogArtwork.DiscRip, ButtonAction.RipTracks.Path);
        Assert.NotEqual(ButtonAction.Update.Path, ButtonAction.RestartToUpdate.Path);
        var button = new Button { Content = ButtonAction.Update };
        var peer = ControlAutomationPeer.CreatePeerForElement(button)!;
        Assert.Equal("Update", peer.GetName());
        button.Content = ButtonAction.RestartToUpdate;
        Assert.Equal("Restart to update", peer.GetName());
    }

    [Fact]
    public void DismissalNavigationAndStoppingHaveDistinctIcons()
    {
        Assert.Same(ButtonAction.Cancel, SettingsDefinitions.Instance.Cancel.Action);
        Assert.Equal("Cancel", ButtonAction.Cancel.Label);
        Assert.Equal(ButtonAction.Cancel.Path, ButtonAction.CancelScan.Path);
        Assert.Equal(ButtonAction.Cancel.Path, ButtonAction.CancelDownload.Path);
        Assert.Equal("Cancel download", ButtonAction.CancelDownload.Label);
        Assert.Equal(ButtonAction.Stop.Path, ButtonAction.StopOperation.Path);
        Assert.Distinct(new[] { ButtonAction.Back.Path, ButtonAction.Cancel.Path, ButtonAction.Stop.Path, ButtonAction.Close.Path });
    }
}
