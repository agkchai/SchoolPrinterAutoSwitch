using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Windows SDK CfgMgr32 constants (cfgmgr32.h).
/// </summary>
public static class CfgMgr32Constants
{
    public const uint CR_SUCCESS = 0x00000000;
    public const uint CR_DEFAULT = 0x00000001;
    public const uint CR_OUT_OF_MEMORY = 0x00000002;
    public const uint CR_INVALID_POINTER = 0x00000003;
    public const uint CR_INVALID_FLAG = 0x00000004;
    public const uint CR_INVALID_DEVNODE = 0x00000005;
    public const uint CR_NO_SUCH_DEVNODE = 0x0000000D;
    public const uint CR_NO_SUCH_VALUE = 0x00000025;
    public const uint CR_BUFFER_SMALL = 0x0000001A;
    public const uint CR_FAILURE = 0x00000013;

    // Exact Windows SDK CM_GETIDLIST_FILTER_* constants
    public const uint CM_GETIDLIST_FILTER_NONE = 0x00000000;
    public const uint CM_GETIDLIST_FILTER_ENUMERATOR = 0x00000001;
    public const uint CM_GETIDLIST_FILTER_SERVICE = 0x00000002;
    public const uint CM_GETIDLIST_FILTER_EJECTRELATIONS = 0x00000004;
    public const uint CM_GETIDLIST_FILTER_REMOVALRELATIONS = 0x00000008;
    public const uint CM_GETIDLIST_FILTER_POWERRELATIONS = 0x00000010;
    public const uint CM_GETIDLIST_FILTER_BUSRELATIONS = 0x00000020;
    public const uint CM_GETIDLIST_FILTER_PRESENT = 0x00000100;

    // Live vs. Historical filter combinations
    public const uint LiveUsbEnumerationFlags = CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT;
    public const uint HistoricalUsbEnumerationFlags = CM_GETIDLIST_FILTER_ENUMERATOR;

    // CM_Locate_DevNodeW flags
    public const uint CM_LOCATE_DEVNODE_NORMAL = 0x00000000;
    public const uint CM_LOCATE_DEVNODE_PHANTOM = 0x00000001;

    // DevNode Status bitmask (cfg.h)
    public const uint DN_ROOT_ENUMERATED = 0x00000001;
    public const uint DN_DRIVER_LOADED = 0x00000002;
    public const uint DN_ENUM_LOADED = 0x00000004;
    public const uint DN_STARTED = 0x00000008;
    public const uint DN_MANUAL = 0x00000010;
    public const uint DN_NEED_TO_ENUM = 0x00000020;
    public const uint DN_NOT_FIRST_TIME = 0x00000040;
    public const uint DN_HARDWARE_ENUM = 0x00000080;
    public const uint DN_LIAR = 0x00000100;
    public const uint DN_HAS_MARK = 0x00000200;
    public const uint DN_HAS_PROBLEM = 0x00000400;
    public const uint DN_FILTERED = 0x00000800;

    public static string FormatConfigRet(uint configRet)
    {
        string symbolic = configRet switch
        {
            CR_SUCCESS => "CR_SUCCESS",
            CR_INVALID_DEVNODE => "CR_INVALID_DEVNODE",
            CR_NO_SUCH_DEVNODE => "CR_NO_SUCH_DEVNODE",
            CR_BUFFER_SMALL => "CR_BUFFER_SMALL",
            CR_NO_SUCH_VALUE => "CR_NO_SUCH_VALUE",
            CR_FAILURE => "CR_FAILURE",
            _ => "CR_ERROR"
        };
        return $"{symbolic} [0x{configRet:X8} / {configRet}]";
    }
}

