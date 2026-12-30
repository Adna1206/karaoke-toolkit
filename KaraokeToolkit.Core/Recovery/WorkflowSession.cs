using System.Text;
using System.Text.Json;
using KaraokeToolkit.Core.FileOperations.DiscGrouping;
using KaraokeToolkit.Core.FileOperations.TrackGrouping;
using System.Text.Json.Serialization;
using OperationIdValue = KaraokeToolkit.Core.Execution.OperationId;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Recipes;
using KaraokeToolkit.Core.Tagging;
using KaraokeToolkit.Core.Audio;
using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Core.Recovery;

public enum RecoveryKind { Conversion, Recipe, Tagging, TrackGrouping, FileMoves, AudioGain }

internal sealed record WorkflowData
{
    public int Version { get; set; } = 2;
    public bool SaveResumableRun { get; set; } = true;
    public bool SkipUnavailableMoveGroups { get; set; }
    public int? ActiveMoveGroup { get; set; }
    // Journals written before this field was added contain SHA-256 fingerprints.
    public RecoveryVerificationMode VerificationMode { get; set; } = RecoveryVerificationMode.Sha256;
    // Journals without this field used a batch-wide fingerprint pass.
    public FileCheckTiming CheckTiming { get; set; } = FileCheckTiming.BeforeBatch;
    public RecoveryKind Kind { get; set; }
    public string? RequiredMachine { get; set; }
    public string[] Roots { get; set; } = [];
    public string[] Inputs { get; set; } = [];
    public string[] CurrentInputs { get; set; } = [];
    public RecipeDefinition? Recipe { get; set; }
    public List<RecipeStepResult> Steps { get; set; } = [];
    public bool StepStarted { get; set; }
    public Dictionary<string, string> Expected { get; set; } = new(InputSelection.Paths);
    public List<WorkflowConversion>? Conversions { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OperationIdValue? OperationId { get; set; }
    public bool CopyGrouping { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? TrackGroupingRoots { get; set; }
    public List<WorkflowMoveGroup>? Moves { get; set; }
    public TaggingPlanItem[] TagFiles { get; set; } = [];
    public bool TagStepStarted { get; set; }
    public TaggingOptions TagOptions { get; set; } = new();
    public ConversionOptions Processing { get; set; } = new();
    public Dictionary<string, ConversionFileResult> TagResults { get; set; } = new(InputSelection.Paths);
    public string? TagCurrent { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AudioGainItem[]? GainItems { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AudioGainRow[]? GainRows { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AudioGainOptions? GainOptions { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AudioKeyOptions? KeyOptions { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AudioTempoOptions? TempoOptions { get; set; }
    // Older checkpoints retain their originally approved filenames.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NameAdjustedCopies { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LabelKeyInCopyNames { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GainUseInputFolders { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GainDeleteOriginals { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GainPendingDeletion { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public OverwritePolicy GainPolicy { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GainCurrent { get; set; }
    public Dictionary<string, ConversionFileResult> GainResults { get; set; } = new(InputSelection.Paths);
    public string? Workspace { get; set; }
    public bool Finished { get; set; }
}

internal sealed class WorkflowConversion
{
    public required string Folder { get; set; }
    public required string[] Sources { get; set; }
    public string? Journal { get; set; }
    public ConversionResult? Result { get; set; }
}

internal sealed record WorkflowMove(string Source, string? Target, string Hash, bool Directory = false);
internal sealed class WorkflowMoveGroup
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? UnchangedCompanions { get; set; }
    public WorkflowMove[] Items { get; set; } = [];
    public bool CopyPrepared { get; set; }
    public string? SkipReason { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZipRewrite? ZipRewrite { get; set; }
    public List<ConversionFileResult>? Results { get; set; }
}

/// <summary>A durable recipe/tagging checkpoint. Transaction receipts are saved before backups
/// disappear; child conversions and frozen move plans close the gap inside an interrupted step.</summary>
internal sealed class WorkflowSession : IDisposable
{
    internal static readonly AsyncLocal<WorkflowSession?> Current = new();
    internal WorkflowData Data { get; private set; }
    internal string Journal { get; }
    internal RecoveryStore Store { get; }
    private readonly FileStream lease;
    private readonly WorkflowSession? previous;
    private readonly MoveCheckpointLog? moveLog;
    private const int ZipRenameWorkflowVersion = 4;
    private const int MultipleGroupingRootsWorkflowVersion = 5;

    internal WorkflowSession(RecoveryStore store, WorkflowData data)
    {
        Store = store;
        Data = data;
        data.RequiredMachine = SharedRecoveryIndex.RequiredMachine(data.Roots);
        string directory = Path.Combine(data.Roots[0], ".karaoke-job-workflow-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        Journal = Path.Combine(directory, "workflow.json");
        lease = RunSession.Lease(directory);
        previous = Current.Value;
        try
        {
            if (UsesMoveLog(data))
            {
                data.Version = MovePlanVersion(data);
                moveLog = MoveCheckpointLog.Create(Journal);
            }
            DurableJson.Write(Journal, Data);
            store.Register(Journal, Data.Roots);
        }
        catch { moveLog?.Dispose(); lease.Dispose(); throw; }
    }

    internal WorkflowSession(RecoveryStore store, RecoveryJob job)
    {
        Store = store;
        Journal = Path.GetFullPath(job.JournalPath);
        Data = Read(Journal);
        lease = RunSession.Lease(Path.GetDirectoryName(Journal)!);
        previous = Current.Value;
        try
        {
            if (RecoveryStore.IsAbandoned(Journal)) throw new IOException("This interrupted workflow was abandoned.");
            Data = Read(Journal, out int committedLength);
            if (Data.Finished) throw new IOException("This workflow has already finished.");
            if (UsesMoveLog(Data))
                moveLog = MoveCheckpointLog.Open(Journal, committedLength);
        }
        catch { lease.Dispose(); throw; }
    }

    internal static string[] RootsFor(IEnumerable<string> inputs) => inputs.Select(p => Directory.Exists(p) ? Path.GetFullPath(p) : Path.GetDirectoryName(Path.GetFullPath(p))!)
        .Distinct(InputSelection.Paths).ToArray();

    internal static WorkflowData Read(string journal) => Read(journal, out _);

    private static bool UsesMoveLog(WorkflowData data) => data.Kind is RecoveryKind.TrackGrouping or RecoveryKind.FileMoves;

    private static int MovePlanVersion(WorkflowData data) => data.TrackGroupingRoots != null
        ? MultipleGroupingRootsWorkflowVersion : data.Moves?.Any(group => group.ZipRewrite != null) == true
            ? ZipRenameWorkflowVersion : MoveCheckpointLog.WorkflowVersion;

    private static WorkflowData Read(string journal, out int committedLength)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(journal))!;
        if (Path.GetFileName(journal) != "workflow.json" || !Path.GetFileName(directory).StartsWith(".karaoke-job-workflow-", StringComparison.Ordinal))
            throw new IOException("Invalid workflow journal location.");
        RunSession.CheckPlainPath(journal);
        var data = JsonSerializer.Deserialize<WorkflowData>(File.ReadAllText(journal), DurableJson.Settings) ?? throw new IOException("Empty workflow journal.");
        bool standaloneGroups = UsesMoveLog(data);
        bool sameFolderRename = data.OperationId is OperationIdValue.RenameByPattern or OperationIdValue.ChangeTrackIdSeparator or OperationIdValue.CleanUpFilenames;
        if (standaloneGroups && data.Version != MovePlanVersion(data))
            throw new IOException("This file grouping or move uses an unsupported journal format. Resume it with the version that created it.");
        if ((!standaloneGroups && data.Version != 2) || !Enum.IsDefined(data.VerificationMode) || !Enum.IsDefined(data.CheckTiming) ||
            data.Kind is not (RecoveryKind.Recipe or RecoveryKind.Tagging or RecoveryKind.TrackGrouping or RecoveryKind.FileMoves or RecoveryKind.AudioGain) || data.Roots is not { Length: > 0 } ||
            data.Inputs == null || data.CurrentInputs == null || data.Steps == null || data.Expected == null || data.TagFiles == null || data.TagResults == null ||
            !InputSelection.Paths.Equals(Path.GetDirectoryName(directory), data.Roots[0])) throw new IOException("Invalid workflow checkpoint.");
        SharedRecoveryIndex.ValidateScope(journal, data.Roots, data.RequiredMachine);
        data.Expected = new(data.Expected, InputSelection.Paths);
        committedLength = standaloneGroups && !data.Finished ? MoveCheckpointLog.Replay(journal, data) : 0;
        if (data.SkipUnavailableMoveGroups && !(data.Kind == RecoveryKind.TrackGrouping || data.Kind == RecoveryKind.FileMoves &&
            data.OperationId is OperationIdValue.OrganizeFiles or OperationIdValue.OrganizeFolders or OperationIdValue.RenameByPattern or OperationIdValue.ChangeTrackIdSeparator or OperationIdValue.CleanUpFilenames
                or OperationIdValue.FlattenOneLayer or OperationIdValue.FlattenAllLayers or OperationIdValue.GroupByDiscId))
            throw new IOException("Only approved file plans can skip unavailable move groups.");
        foreach (string root in data.Roots)
        {
            if (!Path.IsPathFullyQualified(root) || !InputSelection.Paths.Equals(root, Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))))
                throw new IOException("Invalid workflow root.");
            if (!data.SkipUnavailableMoveGroups || InputSelection.Paths.Equals(root, data.Roots[0]))
                RunSession.CheckPlainPath(root);
        }
        void Check(string path, bool requirePlainPath = true)
        {
            if (!Path.IsPathFullyQualified(path) || !data.Roots.Any(root => IsWithin(root, path))) throw new IOException("Workflow path is outside the saved roots.");
            if (requirePlainPath) RunSession.CheckPlainPath(path);
        }
        foreach (string path in data.Inputs.Concat(data.CurrentInputs).Concat(data.Expected.Keys).Concat(data.TagFiles.Select(f => f.Path)).Concat(data.TagResults.Keys)) Check(path);
        foreach (var step in data.Steps)
        foreach (var file in step.Result.Files)
            foreach (string output in file.Outputs) Check(output);
        foreach (var plan in data.Conversions ?? [])
        {
            Check(plan.Folder); foreach (string source in plan.Sources) Check(source);
            if (plan.Journal != null && (Path.GetFileName(plan.Journal) != "run.json" ||
                !InputSelection.Paths.Equals(Path.GetDirectoryName(Path.GetDirectoryName(plan.Journal)), plan.Folder))) throw new IOException("Invalid child conversion journal.");
            foreach (var file in plan.Result?.Files ?? []) foreach (string output in file.Outputs) Check(output);
        }
        var moveGroups = data.Moves ?? [];
        var zipGroups = moveGroups.Where(group => group.ZipRewrite != null).ToArray();
        if (zipGroups.Length > 0 && (data.Kind != RecoveryKind.FileMoves ||
            !sameFolderRename && data.OperationId != OperationIdValue.GroupByDiscId ||
            zipGroups.Any(group => !ZipRenamePublication.IsValid(group)) ||
            zipGroups.Select(group => group.ZipRewrite!.WorkspaceId).Distinct().Count() != zipGroups.Length))
            throw new IOException("Invalid ZIP rename checkpoint.");
        for (int index = 0; index < moveGroups.Count; index++)
        {
            var group = moveGroups[index];
            bool requirePlainPath = !data.SkipUnavailableMoveGroups || data.ActiveMoveGroup == index ||
                group.Results?.Any(result => result.Status == ConversionStatus.Succeeded) == true;
            if (group.UnchangedCompanions is { } companions)
            {
                if (data.OperationId != OperationIdValue.CleanUpFilenames || group.Items.Length == 0 ||
                    companions.Any(path => string.IsNullOrEmpty(path) || !FileOperations.KaraokeCompanions.IsMember(path) ||
                        FileOperations.KaraokeCompanions.ApprovalGroup(path) != FileOperations.KaraokeCompanions.ApprovalGroup(group.Items[0].Source)))
                    throw new IOException("Invalid cleanup companion checkpoint.");
                foreach (string path in companions) Check(path, requirePlainPath);
            }
            foreach (var move in group.Items)
            {
                if (group.SkipReason != null && move.Target == null) continue;
                Check(move.Source, requirePlainPath);
                if (move.Target != null) Check(move.Target, requirePlainPath);
            }
        }
        if (data.Expected.Values.Any(hash => hash != "directory" && !RecoveryFingerprint.IsValid(hash, data.VerificationMode))) throw new IOException("Invalid workflow fingerprint.");
        if (data.TagFiles.Select(f => f.Path).Distinct(InputSelection.Paths).Count() != data.TagFiles.Length ||
            data.TagResults.Keys.Any(p => !data.TagFiles.Any(f => InputSelection.Paths.Equals(f.Path, p))) ||
            data.TagCurrent != null && !data.TagFiles.Any(f => InputSelection.Paths.Equals(f.Path, data.TagCurrent))) throw new IOException("Invalid tagging checkpoint.");
        if (data.Workspace != null)
        {
            Check(data.Workspace);
            string name = Path.GetFileName(data.Workspace);
            if (!name.StartsWith(".karaoke-job-", StringComparison.Ordinal) || !Guid.TryParseExact(name[13..], "N", out _)) throw new IOException("Invalid workflow transaction workspace.");
        }
        bool perItem = data.CheckTiming == FileCheckTiming.BeforeItem;
        if (perItem && (data.Kind is not (RecoveryKind.TrackGrouping or RecoveryKind.FileMoves) || data.Moves == null))
            throw new IOException("Item check timing is only valid for standalone move plans.");
        bool ValidFingerprint(WorkflowMoveGroup group, WorkflowMove move) =>
            RecoveryFingerprint.IsValid(move.Hash, group.ZipRewrite?.Verification ?? data.VerificationMode) ||
            data.SkipUnavailableMoveGroups && move.Hash == "" && !group.CopyPrepared &&
            group.Results?.All(result => result.Status != ConversionStatus.Succeeded) == true ||
            perItem && move.Hash == "" && !group.CopyPrepared &&
            group.Results?.Any(result => result.Status == ConversionStatus.Succeeded) != true &&
            group.Items.All(item => item.Target == null || item.Hash == "");
        var groupingRoots = data.TrackGroupingRoots?.ToHashSet(InputSelection.Paths);
        if (groupingRoots != null && (data.Kind != RecoveryKind.TrackGrouping || !groupingRoots.Contains(data.Roots[0]) ||
            groupingRoots.Count != data.TrackGroupingRoots!.Length || !groupingRoots.IsSubsetOf(data.Roots)))
            throw new IOException("Invalid track grouping roots.");
        if (data.Kind == RecoveryKind.TrackGrouping && (data.OperationId != OperationIdValue.GroupByTrackId || data.Moves is not { Count: > 0 } ||
            data.Moves.Any(g => g.Items.Length == 0 || g.Items.Any(m =>
                m.Target == null || InputSelection.Paths.Equals(m.Source, m.Target) ||
                (groupingRoots == null ? !IsWithin(data.Roots[0], m.Target) : m.Directory ||
                    !WorkflowMoves.IsNormalizedPath(m.Source) || !WorkflowMoves.IsNormalizedPath(m.Target) ||
                    !TrackGroupingPlanner.HasGroupingRoot(m.Source, m.Target, groupingRoots) ||
                    !InputSelection.Paths.Equals(Path.GetDirectoryName(g.Items[0].Source), Path.GetDirectoryName(m.Source)) ||
                    !InputSelection.Paths.Equals(Path.GetFileName(m.Source), Path.GetFileName(m.Target))) ||
                !ValidFingerprint(g, m)))))
            throw new IOException("Invalid track grouping checkpoint.");
        if (data.ActiveMoveGroup is int active &&
            (!standaloneGroups ||
             data.Moves == null || active < 0 || active >= data.Moves.Count || data.Moves[active].Results != null ||
             data.Moves.Take(active).Any(group => group.Results == null)))
            throw new IOException("Invalid interrupted move group checkpoint.");
        if (data.CopyGrouping && data.Moves != null &&
            data.Moves!.Where((group, index) => index != data.ActiveMoveGroup).Any(group => group.CopyPrepared && group.Results == null))
            throw new IOException("A prepared copy has no matching interrupted group checkpoint.");
        var movePaths = sameFolderRename || data.OperationId == OperationIdValue.GroupByDiscId
            ? StringComparer.Ordinal : InputSelection.Paths;
        if (data.Kind == RecoveryKind.FileMoves && (data.OperationId is not (OperationIdValue.OrganizeFiles or
            OperationIdValue.OrganizeFolders or OperationIdValue.FlattenOneLayer or OperationIdValue.FlattenAllLayers or
            OperationIdValue.RenameByPattern or OperationIdValue.ChangeTrackIdSeparator or OperationIdValue.CleanUpFilenames or OperationIdValue.GroupByDiscId) ||
            data.CopyGrouping || data.Moves is not { Count: > 0 } || data.Moves.Any(g => g.Items.Length == 0 || g.Items.Any(m =>
                m.Target != null ? !ValidFingerprint(g, m) || movePaths.Equals(m.Source, m.Target) &&
                    !(data.OperationId == OperationIdValue.GroupByDiscId && g.ZipRewrite != null)
                : g.SkipReason == null && (!m.Directory || m.Hash != "empty" || data.Roots.Contains(m.Source, InputSelection.Paths))))))
            throw new IOException("Invalid standalone file move checkpoint.");
        if (sameFolderRename &&
            (data.Kind != RecoveryKind.FileMoves || data.Moves!.Any(group =>
                group.SkipReason != null || group.Items.Any(move => move.Directory || move.Target == null ||
                    !InputSelection.Paths.Equals(Path.GetDirectoryName(group.Items[0].Source), Path.GetDirectoryName(move.Source)) ||
                    !InputSelection.Paths.Equals(Path.GetDirectoryName(move.Source), Path.GetDirectoryName(move.Target))))))
            throw new IOException("Invalid filename rename checkpoint.");
        if (data.OperationId == OperationIdValue.GroupByDiscId &&
            (data.Kind != RecoveryKind.FileMoves || data.Moves!.Any(group =>
                group.SkipReason != null || group.Items.Any(move => move.Directory || move.Target == null ||
                    !InputSelection.Paths.Equals(Path.GetDirectoryName(group.Items[0].Source), Path.GetDirectoryName(move.Source)) ||
                    !InputSelection.Paths.Equals(Path.GetDirectoryName(group.Items[0].Target!), Path.GetDirectoryName(move.Target)) ||
                    !DiscGroupingService.IsDestination(move.Source, move.Target)))))
            throw new IOException("Invalid Disc ID grouping checkpoint.");
        if (data.Kind == RecoveryKind.Recipe)
        {
            RecipeOperations.Validate(data.Recipe!);
            if (data.Steps.Count > data.Recipe!.Steps.Count || data.Steps.Where((s, i) => s.Number != i + 1 || s.OperationId != data.Recipe.Steps[i].OperationId).Any())
                throw new IOException("Invalid completed recipe steps.");
        }
        if (data.Kind == RecoveryKind.AudioGain)
            AudioGainRecovery.Validate(data);
        data.TagResults = new(data.TagResults, InputSelection.Paths);
        return data;
    }

    internal static bool IsWithin(string root, string path) => InputSelection.Paths.Equals(root, Path.GetFullPath(path)) ||
        Path.GetFullPath(path).StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    internal void Save()
    {
        if (moveLog != null) throw new InvalidOperationException("Save move progress through the group checkpoint.");
        DurableJson.Write(Journal, Data);
    }
    internal void Enter() => Current.Value = this;
    internal void StartStep(CancellationToken token = default)
    {
        Data.Expected = Capture(Data.CurrentInputs, Data.VerificationMode, token);
        Data.StepStarted = true;
        Data.Conversions = null; Data.Moves = null;
        Data.TagStepStarted = false; Data.TagFiles = []; Data.TagResults.Clear(); Data.TagCurrent = null;
        Save();
    }
    internal void CompleteStep(RecipeStepResult result, string[] next)
    {
        var checkpoint = Data with
        {
            Steps = [.. Data.Steps, result],
            CurrentInputs = next,
            StepStarted = false,
            Conversions = null,
            Moves = null,
            Workspace = null,
            TagStepStarted = false,
            TagFiles = [],
            TagResults = new(InputSelection.Paths),
            TagCurrent = null,
            Expected = Capture(next, Data.VerificationMode)
        };
        DurableJson.Write(Journal, checkpoint);
        Data = checkpoint;
    }
    internal void VerifyExpected()
    {
        foreach (var item in Data.Expected)
        {
            var attributes = RunSession.CheckPlainPath(item.Key);
            bool isDirectory = attributes is { } found && (found & FileAttributes.Directory) != 0;
            if (item.Value == "directory" ? !isDirectory : attributes == null || isDirectory ||
                RecoveryFingerprint.Hash(item.Key, Data.VerificationMode) != item.Value)
            {
                bool pendingMove = Data.Moves?.Where(g => g.Results == null).SelectMany(g => g.Items).Any(m =>
                    m.Target == null ? InputSelection.Paths.Equals(m.Source, item.Key) && item.Value == "directory" && !Directory.Exists(m.Source)
                        : IsWithin(m.Source, item.Key) && !WorkflowMoves.Exists(m.Source) && WorkflowMoves.Exists(m.Target) && WorkflowMoves.Hash(m.Target, m.Directory, Data.VerificationMode) == m.Hash) == true;
                if (!pendingMove) throw new IOException("Saved workflow input/output changed or disappeared: " + item.Key);
            }
        }
    }
    internal static Dictionary<string, string> Capture(IEnumerable<string> paths,
        RecoveryVerificationMode mode = RecoveryVerificationMode.Sha256, CancellationToken token = default)
    {
        var result = new Dictionary<string, string>(InputSelection.Paths);
        foreach (string path in InputSelection.ScanEntries(paths, token))
        {
            var attributes = RunSession.CheckPlainPath(path);
            if (attributes == null) throw new IOException("Workflow input/output is missing: " + path);
            if ((attributes.Value & FileAttributes.Directory) == 0) result[path] = RecoveryFingerprint.Hash(path, mode);
            else
                foreach (string folder in ConversionService.EnumerateFolders(path, true, token))
                {
                    result[folder] = "directory";
                    foreach (string file in InputSelection.ScanEntries(Directory.EnumerateFiles(folder), token))
                    {
                        RunSession.CheckPlainPath(file);
                        result[file] = RecoveryFingerprint.Hash(file, mode);
                    }
                }
        }
        return result;
    }
    internal void Attach(string workspace) { Data.Workspace = workspace; Save(); }
    /// <summary>Durably records published content and removed paths before transaction backups can be cleaned.</summary>
    internal void Published(IReadOnlyList<string> outputs, IReadOnlyList<string> removed, TransactionJournal transaction)
    {
        foreach (string path in removed) Data.Expected.Remove(path);
        bool sameMode = RecoveryFingerprint.Parse(transaction.VerificationMode) == Data.VerificationMode;
        for (int i = 0; i < outputs.Count; i++)
            Data.Expected[outputs[i]] = sameMode ? transaction.Outputs[i].Hash : RecoveryFingerprint.Hash(outputs[i], Data.VerificationMode);
        if ((Data.Kind == RecoveryKind.Tagging || Data.TagStepStarted) && Data.TagCurrent != null)
            Data.TagResults[Data.TagCurrent] = new(Data.TagCurrent, ConversionStatus.Succeeded, outputs, "Tags verified and published.");
        if (Data.Kind == RecoveryKind.AudioGain && Data.GainCurrent != null)
        {
            var index = Array.FindIndex(Data.GainRows!, r => InputSelection.Paths.Equals(r.Source, Data.GainCurrent));
            var row = Data.GainRows![index];
            bool separate = AudioGainRecovery.UsesSeparateRetirement(Data, row);
            bool retiring = separate && outputs.Count == 0;
            string[] adjusted = AudioGainService.Outputs(row);
            var originals = AudioGainService.OriginalsToRemove(Data.GainItems![index], AudioGainRecovery.DeletesOriginals(Data, row) && (!separate || retiring));
            if ((retiring ? !Data.GainPendingDeletion && !Data.GainResults.ContainsKey(row.Source)
                    : !outputs.SequenceEqual(adjusted, InputSelection.Paths)) ||
                !removed.Except(outputs, InputSelection.Paths).ToHashSet(InputSelection.Paths).SetEquals(originals))
                throw new IOException("Publication differs from the saved audio gain plan.");
            Data.GainPendingDeletion = separate && !retiring;
            if (!Data.GainPendingDeletion)
                Data.GainResults[row.Source] = new(row.Source, ConversionStatus.Succeeded, adjusted,
                    AudioGainService.GainMessage(row, AudioGainRecovery.DeletesOriginals(Data, row)));
        }
        Save();
    }
    /// <summary>Resolves the attached transaction and records its publication before deleting disposable files.</summary>
    /// <remarks>Uses the workflow's saved state; failures leave its workspace available for a later recovery attempt.</remarks>
    internal void RecoverTransaction()
    {
        if (Data.Workspace == null || !Directory.Exists(Data.Workspace)) return;
        string path = Path.Combine(Data.Workspace, "recovery.json");
        var audioRow = Data.Kind == RecoveryKind.AudioGain
            ? Data.GainRows!.Single(row => InputSelection.Paths.Equals(row.Source, Data.GainCurrent)) : null;
        bool retiring = audioRow != null && AudioGainRecovery.IsRetirementWorkspace(Data, audioRow);
        using var destinationLease = retiring ? AudioGainRecovery.VerifyPublishedOutputs(Data, audioRow!) : null;
        TransactionJournal? journal = null;
        IReadOnlyList<string>? outputs;
        if (audioRow != null)
            outputs = FileTransactionRecovery.Recover(Data.Workspace, transaction =>
            {
                AudioGainRecovery.ValidateTransaction(Data, transaction, retiring);
                journal = transaction;
            }, retireOnly: retiring);
        else
        {
            journal = File.Exists(path) ? JsonSerializer.Deserialize<TransactionJournal>(File.ReadAllText(path)) : null;
            outputs = FileTransactionRecovery.Recover(Data.Workspace);
        }
        if (outputs != null)
            Published(outputs, journal!.Backups.Select(b => Path.Combine(Path.GetDirectoryName(Data.Workspace)!, b.Name)).ToArray(), journal);
        RecoveryWorkspaceCleanup.Delete(Data.Workspace);
        Data.Workspace = null; Save();
    }
    internal void RecordChild(string journal, RunData child)
    {
        if (Data.Kind != RecoveryKind.Recipe || Data.Conversions == null) return;
        if (!InputSelection.Paths.Equals(child.OwnerWorkflow, Journal)) throw new IOException("Child conversion belongs to a different workflow.");
        var plan = Data.Conversions.Single(p => InputSelection.Paths.Equals(p.Folder, child.Request.Folder));
        plan.Journal = journal;
        if (child.Finished)
            plan.Result = new(child.Results.Values.Concat(child.MetadataResults.Values.Where(r => r.Status is ConversionStatus.Failed or ConversionStatus.Skipped)).ToArray(), false) { Found = child.Sources.Length };
        Save();
    }
    internal bool HasPendingPublication => Data.Workspace != null && Directory.Exists(Data.Workspace);
    internal void BeginMoveGroup(int index)
    {
        if (moveLog == null || Data.ActiveMoveGroup == index) return;
        moveLog.Begin(index, Data.Moves![index]);
        Data.ActiveMoveGroup = index;
    }

    internal void PrepareCopyGroup(int index, WorkflowMove[] verified)
    {
        var group = Data.Moves![index];
        if (moveLog == null || !Data.CopyGrouping || Data.ActiveMoveGroup != index || group.CopyPrepared)
            throw new InvalidOperationException("Only the active copy group can be prepared.");
        moveLog.PrepareCopy(index, verified);
        group.Items = verified;
        group.CopyPrepared = true;
    }

    internal void CompleteMoveGroup(int index, List<ConversionFileResult> results)
    {
        Data.Moves![index].Results = results;
        Data.ActiveMoveGroup = null;
        if (moveLog != null) moveLog.Complete(index, results);
        else Save();
    }

    internal void Finish(bool interruptedMoveOnly = false)
    {
        // A cleared active checkpoint proves item-only recovery has settled. Later groups
        // were never started and their source paths may have changed independently.
        bool partialMove = !interruptedMoveOnly && !Data.CopyGrouping && !Data.SkipUnavailableMoveGroups &&
            Data.Moves?.Any(group => group.Results == null && group.SkipReason == null &&
            group.Items.Any(move => !WorkflowMoves.MovePathExists(move, move.Source, Data.OperationId is OperationIdValue.RenameByPattern or OperationIdValue.CleanUpFilenames))) == true;
        if (HasPendingPublication || Data.ActiveMoveGroup != null || partialMove ||
            Data.Conversions?.Any(p => p.Journal != null && File.Exists(p.Journal) && !RunSession.Read(p.Journal).Finished) == true)
            throw new IOException("An interrupted publication remains. Use Recover to resume this workflow.");
        Data.Finished = true;
        // Seal the final state before deleting the log and index during workspace cleanup.
        try { DurableJson.Write(Journal, Data); }
        catch { Data.Finished = false; throw; }
        SharedRecoveryIndex.Remove(Journal, Data.Roots);
        DurableJson.Delete(Store.IndexPath(Journal));
    }
    public void Dispose()
    {
        if (Current.Value == this) Current.Value = previous;
        moveLog?.Dispose();
        lease.Dispose();
        if (Data.Finished) RecoveryWorkspaceCleanup.Delete(Path.GetDirectoryName(Journal)!, "workflow.json");
    }

    internal static string TreeHash(string directory, RecoveryVerificationMode mode = RecoveryVerificationMode.Sha256,
        Action<string>? visitDirectory = null, Func<string, string>? fingerprintFile = null, Action<string>? checkEntry = null)
    {

        using var digest = mode == RecoveryVerificationMode.None ? null : RecoveryFingerprint.CreateContentHash(
            mode == RecoveryVerificationMode.MetadataOnly ? RecoveryVerificationMode.XxHash128 : mode);
        void Visit(string folder)
        {
            RunSession.CheckPlainPath(folder);
            visitDirectory?.Invoke(folder);
            foreach (string entry in Directory.GetFileSystemEntries(folder).Order(InputSelection.Paths))
            {
                checkEntry?.Invoke(entry);
                RunSession.CheckPlainPath(entry);
                digest?.Append(Encoding.UTF8.GetBytes(Path.GetRelativePath(directory, entry) + "\n"));
                if (Directory.Exists(entry)) Visit(entry);
                else
                {
                    string fingerprint = fingerprintFile?.Invoke(entry) ?? RecoveryFingerprint.Hash(entry, mode);
                    digest?.Append(Encoding.UTF8.GetBytes(fingerprint));
                }
            }
        }
        Visit(directory);
        return digest?.GetHex() ?? "unverified";
    }
}
