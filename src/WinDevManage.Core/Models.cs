namespace WinDevManage.Core;

public enum PresenceState
{
    Present,
    Absent,
    Unknown
}

public enum InvestigationState
{
    Complete,
    Incomplete
}

public enum ObservationKind
{
    PresentNow,
    LastSeenPresent,
    UnknownBeforeInstall,
    AbsentSinceObservationStart,
    Unknown
}

public enum UserDisposition
{
    None,
    Discarded,
    WillNotUse
}

public enum CleanupReadiness
{
    Protected,
    ObservationInsufficient,
    LongAbsent,
    NotEligible,
    AwaitingUserDisposition,
    ReadyForReview
}

public enum CapacityCertainty
{
    Confirmed,
    Partial,
    Unavailable
}

public enum ActionKind
{
    RemoveRegistration,
    ExportBackup,
    DeletePackage,
    RestorePackage,
    Rediscover
}

public enum ActionStatus
{
    Planned,
    Approved,
    Running,
    Succeeded,
    Incomplete,
    Aborted,
    AwaitingRecheck
}

public enum DependencyState
{
    Known,
    Unknown
}

public sealed class Clock
{
    public DateTimeOffset UtcNow { get; init; } = DateTimeOffset.UtcNow;
    public DateOnly LocalToday { get; init; } = DateOnly.FromDateTime(DateTime.Now);

    public static Clock Now() => new()
    {
        UtcNow = DateTimeOffset.UtcNow,
        LocalToday = DateOnly.FromDateTime(DateTime.Now)
    };
}

public sealed class EnumeratedFunction
{
    public required string InstanceId { get; init; }
    public string? ContainerId { get; init; }
    public string? ClassName { get; init; }
    public string? ClassGuid { get; init; }
    public string? FriendlyName { get; init; }
    public string? Description { get; init; }
    public string? Manufacturer { get; init; }
    public IReadOnlyList<string> HardwareIds { get; init; } = [];
    public string? Enumerator { get; init; }
    public string? ParentId { get; init; }
    public IReadOnlyList<string> ChildIds { get; init; } = [];
    public string? DriverInfPath { get; init; }
    public string? DriverVersion { get; init; }
    public bool Present { get; init; }
    public bool StatusFetchSucceeded { get; init; }
    public bool HasProblem { get; init; }
    public uint? ProblemCode { get; init; }
    public string? Serial { get; init; }
}

public sealed class DriverPackageInfo
{
    public required string PublishedInf { get; init; }
    public string? OriginalFileName { get; init; }
    public string? ProviderName { get; init; }
    public string? Version { get; init; }
    public string? ClassName { get; init; }
    public bool InBox { get; init; }
    public bool BootCritical { get; init; }
    public string? ContentHash { get; init; }
    public bool IsExtensionOrFilter { get; init; }
}

public sealed class PackageFileRecord
{
    public required string PublishedInf { get; init; }
    public required string Path { get; init; }
    public long LogicalSize { get; init; }
    public ulong? VolumeSerial { get; init; }
    public string? FileId { get; init; }
    public bool IsRegularFile { get; init; } = true;
}

public sealed class ScanSnapshot
{
    public required DateTimeOffset StartedUtc { get; init; }
    public required DateTimeOffset FinishedUtc { get; init; }
    public required bool AllDevicesSucceeded { get; init; }
    public required bool PresentDevicesSucceeded { get; init; }
    public required bool HotplugDetected { get; init; }
    public required bool PackageEnumerationSucceeded { get; init; }
    public required bool PackageEnumerationAttempted { get; init; }
    public required IReadOnlyList<EnumeratedFunction> Functions { get; init; }
    public required IReadOnlyList<DriverPackageInfo> Packages { get; init; }
    public string? IncompleteReason { get; init; }

    public bool IsComplete =>
        AllDevicesSucceeded
        && PresentDevicesSucceeded
        && !HotplugDetected
        && Functions.All(f => !string.IsNullOrWhiteSpace(f.InstanceId))
        && string.IsNullOrEmpty(IncompleteReason);
}