/// <summary>
/// Win32 Print Spooler error codes and attributes.
/// </summary>
public static class WinSpoolConstants
{
    public const int ERROR_SUCCESS = 0;
    public const int ERROR_FILE_NOT_FOUND = 2;
    public const int ERROR_ACCESS_DENIED = 5;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;
    public const int RPC_S_SERVER_UNAVAILABLE = 1722;
    public const int RPC_S_CALL_FAILED = 1726;
    public const int RPC_S_CALL_FAILED_DNE = 1727;
    public const int ERROR_INVALID_PRINTER_NAME = 1801;
    public const int ERROR_PRINTER_DELETED = 1905;

    public const uint PRINTER_ATTRIBUTE_SHARED = 0x00000008;
    public const uint PRINTER_ATTRIBUTE_WORK_OFFLINE = 0x00000400;
    public const uint PRINTER_STATUS_PENDING_DELETION = 0x00000004;
}

/// <summary>
/// The 11 explicit application states defined in Phase 1 Version 1.2 Section 7.1.
/// </summary>
public enum ApplicationState
{
    Idle,
    DeviceDetected,
    Resolving,
    Ready,
    Switching,
    Active,
    UnknownDevice,
    IdentityUnresolved,
    MultipleDevicesBlocked,
    SwitchFailed,
    Paused
}

/// <summary>
/// Verification status for a room registration record (Section 6.1).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VerificationStatus
{
    [JsonPropertyName("VERIFIED")]
    Verified,

    [JsonPropertyName("UNVERIFIED_OFFLINE")]
    UnverifiedOffline
}

/// <summary>
/// Classification of Windows LegacyDefaultPrinterMode Registry value (Section 10.1).
/// </summary>
public enum LegacyDefaultPrinterPolicyState
{
    UserManagedDefault_1,
    WindowsManagedDefaultEnabled_0,
    MissingRegistryValueRequiresValidation,
    PolicyStateUnknown
}

/// <summary>
/// Operation-specific Spooler failure classification (Section 12.1).
/// </summary>
public enum SpoolerErrorCategory
{
    None,
    InternalBufferResize,
    TransientSpoolerUnavailable,
    AmbiguousRpcFailure,
    NoCurrentDefaultPrinter,
    PermanentQueueInvalidity,
    PermanentPermissionFailure,
    UnclassifiedSpoolerFailure
}

/// <summary>
/// Persistent registration entry stored in printers.json (Schema Version 2).
/// </summary>
public sealed record PrinterRegistration
{
    [JsonPropertyName("usbSerial")]
    public string UsbSerial { get; init; } = string.Empty;

    [JsonPropertyName("roomName")]
    public string RoomName { get; init; } = string.Empty;

    [JsonPropertyName("ownedQueueName")]
    public string OwnedQueueName { get; init; } = string.Empty;

    [JsonPropertyName("verificationStatus")]
    public VerificationStatus VerificationStatus { get; init; } = VerificationStatus.UnverifiedOffline;

    [JsonPropertyName("lastVerifiedQueueName")]
    public string? LastVerifiedQueueName { get; init; }

    [JsonPropertyName("lastVerifiedPort")]
    public string? LastVerifiedPort { get; init; }

    [JsonPropertyName("containerId")]
    public string? ContainerId { get; init; }

    [JsonPropertyName("registeredAtUtc")]
    public DateTimeOffset RegisteredAtUtc { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("lastVerifiedAtUtc")]
    public DateTimeOffset? LastVerifiedAtUtc { get; init; }
}

/// <summary>
/// On-disk JSON configuration document (printers.json).
/// </summary>
public sealed record ConfigurationDocument
{
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; init; } = 2;

    [JsonPropertyName("configGeneration")]
    public long ConfigGeneration { get; init; } = 1;

    [JsonPropertyName("updatedAtUtc")]
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("registrations")]
    public List<PrinterRegistration> Registrations { get; init; } = new();
}

