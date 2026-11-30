using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.App.Shared;

namespace KaraokeToolkit.App.Shared.Previews;

public sealed partial class PreviewChoice : ObservableObject
{
    internal PreviewChoice(string key, int count, bool included, Action<PreviewChoice> changed)
    {
        Key = key;
        Count = count;
        this.included = included;
        this.changed = changed;
    }

    private readonly Action<PreviewChoice> changed;
    internal string Key { get; }
    internal int Count { get; }
    [ObservableProperty] private bool included;
    partial void OnIncludedChanged(bool value) => changed(this);
}

/// <summary>Shares an approval choice between rows that must run together.</summary>
public sealed partial class PreviewSelection : ObservableObject
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly HashSet<string> excluded = new(Paths);
    private Dictionary<string, PreviewChoice> choices = new(Paths);
    private bool changingSelection;
    private int count;

    public bool HasChoices => count > 0;
    public int SelectedCount { get; private set; }
    public bool HasExclusions => count != SelectedCount;
    public bool? AllIncluded => SelectedCount == 0 ? false : SelectedCount == count ? true : null;
    public string SelectionSummary => HasExclusions ? $"{SelectedCount:N0} selected" : "";
    internal event Action? Changed;

    internal void SetChoices(IEnumerable<string> keys)
    {
        choices = keys.GroupBy(key => key, Paths).ToDictionary(group => group.Key,
            group => new PreviewChoice(group.Key, group.Count(), !excluded.Contains(group.Key), UpdateChoice), Paths);
        count = choices.Values.Sum(choice => choice.Count);
        SelectedCount = choices.Values.Sum(choice => choice.Included ? choice.Count : 0);
        NotifySelection();
    }

    internal PreviewChoice Choice(string key) => choices[key];
    internal bool Includes(string key) => choices.TryGetValue(key, out var choice) && choice.Included;

    [RelayCommand]
    private void ToggleAll() => SetIncluded(choices.Values, AllIncluded != true);

    internal void SetIncluded(IEnumerable<PreviewChoice> items, bool include)
    {
        changingSelection = true;
        try
        {
            foreach (var choice in items) choice.Included = include;
        }
        finally
        {
            changingSelection = false;
            NotifySelection();
        }
    }

    private void UpdateChoice(PreviewChoice choice)
    {
        if (!choices.TryGetValue(choice.Key, out var current) || current != choice) return;
        if (choice.Included) excluded.Remove(choice.Key);
        else excluded.Add(choice.Key);
        SelectedCount += choice.Included ? choice.Count : -choice.Count;
        if (!changingSelection) NotifySelection();
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(HasChoices));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasExclusions));
        OnPropertyChanged(nameof(AllIncluded));
        OnPropertyChanged(nameof(SelectionSummary));
        Changed?.Invoke();
    }
}

public abstract class SelectablePreviewViewModel : ViewModelBase
{
    protected SelectablePreviewViewModel() => Selection.Changed += () => OnPropertyChanged(nameof(CanApply));

    public PreviewSelection Selection { get; } = new();
    public abstract bool CanApply { get; }
}
