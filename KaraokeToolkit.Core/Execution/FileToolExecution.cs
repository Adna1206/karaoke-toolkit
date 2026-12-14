using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.FileOperations.DiscGrouping;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;
using KaraokeToolkit.Core.FileOperations.Flattening;
using KaraokeToolkit.Core.Recovery;
using KaraokeToolkit.Core.Reporting;

namespace KaraokeToolkit.Core.Execution;

internal static class FileToolExecution
{
    internal static void ValidateOptions(OperationRequest request)
    {
        var id = request.OperationId;
        if (request.Options.FilenameCleanup != null && id != OperationId.CleanUpFilenames)
            throw new ArgumentException("Filename cleanup settings require clean-up-filenames.");
        if (id == OperationId.CleanUpFilenames)
            new ConversionRequest(id, ".", request.Options) { OutputFolder = request.OutputFolder }.Validate();
        if (request.DiscGrouping != null && id != OperationId.GroupByDiscId)
            throw new ArgumentException("Disc grouping options require group-by-disc-id.");
        if (request.FilenameRename != null && id != OperationId.RenameByPattern)
            throw new ArgumentException("Filename rename options require rename-by-filename-pattern.");
        if (request.AlphabeticalTrackIdSeparator != null && id != OperationId.OrganizeFiles)
            throw new ArgumentException("An alphabetical Track ID separator requires group-by-alphabet-files.");
        if (request.FlattenLevels is { } levels &&
            (levels < 0 || id is not (OperationId.FlattenOneLayer or OperationId.FlattenAllLayers)))
            throw new ArgumentException("Flatten levels require a flatten operation and must be positive, or zero for all levels.");
        if (request.WriteRecoveryVerification is { } verification &&
            (!Enum.IsDefined(verification) || id is not (OperationId.RenameByPattern or OperationId.GroupByDiscId)))
            throw new ArgumentException("ZIP write verification requires rename-by-filename-pattern or group-by-disc-id and a valid verification mode.");
        if (id is OperationId.RenameByPattern or OperationId.GroupByDiscId &&
            request.OverwritePolicy is not (OverwritePolicy.Fail or OverwritePolicy.Skip))
            throw new ArgumentException("Filename renaming and Disc ID grouping protect existing destinations. Use fail or skip.");
    }

    // Keep existing unattended folder jobs on their original folder transaction.
    internal static bool UsesRenamePlan(OperationRequest request) =>
        request.OperationId == OperationId.RenameByPattern ||
        request.OperationId == OperationId.CleanUpFilenames &&
        (request.Options.FilenameCleanup != null || request.Inputs.Any(File.Exists));

    internal static FilenameRenameRequest RenameRequest(OperationRequest request) =>
        request.OperationId == OperationId.CleanUpFilenames
            ? (request.Options.FilenameCleanup ?? new()).ForInputs(request.Inputs, request.Options.RecurseFolders)
            : (request.FilenameRename ?? new()).ForInputs(request.Inputs, request.Options.RecurseFolders);

    internal static DiscGroupingRequest DiscRequest(OperationRequest request) =>
        (request.DiscGrouping ?? new()).ForInputs(request.Inputs, request.Options.RecurseFolders);

    internal static int? FlattenDepth(OperationRequest request)
    {
        int depth = request.FlattenLevels ?? (request.OperationId == OperationId.FlattenOneLayer ? 1 : 0);
        return depth == 0 ? null : depth;
    }

    internal static HashSet<string> FlattenGroups(FlattenPlan plan) =>
        plan.Moves.Select(move => move.Group).ToHashSet(InputSelection.Paths);

    internal static Task<DiscGroupingPlan> PlanDiscAsync(DiscGroupingRequest request, CancellationToken token) =>
        Task.Run(() => DiscGroupingService.Plan(request, FilenameRenameService.ReadInputs(request.Inputs, request.Recurse, token), token), token);

    internal static IEnumerable<ReportEntry> DescribeRenames(IEnumerable<FilenameRenameItem> items) => items.Select(item =>
    {
        if (item.Destination is not { } destination)
            return new ReportEntry(item.Source, "Skipped", item.Issue ?? "No change.", []);

        var members = item.ZipMembers.Where(member => member.Source != member.Destination).ToArray();
        return new ReportEntry(item.Source, "Planned", "Planned move.", [destination])
            { ZipMemberRenames = members.Length == 0 ? null : members };
    });

    internal static ConversionResult SkippedRenames(IReadOnlyList<FilenameRenameItem> items) =>
        new(items.Select(item => new ConversionFileResult(item.Source, ConversionStatus.Skipped, [], item.Issue ?? "No change.")).ToArray(), false)
        { Found = items.Count };
}
