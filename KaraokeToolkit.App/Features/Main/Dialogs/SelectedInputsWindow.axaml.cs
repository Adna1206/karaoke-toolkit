using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace KaraokeToolkit.App.Features.Main.Dialogs;

public partial class SelectedInputsWindow : Window
{
    private readonly HashSet<string> removed = [];

    public SelectedInputsWindow() => InitializeComponent();

    internal SelectedInputsWindow(string[] inputs) : this() => Paths.ItemsSource = inputs;

    private void Paths_SelectionChanged(object? sender, SelectionChangedEventArgs e)
        => RemoveButton.IsEnabled = Paths.SelectedIndex >= 0;

    private void Remove_Click(object? sender, RoutedEventArgs e)
    {
        removed.UnionWith(Paths.SelectedItems!.Cast<string>());
        Paths.ItemsSource = Paths.Items.Cast<string>().Where(path => !removed.Contains(path)).ToArray();
        Paths.UnselectAll();
        ApplyButton.IsEnabled = removed.Count > 0;
    }

    private void Apply_Click(object? sender, RoutedEventArgs e) => Close(removed.ToArray());
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