public sealed class DeviceRecord
{
    public required string InstanceId { get; set; }
    public string? ContainerId { get; set; }
    public required string GroupKey { get; set; }
    public string? ClassName { get; set; }
    public string? ClassGuid { get; set; }
    public string? FriendlyName { get; set; }
    public string? Description { get; set; }
    public string? Manufacturer { get; set; }
    public string? HardwareIds { get; set; }
    public string? Enumerator { get; set; }
    public string? ParentId { get; set; }
    public string? ChildIds { get; set; }
    public string? Purpose { get; set; }
    public UserDisposition Disposition { get; set; }
    public bool UserProtected { get; set; }
    public string? ProtectionReasons { get; set; }
    public DateTimeOffset FirstRegisteredUtc { get; set; }
    public DateTimeOffset? LastSeenPresentUtc { get; set; }
    public DateTimeOffset? FirstSeenAbsentUtc { get; set; }
    public bool EverSeenPresent { get; set; }
    public string? LastInf { get; set; }
    public bool LastInfUnknown { get; set; }
    public uint? LastProblemCode { get; set; }
    public bool LastProblemFetchOk { get; set; }
    public bool LastPresent { get; set; }
    public string? SerialProtected { get; set; }
    public string? PossibleRelatedInstanceId { get; set; }
    public bool IdentityConfirmed { get; set; }
    public bool StillRegistered { get; set; } = true;
}

public sealed class ScanRecord
{
    public long ScanId { get; set; }
    public DateTimeOffset StartedUtc { get; set; }
    public DateTimeOffset FinishedUtc { get; set; }
    public bool Success { get; set; }
    public bool Complete { get; set; }
    public string? IncompleteReason { get; set; }
}

public sealed class BindingRecord
{
    public long ScanId { get; set; }
    public required string InstanceId { get; set; }
    public bool Present { get; set; }
    public string? InfName { get; set; }
    public bool InfUnknown { get; set; }
    public uint? ProblemCode { get; set; }
    public bool ProblemFetchOk { get; set; }
}

