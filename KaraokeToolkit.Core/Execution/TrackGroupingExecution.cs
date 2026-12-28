using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.FileOperations;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Reporting;
using KaraokeToolkit.Core.FileOperations.TrackGrouping;

namespace KaraokeToolkit.Core.Execution;

public sealed partial class OperationExecutionService
{
    public async Task<ExecutionResult> ExecuteGroupingAsync(OperationRequest request, TrackGroupingPlan? approvedPlan,
        IProgress<ConversionProgress>? progress = null, CancellationToken token = default, OperationFolderLease? reservation = null)
    {
        TrackGroupingExecution.Validate(request);
        // The desktop keeps its existing reservation through preview and approval.
        using var owned = reservation == null ? await FolderAccess.RequireAsync(request, token) : null;
        reservation?.RequireCoverage(OperationFolderAccess.Folders(request));
        return await Task.Run(() => TrackGroupingExecution.Run(recovery, request, approvedPlan, progress, token), token);
    }
}

internal static class TrackGroupingExecution
{
    internal static ExecutionResult PlanReport(OperationRequest request, CancellationToken token) =>
        Report(Plan(request, token), dryRun: true);

    private static TrackGroupingPlan Plan(OperationRequest request, CancellationToken token)
    {
        Validate(request);
        return TrackGroupingPlanner.Plan(request.Inputs, request.OutputFolder, request.Grouping, token);
    }

    internal static void Validate(OperationRequest request)
    {
        if (request.OperationId != OperationId.GroupByTrackId || request.OverwritePolicy != OverwritePolicy.Fail)
            throw new ArgumentException("Track grouping requires the fail-on-conflict policy.");
        if (!Enum.IsDefined(request.RecoveryVerification)) throw new ArgumentException("Unknown recovery verification mode.");
        if (!Enum.IsDefined(request.CheckTiming)) throw new ArgumentException("Unknown file check timing.");
    }

    private static ExecutionResult Report(TrackGroupingPlan plan, bool dryRun)
    {
        var entries = plan.Issues.Select(i => new ReportEntry(i.Source, i.IsConflict ? "Blocked" : "Skipped", i.Message, [])).ToList();
        entries.AddRange(plan.Items.Select(i => new ReportEntry(i.Source, dryRun ? "Planned" : "Skipped",
            dryRun ? "Proposed destination." : "Batch blocked by conflicts.", [i.Destination])));
        return new(new(nameof(OperationId.GroupByTrackId), DateTimeOffset.Now, false, entries)
            { ReportType = dryRun ? "Dry Run Report" : "Track Grouping Report" },
            entries.Count, plan.Issues.Any(i => i.IsConflict));
    }

