using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Settings;
using System.Text.Json;

namespace KaraokeToolkit.Core.Recovery;

public sealed record RecoveryJob(string JournalPath, string Folder, string Action, int Completed, int Total, string? Problem = null)
{
    public RecoveryKind Kind { get; init; }
    public bool ContinueBatchAfterRecovery { get; init; } = true;
}

/// <summary>Finds interrupted runs without scanning a drive. The folder journal remains authoritative.</summary>
public sealed class RecoveryStore
{
    internal string IndexDirectory
    {
        get;
    }
    public RecoveryStore(string? indexDirectory = null) => IndexDirectory = indexDirectory ?? UserDataPaths.RecoveryDirectory();

    /// <summary>Discovers unfinished jobs through the startup index or an explicitly supplied folder scope.</summary>
    /// <remarks>Excludes jobs whose leases are held and folds child conversions into their owning workflow.
    /// Discovery does not resume publication or sweep orphan transaction backups.</remarks>
    public IReadOnlyList<RecoveryJob> Find(string? folder = null, bool recurse = true) =>
        FindScoped(folder == null ? null : [folder], recurse);

    internal IReadOnlyList<RecoveryJob> FindInFolders(IReadOnlyList<string> folders) =>
        folders.Count == 0 ? [] : FindScoped(folders, recurse: false);

