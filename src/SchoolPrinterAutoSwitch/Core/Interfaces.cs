namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Abstraction over Windows CfgMgr32.dll and USBPRINT interface port Registry inspection.
/// Isolates all native PnP calls so the domain core is 100% unit-testable without physical hardware.
/// </summary>
public interface IPnpDeviceEnumerator
{
    /// <summary>
    /// Enumerates USB device instance IDs using CM_Get_Device_ID_List_SizeW and CM_Get_Device_ID_ListW.
    /// When presentOnly is true, uses CM_GETIDLIST_FILTER_ENUMERATOR | CM_GETIDLIST_FILTER_PRESENT (0x00000101).
    /// When presentOnly is false, uses CM_GETIDLIST_FILTER_ENUMERATOR (0x00000001).
    /// </summary>
    PnpOperationResult<IReadOnlyList<string>> GetUsbDeviceInstanceIds(bool presentOnly);

    /// <summary>
    /// Locates a devnode via CM_Locate_DevNodeW (NORMAL when allowPhantom is false; PHANTOM when allowPhantom is true)
    /// and reads its status, ContainerId, FriendlyName, parent instance ID, and direct child instance IDs.
    /// </summary>
    PnpOperationResult<PnpDeviceNode> InspectDeviceNode(string instanceId, bool allowPhantom = false);

    /// <summary>
    /// Checks only whether a present root devnode currently has DN_STARTED set and DN_HAS_PROBLEM clear.
    /// Used for the final pre-switch presence check right before SetDefaultPrinterW.
    /// </summary>
    PnpOperationResult<bool> IsDeviceNodePresentAndStarted(string instanceId);

    /// <summary>
    /// Corroborates the active USB00x virtual port from HKLM\SYSTEM\CurrentControlSet\Control\DeviceClasses\{28d78fad-5a12-11d1-ae5b-0000f803a8c2}
    /// for the specified MI_01 printing support device instance ID.
    /// </summary>
    PnpOperationResult<string> GetCorroboratedRegistryUsbPort(string mi01InstanceId);
}

/// <summary>
/// Abstraction over Windows Print Spooler (winspool.drv) and WM_SETTINGCHANGE broadcast.
/// </summary>
public interface IPrintSpoolerGateway
{
    /// <summary>
    /// Enumerates all local print queues via EnumPrintersW (level 2 PRINTER_INFO_2).
    /// </summary>
    SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>> EnumerateLocalQueues();

    /// <summary>
    /// Reads the current Windows Default Printer using the two-call dynamic buffer sizing pattern.
    /// Returns Value = null with IsSuccess = true if ERROR_FILE_NOT_FOUND (2) indicates no current default printer.
    /// </summary>
    SpoolerOperationResult<string?> GetDefaultPrinter();

    /// <summary>
    /// Sets the Windows Default Printer via SetDefaultPrinterW.
    /// </summary>
    SpoolerOperationResult<bool> SetDefaultPrinter(string queueName);

    /// <summary>
    /// Broadcasts WM_SETTINGCHANGE ("windows") via SendMessageTimeoutW (500 ms, SMTO_ABORTIFHUNG | SMTO_NORMAL).
    /// Returns true if broadcast succeeded, false if timed out (non-fatal after read-back verification).
    /// </summary>
    bool BroadcastDefaultPrinterChangeNonBlocking(out int win32ErrorCode);
}

/// <summary>
/// Read-only inspection of Windows LegacyDefaultPrinterMode Registry policy (Section 10.1).
/// Never modifies the Windows Registry.
/// </summary>
public interface IWindowsPrinterPolicyInspector
{
    LegacyDefaultPrinterPolicyState InspectLegacyDefaultPrinterMode(out string diagnosticText);
}

/// <summary>
/// Persistent storage abstraction for printers.json (Section 13).
/// </summary>
public interface IRoomRegistryStore
{
    ConfigurationDocument LoadOrQuarantine(out bool wasCorruptQuarantined, out string? quarantineMessage);
    void SaveAtomically(ConfigurationDocument document);
    (bool IsSuccess, ConfigurationDocument? RestoredDocument, string Message) RestoreFromBackup();
}

/// <summary>
/// Structured diagnostic logger abstraction (Section 14).
/// </summary>
public interface IDiagnosticLogger
{
    void Log(DiagnosticLogEntry entry);
    IReadOnlyList<DiagnosticLogEntry> GetRecentEntries(int maxCount = 100);
    void RunRetentionCleanup();
}

/// <summary>
/// Source of OS device arrival/removal and setting change notifications.
/// </summary>
public interface IDeviceNotificationSink : IDisposable
{
    event EventHandler<string>? UsbDeviceChangeNotificationReceived;
    event EventHandler<string>? WindowsSettingChangeNotificationReceived;
}

/// <summary>
/// Manages Windows startup auto-launch (HKCU\...\Run with --minimized).
/// </summary>
public interface IAutoStartService
{
    bool IsAutoStartEnabled();
    (bool IsSuccess, string Message) SetAutoStartEnabled(bool enabled);
}

/// <summary>
/// Manages Windows Print Spooler network sharing and LAN address discovery.
/// </summary>
public interface IWindowsPrinterShareService
{
    PrinterShareStatus GetShareStatus(string queueName);
    (bool IsSuccess, bool RequiresElevation, string Message) SetPrinterShared(string queueName, bool shared, string shareName);
    string GetLocalLanIpAddress();
    string GetMachineName();
}

/// <summary>
/// Dispatches incoming LAN print jobs (RAW stream, text, or image) to a target local Spooler queue.
/// </summary>
public interface ILanPrintJobDispatcher
{
    (bool IsSuccess, string Message) SendRawBytes(string queueName, string documentName, byte[] data);
    (bool IsSuccess, string Message) PrintText(string queueName, string documentName, string textContent);
    (bool IsSuccess, string Message) PrintImage(string queueName, string documentName, byte[] imageBytes);
}

/// <summary>
/// Checks installed Canon PIXMA G2010 driver version and launches bundled or official Canon installer.
/// </summary>
public interface IG2010DriverService
{
    G2010DriverStatus CheckDriverStatus();
    (bool IsSuccess, string Message) LaunchBundledOrOpenDownloadPage();
}