/// <summary>
/// Immutable in-memory configuration snapshot stamped with ConfigGeneration (Section 8.1).
/// </summary>
public sealed record ConfigurationSnapshot(
    long ConfigGeneration,
    bool IsCorruptQuarantined,
    string? QuarantineErrorMessage,
    ImmutableDictionary<string, PrinterRegistration> BySerial,
    ImmutableDictionary<string, PrinterRegistration> ByRoomName,
    ImmutableDictionary<string, PrinterRegistration> ByOwnedQueueName)
{
    public static ConfigurationSnapshot Create(
        long configGeneration,
        IEnumerable<PrinterRegistration> registrations,
        bool isCorruptQuarantined = false,
        string? quarantineErrorMessage = null)
    {
        var bySerial = ImmutableDictionary.CreateBuilder<string, PrinterRegistration>(StringComparer.OrdinalIgnoreCase);
        var byRoom = ImmutableDictionary.CreateBuilder<string, PrinterRegistration>(StringComparer.OrdinalIgnoreCase);
        var byQueue = ImmutableDictionary.CreateBuilder<string, PrinterRegistration>(StringComparer.OrdinalIgnoreCase);

        foreach (var reg in registrations)
        {
            bySerial[reg.UsbSerial.Trim().ToUpperInvariant()] = reg;
            byRoom[reg.RoomName.Trim()] = reg;
            byQueue[reg.OwnedQueueName.Trim()] = reg;
        }

        return new ConfigurationSnapshot(
            configGeneration,
            isCorruptQuarantined,
            quarantineErrorMessage,
            bySerial.ToImmutable(),
            byRoom.ToImmutable(),
            byQueue.ToImmutable());
    }
}

/// <summary>
/// Represent a PnP device node returned by IPnpDeviceEnumerator.
/// </summary>
public sealed record PnpDeviceNode(
    string InstanceId,
    uint DevInst,
    bool IsPresent,
    uint StatusFlags,
    uint ProblemNumber,
    Guid? ContainerId,
    string? FriendlyName,
    string? ParentInstanceId,
    IReadOnlyList<string> ChildInstanceIds)
{
    public bool IsStarted => (StatusFlags & CfgMgr32Constants.DN_STARTED) != 0;
    public bool HasProblem => (StatusFlags & CfgMgr32Constants.DN_HAS_PROBLEM) != 0;
}

/// <summary>
/// Result of a CfgMgr32 PnP operation carrying an explicit CONFIGRET code.
/// </summary>
public sealed record PnpOperationResult<T>(
    uint ConfigRet,
    T? Value,
    string? DiagnosticMessage = null)
{
    public bool IsSuccess => ConfigRet == CfgMgr32Constants.CR_SUCCESS && Value is not null;
    public string FormattedConfigRet => CfgMgr32Constants.FormatConfigRet(ConfigRet);
}

/// <summary>
/// Represents a local Windows Print Spooler queue (from PRINTER_INFO_2).
/// </summary>
public sealed record SpoolerQueueInfo(
    string QueueName,
    string PortName,
    uint Attributes,
    uint Status,
    bool IsShared = false,
    string? ShareName = null)
{
    public bool IsWorkOffline => (Attributes & WinSpoolConstants.PRINTER_ATTRIBUTE_WORK_OFFLINE) != 0;
    public bool IsPendingDeletion => (Status & WinSpoolConstants.PRINTER_STATUS_PENDING_DELETION) != 0;
    public bool IsPooledOrMultiPort =>
        string.IsNullOrWhiteSpace(PortName) ||
        PortName.Contains(',') ||
        PortName.Contains(';');
}

/// <summary>
/// Result of a WinSpool operation with explicit Win32 error code and category.
/// </summary>
public sealed record SpoolerOperationResult<T>(
    bool IsSuccess,
    T? Value,
    int Win32ErrorCode,
    SpoolerErrorCategory ErrorCategory,
    string? ErrorMessage = null);

/// <summary>
/// Result of Stage A Physical Root Device Counting (Section 4.1).
/// </summary>
public sealed record PhysicalRootCountResult(
    bool IsEnumerationReliable,
    uint ConfigRet,
    int PresentPhysicalRootCount,
    IReadOnlyList<string> PresentRootInstanceIds,
    string? FailureReason = null);

