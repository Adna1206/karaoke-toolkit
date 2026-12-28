using System.Threading.Tasks;
using Avalonia.Controls;

namespace KaraokeToolkit.App.Shared;

internal static class BusyOperationDialog
{
    internal static async Task<bool> ShowAsync(Window owner, string action, bool canCancel, bool isPreview = false)
    {
        var model = owner.DataContext as IBusyViewModel;
        bool paused = !isPreview && canCancel && model?.RunProgress?.IsPaused == true;
        var interrupt = isPreview ? ButtonAction.Cancel : model?.InterruptAction ?? ButtonAction.Cancel;
        var stay = new Button { Content = paused ? "Keep paused" : "Keep working" };
        var leave = new Button
        {
            Content = canCancel
                ? interrupt with { Label = $"{interrupt.Label} and {action.ToLowerInvariant()}" }
                : $"{action} when finished",
            Classes = { canCancel ? "destructive" : "accent" }
        };
        string message;
        if (isPreview) message = "The preview will stop and any preview edits will be discarded.";
        else if (paused) message = "Stopping ends this run. Completed changes are kept.";
        else if (canCancel && interrupt == ButtonAction.Stop) message = "The current operation will stop at a safe point. Completed changes are kept.";
        else if (canCancel) message = "The current operation will be cancelled.";
        else message = action == "Go back"
            ? "The current operation will finish before you return to the operation list."
            : "The current operation will finish before this window closes.";
        string title = paused ? $"{action} while processing is paused?" : $"{action} while an operation is running?";
        var dialog = PromptDialog.Create(title, PromptDialog.Message(message), 480,
            DialogArtwork.Warning, canCancel, stay, leave);
        stay.Click += (_, _) => dialog.Close(false);
        leave.Click += (_, _) => dialog.Close(true);
        dialog.Opened += (_, _) => stay.Focus();
        return await ModalDialog.ShowAsync<bool?>(dialog, owner) == true;
    }
}
