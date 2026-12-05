using KaraokeToolkit.Core.Archives;
using KaraokeToolkit.Core.Conversion;
using KaraokeToolkit.Core.Execution;
using KaraokeToolkit.Core.FileOperations;
using SharpCompress.Common;
using KaraokeToolkit.Core.FileOperations.FilenameRenaming;

namespace KaraokeToolkit.Core.Recovery;

internal sealed record ZipRewrite(Guid WorkspaceId, ZipMemberRename[] Members, string SourceMetadata,
    RecoveryVerificationMode Verification, ZipAlgorithm Algorithm, ZipCompression Compression);

internal static class ZipRenamePublication
{
    internal static bool IsValid(WorkflowMoveGroup group) => group is { ZipRewrite: { } rewrite, Items: [var move] } &&
        !move.Directory && move.Target != null && FilenameRenameService.IsZip(move.Source) && FilenameRenameService.IsZip(move.Target) &&
        rewrite.WorkspaceId != Guid.Empty && Enum.IsDefined(rewrite.Algorithm) && Enum.IsDefined(rewrite.Compression) &&
        Enum.IsDefined(rewrite.Verification) && RecoveryFingerprint.IsValid(rewrite.SourceMetadata, RecoveryVerificationMode.MetadataOnly) &&
        ZipFilenameRename.IsValid(rewrite.Members, move.Target);

    internal static bool IsItemError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException
        or ArchiveException or NotSupportedException or ArgumentException;

    internal static string Workspace(WorkflowMoveGroup group) => Path.Combine(Path.GetDirectoryName(group.Items[0].Source)!,
        ".karaoke-job-" + group.ZipRewrite!.WorkspaceId.ToString("N"));

    internal static void CleanCompleted(WorkflowSession session)
    {
        // A published receipt can outlive transaction cleanup if the process stops immediately after saving it.
        var last = session.Data.Moves!.LastOrDefault(group => group.Results != null);
        if (last is { ZipRewrite: not null, Results: [{ Status: ConversionStatus.Succeeded }] })
            Clean(Workspace(last));
    }

    internal static void Run(WorkflowSession session, int index, CancellationToken token)
    {
        var group = session.Data.Moves![index];
        var move = group.Items[0];
        var rewrite = group.ZipRewrite!;
        bool discGrouping = session.Data.OperationId == OperationId.GroupByDiscId;
        string? subfolder = DestinationSubfolder(move);
        string workspace = Workspace(group);
        if (session.Data.ActiveMoveGroup == index && RunSession.CheckPlainPath(workspace) != null)
        {
            var outputs = FileTransactionRecovery.Recover(workspace, journal => ValidateTransaction(journal, move, rewrite));
            if (outputs != null) Complete(outputs);
            Clean(workspace);
            if (outputs != null) return;
        }

        try
        {
            WorkflowMoves.CheckApprovedGroup(group, filenameRename: true, rewrite.Verification,
                verifyFingerprints: true, captureFingerprints: true);
        }
        catch (Exception error) when (IsItemError(error))
        {
            session.CompleteMoveGroup(index, WorkflowMoves.Skipped(group, error.Message));
            return;
        }
        session.BeginMoveGroup(index);

        try
        {
            using var transaction = new FileTransaction(Path.GetDirectoryName(move.Source)!, rewrite.Verification, rewrite.WorkspaceId);
            CheckSource();
            string staged = transaction.CopyInputAsync(move.Source, token, group.Items[0].Hash, stagedName: "source.archive").GetAwaiter().GetResult();
            CheckSource();
            var members = ZipFilenameRename.PlanAsync(staged, move.Target!, token, requireMatchingPair: discGrouping).GetAwaiter().GetResult();
            if (!members.SequenceEqual(rewrite.Members)) throw new IOException("The ZIP members changed since preview. Refresh and try again.");
            string output = Path.Combine(workspace, Path.GetFileName(move.Target!));
            if (members.All(member => member.Source == member.Destination))
                File.Move(staged, output);
            else
                ArchiveZipConverter.ConvertAsync(staged, output, new ConversionOptions
                {
                    ZipAlgorithm = rewrite.Algorithm,
                    ZipCompression = rewrite.Compression
                }, token, repackZip: true, verification: rewrite.Verification,
                    renamedMembers: members.ToDictionary(member => member.Source, member => member.Destination, StringComparer.Ordinal))
                    .GetAwaiter().GetResult();

            CheckSource();
            transaction.Commit([output], [move.Source], OverwritePolicy.Fail, token, Complete, subfolder);

            void CheckSource()
            {
                WorkflowMoves.CheckApprovedGroup(group, filenameRename: true, rewrite.Verification, verifyFingerprints: false);
                if (RecoveryFingerprint.Hash(move.Source, RecoveryVerificationMode.MetadataOnly) != rewrite.SourceMetadata)
                    throw new IOException("The ZIP changed since preview. Refresh and try again.");
            }
        }
        catch (Exception error) when (IsItemError(error) || error is OperationCanceledException && token.IsCancellationRequested)
        {
            // Check the workspace after the transaction has disposed or retained its recovery files.
            if (group.Results != null || RunSession.CheckPlainPath(workspace) != null) throw;
            session.CompleteMoveGroup(index, error is OperationCanceledException
                ? WorkflowMoves.Skipped(group, "Cancelled before ZIP publication.")
                : [new(move.Source, ConversionStatus.Failed, [], error.Message)]);
        }

        void Complete(IReadOnlyList<string> outputs) => session.CompleteMoveGroup(index,
            [new(move.Source, ConversionStatus.Succeeded, outputs, "ZIP and member names verified and published.")]);
    }

    private static void ValidateTransaction(TransactionJournal journal, WorkflowMove move, ZipRewrite rewrite)
    {
        if (journal.DestinationSubfolder != DestinationSubfolder(move) ||
            journal.Outputs is not [{ } output] || output.Name != Path.GetFileName(move.Target!) ||
            journal.Backups is not [{ } backup] || backup.Name != Path.GetFileName(move.Source) || backup.Hash != move.Hash ||
            RecoveryFingerprint.Parse(journal.VerificationMode) != rewrite.Verification)
            throw new IOException("The interrupted ZIP publication differs from the saved rename plan.");
    }

    private static string? DestinationSubfolder(WorkflowMove move)
    {
        string? targetFolder = Path.GetDirectoryName(move.Target!);
        return InputSelection.Paths.Equals(Path.GetDirectoryName(move.Source), targetFolder) ? null : Path.GetFileName(targetFolder);
    }

    private static void Clean(string workspace)
    {
        if (RunSession.CheckPlainPath(workspace) == null) return;
        using var lease = FileTransaction.AcquireLease(Path.GetDirectoryName(workspace)!);
        RecoveryWorkspaceCleanup.Delete(workspace);
    }
}
