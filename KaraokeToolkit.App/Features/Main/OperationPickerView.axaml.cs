using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace KaraokeToolkit.App.Features.Main;

public partial class OperationPickerView : UserControl
{
    public static readonly StyledProperty<Control?> SourcePanelProperty =
        AvaloniaProperty.Register<OperationPickerView, Control?>(nameof(SourcePanel));

    public Control? SourcePanel
    {
        get => GetValue(SourcePanelProperty);
        set => SetValue(SourcePanelProperty, value);
    }

    public OperationPickerView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, FindOperation, RoutingStrategies.Tunnel);
        CategoryList.AddHandler(KeyDownEvent, CategoryList_KeyDown, RoutingStrategies.Tunnel);
        OperationList.AddHandler(KeyDownEvent, OperationList_KeyDown, RoutingStrategies.Tunnel);
    }

    private void FindOperation(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.F || e.KeyModifiers != KeyModifiers.Control || !SearchBox.IsEnabled) return;
        SearchBox.Focus();
        SearchBox.SelectAll();
        e.Handled = true;
    }

    private void ClearSearch_Click(object? sender, RoutedEventArgs e) => SearchBox.Focus();

    private void Search_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is MainViewModel { IsSearching: true } model)
        {
            model.ClearSearchCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Down)
            e.Handled = FocusSelection(OperationList);
    }

    // Keep the arrow keys ready without showing a keyboard navigation outline at startup.
    internal void FocusSelectedCategory() => FocusSelection(CategoryList, NavigationMethod.Unspecified);

    private void Category_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is MainViewModel { IsBusy: false } model &&
            e.AddedItems.Count > 0 && e.AddedItems[0] is OperationSectionViewModel section)
            model.SelectedSection = section;
    }

    private void CategoryList_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Right && e.KeyModifiers == KeyModifiers.None)
            e.Handled = FocusSelection(OperationList);
    }

    private void OperationList_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.None)
            e.Handled = FocusSelection(CategoryList);
    }

    private static bool FocusSelection(ListBox list, NavigationMethod method = NavigationMethod.Directional)
    {
        list.UpdateLayout();
        if (!list.IsEnabled || list.ItemCount == 0) return false;
        if (list.SelectedIndex < 0) list.SelectedIndex = 0;
        if (list.SelectedItem is not { } selectedItem) return false;
        // A newly selected category may not have realised its operation rows yet.
        // Select before focusing, then allow layout to materialise the chosen row.
        list.UpdateLayout();
        list.ScrollIntoView(selectedItem);
        list.UpdateLayout();
        if (list.ContainerFromIndex(list.SelectedIndex)?.Focus(method) != true)
        {
            // Focus can return false even when a container exists. Keep keyboard
            // focus in the destination while waiting for its layout to complete.
            list.Focus(method);
            Dispatcher.UIThread.Post(() =>
            {
                if (list.IsEnabled && list.IsKeyboardFocusWithin)
                    list.ContainerFromIndex(list.SelectedIndex)?.Focus(method);
            }, DispatcherPriority.Loaded);
        }
        return true;
    }

    private void Operation_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // Clearing the other group's selection must not clear the shared operation.
        if (DataContext is MainViewModel { IsBusy: false } model &&
            e.AddedItems.Count > 0 && e.AddedItems[0] is ActionChoice choice)
            model.SelectedOperation = choice;
    }

}
