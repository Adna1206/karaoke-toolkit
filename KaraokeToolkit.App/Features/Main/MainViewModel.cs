using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.App.Features.AlphabeticalGrouping;
using KaraokeToolkit.App.Features.DiscGrouping;
using KaraokeToolkit.App.Features.Flattening;
using KaraokeToolkit.App.Features.ZipRepack;
using KaraokeToolkit.App.Shared.Processing;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.App.Shared;
using KaraokeToolkit.App.Features.Settings;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.App.Metadata;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Reporting;
using KaraokeToolkit.Core.Settings;
using KaraokeToolkit.Core.Validation;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.FileOperations.Flattening;
using KaraokeToolkit.Core.FileOperations.DiscGrouping;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.Core;
using Action = KaraokeToolkit.Core.Execution.OperationId;
using KaraokeToolkit.Core.FileOperations.AlphabeticalGrouping;
using KaraokeToolkit.Core.FileOperations.TrackGrouping;
namespace KaraokeToolkit.App.Features.Main;

/// <summary>Coordinates main-screen selection, preferences, commands and presentation of processing results.</summary>
/// <remarks>Core services own file processing and recovery guarantees. ProcessingRun owns each run's
/// cancellation and progress lifetime; this viewmodel owns the corresponding busy state and reports.</remarks>
public partial class MainViewModel : ViewModelBase, IBusyViewModel
{
    public OperationProgress RunProgress { get; }
    private readonly ApplicationSettingsStore store;
    private readonly SharedSettingsStore? sharedProfile;
    public IReadOnlyList<OperationSectionViewModel> OperationSections { get; }
    public IReadOnlyList<OperationSectionViewModel> VisibleSections => OperationSections.Where(section => section.IsVisible).ToArray();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SelectedSectionTitle))]
    public partial OperationSectionViewModel? SelectedSection { get; set; }
    public IReadOnlyList<ActionChoice> VisibleOperations => searchResults ?? SelectedSection?.Operations ?? [];
    public string SelectedSectionTitle => IsSearching ? "Search results" : SelectedSection?.Header ?? "Choose an operation";
    public bool NeedsSource => SelectedOperation?.Definition.AllowsMultipleSources == true;
    public bool CanClearInputs => CanEdit && HasInputs;
    public string SourceInstruction => SelectedOperation?.Definition.Inputs switch
    {
        OperationInputKind.SingleDisc => "Click Start to choose a drive, tracks and output folder.",
        OperationInputKind.SingleManifest => "Click Start to choose a damaged batch manifest to restore.",
        _ => "Select an operation to choose its inputs."
    };
    public IReadOnlyList<ActionChoice> FavouriteOperations => Operations.Concat(RecipeChoices).Where(operation => operation.Available && operation.IsFavourite &&
        (!operation.IsRip || Options.ExperimentalDiscRipping)).ToArray();
    private readonly RecoveryStore recovery;
    private string[] selectedInputs = [];
    private bool settingInputs;
    private IReadOnlyList<ConversionRetry> retryRequests = [];
    public bool HasInputs => !string.IsNullOrWhiteSpace(FolderPath);
    public string InputSummary { get; private set; } = "";
    public string SourcePath
    {
        get => selectedInputs.Length > 1 ? "" : FolderPath;
        set
        {
            // A paste can match the first path even though the multi-selection editor is blank.
            if (selectedInputs.Length > 1 && value == FolderPath)
                UseInputs([value]);
            else
                FolderPath = value;
        }
    }
    public string PathHint => selectedInputs.Length > 1
        ? "Enter or paste a path to replace the selected inputs…"
        : SelectedOperation?.Definition.Inputs == OperationInputKind.Folders
            ? "Enter or paste a folder path…"
            : "Enter or paste a file or folder path…";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasReport)), NotifyPropertyChangedFor(nameof(CanViewReport))]
    public partial CompletionReport? LastReport
    {
        get; set;
    }
    public IReadOnlyList<ValidationFinding> ValidationFindings { get; private set; } = [];
    public bool CanViewReport => HasReport && !IsBusy;
    public bool HasReport => LastReport != null;
    public bool CanRetry => !IsBusy && retryRequests.Count > 0;
    public IReadOnlyList<string> SelectedInputs => selectedInputs;
    public string[] CurrentInputs => selectedInputs.Length > 0 ? selectedInputs : [FolderPath];
    internal RecoveryVerificationMode RecoveryVerification { get; private set; } = OperationCapabilities.DefaultFileWriteRecoveryVerification;
    internal RecoveryVerificationMode MoveRecoveryVerification { get; private set; } = OperationCapabilities.DefaultFileMoveRecoveryVerification;
    internal bool SaveResumableRun { get; private set; } = true;
    internal FileCheckTiming CheckTiming { get; private set; } = OperationCapabilities.DefaultFileMoveCheckTiming;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowRecoverButton))]
    public partial bool CheckForInterruptedRunsOnStartup { get; private set; } = true;
    internal bool CheckForUpdatesOnStartup { get; private set; }
    public bool RememberInputFolder { get; private set; }
    private string? lastInputFolder;
    internal string? InputPickerStartFolder => RememberInputFolder && Path.IsPathFullyQualified(lastInputFolder ?? "") &&
        Directory.Exists(lastInputFolder) ? lastInputFolder : null;
    public bool CanValidate => !IsBusy && !string.IsNullOrWhiteSpace(FolderPath);

    public void SetInputs(IEnumerable<string> paths, bool suggestOperation = true)
    {
        if (IsBusy)
            return;
        var normalized = SelectedOperation?.IsTagging == true ? KaraokeToolkit.Core.Tagging.KaraokeTaggingService.NormalizeInputs(paths)
            : SelectedOperation?.Recipe is { } recipe
            ? KaraokeToolkit.Core.Recipes.RecipeOperations.NormalizeInputs(recipe, paths)
            : SelectedOperation is { IsOrganizer: true } or { IsFlatten: true } or { IsTrackGrouping: true } or { IsDiscGrouping: true } or { IsAudioAdjustment: true }
            ? paths.Select(p => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(p))).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray()
            : InputSelection.Normalize(paths, allowKma: suggestOperation || SelectedOperation?.Action == Action.KmaToMp3G);
        if (normalized.Length == 0) throw new ArgumentException("Select existing files or folders.");
        int folders = 0;
        foreach (var path in normalized)
        {
            if (File.Exists(path)) continue;
            if (!Directory.Exists(path)) throw new ArgumentException("Select existing files or folders.");
            folders++;
        }
        if ((!suggestOperation || SelectedOperation?.Definition.Inputs == OperationInputKind.Folders) &&
            GetSourceError(normalized) is { } error)
            throw new ArgumentException(error);
        UseInputs(normalized, folders);
        if (suggestOperation && folders == 0 && SelectedOperation is not { IsOrganizer: true } and not { IsFlatten: true } and not { IsRecipe: true } and
            not { IsTagging: true } and not { IsTrackGrouping: true } and not { IsDiscGrouping: true } and
            not { IsFilenameRename: true } and not { IsAudioAdjustment: true })
        {
            var extensions = normalized.Select(p => Path.GetExtension(p).ToLowerInvariant()).Distinct().ToArray();
            if (extensions.All(e => e == ".zip") && SelectedOperation?.Action != Action.RepackZip)
                SelectedOperation = Operations.First(x => x.Action == Action.ZipToAudioG);
            else if (extensions.All(e => e == ".bin"))
                SelectedOperation = Operations.First(x => x.Action == Action.BinToAudioG);
            else if (extensions.All(e => e == ".kma"))
                SelectedOperation = Operations.First(x => x.Action == Action.KmaToMp3G);
            else if (normalized.All(KaraokeToolkit.Core.Archives.ArchiveZipConverter.IsInput))
                SelectedOperation = Operations.First(x => x.Action == Action.ArchiveToZip);
            else if (extensions.All(e => e is not (".zip" or ".bin")))
                SelectedOperation = Operations.First(x => x.Action == Action.AudioGToZip);
        }
    }

    private void UseInputs(string[] paths, int? folderCount = null)
    {
        selectedInputs = paths;
        settingInputs = true;
        try { FolderPath = paths.FirstOrDefault() ?? ""; }
        finally { settingInputs = false; }
        int folders = folderCount ?? paths.Count(Directory.Exists);
        int files = paths.Length - folders;
        string folderLabel = folders == 1 ? "1 folder" : $"{folders:N0} folders";
        string fileLabel = files == 1 ? "1 file" : $"{files:N0} files";
        InputSummary = paths.Length == 0 ? "" :
            (folders == 0 ? fileLabel : files == 0 ? folderLabel : $"{folderLabel} and {fileLabel}") + " selected";
        NotifyInputsChanged();
    }

    internal void RemoveInputs(IEnumerable<string> removed)
    {
        if (IsBusy || !HasInputs) return;
        var remaining = CurrentInputs.Except(removed, StringComparer.Ordinal).ToArray();
        if (remaining.Length != CurrentInputs.Length) UseInputs(remaining);
    }

    private void NotifyInputsChanged()
    {
        OnPropertyChanged(nameof(HasInputs));
        OnPropertyChanged(nameof(InputSummary));
        OnPropertyChanged(nameof(SourcePath));
        OnPropertyChanged(nameof(PathHint));
        OnPropertyChanged(nameof(SourceSummary));
        OnPropertyChanged(nameof(FooterStatusMessage));
        OnPropertyChanged(nameof(CanClearInputs));
        ClearInputsCommand.NotifyCanExecuteChanged();
        ValidateCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
    }
    public void AddInputs(IEnumerable<string> paths)
        // The home workflow chooses an operation first; adding inputs must not replace that choice.
        => SetInputs(string.IsNullOrWhiteSpace(FolderPath) ? paths : CurrentInputs.Concat(paths), suggestOperation: false);

    internal void AddPickedInputs(string[] paths)
    {
        if (IsBusy || paths.Length == 0) return;
        AddInputs(paths);
        if (!RememberInputFolder) return;

        string first = Path.GetFullPath(paths[0]);
        string folder = Directory.Exists(first) ? first : Path.GetDirectoryName(first)!;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(folder, lastInputFolder, comparison)) return;

        try
        {
            store.Save(lastInputFolder: folder);
            lastInputFolder = folder;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        { Status = "Could not remember the input folder: " + error.Message; }
    }

    [RelayCommand(CanExecute = nameof(CanClearInputs))]
    private void ClearInputs() => UseInputs([]);

    partial void OnSelectedSectionChanged(OperationSectionViewModel? value)
    {
        if (value != null && IsSearching)
        {
            // Choosing a category explicitly supersedes the pre-search selection.
            previousSection = value;
            previousOperationId = SelectedOperation?.Id;
            OperationSearch = "";
            return;
        }
        // A ListBox ignores a selection that isn't in its current items yet.
        OnPropertyChanged(nameof(VisibleOperations));
        if (value != null && !value.Operations.Contains(SelectedOperation))
            SelectedOperation = value.Operations.FirstOrDefault();
    }

    partial void OnSelectedOperationChanged(ActionChoice? value)
    {
        // Keep favourite navigation when it contains the selection; external input routing
        // and recovery can otherwise select an operation from a different category.
        if (value != null && IsSearching && !VisibleOperations.Contains(value))
        {
            previousSection = null;
            previousOperationId = value.Id;
            OperationSearch = "";
        }
        if (value != null && !IsSearching && SelectedSection?.Operations.Contains(value) != true)
            SelectedSection = OperationSections.FirstOrDefault(section => section.Section == value.Section && section.IsVisible);
        OnPropertyChanged(nameof(NeedsSource));
        OnPropertyChanged(nameof(SourceInstruction));
        OnPropertyChanged(nameof(SourceLabel));
        OnPropertyChanged(nameof(PathHint));
        OnPropertyChanged(nameof(FooterStatusMessage));
    }

    private void RefreshNavigation()
    {
        OnPropertyChanged(nameof(VisibleSections));
        if (IsSearching)
        {
            UpdateSearchResults();
            return;
        }
        OnPropertyChanged(nameof(VisibleOperations));
        if (SelectedSection?.IsVisible != true)
            SelectedSection = OperationSections.FirstOrDefault(section => section.IsVisible && section.Section == SelectedOperation?.Section)
                ?? VisibleSections.FirstOrDefault();
        else if (!SelectedSection.Operations.Contains(SelectedOperation))
            SelectedOperation = SelectedSection.Operations.FirstOrDefault();
    }
    partial void OnFolderPathChanged(string value)
    {
        if (!settingInputs)
        {
            selectedInputs = [];
            InputSummary = HasInputs ? "1 source selected" : "";
            NotifyInputsChanged();
        }
    }
    partial void OnIsBusyChanged(bool value)
    {
        if (value) StatusOutcome = RunStatus.Neutral;
        OnPropertyChanged(nameof(FooterStatusMessage));
        RunDiscRipCommand.NotifyCanExecuteChanged();
        ValidateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(CanViewReport));
        OnPropertyChanged(nameof(CanChooseSource));
        OnPropertyChanged(nameof(CanChooseFiles));
        OnPropertyChanged(nameof(CanClearInputs));
        ClearInputsCommand.NotifyCanExecuteChanged();
    }

    public enum RecoveryChoice { Later, Resume, Abandon }

    public Func<RecoveryJob, Task<RecoveryChoice>>? ConfirmRecoveryAsync
    {
        get; set;
    }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowRecoverButton))]
    public partial bool RecoveryAvailable
    {
        get; set;
    }
    public bool ShowRecoverButton => !RunProgress.IsActive && (RecoveryAvailable || !CheckForInterruptedRunsOnStartup);
    [ObservableProperty]
    public partial bool IsRecoveryMode
    {
        get; set;
    }
    [ObservableProperty] public partial string RecoveryMessage { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FooterStatusMessage)), NotifyPropertyChangedFor(nameof(FooterStatusKind)),
        NotifyPropertyChangedFor(nameof(ShowFooterProgress))]
    public partial bool ShowRecoveryCheckProgress { get; private set; }
    public OverwritePolicy OverwritePolicy { get; private set; } = OverwritePolicy.Ask;
    public AccentPreference Accent { get; private set; }
    public ApplicationTheme Theme { get; private set; } = ApplicationTheme.System;
    public ApplicationBackdrop Backdrop { get; private set; } = ApplicationBackdrop.Automatic;
    public event Action<ApplicationBackdrop>? BackdropChanged;
    public bool ValidateBeforeConversion
    {
        get; private set;
    }
    public bool IgnoreLeadingTheForFileOrganization { get; private set; }
    public event Action<ApplicationTheme>? ThemeChanged;
    public Func<OutputConflict, CancellationToken, Task<ConflictDecision>>? ResolveConflictAsync
    {
        get; set;
    }
    internal ResolveOutputConflicts? ResolveConflictsAsync { get; set; }
    public ConversionOptions Options { get; private set; } = new();
    public AudioBitratePreferences AudioBitrates { get; private set; } = new();
    public SettingsWindowSize OptionsWindowSize { get; private set; } = new();
    public int OptionsTabIndex { get; private set; }
    public IReadOnlyList<ActionChoice> Operations { get; } = OperationDefinitions.Desktop.Select(definition => new ActionChoice(definition)).ToArray();
    public RunActivity ActivityLog => RunProgress.ActivityLog;
    [ObservableProperty]
    public partial string FolderPath { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ActionDescription)), NotifyPropertyChangedFor(nameof(CanChooseSource)), NotifyPropertyChangedFor(nameof(CanChooseFiles)), NotifyPropertyChangedFor(nameof(SourceSummary)), NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial ActionChoice? SelectedOperation
    {
        get; set;
    }
    public string ActionDescription => SelectedOperation?.Description ?? "Choose an action to continue.";
    public string SourceLabel => SelectedOperation?.Definition.Inputs == OperationInputKind.Folders ? "Source folders" : "Source files or folders";
    public string SourceSummary => string.IsNullOrWhiteSpace(FolderPath)
        ? SelectedOperation?.Definition.Inputs == OperationInputKind.Folders
            ? "Drop folders here"
            : "Drop files and folders here"
        : GetSourceError(CurrentInputs) ?? InputSummary;

    private string? GetSourceError(IEnumerable<string> inputs)
    {
        if (SelectedOperation is not { Definition.AllowsMultipleSources: true } operation)
            return null;
        var extensions = operation.SourceFileExtensions;
        foreach (string path in inputs)
        {
            if (operation.IsTrackGrouping)
            {
                if (TrackGroupingPlanner.GetInputError(path) is { } error) return error;
                continue;
            }
            if (Directory.Exists(path)) continue;
            if (extensions?.Count == 0)
                return "This operation requires folders. Clear the selection or enter an existing folder path.";
            if (!File.Exists(path))
                return "Choose an existing file or folder.";
            if (extensions != null && !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                return $"{Path.GetFileName(path)} is unsupported for this operation. Select {string.Join(", ", extensions)} files or folders.";
        }
        return null;
    }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit)), NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool IsBusy
    {
        get; set;
    }
    public IRelayCommand CancelCommand => RunProgress.StopCommand;
    public bool CancelRequested => RunProgress.CancelRequested;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCommand)), NotifyPropertyChangedFor(nameof(ShowOperationButtons))]
    public partial bool ShowProgress
    {
        get; set;
    }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FooterStatusMessage))]
    public partial string Status { get; set; } = HomePrompt;
    private const string HomePrompt = "Choose an operation and its inputs, then click Start.";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FooterStatusKind), nameof(ShowNeutralProgress))]
    public partial RunStatus StatusOutcome { get; set; }
    public bool ShowNeutralProgress => RunProgress.IsActive ? CancelRequested : StatusOutcome != RunStatus.Success;
    public bool IsPaused => RunProgress.IsPaused;
    public bool ShowOperationButtons => !ShowProgress || RunProgress.IsActive;
    public bool ShowFooterProgress => ShowRecoveryCheckProgress || RunProgress.ShowPreparation;
    public string FooterStatusMessage => ShowRecoveryCheckProgress ? "Checking for interrupted runs…" :
        RunProgress.PauseMessage ?? (Status == HomePrompt && CanStart ? $"Ready — {SelectedOperation!.Label}" : Status);
    public StatusKind FooterStatusKind => ShowRecoveryCheckProgress ? StatusKind.Info :
        RunProgress.CanResume ? StatusKind.Paused : StatusOutcome switch
    {
        RunStatus.Success => StatusKind.Success,
        RunStatus.Warning => StatusKind.Warning,
        RunStatus.Failure => StatusKind.Failure,
        _ when RunProgress.IsActive && !CancelRequested => StatusKind.Processing,
        _ => StatusKind.Info
    };

    partial void OnShowProgressChanged(bool value)
    {
        if (!value)
        {
            StatusOutcome = RunStatus.Neutral;
            Status = HomePrompt;
        }
    }
    public string RunTitle => RunProgress.Title;
    public bool CanEdit => !IsBusy;
    public Func<Task<ConversionResult?>>? RipDiscAsync { get; set; }
    public Func<Task>? RestoreQuarantinedFilesAsync { get; set; }
    public bool CanChooseSource => CanEdit && NeedsSource;
    public bool CanChooseFiles => CanChooseSource && SelectedOperation?.Definition.Inputs == OperationInputKind.FilesAndFolders;
    public bool CanStart => !IsBusy && !ShowProgress && SelectedOperation?.Available == true &&
        (SelectedOperation.IsRip ? Options.ExperimentalDiscRipping :
            SelectedOperation.IsRestore || !string.IsNullOrWhiteSpace(FolderPath) &&
            GetSourceError(CurrentInputs) == null &&
            (SelectedOperation.Recipe == null || KaraokeToolkit.Core.Recipes.RecipeOperations.CanAcceptInputs(SelectedOperation.Recipe, CurrentInputs)));
    public MainViewModel() : this(UserDataPaths.SharedSettingsPath(), new RecoveryStore()) { }
    public MainViewModel(string settingsPath) : this(settingsPath, null) { }

    private MainViewModel(string settingsPath, RecoveryStore? recoveryStore)
    {
        RunProgress = new(message => Status = message);
        RunProgress.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(OperationProgress.IsActive))
            {
                OnPropertyChanged(nameof(ShowOperationButtons));
                OnPropertyChanged(nameof(ShowRecoverButton));
            }
            if (change.PropertyName == nameof(OperationProgress.CancelRequested)) OnPropertyChanged(nameof(CancelRequested));
            if (change.PropertyName is nameof(OperationProgress.IsActive) or nameof(OperationProgress.CancelRequested))
            {
                OnPropertyChanged(nameof(FooterStatusKind));
                OnPropertyChanged(nameof(ShowNeutralProgress));
            }
            if (change.PropertyName == nameof(OperationProgress.ShowPreparation)) OnPropertyChanged(nameof(ShowFooterProgress));
            if (change.PropertyName == nameof(OperationProgress.IsPaused)) OnPropertyChanged(nameof(IsPaused));
            if (change.PropertyName == nameof(OperationProgress.PauseMessage))
            {
                OnPropertyChanged(nameof(FooterStatusMessage));
                OnPropertyChanged(nameof(FooterStatusKind));
            }
        };
        RecipeDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "Recipes");
        bool isSharedProfile = recoveryStore != null;
        sharedProfile = isSharedProfile ? new SharedSettingsStore(settingsPath) : null;
        store = new(settingsPath, persistRenameBins: true, applyReleaseMigrations: isSharedProfile);
        OperationSections = OperationDefinitions.Sections.Select(section => new OperationSectionViewModel(this, section,
            Operations.Where(operation => operation.Available && operation.Section == section).ToArray())).ToArray();
        recovery = recoveryStore ?? new(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "Recovery"));
        FolderAccess = new(recovery);
        SelectedOperation = Operations.Single(operation => operation.Action == Action.AudioGToZip);
        try
        {
            sharedProfile?.ApplyMigrations();
            Options = store.Load();
            (RecoveryVerification, SaveResumableRun) = store.LoadRecoveryPreferences();
            MoveRecoveryVerification = store.LoadMoveRecoveryVerification();
            CheckTiming = store.LoadFileCheckTiming();
            CheckForInterruptedRunsOnStartup = store.LoadCheckForInterruptedRunsOnStartup();
            CheckForUpdatesOnStartup = store.LoadCheckForUpdatesOnStartup();
            (RememberInputFolder, lastInputFolder) = store.LoadInputFolderPreference();
            AudioBitrates = store.LoadAudioBitrates(Options);
            OptionsWindowSize = store.LoadSettingsWindowSize();
            OverwritePolicy = store.LoadOverwritePolicy();
            Theme = store.LoadTheme();
            Accent = store.LoadAccent();
            Backdrop = store.LoadBackdrop();
            ValidateBeforeConversion = store.LoadValidateBeforeConversion();
            IgnoreLeadingTheForFileOrganization = store.LoadIgnoreLeadingTheForFileOrganization();
            var favouriteIds = store.LoadFavouriteOperations().ToHashSet(StringComparer.Ordinal);
            if (favouriteIds.Contains(OperationCatalog.Get(Action.FlattenAllLayers).Identifier))
                favouriteIds.Add(OperationCatalog.Get(Action.FlattenOneLayer).Identifier);
            if (favouriteIds.Contains(nameof(Action.ChangeVideoTempo)))
                favouriteIds.Add(nameof(Action.ChangeAudioTempo));
            foreach (var operation in Operations) operation.IsFavourite = operation.Available && favouriteIds.Contains(operation.Id);
        }
        catch (Exception e) { Status = "Could not load options: " + e.Message; }
        foreach (var operation in Operations)
            operation.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName != nameof(ActionChoice.IsFavourite)) return;
                OnPropertyChanged(nameof(FavouriteOperations));
                RefreshNavigation();
                SaveFavouriteOperations();
            };
        ReloadRecipes();
    }
    private void SaveFavouriteOperations()
    {
        try
        {
            store.Save(favouriteOperations: Operations.Concat(RecipeChoices).Where(operation => operation.Available && operation.IsFavourite).Select(operation => operation.Id).ToArray());
        }
        catch (Exception error) { Status = "Could not save favourites: " + error.Message; }
    }
    public void RememberOptionsWindow(SettingsWindowSize size, int tabIndex)
    {
        // The tab is session-only. Save the window size using applied settings, never pending dialog edits.
        OptionsTabIndex = Math.Max(0, tabIndex);
        if (!size.IsValid || size == OptionsWindowSize) return;
        OptionsWindowSize = size;
        try { store.Save(settingsWindowSize: size); }
        catch (Exception error) { Status = "Could not save settings window size: " + error.Message; }
    }
    public void SaveOptions(ConversionOptions options) => SaveOptions(options, OverwritePolicy);
    public void SaveOptions(ConversionOptions options, OverwritePolicy policy) => SaveOptions(options, policy, Theme);
    public void SaveOptions(ConversionOptions options, OverwritePolicy policy, ApplicationTheme theme)
        => SaveOptions(options, policy, theme, ValidateBeforeConversion);
    public void SaveOptions(ConversionOptions options, OverwritePolicy policy, ApplicationTheme theme, bool validateBeforeConversion)
        => SaveOptions(options, policy, theme, validateBeforeConversion, IgnoreLeadingTheForFileOrganization);
    public void SaveOptions(ConversionOptions options, OverwritePolicy policy, ApplicationTheme theme, bool validateBeforeConversion, bool ignoreLeadingTheForFileOrganization)
        => SaveOptions(options, policy, theme, validateBeforeConversion, ignoreLeadingTheForFileOrganization,
            AudioBitrates.With(options.AudioEncoder, options.AudioBitrate));
    public void SaveOptions(ConversionOptions options, OverwritePolicy policy, ApplicationTheme theme, bool validateBeforeConversion,
        bool ignoreLeadingTheForFileOrganization, AudioBitratePreferences audioBitrates)
        => SaveOptions(options, policy, theme, validateBeforeConversion, ignoreLeadingTheForFileOrganization, audioBitrates, Backdrop);

    public void SaveOptions(ConversionOptions options, OverwritePolicy policy, ApplicationTheme theme, bool validateBeforeConversion,
        bool ignoreLeadingTheForFileOrganization, AudioBitratePreferences audioBitrates, ApplicationBackdrop backdrop)
        => SaveOptions(options, policy, theme, validateBeforeConversion, ignoreLeadingTheForFileOrganization, audioBitrates, backdrop, RememberInputFolder);

    internal void SaveOptions(ConversionOptions options, OverwritePolicy policy, ApplicationTheme theme, bool validateBeforeConversion,
        bool ignoreLeadingTheForFileOrganization, AudioBitratePreferences audioBitrates, ApplicationBackdrop backdrop, bool rememberInputFolder,
        RecoveryVerificationMode? recoveryVerification = null, bool? saveResumableRun = null, bool? checkForUpdatesOnStartup = null,
        bool? checkForInterruptedRunsOnStartup = null, FileCheckTiming? checkTiming = null,
        RecoveryVerificationMode? moveRecoveryVerification = null, AccentPreference? accent = null)
    {
        store.Save(options, policy, theme, validateBeforeConversion, ignoreLeadingTheForFileOrganization, audioBitrates,
            backdrop: backdrop, rememberInputFolder: rememberInputFolder, recoveryVerification: recoveryVerification, saveResumableRun: saveResumableRun,
            checkForUpdatesOnStartup: checkForUpdatesOnStartup, checkForInterruptedRunsOnStartup: checkForInterruptedRunsOnStartup,
            checkTiming: checkTiming, moveRecoveryVerification: moveRecoveryVerification, accent: accent);
        Accent = accent ?? Accent;
        CheckTiming = checkTiming ?? CheckTiming;
        RecoveryVerification = recoveryVerification ?? RecoveryVerification;
        MoveRecoveryVerification = moveRecoveryVerification ?? MoveRecoveryVerification;
        SaveResumableRun = saveResumableRun ?? SaveResumableRun;
        CheckForInterruptedRunsOnStartup = checkForInterruptedRunsOnStartup ?? CheckForInterruptedRunsOnStartup;
        CheckForUpdatesOnStartup = checkForUpdatesOnStartup ?? CheckForUpdatesOnStartup;
        RememberInputFolder = rememberInputFolder;
        if (!rememberInputFolder) lastInputFolder = null;
        Options = options;
        OverwritePolicy = policy;
        Theme = theme;
        Backdrop = backdrop;
        ValidateBeforeConversion = validateBeforeConversion;
        IgnoreLeadingTheForFileOrganization = ignoreLeadingTheForFileOrganization;
        AudioBitrates = audioBitrates;
        ThemeChanged?.Invoke(theme);
        BackdropChanged?.Invoke(backdrop);
        OnPropertyChanged(nameof(Options));
        RunDiscRipCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(FavouriteOperations));
        if (!options.ExperimentalDiscRipping && SelectedOperation?.IsRip == true) SelectedOperation = Operations.Single(operation => operation.Action == Action.AudioGToZip);
        RefreshNavigation();
        StartCommand.NotifyCanExecuteChanged();
    }
    public bool CanRunDiscRip => !IsBusy && Options.ExperimentalDiscRipping;

    internal bool RefreshSharedSettings()
    {
        if (sharedProfile == null) return true;
        try
        {
            var settings = sharedProfile.Load();
            Options = settings.Options;
            AudioBitrates = settings.AudioBitrates;
            OverwritePolicy = settings.Overwrite;
            ValidateBeforeConversion = settings.ValidateBeforeConversion;
            IgnoreLeadingTheForFileOrganization = settings.IgnoreLeadingThe;
            RecoveryVerification = settings.RecoveryVerification;
            MoveRecoveryVerification = settings.MoveRecoveryVerification;
            CheckTiming = settings.CheckTiming;
            SaveResumableRun = settings.SaveResumableRun;
            CheckForInterruptedRunsOnStartup = settings.CheckForInterruptedRunsOnStartup;
            return true;
        }
        catch (Exception error)
        {
            StatusOutcome = RunStatus.Failure;
            Status = "Could not load shared settings: " + error.Message;
            return false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunDiscRip))]
    private async Task RunDiscRipAsync()
    {
        if (!CanRunDiscRip || !RefreshSharedSettings())
            return;
        IsBusy = true;
        try
        {
            if (RipDiscAsync == null) { StatusOutcome = RunStatus.Failure; Status = "The disc ripping dialog is unavailable."; return; }
            var result = await RipDiscAsync();
            if (result != null)
            {
                LastReport = CompletionReport.FromConversion("Experimental CD+G ripping", result);
                StatusOutcome = RunStatusSummary.From(result);
                Status = $"Ripping: {result.Succeeded} succeeded, {result.Skipped} skipped, {result.Failed} failed.";
            }
        }
        catch (Exception error) { StatusOutcome = RunStatus.Failure; Status = error.Message; }
        finally { IsBusy = false; }
    }

    internal Func<ZipRepackViewModel, Task<ZipRepackSubmission?>>? ConfigureZipRepackAsync { get; set; }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        if (!CanStart || !RefreshSharedSettings())
            return;
        if (SelectedOperation?.Recipe is { } recipe)
        {
            await RunRecipeAsync(recipe, CurrentInputs);
            return;
        }
        if (SelectedOperation?.IsRip == true)
        {
            await RunDiscRipAsync();
            return;
        }
        if (SelectedOperation?.IsRestore == true)
        {
            if (RestoreQuarantinedFilesAsync != null)
                await RestoreQuarantinedFilesAsync();
            else
            {
                StatusOutcome = RunStatus.Failure;
                Status = "The restore picker is not available.";
            }
            return;
        }
        if (SelectedOperation?.IsValidation == true)
        {
            await ValidateAsync();
            return;
        }

        using var folders = await ReserveInputsAsync(CurrentInputs,
            recurse: SelectedOperation is { IsOrganizer: true } or { IsFlatten: true } || Options.RecurseFolders);
        if (folders == null) return;
        if (SelectedOperation?.IsTagging == true)
        {
            await RunTaggingAsync();
            return;
        }
        if (SelectedOperation?.IsAudioAdjustment == true)
        {
            await RunAudioGainAsync(folders: folders);
            return;
        }
        if (SelectedOperation?.IsTrackGrouping == true)
        {
            await RunTrackGroupingAsync(folders: folders);
            return;
        }
        if (SelectedOperation?.IsDiscGrouping == true)
        {
            await ReviewDiscGroupingAsync();
            return;
        }
        if (SelectedOperation is { IsFilenameRename: true } or { IsTrackIdSeparator: true })
        {
            await RunFilenameRenameAsync();
            return;
        }
        if (SelectedOperation is { IsOrganizer: true } or { IsFlatten: true })
        {
            if (SelectedOperation.IsOrganizer) await ReviewAlphabeticalGroupingAsync();
            else await ReviewFlatteningAsync();
            return;
        }
        try
        {
            if (SelectedOperation?.Action == Action.RepackZip)
            {
                if (ConfigureZipRepackAsync == null) throw new InvalidOperationException("The ZIP preview is unavailable.");
                IsBusy = true;
                ZipRepackSubmission? submission;
                try { submission = await ConfigureZipRepackAsync(new(CurrentInputs, Options)); }
                finally { IsBusy = false; }
                if (submission != null) await ExecuteAsync(null, repack: submission);
            }
            else await ExecuteAsync(null);
        }
        catch (Exception error) { StatusOutcome = RunStatus.Failure; Status = "Could not start: " + error.Message; }
    }

    /// <summary>Starts a processing lifetime and resets the shared busy, progress and report presentation.</summary>
    private ProcessingRun BeginRun(string title, string status, bool isIndeterminate = false)
    {
        var run = RunProgress.Begin(title, FolderPath, isIndeterminate);
        try
        {
            IsBusy = true;
            ShowProgress = true;
            LastReport = null;
            ValidationFindings = [];
            retryRequests = [];
            Status = status;
            return run;
        }
        catch
        {
            EndRun(run);
            throw;
        }
    }

    /// <summary>Disposes progress/cancellation before returning the active run's screen state to idle.</summary>
    private void EndRun(ProcessingRun? run)
    {
        RunProgress.End(run);
        IsBusy = false;
        IsRecoveryMode = false;
    }

    private async Task FinishFileRunAsync(ProcessingRun? run)
    {
        try
        {
            if (run != null)
            {
                run.StopProgress();
                await RefreshRecoveryAsync();
            }
        }
        finally { EndRun(run); }
    }

    private async Task ExecuteAsync(RecoveryJob? recoveryJob, IReadOnlyList<ConversionRetry>? retries = null,
        ZipRepackSubmission? repack = null)
    {
        const string scanningSources = "Scanning for source files…";
        if (recoveryJob != null)
        {
            FolderPath = recoveryJob.Folder;
            SelectedOperation = Operations.FirstOrDefault(x => x.Action.ToString() == recoveryJob.Action);
        }
        if (retries is { Count: > 0 })
            SelectedOperation = Operations.First(x => x.Action == retries[0].Action);
        if (SelectedOperation is not { Available: true, Action: { } action } selected)
            return;
        // Dedicated MP3 conversions use MP3's saved bitrate even when
        // another encoder is selected for general BIN/disc output.
        var runOptions = action is Action.LosslessGToMp3G or Action.KmaToMp3G
            ? Options with { AudioBitrate = AudioBitrates.Mp3 }
            : repack?.Options ?? Options;
        var run = BeginRun((recoveryJob != null ? "Recovery — " : "") + selected.Label,
            recoveryJob != null ? "Checking interrupted conversion…" : scanningSources, isIndeterminate: true);
        Func<OutputConflict, CancellationToken, Task<ConflictDecision>>? resolveConflict = ResolveConflictAsync is { } resolveOne
            ? (conflict, token) => run.WithEstimatePausedAsync(() => resolveOne(conflict, token)) : null;
        ResolveOutputConflicts? resolveConflicts = ResolveConflictsAsync is { } resolveMany
            ? (conflicts, token) => run.WithEstimatePausedAsync(() => resolveMany(conflicts, token)) : null;
        IsRecoveryMode = recoveryJob != null;
        RecoveryAvailable = IsRecoveryMode;
        RecoveryMessage = recoveryJob == null ? "" : recoveryJob.ContinueBatchAfterRecovery
            ? "Recovery mode — checking interrupted publication and resuming unfinished work."
            : "Recovery mode — checking the interrupted item only.";
        try
        {
            ConversionResult result;
            try
            {
                if (retries != null)
                {
                    var all = new List<ConversionFileResult>();
                    var nextRetry = new List<ConversionRetry>();
                    int total = 0;
                    TimeSpan elapsed = TimeSpan.Zero;
                    bool cancelled = false;
                    foreach (var retry in retries)
                    {
                        if (run.Token.IsCancellationRequested)
                        {
                            cancelled = true;
                            break;
                        }
                        Status = scanningSources;
                        RunProgress.IsIndeterminate = true;
                        ActivityLog.UpdateItemCount(0, completed: null);
                        var attempt = await new SelectionConversionService(recovery).RunAsync(retry, run.Progress, run.Token,
                            resolveConflict, resolveConflicts);
                        all.AddRange(attempt.Files);
                        nextRetry.AddRange(attempt.RetryRequests);
                        total += attempt.Found;
                        elapsed += attempt.Elapsed;
                        if (attempt.Cancelled)
                        {
                            cancelled = true;
                            break;
                        }
                    }
                    result = new(all, cancelled)
                    {
                        Found = total,
                        Elapsed = elapsed,
                        RetryRequests = nextRetry
                    };
                }
                else if (recoveryJob != null)
                    result = resolveConflicts is { } review
                        ? await new ConversionService(recovery).ResumeWithConflictReviewAsync(recoveryJob, review, run.Progress, run.Token)
                        : await new ConversionService(recovery).ResumeAsync(recoveryJob, run.Progress, run.Token, resolveConflict);
                else if (repack != null || selectedInputs.Length > 0 || File.Exists(FolderPath) ||
                         OverwritePolicy == OverwritePolicy.Ask && resolveConflicts != null)
                    result = await new SelectionConversionService(recovery).RunAsync(new(action, repack?.Inputs ?? CurrentInputs, runOptions, OverwritePolicy)
                    {
                        ValidateBeforeConversion = ValidateBeforeConversion,
                        ContinueBatchAfterRecovery = SaveResumableRun,
                        CheckTiming = CheckTiming,
                        RecoveryVerification = RecoveryVerification
                    }, run.Progress, run.Token, resolveConflict, resolveConflicts);
                else
                    result = await new ConversionService(recovery).RunAsync(new(action, FolderPath, runOptions), OverwritePolicy, run.Progress, run.Token,
                        resolveConflict, ValidateBeforeConversion, continueBatchAfterRecovery: SaveResumableRun,
                        checkTiming: CheckTiming, verificationMode: RecoveryVerification);
            }
            finally { run.StopProgress(); }
            retryRequests = result.RetryRequests;
            ValidationFindings = [];
            LastReport = CompletionReport.FromConversion((retries != null ? "Retry failed: " : "") + RunTitle, result);
            OnPropertyChanged(nameof(CanRetry));
            OnPropertyChanged(nameof(CanViewReport));
            OnPropertyChanged(nameof(CanChooseSource));
            ActivityLog.Complete(result);
            if (!result.Cancelled) RunProgress.MarkComplete();
            Status = $"{(result.Cancelled ? "Stopped" : "Processing finished")}: {result.Succeeded} succeeded, {result.Skipped} skipped, {result.Failed} failed.";
            int warnings = result.Files.Count(file => file.Warning != null);
            if (warnings > 0) Status += $" {warnings} completed with warnings.";
            StatusOutcome = RunStatusSummary.From(result);
            ActivityLog.AppendIssues(result.Files);
            ActivityLog.Add(Status);
        }
        catch (OperationCanceledException) { Status = "Stopped. Unpublished changes were discarded."; ActivityLog.Add(Status); }
        catch (Exception e)
        {
            StatusOutcome = RunStatus.Failure;
            Status = e.Message;
            LastReport = new(RunTitle, DateTimeOffset.Now, false, [new ReportEntry(FolderPath, "Failed", e.Message, [])]);
            ActivityLog.Add(Status);
        }
        finally { await FinishFileRunAsync(run); }
    }
    public async Task RetryFailedAsync()
    {
        if (!CanRetry) return;
        var retries = retryRequests.ToArray();
        using var folders = await ReserveInputsAsync(retries.SelectMany(retry => retry.Inputs).ToArray(),
            recurse: retries.Any(retry => retry.Options.RecurseFolders),
            destinations: retries.Select(retry => retry.OutputFolder).Where(path => !string.IsNullOrWhiteSpace(path)));
        if (folders != null) await ExecuteAsync(null, retries);
    }

    private async Task RunFileOperationAsync(RecoveryReservation? reservation = null, AlphabeticalGroupingSubmission? alphabetical = null,
        FlattenSubmission? flatten = null, DiscGroupingSubmission? discGrouping = null)
    {
        var job = reservation?.Current;
        var run = BeginRun(job == null ? SelectedOperation?.Label ?? "File Operation" : "Recovery — " + job.Action,
            job == null ? "Preparing file moves…" : "Checking interrupted file moves…", isIndeterminate: true);
        IsRecoveryMode = job != null;
        if (job != null)
        {
            try
            {
                var service = new OperationExecutionService(recovery);
                var resumed = await service.ResumeReservedAsync(reservation!, run.Progress, run.Token);
                run.StopProgress();
                LastReport = resumed.Report;
                ActivityLog.Complete(resumed);
                int succeeded = resumed.Report.Entries.Count(entry => entry.Status == "Succeeded");
                int failed = resumed.Report.Entries.Count(entry => entry.Status is "Failed" or "Blocked");
                int skipped = resumed.Report.Entries.Count(entry => entry.Status == "Skipped");
                StatusOutcome = RunStatusSummary.From(resumed.Report.Cancelled, succeeded, failed, skipped);
                if (!resumed.Report.Cancelled) RunProgress.MarkComplete();
                Status = $"{(resumed.Report.Cancelled ? "File move recovery stopped" : "File move recovery finished")}: {succeeded} completed, {skipped} skipped, {failed} failed.";
                ActivityLog.Add(Status);
            }
            catch (Exception error)
            {
                Status = "File move recovery stopped: " + error.Message;
                StatusOutcome = RunStatus.Failure;
            }
            finally { await FinishFileRunAsync(run); }
            return;
        }
        try
        {
            var result = discGrouping != null
                ? await new DiscGroupingService(recovery).ApplyAsync(discGrouping.Request, discGrouping.Plan,
                    MoveRecoveryVerification, RecoveryVerification, SaveResumableRun, CheckTiming, Options, run.Progress, run.Token)
                : alphabetical != null
                ? await new AlphabeticalOrganizer(recovery).ApplyPlanAsync(CurrentInputs, alphabetical.Scope, alphabetical.Plan,
                    run.Progress, run.Token, alphabetical.IgnoreLeadingThe, MoveRecoveryVerification, SaveResumableRun, CheckTiming,
                    alphabetical.TrackIdSeparator)
                : await new FolderFlatteningService(recovery).ApplyPlanAsync(flatten!.Plan, flatten.SelectedGroups, run.Progress, run.Token,
                    MoveRecoveryVerification, SaveResumableRun, CheckTiming);
            run.StopProgress();
            LastReport = CompletionReport.FromConversion(RunTitle, result) with { ReportType = "File Organization Report" };
            ActivityLog.Complete(result);
            if (!result.Cancelled) RunProgress.MarkComplete();
            Status = $"{(result.Cancelled ? "Stopped" : "File operation finished")}: {result.Succeeded} completed, {result.Skipped} skipped, {result.Failed} failed.";
            StatusOutcome = RunStatusSummary.From(result);
            ActivityLog.AppendIssues(result.Files);
            ActivityLog.Add(Status);
        }
        catch (OperationCanceledException) { Status = "File operation stopped."; }
        catch (Exception error)
        {
            Status = "File operation stopped: " + error.Message;
            StatusOutcome = RunStatus.Failure;
            LastReport = new(RunTitle, DateTimeOffset.Now, false, [new ReportEntry(FolderPath, "Failed", error.Message, [])]);
        }
        finally { await FinishFileRunAsync(run); }
    }

    [RelayCommand(CanExecute = nameof(CanValidate))]
    private async Task ValidateAsync()
    {
        using var folders = await ReserveInputsAsync(CurrentInputs, checkRecovery: false);
        if (folders == null) return;
        var run = BeginRun("Validate Karaoke Files", "Finding files to validate…", isIndeterminate: true);
        try
        {
            var result = await new ValidationService().ScanAsync(CurrentInputs, Options.RecurseFolders, run.Progress, run.Token);
            run.StopProgress();
            ValidationFindings = result.Findings;
            retryRequests = [];
            LastReport = CompletionReport.FromValidation(result);
            ActivityLog.UpdateItemCount(result.FoundItems, result.CompletedItems);
            if (!result.Cancelled) RunProgress.MarkComplete();
            int issues = result.Findings.Count(f => f.Status != ValidationStatus.Valid);
            StatusOutcome = result.Cancelled ? RunStatus.Neutral : issues > 0 || result.Findings.Count == 0 ? RunStatus.Warning : RunStatus.Success;
            Status = $"Validation {(result.Cancelled ? "stopped" : "finished")}: {result.Findings.Count - issues} valid, {issues} need attention. Use View Last Run Report to review.";
            ActivityLog.Add(Status);
        }
        catch (OperationCanceledException) { Status = "Validation stopped. No files were changed."; }
        catch (Exception error)
        {
            Status = "Validation failed: " + error.Message;
            StatusOutcome = RunStatus.Failure;
            LastReport = new(RunTitle, DateTimeOffset.Now, false, [new ReportEntry(FolderPath, "Unreadable", error.Message, [])]);
        }
        finally { EndRun(run); }
    }

}





