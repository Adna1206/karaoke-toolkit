using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace KaraokeToolkit.App.Features.Main;

public partial class MainViewModel
{
    private ActionChoice[]? searchResults;
    private OperationSectionViewModel? previousSection;
    private string? previousOperationId;

    [ObservableProperty]
    public partial string OperationSearch { get; set; } = "";
    public bool IsSearching => searchResults != null;
    public bool NoSearchResults => searchResults is { Length: 0 };

    [RelayCommand]
    private void ClearSearch() => OperationSearch = "";

    partial void OnOperationSearchChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            if (!IsSearching)
            {
                previousSection = SelectedSection;
                previousOperationId = SelectedOperation?.Id;
            }
            UpdateSearchResults();
        }
        else if (IsSearching)
        {
            searchResults = null;
            var section = previousSection is { IsVisible: true } ? previousSection :
                VisibleSections.FirstOrDefault(s => s.Operations.Any(item => item.Id == previousOperationId))
                ?? VisibleSections.FirstOrDefault();
            if (SelectedSection == section)
                OnPropertyChanged(nameof(VisibleOperations));
            else
                SelectedSection = section;
            SelectedOperation = section?.Operations.FirstOrDefault(item => item.Id == previousOperationId)
                ?? section?.Operations.FirstOrDefault();
            previousSection = null;
            previousOperationId = null;
            NotifySearchChanged();
        }
    }

    private void UpdateSearchResults()
    {
        var terms = OperationSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        searchResults = VisibleSections.SelectMany(section => section.Operations).Distinct()
            .Where(item => terms.All(term => item.Label.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.ShortDescription.Contains(term, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (SelectedSection == null)
            OnPropertyChanged(nameof(VisibleOperations));
        else
            SelectedSection = null;
        // Never leave Start targeting a filtered-out operation.
        SelectedOperation = searchResults.FirstOrDefault(item => item.Id == SelectedOperation?.Id)
            ?? searchResults.FirstOrDefault();
        NotifySearchChanged();
    }

    private void NotifySearchChanged()
    {
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(NoSearchResults));
        OnPropertyChanged(nameof(SelectedSectionTitle));
    }
}
