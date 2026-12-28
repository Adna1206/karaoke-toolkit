using System.Threading.Tasks;
using Avalonia.Controls;
using KaraokeToolkit.App.Shared;

namespace KaraokeToolkit.App.Features.Recipes.Dialogs;

internal static class UnsavedRecipeDialog
{
    internal static async Task<RecipeEditChoice> ShowAsync(Window owner, bool canSave)
    {
        var cancel = new Button { Content = ButtonAction.Cancel };
        var discard = new Button { Content = "Discard", Classes = { "destructive" } };
        var save = new Button { Content = ButtonAction.SaveRecipe, IsEnabled = canSave, Classes = { "accent" } };
        string message = canSave
            ? "Discarding will lose your unsaved recipe changes."
            : "This recipe cannot be saved yet. Choose Cancel to finish editing or Discard to lose your changes.";
        var dialog = PromptDialog.Create("Save recipe changes?", PromptDialog.Message(message), 480,
            DialogArtwork.Warning, true, cancel, discard, save);
        cancel.Click += (_, _) => dialog.Close(RecipeEditChoice.Cancel);
        discard.Click += (_, _) => dialog.Close(RecipeEditChoice.Discard);
        save.Click += (_, _) => dialog.Close(RecipeEditChoice.Save);
        dialog.Opened += (_, _) => cancel.Focus();
        return await ModalDialog.ShowAsync<RecipeEditChoice?>(dialog, owner) ?? RecipeEditChoice.Cancel;
    }
}
