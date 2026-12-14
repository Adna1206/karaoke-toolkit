using KaraokeToolkit.Core.Recovery;

namespace KaraokeToolkit.Core.Execution;

public enum OperationSupport
{
    Supported, Deferred, HardwareUnverified
}
/// <summary>Availability and execution capabilities for every built-in operation.</summary>
public static class OperationCapabilities
{
    public const RecoveryVerificationMode DefaultFileMoveRecoveryVerification = RecoveryVerificationMode.MetadataOnly;
    public const RecoveryVerificationMode DefaultFileWriteRecoveryVerification = RecoveryVerificationMode.XxHash128;
    public const FileCheckTiming DefaultFileMoveCheckTiming = FileCheckTiming.BeforeItem;

    public static OperationSupport Describe(OperationId operation) => OperationCatalog.Get(operation).Support;
    public static bool RenamesFilenames(OperationId operation) => operation is
        OperationId.CleanUpFilenames or OperationId.ChangeTrackIdSeparator or OperationId.RenameByPattern;
    public static bool IsConversion(OperationId operation) => OperationCatalog.Get(operation).IsConversion;
    public static bool CanRunUnattended(OperationId operation) => OperationCatalog.Get(operation).CanRunUnattended;
    public static bool SupportsFileMoveRecoveryOptions(OperationId operation) => operation is
        OperationId.GroupByTrackId or OperationId.OrganizeFiles or OperationId.OrganizeFolders
        or OperationId.FlattenOneLayer or OperationId.FlattenAllLayers or OperationId.RenameByPattern or OperationId.GroupByDiscId;
    public static bool SupportsConversionCheckTiming(OperationId operation) =>
        IsConversion(operation) && !RenamesFilenames(operation) && !OperationCatalog.Get(operation).RequiresFolders;
    public static bool SupportsFileCheckTiming(OperationId operation) =>
        SupportsFileMoveRecoveryOptions(operation) || SupportsConversionCheckTiming(operation);
    public static bool SupportsBatchContinuation(OperationId operation) =>
        SupportsFileMoveRecoveryOptions(operation) || operation == OperationId.TagKaraoke ||
        IsConversion(operation) && Describe(operation) == OperationSupport.Supported;
    public static bool SupportsRecoveryVerification(OperationId operation) =>
        SupportsFileCheckTiming(operation) || operation == OperationId.TagKaraoke;

    public static RecoveryVerificationMode DefaultRecoveryVerification(OperationId operation, bool move = false) =>
        ResolveRecoveryVerification(operation, move, DefaultFileMoveRecoveryVerification, DefaultFileWriteRecoveryVerification);

    internal static RecoveryVerificationMode ResolveRecoveryVerification(OperationId operation, bool move,
        RecoveryVerificationMode moveVerification, RecoveryVerificationMode writeVerification) =>
        SupportsFileMoveRecoveryOptions(operation) && (operation != OperationId.GroupByTrackId || move)
            ? moveVerification : SupportsRecoveryVerification(operation) ? writeVerification : RecoveryVerificationMode.Sha256;
}
