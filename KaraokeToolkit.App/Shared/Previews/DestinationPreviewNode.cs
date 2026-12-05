using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace KaraokeToolkit.App.Shared.Previews;

public sealed partial class DestinationPreviewNode(string label, string detail, IReadOnlyList<DestinationPreviewNode> children,
    string destination, string? approvalKey = null, string? memberChanges = null) : ObservableObject
{
    public string Label { get; } = label;
    public string Detail { get; } = detail;
    public string? Destination { get; } = approvalKey == null ? null : destination;
    public string Tooltip { get; } = approvalKey == null ? destination : $"From {detail}\nTo {destination}";
    public string? MemberChanges { get; } = memberChanges;
    public IReadOnlyList<DestinationPreviewNode> Children { get; } = children;
    public PreviewChoice? Approval { get; private set; }
    private PreviewSelection? selection;
    private DestinationPreviewNode? parent;
    private int approvalRows;
    private int includedRows;
    public bool? ApprovalState => includedRows == 0 ? false : includedRows == approvalRows ? true : null;
    [ObservableProperty] public partial bool IsExpanded { get; set; }

    internal void SetExpanded(bool expanded)
    {
        IsExpanded = expanded && Children.Count > 0;
        foreach (var child in Children)
            child.SetExpanded(expanded);
    }

    internal void SetApproval(PreviewSelection selection, DestinationPreviewNode? parent = null)
    {
        this.selection = selection;
        this.parent = parent;
        if (approvalKey != null)
        {
            Approval = selection.Choice(approvalKey);
            approvalRows = 1;
            includedRows = Approval.Included ? 1 : 0;
            Approval.PropertyChanged += OnApprovalChanged;
        }
        foreach (var child in Children)
        {
            child.SetApproval(selection, this);
            approvalRows += child.approvalRows;
            includedRows += child.includedRows;
        }
    }

    [RelayCommand]
    private void ToggleApproval() => selection?.SetIncluded(Choices(), ApprovalState != true);

    private IEnumerable<PreviewChoice> Choices()
    {
        if (Approval is { } approval) yield return approval;
        foreach (var child in Children)
            foreach (var choice in child.Choices())
                yield return choice;
    }

    private void OnApprovalChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PreviewChoice.Included))
            UpdateIncludedRows(Approval!.Included ? 1 : -1);
    }

    private void UpdateIncludedRows(int change)
    {
        bool? previous = ApprovalState;
        includedRows += change;
        if (ApprovalState != previous) OnPropertyChanged(nameof(ApprovalState));
        parent?.UpdateIncludedRows(change);
    }
}

internal sealed record DestinationPreviewItem(string Source, string Destination, string Root, bool WholeFolder,
    string ApprovalKey, string? MemberChanges = null);

internal static class DestinationPreview
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static IReadOnlyList<DestinationPreviewNode> Build(IEnumerable<DestinationPreviewItem> items, CancellationToken token,
        bool groupBySource = false, bool groupSiblingRoots = false)
    {
        var roots = items.GroupBy(item => item.Root, Paths).ToArray();
        var parentGroups = groupSiblingRoots ? roots.ToLookup(root => Path.GetDirectoryName(root.Key), Paths) : null;
        var sections = roots.GroupBy(root =>
        {
            string? parent = parentGroups == null ? null : Path.GetDirectoryName(root.Key);
            return parent != null && parentGroups![parent].Skip(1).Any() ? parent : root.Key;
        }, Paths).OrderBy(section => section.Key, Paths).ToArray();
        if (sections.Length == 1) return BuildRoot(sections[0].SelectMany(root => root), sections[0].Key);
        return sections.Select(section => new DestinationPreviewNode(
            $"{section.Key} ({section.Sum(root => root.Count())})", section.Key,
            BuildRoot(section.SelectMany(root => root), section.Key), section.Key)).ToArray();

        IReadOnlyList<DestinationPreviewNode> BuildRoot(IEnumerable<DestinationPreviewItem> section, string root)
        {
            var entries = section.Select(item =>
            {
                token.ThrowIfCancellationRequested();
                string path = groupBySource ? item.Source : item.Destination;
                return (Item: item, Parts: Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar));
            }).ToArray();
            return BuildLevel(entries, 0, root);
        }

        IReadOnlyList<DestinationPreviewNode> BuildLevel(
            IEnumerable<(DestinationPreviewItem Item, string[] Parts)> level, int index, string parent)
        {
            token.ThrowIfCancellationRequested();
            var nodes = new List<DestinationPreviewNode>();
            foreach (var group in level.GroupBy(row => row.Parts[index], Paths).OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                string path = Path.Combine(parent, group.Key);
                var descendants = group.Where(row => row.Parts.Length > index + 1).ToArray();
                if (descendants.Length > 0)
                    nodes.Add(new($"{group.Key} ({descendants.Length})", group.Key, BuildLevel(descendants, index + 1, path), path));
                foreach (var leaf in group.Where(row => row.Parts.Length == index + 1))
                {
                    string label = leaf.Item.WholeFolder ? $"{group.Key} (whole folder)" : group.Key;
                    nodes.Add(new(label, leaf.Item.Source, [], leaf.Item.Destination, leaf.Item.ApprovalKey, leaf.Item.MemberChanges));
                }
            }
            return nodes;
        }
    }
}
