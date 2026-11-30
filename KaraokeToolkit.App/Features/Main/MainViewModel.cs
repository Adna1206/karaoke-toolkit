using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.App.Features.AlphabeticalGrouping;
using KaraokeToolkit.App.Features.Flattening;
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
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KaraokeToolkit.Core;
using Action = KaraokeToolkit.Core.Execution.OperationId;
namespace KaraokeToolkit.App.Features.Main;

public sealed record ActivityEntry(string Time, string Message);
/// <summary>Coordinates main-screen selection, preferences, commands and presentation of processing results.</summary>
/// <remarks>Core services own file processing and recovery guarantees. ProcessingRun owns each run's
/// cancellation and progress lifetime; this viewmodel owns the corresponding busy state and reports.</remarks>
public partial class MainViewModel : ViewModelBase, IBusyViewModel
{
    private ProcessingRun? activeRun;
    private readonly ApplicationSettingsStore store;
    private readonly SharedSettingsStore? sharedProfile;
    public IReadOnlyList<OperationSectionViewModel> OperationSections { get; }
    public IReadOnlyList<OperationSectionViewModel> VisibleSections => OperationSections.Where(section => section.IsVisible).ToArray();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleOperations)), NotifyPropertyChangedFor(nameof(SelectedSectionTitle))]
    public partial OperationSectionViewModel? SelectedSection { get; set; }
    public IReadOnlyList<ActionChoice> VisibleOperations => SelectedSection?.Operations ?? [];
    public string SelectedSectionTitle => SelectedSection?.Header ?? "Choose an operation";
    public bool NeedsSource => SelectedOperation?.Definition.AllowsMultipleSources == true;
    public bool CanClearInputs => CanEdit && !string.IsNullOrWhiteSpace(FolderPath);
    public string SourceInstruction => SelectedOperation?.Definition.Inputs switch
    {
        OperationInputKind.SingleDisc => "Click Start to choose a drive, tracks and output folder.",
        OperationInputKind.SingleManifest => "Click Start to choose a damaged batch manifest to restore.",
        _ => ""
    };
    public IReadOnlyList<ActionChoice> FavouriteOperations => Operations.Concat(RecipeChoices).Where(operation => operation.Available && operation.IsFavourite &&
        (!operation.IsRip || Options.ExperimentalDiscRipping)).ToArray();
    private readonly RecoveryStore recovery;
    private string[] selectedInputs = [];
    private bool settingInputs;
    private IReadOnlyList<ConversionRetry> retryRequests = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SourceSummary))]
    public partial string InputSummary { get; set; } = "Drop files or folders here, or use Add Folders / Add Files.";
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
            : SelectedOperation is { IsOrganizer: true } or { IsFlatten: true } or { IsTrackGrouping: true } or { IsAudioAdjustment: true }
            ? paths.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToArray()
            : InputSelection.Normalize(paths, allowKma: suggestOperation || SelectedOperation?.Action == Action.KmaToMp3G);
        if (normalized.Length == 0 || normalized.Any(p => !File.Exists(p) && !Directory.Exists(p)))
            throw new ArgumentException("Select existing files or folders.");
        if ((!suggestOperation || SelectedOperation?.Definition.Inputs == OperationInputKind.Folders) &&
            GetSourceError(normalized) is { } error)
            throw new ArgumentException(error);
        settingInputs = true;
        try
        {
            FolderPath = normalized[0];
            selectedInputs = normalized;
        }
        finally { settingInputs = false; }
        InputSummary = normalized.Length == 1 ? "Selected: " + normalized[0] : normalized.Length + " selected inputs: " + string.Join("; ", normalized.Select(Path.GetFileName));
        var extensions = normalized.Where(File.Exists).Select(p => Path.GetExtension(p).ToLowerInvariant()).Distinct().ToArray();
        if (suggestOperation && SelectedOperation is not { IsOrganizer: true } and not { IsFlatten: true } and not { IsRecipe: true } and
            not { IsTagging: true } and not { IsTrackGrouping: true } and not { IsFilenameRename: true } and not { IsAudioAdjustment: true } && normalized.All(File.Exists))
        {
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
        ValidateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanClearInputs));
        ClearInputsCommand.NotifyCanExecuteChanged();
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
    private void ClearInputs()
    {
        selectedInputs = [];
        FolderPath = "";
        InputSummary = "Drop files or folders here, or use Add Folders / Add Files.";
    }

    partial void OnSelectedSectionChanged(OperationSectionViewModel? value)
    {
        if (value != null && !value.Operations.Contains(SelectedOperation))
            SelectedOperation = value.Operations.FirstOrDefault();
    }

    partial void OnSelectedOperationChanged(ActionChoice? value)
    {
        // Keep favourite navigation when it contains the selection; external input routing
        // and recovery can otherwise select an operation from a different category.
        if (value != null && SelectedSection?.Operations.Contains(value) != true)
            SelectedSection = OperationSections.FirstOrDefault(section => section.Section == value.Section && section.IsVisible);
        OnPropertyChanged(nameof(NeedsSource));
        OnPropertyChanged(nameof(SourceInstruction));
        OnPropertyChanged(nameof(SourceLabel));
    }

    private void RefreshNavigation()
    {
        OnPropertyChanged(nameof(VisibleSections));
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
            InputSummary = string.IsNullOrWhiteSpace(value) ? "Drop files or folders here, or use Add Folders / Add Files." : "Typed input: " + value;
        }
        ValidateCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanClearInputs));
        ClearInputsCommand.NotifyCanExecuteChanged();
    }
    partial void OnIsBusyChanged(bool value)
    {
        if (value) StatusOutcome = RunStatus.Neutral;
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
    public bool ShowRecoverButton => RecoveryAvailable || !CheckForInterruptedRunsOnStartup;
    [ObservableProperty]
    public partial bool IsRecoveryMode
    {
        get; set;
    }
    [ObservableProperty] public partial string RecoveryMessage { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FooterStatusMessage)), NotifyPropertyChangedFor(nameof(FooterStatusKind)),
        NotifyPropertyChangedFor(nameof(ShowFooterProgress))]
    public partial bool ShowRecoveryCheckProgress { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowFooterProgress))]
    public partial bool IsRunProgressIndeterminate { get; internal set; }
    private string lastMessage = "";
    private string? activityRoot;
    public OverwritePolicy OverwritePolicy { get; private set; } = OverwritePolicy.Ask;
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
    public ObservableCollection<ActivityEntry> Activity { get; } = new();
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCommand))]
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
            ? "Select one or more folders, or type a folder path."
            : "Select one or more files or folders, or type a path."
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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanEdit)), NotifyCanExecuteChangedFor(nameof(StartCommand)), NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsBusy
    {
        get; set;
    }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool CancelRequested
    {
        get; set;
    }
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool ShowProgress
    {
        get; set;
    }
    [ObservableProperty]
    public partial int Progress
    {
        get; set;
    }
    [ObservableProperty]
    public partial int TotalProgress
    {
        get; set;
    }
    private int foundItems;
    private int? completedItems;
    public string ActivityItemCount => completedItems is int completed
        ? $"{completed:N0} of {foundItems:N0} {(foundItems == 1 ? "item" : "items")}"
        : $"{foundItems:N0} {(foundItems == 1 ? "item" : "items")} found";
    [ObservableProperty] public partial string Elapsed { get; set; } = "00:00:00";
    [ObservableProperty] public partial string RemainingTime { get; set; } = "—";
    [ObservableProperty] public partial string Throughput { get; set; } = "—";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FooterStatusMessage))]
    public partial string Status { get; set; } = "Choose an operation and its inputs, then click Start.";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FooterStatusKind))]
    public partial RunStatus StatusOutcome { get; set; }
    public bool ShowFooterProgress => ShowRecoveryCheckProgress || IsRunProgressIndeterminate;
    public string FooterStatusMessage => ShowRecoveryCheckProgress ? "Checking for interrupted runs…" : Status;
    public StatusKind FooterStatusKind => ShowRecoveryCheckProgress ? StatusKind.Info : StatusOutcome switch
    {
        RunStatus.Success => StatusKind.Success,
        RunStatus.Warning => StatusKind.Warning,
        RunStatus.Failure => StatusKind.Failure,
        _ => StatusKind.Info
    };

    partial void OnShowProgressChanged(bool value)
    {
        if (!value)
        {
            StatusOutcome = RunStatus.Neutral;
            Status = "Choose an operation and its inputs, then click Start.";
        }
    }
    [ObservableProperty] public partial string RunTitle { get; set; } = "Current Progress";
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
    public bool CanCancel => IsBusy && !CancelRequested;
    internal bool CanCancelActiveRun => activeRun != null && CanCancel;
    public MainViewModel() : this(UserDataPaths.DesktopSettingsPath(), new RecoveryStore()) { }
    public MainViewModel(string settingsPath) : this(settingsPath, null) { }

    private MainViewModel(string settingsPath, RecoveryStore? recoveryStore)
    {
        RecipeDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "Recipes");
        bool isSharedProfile = recoveryStore != null;
        sharedProfile = isSharedProfile ? new SharedSettingsStore(settingsPath) : null;
        store = new(settingsPath, persistRenameBins: true, applyReleaseMigrations: isSharedProfile);
        OperationSections = OperationDefinitions.Sections.Select(section => new OperationSectionViewModel(this, section,
            Operations.Where(operation => operation.Available && operation.Section == section).ToArray())).ToArray();
        recovery = recoveryStore ?? new(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "Recovery"));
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
            Backdrop = store.LoadBackdrop();
            ValidateBeforeConversion = store.LoadValidateBeforeConversion();
            IgnoreLeadingTheForFileOrganization = store.LoadIgnoreLeadingTheForFileOrganization();
            var favouriteIds = store.LoadFavouriteOperations().ToHashSet(StringComparer.Ordinal);
            if (favouriteIds.Contains(OperationCatalog.Get(Action.FlattenAllLayers).Identifier))
                favouriteIds.Add(OperationCatalog.Get(Action.FlattenOneLayer).Identifier);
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
        RecoveryVerificationMode? moveRecoveryVerification = null)
    {
        store.Save(options, policy, theme, validateBeforeConversion, ignoreLeadingTheForFileOrganization, audioBitrates,
            backdrop: backdrop, rememberInputFolder: rememberInputFolder, recoveryVerification: recoveryVerification, saveResumableRun: saveResumableRun,
            checkForUpdatesOnStartup: checkForUpdatesOnStartup, checkForInterruptedRunsOnStartup: checkForInterruptedRunsOnStartup,
            checkTiming: checkTiming, moveRecoveryVerification: moveRecoveryVerification);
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
        if (SelectedOperation?.IsTagging == true)
        {
            foreach (string input in CurrentInputs)
                if (await CheckForRecoveryAsync(Directory.Exists(input) ? input : Path.GetDirectoryName(Path.GetFullPath(input))!)) return;
            await RunTaggingAsync();
            return;
        }
        if (SelectedOperation?.IsAudioAdjustment == true)
        {
            await RunAudioGainAsync();
            return;
        }
        if (SelectedOperation?.IsTrackGrouping == true)
        {
            await RunTrackGroupingAsync();
            return;
        }
        if (SelectedOperation?.IsFilenameRename == true)
        {
            await RunFilenameRenameAsync();
            return;
        }
        if (SelectedOperation?.IsValidation == true)
        {
            await ValidateAsync();
            return;
        }
        if (SelectedOperation is { IsOrganizer: true } or { IsFlatten: true })
        {
            foreach (string input in CurrentInputs)
            {
                string folder = Directory.Exists(input) ? input : Path.GetDirectoryName(Path.GetFullPath(input))!;
                if (await CheckForRecoveryAsync(folder, recurse: true))
                    return;
            }
            if (SelectedOperation.IsOrganizer) await ReviewAlphabeticalGroupingAsync();
            else await ReviewFlatteningAsync();
            return;
        }
        try
        {
            foreach (string input in CurrentInputs)
            {
                string folder = Directory.Exists(input) ? input : Path.GetDirectoryName(Path.GetFullPath(input))!;
                if (await CheckForRecoveryAsync(folder))
                    return;
            }
            await ExecuteAsync(null);
        }
        catch (Exception error) { StatusOutcome = RunStatus.Failure; Status = "Could not start: " + error.Message; }
    }
    [RelayCommand]
    private async Task CheckRecoveryAsync()
    {
        if (await CheckForRecoveryAsync()) return;
        StatusOutcome = RunStatus.Neutral;
        Status = "No interrupted runs found.";
    }

    internal Task CheckForRecoveryOnStartupAsync() =>
        CheckForInterruptedRunsOnStartup ? CheckForRecoveryAsync() : Task.CompletedTask;

    public async Task<bool> CheckForRecoveryAsync(string? folder = null, bool? recurse = null)
    {
        if (IsBusy)
            return true;
        IsBusy = true;
        RecoveryJob? resume = null;
        try
        {
            ShowRecoveryCheckProgress = true;
            var jobs = await Task.Run(() => recovery.Find(folder, recurse ?? Options.RecurseFolders));
            ShowRecoveryCheckProgress = false;
            // The modal owns input while the user decides. Show the normal
            // workspace behind it now that discovery has finished.
            IsBusy = false;
            RecoveryAvailable = jobs.Count > 0;
            RecoveryMessage = RecoveryAvailable ? $"Recovery available: {jobs.Count} interrupted run(s)." : "";
            if (!RecoveryAvailable)
                return false;
            StatusOutcome = RunStatus.Warning;
            Status = RecoveryMessage;
            if (ConfirmRecoveryAsync != null)
            {
                var choice = await ConfirmRecoveryAsync(jobs[0]);
                if (choice == RecoveryChoice.Resume)
                    resume = jobs[0];
                if (choice == RecoveryChoice.Abandon)
                {
                    IsBusy = true;
                    await Task.Run(() => recovery.Abandon(jobs[0]));
                    RecoveryAvailable = await Task.Run(() => recovery.Find().Count > 0);
                    RecoveryMessage = RecoveryAvailable ? "Other interrupted runs are available for recovery." : "";
                    StatusOutcome = RunStatus.Warning;
                    Status = "Interrupted run abandoned. Recovery files were kept.";
                    return true;
                }
            }
        }
        catch (Exception error) { StatusOutcome = RunStatus.Failure; Status = "Could not inspect recovery files: " + error.Message; return true; }
        finally
        {
            ShowRecoveryCheckProgress = false;
            IsBusy = false;
        }
        if (resume != null)
        try
        {
            if (resume.Kind == RecoveryKind.Recipe) await ResumeRecipeAsync(resume);
            else if (resume.Kind == RecoveryKind.Tagging) await RunTaggingAsync(resume);
            else if (resume.Kind == RecoveryKind.FileMoves) await RunFileOperationAsync(resume);
            else if (resume.Kind == RecoveryKind.TrackGrouping) await RunTrackGroupingAsync(resume);
            else if (resume.Kind == RecoveryKind.AudioGain) await RunAudioGainAsync(resume);
            else await ExecuteAsync(resume);
        }
        catch (Exception error) { StatusOutcome = RunStatus.Failure; Status = "Recovery stopped: " + error.Message; }
        return true; // Later never starts a fresh run over an interrupted one.
    }

    /// <summary>Starts a processing lifetime and resets the shared busy, progress and report presentation.</summary>
    private ProcessingRun BeginRun(string title, string status, bool isIndeterminate = false)
    {
        if (activeRun != null) throw new InvalidOperationException("A processing run is already active.");
        var run = new ProcessingRun(Report, elapsed => Elapsed = elapsed, updateEstimate: UpdateActivityEstimate);
        activeRun = run;
        try
        {
            IsBusy = true;
            CancelRequested = false;
            ShowProgress = true;
            RunTitle = title;
            Activity.Clear();
            lastMessage = "";
            activityRoot = string.IsNullOrWhiteSpace(FolderPath) ? null
                : Directory.Exists(FolderPath) ? Path.GetFullPath(FolderPath)
                : Path.GetDirectoryName(Path.GetFullPath(FolderPath));
            LastReport = null;
            ValidationFindings = [];
            retryRequests = [];
            Progress = TotalProgress = 0;
            UpdateActivityItemCount(0, completed: null);
            IsRunProgressIndeterminate = isIndeterminate;
            Elapsed = "00:00:00";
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
        run?.Dispose();
        if (run != null) Elapsed = run.Elapsed;
        activeRun = null;
        IsRunProgressIndeterminate = false;
        IsBusy = false;
        IsRecoveryMode = false;
    }

    private async Task ExecuteAsync(RecoveryJob? recoveryJob, IReadOnlyList<ConversionRetry>? retries = null)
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
            : Options;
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
                        IsRunProgressIndeterminate = true;
                        UpdateActivityItemCount(0, completed: null);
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
                else if (selectedInputs.Length > 0 || File.Exists(FolderPath) ||
                         OverwritePolicy == OverwritePolicy.Ask && resolveConflicts != null)
                    result = await new SelectionConversionService(recovery).RunAsync(new(action, CurrentInputs, runOptions, OverwritePolicy)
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
            CompleteActivityItemCount(result);
            if (!result.Cancelled)
            {
                Progress = 100;
                TotalProgress = 100;
            }
            Status = $"{(result.Cancelled ? "Cancelled" : "Processing finished")}: {result.Succeeded} succeeded, {result.Skipped} skipped, {result.Failed} failed.";
            int warnings = result.Files.Count(file => file.Warning != null);
            if (warnings > 0) Status += $" {warnings} completed with warnings.";
            StatusOutcome = RunStatusSummary.From(result);
            AppendActivityIssues(result.Files);
            AddActivity(Status);
        }
        catch (OperationCanceledException) { Status = "Cancelled. Unpublished changes were discarded."; AddActivity(Status); }
        catch (Exception e)
        {
            StatusOutcome = RunStatus.Failure;
            Status = e.Message;
            LastReport = new(RunTitle, DateTimeOffset.Now, false, [new ReportEntry(FolderPath, "Failed", e.Message, [])]);
            AddActivity(Status);
        }
        finally
        {
            EndRun(run);
            try
            {
                RecoveryAvailable = recovery.Find().Count > 0;
                RecoveryMessage = RecoveryAvailable ? "An interrupted run remains. Use Recover to review it." : "";
            }
            catch { /* The operation error remains visible in Status. */ }
        }
    }
    public async Task RetryFailedAsync()
    {
        if (CanRetry)
            await ExecuteAsync(null, retryRequests.ToArray());
    }

    private async Task RunFileOperationAsync(RecoveryJob? job = null, AlphabeticalGroupingSubmission? alphabetical = null,
        FlattenSubmission? flatten = null)
    {
        var run = BeginRun(job == null ? SelectedOperation?.Label ?? "File Operation" : "Recovery — " + job.Action,
            job == null ? "Preparing file moves…" : "Checking interrupted file moves…", isIndeterminate: true);
        IsRecoveryMode = job != null;
        if (job != null)
        {
            try
            {
                var service = new OperationExecutionService(recovery);
                var resumed = await Task.Run(() => service.ResumeAsync(job.JournalPath, run.Progress, run.Token));
                run.StopProgress();
                LastReport = resumed.Report;
                CompleteActivityItemCount(resumed);
                int succeeded = resumed.Report.Entries.Count(entry => entry.Status == "Succeeded");
                int failed = resumed.Report.Entries.Count(entry => entry.Status is "Failed" or "Blocked");
                int skipped = resumed.Report.Entries.Count(entry => entry.Status == "Skipped");
                StatusOutcome = RunStatusSummary.From(resumed.Report.Cancelled, succeeded, failed, skipped);
                if (!resumed.Report.Cancelled) Progress = TotalProgress = 100;
                Status = $"{(resumed.Report.Cancelled ? "File move recovery cancelled" : "File move recovery finished")}: {succeeded} completed, {skipped} skipped, {failed} failed.";
                AddActivity(Status);
            }
            catch (Exception error)
            {
                Status = "File move recovery stopped: " + error.Message;
                StatusOutcome = RunStatus.Failure;
            }
            finally { EndRun(run); RecoveryAvailable = recovery.Find().Count > 0; }
            return;
        }
        try
        {
            var result = alphabetical != null
                ? await new AlphabeticalOrganizer(recovery).ApplyPreviewAsync(CurrentInputs, alphabetical.Scope, alphabetical.Plan,
                    run.Progress, run.Token, alphabetical.IgnoreLeadingThe, MoveRecoveryVerification, SaveResumableRun, CheckTiming,
                    alphabetical.TrackIdSeparator)
                : await new FlattenFolderLayer(recovery).ApplyPreviewAsync(flatten!.Plan, flatten.SelectedGroups, run.Progress, run.Token,
                    MoveRecoveryVerification, SaveResumableRun, CheckTiming);
            run.StopProgress();
            LastReport = CompletionReport.FromConversion(RunTitle, result) with { ReportType = "File Organization Report" };
            CompleteActivityItemCount(result);
            if (!result.Cancelled) Progress = TotalProgress = 100;
            Status = $"{(result.Cancelled ? "Cancelled" : "File operation finished")}: {result.Succeeded} completed, {result.Skipped} skipped, {result.Failed} failed.";
            StatusOutcome = RunStatusSummary.From(result);
            AppendActivityIssues(result.Files);
            AddActivity(Status);
        }
        catch (OperationCanceledException) { Status = "File operation cancelled."; }
        catch (Exception error)
        {
            Status = "File operation stopped: " + error.Message;
            StatusOutcome = RunStatus.Failure;
            LastReport = new(RunTitle, DateTimeOffset.Now, false, [new ReportEntry(FolderPath, "Failed", error.Message, [])]);
        }
        finally
        {
            EndRun(run);
            RecoveryAvailable = recovery.Find().Count > 0;
        }
    }

    [RelayCommand(CanExecute = nameof(CanValidate))]
    private async Task ValidateAsync()
    {
        var run = BeginRun("Validate Karaoke Files", "Finding files to validate…", isIndeterminate: true);
        try
        {
            var result = await new ValidationService().ScanAsync(CurrentInputs, Options.RecurseFolders, run.Progress, run.Token);
            run.StopProgress();
            ValidationFindings = result.Findings;
            retryRequests = [];
            LastReport = CompletionReport.FromValidation(result);
            UpdateActivityItemCount(result.FoundItems, result.CompletedItems);
            if (!result.Cancelled)
                Progress = TotalProgress = 100;
            int issues = result.Findings.Count(f => f.Status != ValidationStatus.Valid);
            StatusOutcome = result.Cancelled ? RunStatus.Neutral : issues > 0 || result.Findings.Count == 0 ? RunStatus.Warning : RunStatus.Success;
            Status = $"Validation {(result.Cancelled ? "cancelled" : "finished")}: {result.Findings.Count - issues} valid, {issues} need attention. Use View Last Run Report to review.";
            AddActivity(Status);
        }
        catch (OperationCanceledException) { Status = "Validation cancelled. No files were changed."; }
        catch (Exception error)
        {
            Status = "Validation failed: " + error.Message;
            StatusOutcome = RunStatus.Failure;
            LastReport = new(RunTitle, DateTimeOffset.Now, false, [new ReportEntry(FolderPath, "Unreadable", error.Message, [])]);
        }
        finally { EndRun(run); }
    }

    internal void UpdateActivityEstimate(ProcessingEstimate? estimate)
    {
        long maxWholeSeconds = TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond;
        RemainingTime = estimate is { } value
            ? ProcessingRun.FormatDuration(TimeSpan.FromSeconds(Math.Min(Math.Ceiling(value.RemainingSeconds), maxWholeSeconds)))
            : "—";
        Throughput = estimate?.ItemsPerSecond switch
        {
            null => "—",
            < 0.1 => "<0.1 items/s",
            double rate => $"{rate:N1} items/s"
        };
    }

    private void UpdateActivityItemCount(int found, int? completed)
    {
        if (completed is int count) completed = Math.Clamp(count, 0, found);
        if (found == foundItems && completed == completedItems) return;
        foundItems = found;
        completedItems = completed;
        OnPropertyChanged(nameof(ActivityItemCount));
    }

    private void CompleteActivityItemCount(ConversionResult result) => UpdateActivityItemCount(result.Found,
        result.Cancelled ? result.Files.Count(file => !file.IsMetadata && file.Status != ConversionStatus.Cancelled) : result.Found);

    private void CompleteActivityItemCount(ExecutionResult result) => UpdateActivityItemCount(result.Found,
        result.Report.Cancelled ? result.Report.Entries.Count(entry => entry.Status is "Succeeded" or "Failed" or "Skipped" or "Blocked") : result.Found);

    internal void Report(ConversionProgress report)
    {
        bool preparationFinished = IsRunProgressIndeterminate && !report.IsIndeterminate;
        IsRunProgressIndeterminate = report.IsIndeterminate;
        Progress = report.FilePercent;
        TotalProgress = report.TotalPercent;
        UpdateActivityItemCount(report.Found, report.IsIndeterminate ? null : report.Completed);
        if (!report.ShowInActivity || IsRoutineSkip(report.ActivityLabel, report.ActivityDetail))
        {
            if (preparationFinished) Status = report.Message;
            return;
        }
        Status = report is { ActivityLabel: { } label, ActivitySource: { } source }
            ? FormatActivityMessage(label, source, report.ActivityDetail) : report.Message;
        if (lastMessage != Status)
        {
            AddActivity(Status);
            lastMessage = Status;
        }
    }

    private void AddActivity(string message) => Activity.Add(new(activeRun?.Elapsed ?? Elapsed, message));

    private static bool IsRoutineSkip(string? label, string? detail)
        => label == nameof(ConversionStatus.Skipped) && detail == "Names already clean.";

    private string FormatActivityMessage(string label, string source, string? detail)
    {
        string path = RelativeActivityPath(source, activityRoot);
        string? reason = detail?.Split(['\r', '\n'], 2)[0].Trim();
        return string.IsNullOrWhiteSpace(reason) ? $"{label}: {path}" : $"{label}: {path} — {reason}";
    }

    internal static string RelativeActivityPath(string source, string? root)
    {
        if (root == null || !Path.IsPathFullyQualified(source)) return source;
        string relative = Path.GetRelativePath(root, source);
        if (relative == ".")
        {
            string folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(root));
            return folder.Length == 0 ? root : folder;
        }
        if (Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return source;
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    // Completion can suppress progress callbacks still waiting on the UI dispatcher.
    private void AppendActivityIssues(IEnumerable<ConversionFileResult> files, string prefix = "")
    {
        var logged = Activity.Select(entry => entry.Message).ToHashSet(StringComparer.Ordinal);
        foreach (var file in files)
        {
            string label = file.Warning == null ? file.Status.ToString() : "Warning";
            string detail = file.Warning ?? file.Message;
            if ((file.Warning == null && file.Status is not (ConversionStatus.Skipped or ConversionStatus.Failed)) || IsRoutineSkip(label, detail))
                continue;
            string message = FormatActivityMessage(prefix + label, file.Source, detail);
            if (logged.Add(message))
                AddActivity(message);
        }
    }
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        CancelRequested = true;
        activeRun?.Cancel();
        Status = "Cancellation requested. Finishing any publication already in progress.";
    }
}





