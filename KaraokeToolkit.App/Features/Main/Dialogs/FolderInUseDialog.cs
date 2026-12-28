using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using KaraokeToolkit.App.Shared;

namespace KaraokeToolkit.App.Features.Main.Dialogs;

internal static class FolderInUseDialog
{
    internal static Task ShowAsync(Window owner, string folder)
    {
        var close = new Button { Content = ButtonAction.Close, Classes = { "accent" } };
        var path = PromptDialog.Message(folder);
        path.FontWeight = FontWeight.SemiBold;
        var body = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                PromptDialog.Message("Another operation is using this folder or one of its subfolders."),
                new ScrollViewer { Content = path, MaxHeight = 130 },
                PromptDialog.Message("Finish or stop the other operation, or choose a different folder. Paused runs still hold their folders.")
            }
        };
        var dialog = PromptDialog.Create("Folder in use", body, 560, DialogArtwork.Warning, false, close);
        close.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => close.Focus();
        return ModalDialog.ShowAsync(dialog, owner);
    }
}