public sealed class PackageRecord
{
    public required string PublishedInf { get; set; }
    public int Generation { get; set; }
    public string? OriginalFileName { get; set; }
    public string? ProviderName { get; set; }
    public string? Version { get; set; }
    public string? ContentHash { get; set; }
    public bool InBox { get; set; }
    public bool BootCritical { get; set; }
    public string? ClassName { get; set; }
    public DateTimeOffset FirstSeenUtc { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
}

public sealed class ActionRecord
{
    public required string ActionId { get; set; }
    public ActionKind Kind { get; set; }
    public required string Target { get; set; }
    public DateTimeOffset ApprovedUtc { get; set; }
    public DateTimeOffset? StartedUtc { get; set; }
    public DateTimeOffset? FinishedUtc { get; set; }
    public int? ExitCode { get; set; }
    public ActionStatus Status { get; set; }
    public string? Reason { get; set; }
    public string? PlanJson { get; set; }
    public string? Verification { get; set; }
    public string? AppliedVersion { get; set; }
    public uint? ProblemCodeAfter { get; set; }
    public string? DeviceCheckNotes { get; set; }
}

public sealed class BackupRecord
{
    public required string BackupId { get; set; }
    public string? ActionId { get; set; }
    public required string PublishedInf { get; set; }
    public required string Folder { get; set; }
    public string? FileListJson { get; set; }
    public string? HashJson { get; set; }
    public bool Verified { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
}

public sealed class LedgerDeviceView
{
    public required string GroupKey { get; init; }
    public required string DisplayName { get; init; }
    public required string Model { get; init; }
    public required PresenceState Presence { get; init; }
    public required string PresenceText { get; init; }
    public required string FirstObservedText { get; init; }
    public required string LastObservedText { get; init; }
    public required string PurposeText { get; init; }
    public required string ProtectionText { get; init; }
    public required bool Protected { get; init; }
    public required int FunctionCount { get; init; }
    public required IReadOnlyList<DeviceRecord> Functions { get; init; }
    public string? PossibleRelationText { get; init; }
}

public sealed class ProblemView
{
    public required string InstanceId { get; init; }
    public required string DisplayName { get; init; }
    public required bool Present { get; init; }
    public required string ProblemText { get; init; }
    public required string FirstCheck { get; init; }
    public required bool StatusFetchFailed { get; init; }
    public required uint? ProblemCode { get; init; }
    public required IReadOnlyList<TimelineEvent> Timeline { get; init; }
    public required bool SuggestsRemoval { get; init; }
}

public sealed class TimelineEvent
{
    public required DateTimeOffset AtUtc { get; init; }
    public required string Kind { get; init; }
    public required string Detail { get; init; }
    public bool CauseConfirmed { get; init; }
}

public sealed class CleanupCandidateView
{
    public required string InstanceId { get; init; }
    public required string DisplayName { get; init; }
    public required CleanupReadiness Readiness { get; init; }
    public required string ReadinessText { get; init; }
    public required string Evidence { get; init; }
    public required string ObservationGapNote { get; init; }
    public required bool Protected { get; init; }
    public required IReadOnlyList<string> SharedWith { get; init; }
    public required bool CanReviewRemoval { get; init; }
    public required bool CanDeletePackage { get; init; }
}

public sealed class CapacityRow
{
    public required string PublishedInf { get; init; }
    public required string ExclusiveText { get; init; }
    public required string SharedText { get; init; }
    public required string TotalText { get; init; }
    public required CapacityCertainty Certainty { get; init; }
    public required string ScopeText { get; init; }
    public required string ReleaseEstimateText { get; init; }
    public long ExclusiveBytes { get; init; }
    public long SharedBytes { get; init; }
}

public sealed class CapacitySummary
{
    public required IReadOnlyList<CapacityRow> Rows { get; init; }
    public required string GrandTotalText { get; init; }
    public required CapacityCertainty Certainty { get; init; }
    public long? FreeBytesBefore { get; init; }
    public long? FreeBytesAfter { get; init; }
    public required string FreeDeltaText { get; init; }
    public bool RebootPending { get; init; }
}

public sealed class ApprovalPlan
{
    public required string ActionId { get; init; }
    public required ActionKind Kind { get; init; }
    public required string TargetId { get; init; }
    public string? PublishedInf { get; init; }
    public string? DriverVersion { get; init; }
    public required IReadOnlyList<string> SharedInstanceIds { get; init; }
    public required IReadOnlyList<string> LostFunctions { get; init; }
    public string? BackupFolder { get; init; }
    public required string ReinstallMethod { get; init; }
    public required DateTimeOffset PlannedUtc { get; init; }
    public required string Fingerprint { get; init; }
}

public sealed class OperationResult
{
    public required bool Succeeded { get; init; }
    public required ActionStatus Status { get; init; }
    public required string Message { get; init; }
    public int? ExitCode { get; init; }
    public string? ActionId { get; init; }
}

public sealed class SharedProtectionEntry
{
    public required string InstanceId { get; init; }
    public required string Reason { get; init; }
}

public sealed class ReleasePolicy
{
    public bool ReadOnlyByDefault { get; init; } = true;
    public HashSet<string> EnabledClasses { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public bool ParserUntrusted { get; init; }

    public bool MutationsAllowedFor(string? className)
    {
        if (ParserUntrusted)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(className))
        {
            return false;
        }

        return EnabledClasses.Contains(className);
    }
}

public static class SpecNotes
{
    public const string MonitoringGap =
        "監視停止中の利用は検出できない。";

    public const string TemporalNearnessIsNotCause =
        "時系列上の近さは原因の確定ではない。";

    public const string RegistrationCountIsNotEvidence =
        "古い登録の件数は、速度低下や競合の証拠にならない。";
}