/// <summary>
/// Outcome categories for Stage B & 9-Step Identity and Queue Resolution.
/// </summary>
public enum ResolutionStatus
{
    NoDeviceConnected,
    MultipleDevicesBlocked,
    TransientIncompleteRetryable,
    TransientWorkOfflineRetryable,
    QueueWorkOfflineFailedClosed,
    IdentityUnresolved,
    UnregisteredDevice,
    UnverifiedOfflineRegistration,
    RegisteredQueueNameDrift,
    QueueCollisionWithRegisteredRoom,
    ReadyToSwitch,
    CanceledByNewerGeneration
}

/// <summary>
/// Complete output of a resolution pass.
/// </summary>
public sealed record ResolutionEvaluation(
    ResolutionStatus Status,
    int PresentPhysicalRootCount,
    string? RawSerialSegment,
    string? ValidatedUsbSerial,
    string? RootInstanceId,
    string? Mi01InstanceId,
    string? UsbPrintInstanceId,
    string? PrintQueueInstanceId,
    Guid? ContainerId,
    string? ResolvedPortName,
    string? ResolvedQueueName,
    bool? WorkOffline,
    PrinterRegistration? MatchedRegistration,
    PrinterRegistration? CollidingRegistration,
    uint LastConfigRet,
    int LastWin32ErrorCode,
    string DiagnosticCode,
    string UserFacingMessage);

/// <summary>
/// Discovered printer item for the Room Registration UI (Live vs. Historical Offline).
/// </summary>
public sealed record DiscoveredPrinterCandidate(
    string UsbSerial,
    string RootInstanceId,
    bool IsCurrentlyConnectedLive,
    Guid? ContainerId,
    string? ResolvedOrHistoricalPort,
    string? ResolvedOrHistoricalQueueName,
    bool? IsQueueWorkOffline,
    PrinterRegistration? ExistingRegistration,
    string StatusBadgeText);

/// <summary>
/// Immutable snapshot of the coordinator's current status for UI and System Tray binding.
/// </summary>
public sealed record CoordinatorStatusSnapshot(
    ApplicationState State,
    string UiStatusLabel,
    string TrayTooltipText,
    long DetectionGeneration,
    long ConfigGeneration,
    int PresentPhysicalRootCount,
    string? ConnectedUsbSerial,
    string? ConnectedRootInstanceId,
    Guid? ConnectedContainerId,
    string? RegisteredRoomName,
    VerificationStatus? RegistrationVerificationStatus,
    string? OwnedQueueName,
    string? ResolvedUsbPort,
    string? ResolvedQueueName,
    bool? IsQueueWorkOffline,
    string? CurrentWindowsDefaultPrinter,
    LegacyDefaultPrinterPolicyState PolicyState,
    string PolicyStatusText,
    string DiagnosticCode,
    string DetailMessage,
    string? PendingDriftNewQueueName,
    DateTimeOffset TimestampUtc);