    private IReadOnlyList<RecoveryJob> FindScoped(IReadOnlyList<string>? folders, bool recurse)
    {
        var scope = folders?.Where(folder => !string.IsNullOrWhiteSpace(folder)).Select(Path.GetFullPath).ToArray();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in scope ?? [])
        {
            if (!Directory.Exists(folder)) continue;
            foreach (string directory in ConversionService.EnumerateFolders(folder, recurse))
            {
                foreach (string run in Directory.GetDirectories(directory, ".karaoke-job-run-*"))
                    paths.Add(Path.Combine(run, "run.json"));
                foreach (string workflow in Directory.GetDirectories(directory, ".karaoke-job-workflow-*"))
                    paths.Add(Path.Combine(workflow, "workflow.json"));
            }
        }
        // Workflow indexes also cover selections spanning several source folders.
        if (Directory.Exists(IndexDirectory))
            foreach (string index in Directory.GetFiles(IndexDirectory, "*.json"))
                try
                {
                    string? path = JsonSerializer.Deserialize<string>(File.ReadAllText(index));
                    if (path != null && (scope == null || Path.GetFileName(path) == "workflow.json")) paths.Add(path);
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        var jobs = new List<RecoveryJob>();
        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                continue;
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            if (Path.GetFileName(path) == "workflow.json")
            {
                if (!Path.GetFileName(directory).StartsWith(".karaoke-job-workflow-", StringComparison.Ordinal)) continue;
                FileStream workflowLease;
                try { RunSession.CheckPlainPath(directory); workflowLease = RunSession.Lease(directory); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                using (workflowLease)
                {
                    if (IsAbandoned(path)) continue;
                    try
                    {
                        var workflow = WorkflowSession.Read(path);
                        if (scope != null && !workflow.Roots.Any(root => scope.Any(folder =>
                            WorkflowSession.IsWithin(root, folder) || WorkflowSession.IsWithin(folder, root)))) continue;
                        if (!workflow.Finished && workflow.Kind is RecoveryKind.TrackGrouping or RecoveryKind.FileMoves)
                            jobs.Add(new(path, workflow.Roots[0], workflow.Kind == RecoveryKind.TrackGrouping ? "Group by Track ID" : workflow.OperationId!.Value.ToString(),
                                workflow.Moves!.Count(g => g.Results != null), workflow.Moves!.Count, MoveRecoveryProblem(workflow))
                            { Kind = workflow.Kind, ContinueBatchAfterRecovery = workflow.SaveResumableRun });
                        else if (!workflow.Finished && workflow.Kind == RecoveryKind.AudioGain)
                            jobs.Add(new(path, workflow.Roots[0], workflow.OperationId == OperationId.ChangeAudioKey ? "Change Audio Key" : "Normalize Audio Gain",
                                workflow.GainResults.Count, workflow.GainRows!.Length)
                            { Kind = workflow.Kind });
                        else if (!workflow.Finished)
                            jobs.Add(new(path, workflow.Roots[0], workflow.Kind == RecoveryKind.Recipe ? "Recipe — " + workflow.Recipe!.Name : "Tag Karaoke Files",
                                workflow.Kind == RecoveryKind.Recipe ? workflow.Steps.Count : workflow.TagResults.Count,
                                workflow.Kind == RecoveryKind.Recipe ? workflow.Recipe!.Steps.Count : workflow.TagFiles.Length)
                            { Kind = workflow.Kind, ContinueBatchAfterRecovery = workflow.Kind == RecoveryKind.Recipe || workflow.SaveResumableRun });
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or NullReferenceException)
                    { jobs.Add(new(path, Path.GetDirectoryName(directory)!, "Workflow recovery needs attention", 0, 0, "The workflow journal could not be read safely. Keep the recovery files for inspection. " + e.Message) { Kind = RecoveryKind.Recipe }); }
                }
                continue;
            }
            if (Path.GetFileName(path) != "run.json" || !Path.GetFileName(directory).StartsWith(".karaoke-job-run-", StringComparison.Ordinal))
                continue;
            FileStream lease;
            try
            {
                RunSession.CheckPlainPath(directory);
                lease = RunSession.Lease(directory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            using (lease)
            {
                if (IsAbandoned(path)) continue;
                try
                {
                    var data = RunSession.Read(path);
                    // A recipe owns continuation of its child runs; offer one prompt for the workflow.
                    if (data.OwnerWorkflow != null && File.Exists(data.OwnerWorkflow))
                    {
                        if (IsAbandoned(data.OwnerWorkflow)) continue;
                        var owner = WorkflowSession.Read(data.OwnerWorkflow);
                        if (!owner.Finished && owner.Conversions?.Any(c => InputSelection.Paths.Equals(c.Journal, path)) == true)
                        {
                            // Revisit discovery still finds the parent through its child when
                            // the startup index was lost and the selected root is a later folder.
                            try
                            {
                                using var ownerLease = RunSession.Lease(Path.GetDirectoryName(data.OwnerWorkflow)!);
                                if (IsAbandoned(data.OwnerWorkflow)) continue;
                                jobs.Add(new(data.OwnerWorkflow, owner.Roots[0], "Recipe — " + owner.Recipe!.Name, owner.Steps.Count, owner.Recipe.Steps.Count) { Kind = RecoveryKind.Recipe });
                            }
                            catch (IOException) { /* The parent is active; do not offer it or its child. */ }
                            continue;
                        }
                    }
                    if (!data.Finished)
                        jobs.Add(new(path, data.Request.Folder, data.Request.Action.ToString(), data.Results.Count, data.Sources.Length,
                            ConversionRecoveryProblem(data))
                        { ContinueBatchAfterRecovery = data.ContinueBatchAfterRecovery });
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or NullReferenceException)
                {
                    jobs.Add(new(path, Path.GetDirectoryName(directory)!, "Recovery needs attention", 0, 0,
                        "The journal could not be read safely. Keep the recovery files for inspection. " + e.Message));
                }
            }
        }
        return jobs.DistinctBy(j => j.JournalPath, InputSelection.Paths).ToArray();
    }

    public void Abandon(RecoveryJob job)
    {
        string journal = Path.GetFullPath(job.JournalPath);
        string directory = Path.GetDirectoryName(journal)!;
        string prefix = Path.GetFileName(journal) switch
        {
            "run.json" => ".karaoke-job-run-",
            "workflow.json" => ".karaoke-job-workflow-",
            _ => throw new IOException("Invalid recovery journal.")
        };
        if (!Path.GetFileName(directory).StartsWith(prefix, StringComparison.Ordinal) ||
            RunSession.CheckPlainPath(journal) is not { } attributes || (attributes & FileAttributes.Directory) != 0)
            throw new IOException("The recovery journal is missing or invalid.");

        using var lease = RunSession.Lease(directory);
        if (!IsAbandoned(journal))
            DurableJson.Write(journal + ".abandoned", DateTimeOffset.UtcNow);
    }

    internal static bool IsAbandoned(string journal) => File.Exists(journal + ".abandoned");

    internal string IndexPath(string journal) => Path.Combine(IndexDirectory, Path.GetFileName(Path.GetDirectoryName(journal)) + ".json");
    private static string? ConversionRecoveryProblem(RunData data) =>
        !RecoveryFingerprint.IsContentVerified(data.VerificationMode) && data.Workspace != null &&
        !data.HasCurrentReceipt && File.Exists(Path.Combine(data.Workspace, "recovery.json"))
            ? "Interrupted publication has no content fingerprints. Keep the workspace for manual recovery."
            : null;

    private static string? MoveRecoveryProblem(WorkflowData workflow)
    {
        if (workflow.ActiveMoveGroup is int index && workflow.Moves![index] is { ZipRewrite: { } rewrite } group &&
            !RecoveryFingerprint.IsContentVerified(rewrite.Verification) &&
            File.Exists(Path.Combine(ZipRenamePublication.Workspace(group), "recovery.json")))
            return "Interrupted ZIP publication has no content fingerprints. Keep the workspace for manual recovery.";
        if (workflow.VerificationMode == RecoveryVerificationMode.None ||
            workflow.CopyGrouping && !RecoveryFingerprint.IsContentVerified(workflow.VerificationMode))
            return "This run has insufficient fingerprints for automatic recovery. Keep the journal for manual review.";
        return null;
    }

    internal void Register(string journal)
    {
        Directory.CreateDirectory(IndexDirectory);
        DurableJson.Write(IndexPath(journal), journal);
    }
}

internal static class DurableJson
{
    // Human-readable checkpoints must not depend on enum member ordering.
    internal static System.Text.Json.JsonSerializerOptions Settings { get; } = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal static void Write<T>(string path, T value)
    {
        string temporary = path + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Settings);
            stream.Flush(flushToDisk: true);
        }
        // Windows readers/scanners can briefly deny replacement. Keep the old journal
        // intact and retry only the atomic rename; never fall back to an in-place write.
        Retry(() => File.Move(temporary, path, overwrite: true));
    }