    internal static ExecutionResult Run(RecoveryStore recovery, OperationRequest request, TrackGroupingPlan? approved,
        IProgress<ConversionProgress>? progress, CancellationToken token)
    {
        var groupingRoots = request.Grouping.UseSelectedFolderRoots
            ? request.Inputs.Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path))).ToHashSet(InputSelection.Paths)
            : null;
        if (groupingRoots is { Count: 0 } || groupingRoots != null && request.Grouping.WholeFolders)
            throw new ArgumentException("Select folders to group files into their own roots.");
        string output = groupingRoots == null ? Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(request.OutputFolder)) : "";
        using var leases = DestinationLeases.Acquire(groupingRoots ?? [output]);
        if (approved == null)
            progress?.Report(new(0, 0, 0, 0, "Checking grouping plan…", "00:00:00") { IsIndeterminate = true });
        var plan = approved ?? TrackGroupingPlanner.Plan(request.Inputs, output, request.Grouping, token);
        if (plan.Items.Count == 0 || plan.Issues.Any(i => i.IsConflict))
            return Report(plan, dryRun: false);
        if (groupingRoots != null)
            output = groupingRoots.Order(InputSelection.Paths).FirstOrDefault(WorkflowMoves.IsAvailableFolder)
                ?? throw new DirectoryNotFoundException("No selected folder is available to save grouping recovery.");
        if (approved != null) ValidateApprovedPlan(approved, request, output, groupingRoots);
        var roots = plan.Items.Select(i => Path.GetDirectoryName(i.Source)!).Concat(groupingRoots ?? []).Prepend(output)
            .Distinct(InputSelection.Paths).ToArray();
        if (approved != null)
            WorkflowMoves.CheckApprovedRecovery(recovery, roots.Concat(plan.Items.Select(item => Path.GetDirectoryName(item.Destination)!)), token);
        else
            foreach (string root in roots)
                if (recovery.Find(root, true).Count > 0)
                    throw new IOException("Recover interrupted work before grouping items in: " + root);

        progress?.Report(new(0, 0, plan.Items.Count, 0, "Preparing recovery for grouped items…", "00:00:00") { IsIndeterminate = true });
        var groups = plan.Items.GroupBy(TrackGroupingPlanner.ApprovalGroup, InputSelection.Paths)
            .Select(g =>
            {
                OperationPause.Wait(token);
                token.ThrowIfCancellationRequested();
                return approved == null
                    ? new WorkflowMoveGroup { Items = g.Select(i => WorkflowMoves.Move(i.Source, i.Destination, request.RecoveryVerification, request.CheckTiming)).ToArray() }
                    : WorkflowMoves.ApprovedGroup(g.Select(i => new WorkflowMove(i.Source, i.Destination, "", i.IsDirectory)),
                        request.RecoveryVerification, request.CheckTiming);
            }).ToList();
        RunSession.CheckPlainPath(output);
        if (groupingRoots == null) Directory.CreateDirectory(output);
        else if (!Directory.Exists(output)) throw new DirectoryNotFoundException("A selected folder is missing: " + output);
        // Preserve the selection boundary for cleanup on resume, even with a separate output folder.
        string[] sourceRoots = request.Grouping is { Move: true, Recurse: true, WholeFolders: false }
            ? request.Inputs.Where(Directory.Exists).Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path)))
                .Distinct(InputSelection.Paths).ToArray()
            : [];
        using var session = new WorkflowSession(recovery, new WorkflowData
        {
            Kind = RecoveryKind.TrackGrouping, Roots = roots.Union(sourceRoots, InputSelection.Paths).ToArray(),
            Inputs = sourceRoots, CopyGrouping = !request.Grouping.Move,
            TrackGroupingRoots = groupingRoots?.ToArray(),
            OperationId = OperationId.GroupByTrackId, Moves = groups, VerificationMode = request.RecoveryVerification,
            SaveResumableRun = request.SaveResumableRun, CheckTiming = request.CheckTiming, SkipUnavailableMoveGroups = approved != null
        });
        var result = Apply(session, progress, token);
        return result with { Found = result.Found + plan.Issues.Count, Report = result.Report with
        {
            Entries = result.Report.Entries.Concat(plan.Issues.Select(i => new ReportEntry(i.Source, "Skipped", i.Message, []))).ToArray()
        } };
    }

    private static void ValidateApprovedPlan(TrackGroupingPlan plan, OperationRequest request, string output, HashSet<string>? groupingRoots)
    {
        var inputs = request.Inputs.Select(path => Path.TrimEndingDirectorySeparator(SharedStorage.FullPath(path))).ToArray();
        var sources = new HashSet<string>(InputSelection.Paths);
        var targets = new HashSet<string>(InputSelection.Paths);
        if (!WorkflowMoves.IsNormalizedPath(output) || plan.Items.Any(item =>
            !WorkflowMoves.IsNormalizedPath(item.Source) || !WorkflowMoves.IsNormalizedPath(item.Destination) ||
            (groupingRoots == null
                ? !WorkflowMoves.IsApprovedSource(inputs, item.Source, includeCompanions: true) ||
                    !WorkflowSession.IsWithin(output, item.Destination) || InputSelection.Paths.Equals(output, item.Destination)
                : item.IsDirectory || !TrackGroupingPlanner.HasGroupingRoot(item.Source, item.Destination, groupingRoots)) ||
            InputSelection.Paths.Equals(item.Source, item.Destination) ||
            !InputSelection.Paths.Equals(Path.GetFileName(item.Source), Path.GetFileName(item.Destination)) ||
            item.IsDirectory && (!request.Grouping.WholeFolders || !inputs.Contains(item.Source, InputSelection.Paths) ||
                WorkflowSession.IsWithin(item.Source, output)) ||
            !sources.Add(item.Source) || !targets.Add(item.Destination)))
            throw new ArgumentException("The approved grouping plan contains an invalid source or destination.");
        if (targets.Overlaps(sources))
            throw new ArgumentException("The approved grouping destinations overlap the sources.");
    }

    internal static ExecutionResult Resume(RecoveryStore recovery, RecoveryJob job, IProgress<ConversionProgress>? progress, CancellationToken token)
    {
        using var session = new WorkflowSession(recovery, job);
        if (session.Data.Kind != RecoveryKind.TrackGrouping) throw new IOException("This recovery job is not track grouping.");
        using var leases = DestinationLeases.Acquire(session.Data.TrackGroupingRoots ?? [job.Folder]);
        session.VerifyExpected();
        return Apply(session, progress, token, interruptedOnly: !session.Data.SaveResumableRun);
    }

    private sealed class DestinationLeases : IDisposable
    {
        private readonly List<FileStream> leases = [];

        internal static DestinationLeases Acquire(IEnumerable<string> roots)
        {
            var set = new DestinationLeases();
            try
            {
                foreach (string root in roots.Order(InputSelection.Paths))
                    set.leases.Add(FileTransaction.AcquireLease(root));
                return set;
            }
            catch { set.Dispose(); throw; }
        }

        public void Dispose()
        {
            foreach (var lease in leases) lease.Dispose();
        }
    }

    private static ExecutionResult Apply(WorkflowSession session, IProgress<ConversionProgress>? progress, CancellationToken token,
        bool interruptedOnly = false)
    {
        var result = session.Data.CopyGrouping
            ? TrackGroupingCopies.Run(session, progress, token, interruptedOnly)
            : WorkflowMoves.Run(session, null, progress, token, interruptedOnly);
        if (!session.Data.CopyGrouping && !result.Cancelled && session.Data.Inputs.Length > 0)
            result = CleanSourceFolders(session.Data, result, token);
        if (!interruptedOnly || !result.Cancelled)
            session.Finish(interruptedMoveOnly: interruptedOnly);
        return new(CompletionReport.FromConversion(nameof(OperationId.GroupByTrackId), result), result.Found, result.Failed > 0 || result.Files.Any(f => f.Status == ConversionStatus.Skipped));
    }

    private static ConversionResult CleanSourceFolders(WorkflowData data, ConversionResult result, CancellationToken token)
    {
        var roots = data.Inputs.ToHashSet(InputSelection.Paths);
        var folders = new HashSet<string>(InputSelection.Paths);
        foreach (var group in data.Moves!)
        {
            if (group.Results?.Any(file => file.Status == ConversionStatus.Succeeded) != true) continue;
            foreach (var move in group.Items)
            {
                if (move.Directory || TrackGroupingPlanner.FindSelectedRoot(move.Source, roots) is not { } root) continue;
                for (string? folder = Path.GetDirectoryName(move.Source); folder != null; folder = Path.GetDirectoryName(folder))
                {
                    if (InputSelection.Paths.Equals(folder, root) || InputSelection.Paths.Equals(folder, data.Roots[0]) ||
                        !folders.Add(folder)) break;
                }
            }
        }

        var failures = new List<ConversionFileResult>();
        foreach (string folder in folders.OrderByDescending(path => path.Length))
        {
            OperationPause.Wait(token);
            if (token.IsCancellationRequested) { result = result with { Cancelled = true }; break; }
            try
            {
                using var lease = FileTransaction.AcquireLease(folder);
                if (RunSession.CheckPlainPath(folder) is not { } attributes ||
                    (attributes & FileAttributes.Directory) == 0 || Directory.EnumerateFileSystemEntries(folder).Any())
                    continue;
                WorkflowMoves.DeleteEmptyFolder(folder, attributes);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                failures.Add(new(folder, ConversionStatus.Failed, [], "Could not remove child folder: " + error.Message));
            }
        }
        return failures.Count == 0 ? result : result with { Files = [.. result.Files, .. failures], Found = result.Found + failures.Count };
    }
}
