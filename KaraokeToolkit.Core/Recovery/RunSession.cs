using System.Text.Json;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;

namespace KaraokeToolkit.Core.Recovery;

internal sealed class RunData
{
    public bool ContinueBatchAfterRecovery { get; set; } = true;
    // Previous conversion journals used SHA-256.
    public RecoveryVerificationMode VerificationMode { get; set; } = RecoveryVerificationMode.Sha256;
    public string? RequiredMachine { get; set; }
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
    private readonly ConversionBatchLeases? batch;
    private readonly RecoveryStore store;
    private readonly CheckpointLog<Checkpoint>? progressLog;
    // Discovery in different windows may read the same idle journal concurrently.
    // Resume, abandon and live runs still need an exclusive handle.
    internal static FileStream Lease(string directory, bool inspect = false)
    {
        string file = Path.Combine(directory, "run.lock");
        if (CheckPlainEntry(file) == null && inspect)
        {
            // Damaged records may lack a lock file. Discovery must not create one.
            string name = Path.GetFileName(directory).StartsWith(".karaoke-job-run-", StringComparison.Ordinal)
                ? "run.json" : "workflow.json";
            file = Path.Combine(directory, name);
            CheckPlainEntry(file);
        }
        return new(file, inspect ? FileMode.Open : FileMode.OpenOrCreate,
            inspect ? FileAccess.Read : FileAccess.ReadWrite, inspect ? FileShare.ReadWrite : FileShare.None);
    }

    private static FileStream LeaseFolder(string folder)
    {
        try { return FileTransaction.AcquireLease(Path.Combine(Path.GetFullPath(folder), ".karaoke-run-lease")); }
        catch (IOException error)
        {
            throw new IOException($"Could not lock the source folder '{folder}'. Check for a running or paused conversion in the desktop, CLI or MCP.", error);
        }
    }

    internal RunSession(RecoveryStore store, ConversionRequest request, OverwritePolicy policy, string[] sources, bool validateBeforeConversion = false,
        bool continueBatchAfterRecovery = true, Dictionary<string, ConversionInputSnapshot>? batchInputs = null,
        RecoveryVerificationMode verificationMode = RecoveryVerificationMode.Sha256, ConversionBatchLeases? batch = null)
    {
        this.store = store;
        this.batch = batch;
        request = request with
        {
            Folder = Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(request.Folder)),
            OutputFolder = string.IsNullOrEmpty(request.OutputFolder) ? "" : SharedStorage.FullPath(request.OutputFolder)
        };
        rootLease = LeaseFolder(request.Folder);
        try
        {
            foreach (string existing in Directory.GetDirectories(request.Folder, ".karaoke-job-run-*"))
                if (File.Exists(Path.Combine(existing, "run.json")) && !IsInactiveRun(Path.Combine(existing, "run.json")))
                    throw new IOException("Recovery required. Resume the interrupted run before starting another in this folder.");
        }
        catch { rootLease.Dispose(); throw; }
        string directory = Path.Combine(request.Folder, ".karaoke-job-run-" + Guid.NewGuid().ToString("N"));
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
            Request = request,
            Policy = policy,
            Sources = sources,
            BatchInputs = batchInputs,
            ValidateBeforeConversion = validateBeforeConversion
        };
        try
        {
            Data.RequiredMachine = SharedRecoveryIndex.RequiredMachine(SharedRecoveryIndex.Folders(Data.Request));
            if (Data.OwnerWorkflow == null)
            {
                Data.Version = LogVersion;
                progressLog = CheckpointLog<Checkpoint>.Create(LogPath(Journal));
                DurableJson.Write(Journal, Data);
            }
            else Save();
            store.Register(Journal, SharedRecoveryIndex.Folders(Data.Request));
        }
        catch { progressLog?.Dispose(); lease.Dispose(); rootLease.Dispose(); throw; }
    }

    internal RunSession(RecoveryStore store, string journal, ConversionBatchLeases? batch = null)
    {
        this.store = store;
        this.batch = batch;
        Journal = SharedStorage.FullPath(journal);
        (lease, rootLease) = batch?.Take(Journal) ?? LeaseExisting(Journal);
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

    private static (FileStream Journal, FileStream Folder) LeaseExisting(string journal)
    {
        // Read validates the journal's location. Callers re-read the checkpoint under both locks.
        var folder = LeaseFolder(Read(journal).Request.Folder);
        try { return (Lease(Path.GetDirectoryName(journal)!), folder); }
        catch { folder.Dispose(); throw; }
    }

    internal static RunData ReserveForBatch(string journal, ConversionBatchLeases batch)
    {
        journal = Path.GetFullPath(journal);
        var held = LeaseExisting(journal);
        batch.Hold(journal, held.Journal, held.Folder);
        return Read(journal);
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
        SharedRecoveryIndex.ValidateScope(journal, SharedRecoveryIndex.Folders(data.Request), data.RequiredMachine);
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
            if (!isLeaf && SharedStorage.IsShareRoot(current)) break;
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
        SharedRecoveryIndex.Remove(Journal, SharedRecoveryIndex.Folders(Data.Request));
        DurableJson.Delete(store.IndexPath(Journal));
    }
    public void Dispose()
    {
        progressLog?.Dispose();
        if (batch != null && !Data.Finished) batch.Hold(Journal, lease, rootLease);
        else
        {
            lease.Dispose();
            rootLease.Dispose();
        }
        if (Data.Finished) RecoveryWorkspaceCleanup.Delete(Path.GetDirectoryName(Journal)!, "run.json");
    }
}
