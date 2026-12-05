using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Settings;
using System.Text.Json;

namespace KaraokeToolkit.Core.Recovery;

public sealed record RecoveryJob(string JournalPath, string Folder, string Action, int Completed, int Total, string? Problem = null)
{
    public RecoveryKind Kind { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public OperationId? OperationId { get; init; }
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
                            jobs.Add(new(path, workflow.Roots[0], workflow.OperationId switch
                                {
                                    OperationId.ChangeVideoTempo => "Change Tempo for Video",
                                    OperationId.ChangeAudioTempo => "Change Tempo for Audio+G",
                                    OperationId.ChangeAudioKey => "Change Audio Key",
                                    _ => "Normalize Audio Gain"
                                },
                                workflow.GainResults.Count, workflow.GainRows!.Length)
                            { Kind = workflow.Kind, OperationId = workflow.OperationId });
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