    internal static void Delete(string path) => Retry(() => File.Delete(path));

    private static void Retry(Action action)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { action(); return; }
            catch (Exception error) when (attempt < 4 && (error is IOException or UnauthorizedAccessException))
            { Thread.Sleep(25 * (attempt + 1)); }
        }
    }
}

internal sealed class RunData
{
    public bool ContinueBatchAfterRecovery { get; set; } = true;
    // Previous conversion journals used SHA-256.
    public RecoveryVerificationMode VerificationMode { get; set; } = RecoveryVerificationMode.Sha256;
    public string? OwnerWorkflow { get; set; }
    public int Version { get; set; } = 2;
    public required ConversionRequest Request
    {
        get; set;
    }
    public OverwritePolicy Policy
    {
        get; set;
    }
    public bool ValidateBeforeConversion
    {
        get; set;
    }
    public string[] Sources { get; set; } = [];
    // A missing baseline means per-item timing, including journals written before this setting.
    public Dictionary<string, ConversionInputSnapshot>? BatchInputs { get; set; }
    public Dictionary<string, ConversionFileResult> Results { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ConversionFileResult> MetadataResults { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PublicationWarning { get; set; }
    internal bool HasCurrentReceipt => Current != null && (IsMetadata ? Metadata.Contains(Current) : Results.ContainsKey(Current));
    public string? Current
    {
        get; set;
    }
    public bool IsMetadata
    {
        get; set;
    }
    public string? Workspace
    {
        get; set;
    }
    public bool Finished
    {
        get; set;
    }
}

/// <summary>A durable batch checkpoint. A transaction records success before its backups are removed.</summary>
internal sealed class RunSession : IDisposable
{
    private const int LogVersion = 3;
    private sealed record Checkpoint(string? Current, bool IsMetadata, string? Workspace, string? Warning, ConversionFileResult? Result);
    internal static readonly AsyncLocal<RunSession?> Current = new();
    internal RunData Data
    {
        get;
    }
    internal string Journal
    {
        get;
    }
    private readonly FileStream lease;
    private readonly FileStream rootLease;
    private readonly RecoveryStore store;
    private readonly CheckpointLog<Checkpoint>? progressLog;
    internal static FileStream Lease(string directory) => new(Path.Combine(directory, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    internal RunSession(RecoveryStore store, ConversionRequest request, OverwritePolicy policy, string[] sources, bool validateBeforeConversion = false,
        bool continueBatchAfterRecovery = true, Dictionary<string, ConversionInputSnapshot>? batchInputs = null,
        RecoveryVerificationMode verificationMode = RecoveryVerificationMode.Sha256)
    {
        this.store = store;
        rootLease = FileTransaction.AcquireLease(Path.Combine(Path.GetFullPath(request.Folder), ".karaoke-run-lease"));
        try
        {
            foreach (string existing in Directory.GetDirectories(request.Folder, ".karaoke-job-run-*"))
                if (File.Exists(Path.Combine(existing, "run.json")) && !IsInactiveRun(Path.Combine(existing, "run.json")))
                    throw new IOException("Recovery required. Resume the interrupted run before starting another in this folder.");
        }
        catch { rootLease.Dispose(); throw; }
        string directory = Path.Combine(Path.GetFullPath(request.Folder), ".karaoke-job-run-" + Guid.NewGuid().ToString("N"));
        Journal = Path.Combine(directory, "run.json");
        try
        {
            Directory.CreateDirectory(directory);
            lease = Lease(directory);
        }
        catch { rootLease.Dispose(); throw; }
        Data = new()
        {
            OwnerWorkflow = WorkflowSession.Current.Value?.Journal,
            ContinueBatchAfterRecovery = WorkflowSession.Current.Value != null || continueBatchAfterRecovery,
            VerificationMode = verificationMode,
            Request = request with
            {
                Folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.Folder))
            },
            Policy = policy,
            Sources = sources,
            BatchInputs = batchInputs,
            ValidateBeforeConversion = validateBeforeConversion
        };
        try
        {
            if (Data.OwnerWorkflow == null)
            {
                Data.Version = LogVersion;
                progressLog = CheckpointLog<Checkpoint>.Create(LogPath(Journal));
                DurableJson.Write(Journal, Data);
            }
            else Save();
            store.Register(Journal);
        }
        catch { progressLog?.Dispose(); lease.Dispose(); rootLease.Dispose(); throw; }
    }

    internal RunSession(RecoveryStore store, string journal)
    {
        this.store = store;
        Journal = Path.GetFullPath(journal);
        var data = Read(Journal);
        rootLease = FileTransaction.AcquireLease(Path.Combine(data.Request.Folder, ".karaoke-run-lease"));
        try
        {
            lease = Lease(Path.GetDirectoryName(Journal)!);
        }
        catch { rootLease.Dispose(); throw; }
        try
        {
            Data = Read(Journal, out int committedLength);
            if (RecoveryStore.IsAbandoned(Journal) ||
                (Data.OwnerWorkflow is { } owner && RecoveryStore.IsAbandoned(owner)))
                throw new IOException("This interrupted run was abandoned.");
            if (Data.Version == LogVersion && !Data.Finished)
                progressLog = CheckpointLog<Checkpoint>.Open(LogPath(Journal), committedLength);
        }
        catch { lease.Dispose(); rootLease.Dispose(); throw; }
    }

    private static bool IsInactiveRun(string journal)
    {
        if (RecoveryStore.IsAbandoned(journal)) return true;
        var data = Read(journal);
        return data.Finished || (data.OwnerWorkflow is { } owner && RecoveryStore.IsAbandoned(owner));
    }

    internal static RunData Read(string journal) => Read(journal, out _);

    private static string LogPath(string journal) => Path.Combine(Path.GetDirectoryName(journal)!, "progress.jsonl");

    private static RunData Read(string journal, out int committedLength)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(journal))!;
        if (Path.GetFileName(journal) != "run.json" || !Path.GetFileName(directory).StartsWith(".karaoke-job-run-", StringComparison.Ordinal))
            throw new IOException("Invalid recovery journal location.");
        CheckPlainPath(directory);
        CheckPlainPath(journal);
        var data = JsonSerializer.Deserialize<RunData>(File.ReadAllText(journal), DurableJson.Settings) ?? throw new IOException("Empty recovery journal.");
        string root = Path.GetDirectoryName(directory)!;
        if (data.Version is not (2 or LogVersion) || data.Version == LogVersion && data.OwnerWorkflow != null ||
            data.Request == null || data.Sources == null || data.Results == null || data.Metadata == null || data.MetadataResults == null ||
            !Enum.IsDefined(data.Policy) || !Enum.IsDefined(data.VerificationMode) ||
            !string.Equals(root, Path.GetFullPath(data.Request.Folder), StringComparison.OrdinalIgnoreCase))
            throw new IOException("Unsupported or misplaced recovery journal.");
        var sourceSet = data.Sources.ToHashSet(StringComparer.Ordinal);
        committedLength = data.Version == LogVersion && !data.Finished
            ? CheckpointLog<Checkpoint>.Replay(LogPath(journal), checkpoint =>
            {
                data.Current = checkpoint.Current;
                data.IsMetadata = checkpoint.IsMetadata;
                data.Workspace = checkpoint.Workspace;
                data.PublicationWarning = checkpoint.Warning;
                if (checkpoint.Result is not { } receipt) return;
                if (checkpoint.Current == null || !InputSelection.Paths.Equals(receipt.Source, checkpoint.Current) ||
                    !checkpoint.IsMetadata && !sourceSet.Contains(checkpoint.Current) || receipt.Outputs == null)
                    throw new IOException("Invalid conversion completion record.");
                RecordResult(data, receipt);
            }) : 0;
        foreach (string source in data.Sources.Concat(data.Results.Keys).Concat(data.Metadata).Concat(data.Current == null ? [] : new[] { data.Current }))
            if (!Within(root, source) && !(data.IsMetadata && source == data.Current && source == data.Request.OutputFolder) &&
                !(data.Metadata.Contains(source) && source == data.Request.OutputFolder))
                throw new IOException("Recovery source is outside its root folder.");
        if (data.Current != null && !(data.IsMetadata ? data.Current == data.Request.OutputFolder || data.Sources.Any(s => string.Equals(Path.GetDirectoryName(s), data.Current, StringComparison.OrdinalIgnoreCase)) : data.Sources.Contains(data.Current, StringComparer.OrdinalIgnoreCase)))
            throw new IOException("Invalid current recovery source.");
        if (data.Workspace != null)
        {
            string name = Path.GetFileName(data.Workspace);
            string? expectedFolder = data.Current == null ? null : Directory.Exists(data.Current) ? data.Current : Path.GetDirectoryName(data.Current);
            if (!string.IsNullOrEmpty(data.Request.OutputFolder)) expectedFolder = Path.TrimEndingDirectorySeparator(data.Request.OutputFolder);
            if (!(Within(root, data.Workspace) || !string.IsNullOrEmpty(data.Request.OutputFolder) && Within(data.Request.OutputFolder, data.Workspace)) || !name.StartsWith(".karaoke-job-", StringComparison.Ordinal) ||
                !Guid.TryParseExact(name[13..], "N", out _) ||
                !string.Equals(Path.GetDirectoryName(data.Workspace), expectedFolder, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Invalid recovery workspace.");
        }
        var savedSources = data.Sources.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (data.Results.Any(pair => pair.Value == null || !savedSources.Contains(pair.Key)))
            throw new IOException("Invalid completed source in recovery journal.");
        if (data.BatchInputs is { } snapshots &&
            (!OperationCapabilities.SupportsConversionCheckTiming(data.Request.Action) || data.OwnerWorkflow != null ||
             snapshots.Count != data.Sources.Length || data.Sources.Any(source =>
                !snapshots.TryGetValue(source, out var snapshot) || snapshot == null || !ValidSnapshot(source, snapshot))))
            throw new IOException("Invalid conversion input baseline in recovery journal.");
        data.Request.Validate();
        return data;

        bool ValidSnapshot(string source, ConversionInputSnapshot snapshot)
        {
            if (snapshot.Error != null) return snapshot.Files is { Length: 0 };
            return snapshot.Files is { Length: 1 or 2 } files && files[0] != null &&
                InputSelection.Paths.Equals(files[0].Path, source) &&
                files.All(file => file != null && Within(root, file.Path) &&
                    InputSelection.Paths.Equals(Path.GetDirectoryName(source), Path.GetDirectoryName(file.Path)) &&
                    file.Value is { } value && RecoveryFingerprint.IsValid(value, data.VerificationMode)) &&
                files.Select(file => file.Path).Distinct(InputSelection.Paths).Count() == files.Length;
        }
    }

    internal static bool Within(string root, string path) => Path.IsPathFullyQualified(path) &&
        (string.Equals(Path.GetFullPath(path), root, StringComparison.OrdinalIgnoreCase) ||
        Path.GetFullPath(path).StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    internal static FileAttributes? CheckPlainPath(string path)
    {
        FileAttributes? leaf = null;
        bool isLeaf = true;
        for (string? current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
        {
            var attributes = CheckPlainEntry(current);
            if (isLeaf) leaf = attributes;
            isLeaf = false;
        }
        return leaf;
    }

    internal static FileAttributes? CheckPlainEntry(string path)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Recovery cannot follow linked files or folders: " + path);
        return attributes;
    }

    private void Save(ConversionFileResult? result = null)
    {
        if (progressLog != null)
        {
            progressLog.Append(new(Data.Current, Data.IsMetadata, Data.Workspace, Data.PublicationWarning, result));
            return;
        }
        DurableJson.Write(Journal, Data);
        WorkflowSession.Current.Value?.RecordChild(Journal, Data);
    }
    internal void ThrowIfUnresolved()
    {
        if (Data.Workspace != null && Directory.Exists(Data.Workspace))
            throw new IOException("Recovery required. Publication or transaction cleanup is incomplete. Any published outputs remain in place. Files retained at " + Data.Workspace);
    }
    /// <summary>Reconciles the attached transaction, saves any missing success receipt, then removes disposable staging.</summary>
    /// <remarks>Cleanup failure retains the workspace reference so the owner remains resumable.</remarks>
    internal void RecoverPending()
    {
        if (Data.Workspace == null || !Directory.Exists(Data.Workspace))
            return;
        if (!Data.HasCurrentReceipt)
        {
            var outputs = FileTransactionRecovery.Recover(Data.Workspace);
            if (outputs != null)
                Committed(outputs);
        }
        // Only disposable staged files and checkpointed backups remain.
        RecoveryWorkspaceCleanup.Delete(Data.Workspace);
        Data.Workspace = null;
        Save();
    }
    internal void Begin(string source, bool metadata = false)
    {
        ThrowIfUnresolved();
        Data.Current = source;
        Data.IsMetadata = metadata;
        Data.Workspace = null;
        Data.PublicationWarning = null;
        Save();
    }
    internal void Attach(string workspace)
    {
        Data.Workspace = workspace;
        Save();
    }
    internal void Complete(ConversionFileResult result)
    {
        RecordResult(Data, result);
        Save(result);
    }

    private static void RecordResult(RunData data, ConversionFileResult result)
    {
        if (data.IsMetadata)
        {
            data.Metadata.Add(data.Current!);
            data.MetadataResults[data.Current!] = result;
        }
        else
            data.Results[data.Current!] = result;
    }
    internal void NotePublicationWarning(string warning)
    {
        Data.PublicationWarning = warning;
        Save();
    }

    internal void Committed(IReadOnlyList<string> outputs) => Complete(new(Data.Current!, ConversionStatus.Succeeded, outputs, "Outputs verified and published.")
        { Warning = Data.PublicationWarning });
    internal void Finish()
    {
        progressLog?.ThrowIfFaulted();
        Data.Finished = true;
        try
        {
            if (progressLog != null) DurableJson.Write(Journal, Data);
            else Save();
        }
        catch { Data.Finished = false; throw; }
        DurableJson.Delete(store.IndexPath(Journal));
    }
    public void Dispose()
    {
        progressLog?.Dispose();
        lease.Dispose();
        rootLease.Dispose();
        if (Data.Finished) RecoveryWorkspaceCleanup.Delete(Path.GetDirectoryName(Journal)!, "run.json");
    }
}
