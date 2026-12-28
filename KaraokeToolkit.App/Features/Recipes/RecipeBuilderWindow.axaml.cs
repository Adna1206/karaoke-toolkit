using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using KaraokeToolkit.App.Features.Recipes.Dialogs;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.Core.Recipes;

namespace KaraokeToolkit.App.Features.Recipes;

public partial class RecipeBuilderWindow : Window
{
    public RecipeBuilderWindow()
    {
        InitializeComponent();
        Title = WindowTitles.For("Recipe Builder (Experimental)");
    }
    private RecipeBuilderViewModel Model => (RecipeBuilderViewModel)DataContext!;
    private bool confirmingClose;
    private bool closeApproved;

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || closeApproved || e.CloseReason == WindowCloseReason.OSShutdown ||
            DataContext is not RecipeBuilderViewModel { HasUnsavedChanges: true }) return;

        e.Cancel = true;
        if (confirmingClose) return;
        confirmingClose = true;
        // Wait until the original close event has returned before opening a modal.
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (!IsVisible || !await ConfirmEditsAsync()) return;
                closeApproved = true;
                Close();
            }
            finally { confirmingClose = closeApproved = false; }
        });
    }

    private Task<bool> ConfirmEditsAsync() =>
        Model.CanLeaveAsync(canSave => UnsavedRecipeDialog.ShowAsync(this, canSave));

    private async void New_Click(object? sender, RoutedEventArgs e)
    {
        if (await ConfirmEditsAsync()) Model.NewRecipeCommand.Execute(null);
    }

    private void OpenSavedRecipes_Click(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            ItemsSource = Model.SavedRecipes.Select(recipe =>
            {
                var item = new MenuItem { Header = recipe.Name };
                item.Click += async (_, _) =>
                {
                    if (!await ConfirmEditsAsync()) return;
                    // Reopening the current recipe must also reload discarded changes.
                    var saved = Model.SavedRecipes.Single(entry => entry.Id == recipe.Id);
                    if (Model.SelectedSavedRecipe == saved) Model.Load(saved);
                    else Model.SelectedSavedRecipe = saved;
                };
                return item;
            }).ToArray()
        };
        menu.ShowAt(RecipeNameField);
    }

    private void Save_Click(object? sender, RoutedEventArgs e) => Model.TrySave();
    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (Model.SelectedSavedRecipe is not { } recipe) return;
        try
        {
            if (await DeleteRecipeDialog.ShowAsync(this, recipe.Name))
            {
                Model.DeleteSavedRecipe(recipe.Id);
            }
        }
        catch (Exception error) { Model.SetStatus("Could not delete recipe: " + error.Message, StatusKind.Failure); }
    }
    private static FilePickerFileType RecipeFile => new("Karaoke Toolkit recipe") { Patterns = ["*.json"] };
    private async void Import_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await ModalDialog.RunAsync(this, () => StorageProvider.OpenFilePickerAsync(new() { Title = "Import Recipe", FileTypeFilter = [RecipeFile] }));
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            var imported = RecipeJson.Deserialize(await File.ReadAllTextAsync(path)) with { Id = Guid.NewGuid() };
            if (!IsVisible || !await ConfirmEditsAsync()) return;
            Model.Load(imported);
            Model.SelectedSavedRecipe = null;
            Model.SetStatus("Recipe imported. Save to keep it in your library.", StatusKind.Info);
        }
        catch (Exception error) { Model.SetStatus("Could not import recipe: " + error.Message, StatusKind.Failure); }
    }
    private async void Export_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            string json = RecipeJson.Serialize(Model.Definition());
            var file = await ModalDialog.RunAsync(this, () => StorageProvider.SaveFilePickerAsync(new() { Title = "Export Recipe", SuggestedFileName = "recipe.json", DefaultExtension = "json", FileTypeChoices = [RecipeFile] }));
            if (file?.TryGetLocalPath() is { } path) await File.WriteAllTextAsync(path, json);
        }
        catch (Exception error) { Model.SetStatus("Could not export recipe: " + error.Message, StatusKind.Failure); }
    }
    private async void Settings_Click(object? sender, RoutedEventArgs e)
    {
        if (Model.SelectedStep is not { } item) return;
        var window = new RecipeStepSettingsWindow(item.Step);
        await ModalDialog.ShowAsync(window, this);
        if (window.Result is { } step) Model.UpdateStep(item, step);
    }
}
