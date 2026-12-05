using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.App.Shared;

namespace KaraokeToolkit.App.Shared.Previews;

public sealed partial class PreviewChoice : ObservableObject
{
    internal PreviewChoice(string key, int count, bool included, bool requiresApproval, Action<PreviewChoice> changed)
    {
        Key = key;
        Count = count;
        RequiresApproval = requiresApproval;
        this.included = included;
        this.changed = changed;
    }

    private readonly Action<PreviewChoice> changed;
    internal string Key { get; }
    internal int Count { get; }
    internal bool RequiresApproval { get; }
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
    private int readyCount;
    private int readySelectedCount;

    public bool HasChoices => readyCount > 0;
    public int SelectedCount { get; private set; }
    public bool HasExclusions => count != SelectedCount;
    public bool? AllIncluded => readySelectedCount == 0 ? false : readySelectedCount == readyCount ? true : null;
    public string SelectionSummary => HasExclusions ? $"{SelectedCount:N0} selected" : "";
    internal event Action? Changed;

    /// <summary>Opt-in choices reset to unchecked and stay outside the header checkbox.</summary>
    internal void SetChoices(IEnumerable<string> keys, IEnumerable<string>? optInKeys = null)
    {
        choices = keys.GroupBy(key => key, Paths).ToDictionary(group => group.Key,
            group => new PreviewChoice(group.Key, group.Count(), !excluded.Contains(group.Key), false, UpdateChoice), Paths);
        readyCount = choices.Values.Sum(choice => choice.Count);
        readySelectedCount = choices.Values.Sum(choice => choice.Included ? choice.Count : 0);
        if (optInKeys != null)
            foreach (var group in optInKeys.GroupBy(key => key, Paths))
                choices.Add(group.Key, new(group.Key, group.Count(), false, true, UpdateChoice));
        count = choices.Values.Sum(choice => choice.Count);
        SelectedCount = readySelectedCount;
        NotifySelection();
    }

    internal PreviewChoice Choice(string key) => choices[key];
    internal bool Includes(string key) => choices.TryGetValue(key, out var choice) && choice.Included;

    [RelayCommand]
    private void ToggleAll() => SetIncluded(choices.Values.Where(choice => !choice.RequiresApproval), AllIncluded != true);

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
        int delta = choice.Included ? choice.Count : -choice.Count;
        if (!choice.RequiresApproval)
        {
            if (choice.Included) excluded.Remove(choice.Key);
            else excluded.Add(choice.Key);
            readySelectedCount += delta;
        }
        SelectedCount += delta;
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
