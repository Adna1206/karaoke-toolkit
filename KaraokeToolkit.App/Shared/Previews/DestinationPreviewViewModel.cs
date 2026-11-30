using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace KaraokeToolkit.App.Shared.Previews;

public abstract partial class DestinationPreviewViewModel : SelectablePreviewViewModel
{
    private bool expandedAll;

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(ToggleTreeExpansionCommand))]
    public partial IReadOnlyList<DestinationPreviewNode> Tree { get; private set; } = [];

    public string TreeExpansionLabel => expandedAll ? "Collapse all" : "Expand all";
    private bool CanToggleTreeExpansion => Tree.Any(node => node.Children.Count > 0);

    protected void SetTree(IReadOnlyList<DestinationPreviewNode> tree, IEnumerable<string> approvalKeys)
    {
        Selection.SetChoices(approvalKeys);
        foreach (var node in tree) node.SetApproval(Selection);
        Tree = tree;
        expandedAll = false;
        OnPropertyChanged(nameof(TreeExpansionLabel));
    }

    [RelayCommand(CanExecute = nameof(CanToggleTreeExpansion))]
    private void ToggleTreeExpansion()
    {
        expandedAll = !expandedAll;
        foreach (var node in Tree) node.SetExpanded(expandedAll);
        OnPropertyChanged(nameof(TreeExpansionLabel));
    }
}