/// <summary>
/// Structured JSON Lines diagnostic log entry (Section 14.1).
/// </summary>
public sealed record DiagnosticLogEntry
{
    [JsonPropertyName("timestampUtc")]
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("detectionGen")]
    public long DetectionGen { get; init; }

    [JsonPropertyName("configGen")]
    public long ConfigGen { get; init; }

    [JsonPropertyName("eventType")]
    public string EventType { get; init; } = string.Empty;

    [JsonPropertyName("stateFrom")]
    public string StateFrom { get; init; } = string.Empty;

    [JsonPropertyName("stateTo")]
    public string StateTo { get; init; } = string.Empty;

    [JsonPropertyName("presentPhysicalRootCount")]
    public int PresentPhysicalRootCount { get; init; }

    [JsonPropertyName("usbSerial")]
    public string? UsbSerial { get; init; }

    [JsonPropertyName("rootInstanceId")]
    public string? RootInstanceId { get; init; }

    [JsonPropertyName("mi01InstanceId")]
    public string? Mi01InstanceId { get; init; }

    [JsonPropertyName("usbPrintInstanceId")]
    public string? UsbPrintInstanceId { get; init; }

    [JsonPropertyName("printQueueInstanceId")]
    public string? PrintQueueInstanceId { get; init; }

    [JsonPropertyName("containerId")]
    public string? ContainerId { get; init; }

    [JsonPropertyName("resolvedPort")]
    public string? ResolvedPort { get; init; }

    [JsonPropertyName("resolvedQueueName")]
    public string? ResolvedQueueName { get; init; }

    [JsonPropertyName("ownedQueueName")]
    public string? OwnedQueueName { get; init; }

    [JsonPropertyName("roomName")]
    public string? RoomName { get; init; }

    [JsonPropertyName("verificationStatus")]
    public string? VerificationStatus { get; init; }

    [JsonPropertyName("workOffline")]
    public bool? WorkOffline { get; init; }

    [JsonPropertyName("defaultPrinterBefore")]
    public string? DefaultPrinterBefore { get; init; }

    [JsonPropertyName("defaultPrinterAfter")]
    public string? DefaultPrinterAfter { get; init; }

    [JsonPropertyName("cfgMgrConfigRetHex")]
    public string? CfgMgrConfigRetHex { get; init; }

    [JsonPropertyName("cfgMgrConfigRetDec")]
    public uint? CfgMgrConfigRetDec { get; init; }

    [JsonPropertyName("win32ErrorCode")]
    public int? Win32ErrorCode { get; init; }

    [JsonPropertyName("diagnosticCode")]
    public string? DiagnosticCode { get; init; }

    [JsonPropertyName("message")]
    public string Message { get; init; } = string.Empty;
}

/// <summary>
/// Status of Windows Printer Sharing for a specific local Spooler queue.
/// </summary>
public sealed record PrinterShareStatus(
    bool IsSuccess,
    string QueueName,
    bool IsShared,
    string? ShareName,
    string? UncPath,
    string? ErrorMessage = null);

/// <summary>
/// Live status of the Built-in LAN Print Server (Raw TCP 9100 + Web Print Portal).
/// </summary>
public sealed record LanPrintServerStatus(
    bool IsRunning,
    int RawTcpPort,
    int HttpPortalPort,
    string LocalIpAddress,
    string? ActiveTargetQueue,
    string? ActiveTargetRoom,
    long JobsProcessed,
    long JobsRejected,
    string? LastJobMessage);

/// <summary>
/// Discovered peer computer on the school LAN running SchoolPrinterAutoSwitch (P2P Mesh).
/// </summary>
public sealed record LanPeerInfo(
    string PeerId,
    string MachineName,
    string IpAddress,
    int HttpPortalPort,
    int RawTcpPort,
    bool IsPrintServerRunning,
    string PrinterState,
    string? RoomName,
    string? QueueName,
    string? UsbSerial,
    DateTimeOffset LastSeenUtc);

/// <summary>
/// Installed Canon PIXMA G2010 Windows driver status and bundled/official installer info.
/// </summary>
public sealed record G2010DriverStatus(
    bool IsInstalled,
    string? InstalledDriverName,
    string? InstalledVersion,
    bool HasBundledInstaller,
    string? BundledInstallerPath,
    string OfficialDownloadUrl);

/// <summary>
/// QQ-style P2P LAN instant message between peers running SchoolPrinterAutoSwitch.
/// </summary>
public sealed record PeerChatMessage(
    string MessageId,
    string SenderPeerId,
    string SenderMachineName,
    string SenderIpAddress,
    string? TargetPeerId,
    string Content,
    DateTimeOffset TimestampUtc,
    bool IsOutgoing);

