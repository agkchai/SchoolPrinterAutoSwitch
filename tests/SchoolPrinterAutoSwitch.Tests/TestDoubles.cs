using SchoolPrinterAutoSwitch.Core;
using SchoolPrinterAutoSwitch.Native;

namespace SchoolPrinterAutoSwitch.Tests;

/// <summary>
/// Configurable in-memory mock of IPnpDeviceEnumerator for hardware-free unit and integration testing.
/// </summary>
public sealed class FakePnpDeviceEnumerator : IPnpDeviceEnumerator
{
    private readonly object _lock = new();
    private readonly Dictionary<string, PnpDeviceNode> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _registryPortsByMi01 = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, uint> _injectedNodeErrors = new(StringComparer.OrdinalIgnoreCase);

    public uint InjectedListConfigRet { get; set; } = CfgMgr32Constants.CR_SUCCESS;
    public Func<string, PnpOperationResult<bool>>? CustomPreSwitchPresenceCheck { get; set; }
    public int SimulatedEnumerationDelayMs { get; set; }
    public HashSet<int> ObservedCallingThreadIds { get; } = new();
    public int TotalCallCount { get; private set; }
    public int ConcurrentActiveCalls => _concurrentActiveCalls;
    public int MaxObservedConcurrentCalls => _maxObservedConcurrentCalls;
    private int _concurrentActiveCalls;
    private int _maxObservedConcurrentCalls;

    private void RecordCallerThread()
    {
        int active = Interlocked.Increment(ref _concurrentActiveCalls);
        lock (_lock)
        {
            TotalCallCount++;
            ObservedCallingThreadIds.Add(Environment.CurrentManagedThreadId);
            if (active > _maxObservedConcurrentCalls)
            {
                _maxObservedConcurrentCalls = active;
            }
        }
    }

    private void EndCallerThread()
    {
        Interlocked.Decrement(ref _concurrentActiveCalls);
    }

    public void Clear()
    {
        lock (_lock)
        {
            _nodes.Clear();
            _registryPortsByMi01.Clear();
            _injectedNodeErrors.Clear();
            InjectedListConfigRet = CfgMgr32Constants.CR_SUCCESS;
            CustomPreSwitchPresenceCheck = null;
            SimulatedEnumerationDelayMs = 0;
            ObservedCallingThreadIds.Clear();
            TotalCallCount = 0;
            _concurrentActiveCalls = 0;
            _maxObservedConcurrentCalls = 0;
        }
    }

    public void AddNode(PnpDeviceNode node)
    {
        lock (_lock)
        {
            _nodes[node.InstanceId] = node;
        }
    }

    public void SetRegistryPort(string mi01InstanceId, string usbPort)
    {
        lock (_lock)
        {
            _registryPortsByMi01[mi01InstanceId] = usbPort;
        }
    }

    public void InjectNodeError(string instanceId, uint configRet)
    {
        lock (_lock)
        {
            _injectedNodeErrors[instanceId] = configRet;
        }
    }

    /// <summary>
    /// Helper to add a complete 4-layer Canon PIXMA G2010 PnP device tree to the fake enumerator.
    /// </summary>
    public void AddCompleteCanonG2010Hierarchy(
        string serialOrThirdSegment,
        string usbPort,
        string friendlyQueueName,
        Guid containerId,
        bool isPresent = true,
        bool isStarted = true,
        bool hasProblem = false,
        bool includeMi00ScannerChild = true)
    {
        string rootId = $@"USB\VID_04A9&PID_183A\{serialOrThirdSegment}";
        string mi00Id = $@"USB\VID_04A9&PID_183A&MI_00\6&{serialOrThirdSegment}&0&0000";
        string mi01Id = $@"USB\VID_04A9&PID_183A&MI_01\6&{serialOrThirdSegment}&1&0001";
        string usbPrintId = $@"USBPRINT\CANONG2010_SERIES\7&{serialOrThirdSegment}&0&{usbPort}";
        string printEnumId = $@"SWD\PRINTENUM\{{PRINT-{serialOrThirdSegment}}}";

        uint statusFlags = 0;
        if (isStarted)
        {
            statusFlags |= CfgMgr32Constants.DN_STARTED;
        }
        if (hasProblem)
        {
            statusFlags |= CfgMgr32Constants.DN_HAS_PROBLEM;
        }

        var rootChildren = new List<string>();
        if (includeMi00ScannerChild)
        {
            rootChildren.Add(mi00Id);
            AddNode(new PnpDeviceNode(
                InstanceId: mi00Id,
                DevInst: (uint)Math.Abs(mi00Id.GetHashCode()),
                IsPresent: isPresent,
                StatusFlags: statusFlags,
                ProblemNumber: 0,
                ContainerId: containerId,
                FriendlyName: "Canon G2010 series Scanner",
                ParentInstanceId: rootId,
                ChildInstanceIds: Array.Empty<string>()));
        }
        rootChildren.Add(mi01Id);

        AddNode(new PnpDeviceNode(
            InstanceId: rootId,
            DevInst: (uint)Math.Abs(rootId.GetHashCode()),
            IsPresent: isPresent,
            StatusFlags: statusFlags,
            ProblemNumber: 0,
            ContainerId: containerId,
            FriendlyName: "USB Composite Device",
            ParentInstanceId: @"USB\ROOT_HUB30\4&123456&0&0",
            ChildInstanceIds: rootChildren));

        AddNode(new PnpDeviceNode(
            InstanceId: mi01Id,
            DevInst: (uint)Math.Abs(mi01Id.GetHashCode()),
            IsPresent: isPresent,
            StatusFlags: statusFlags,
            ProblemNumber: 0,
            ContainerId: containerId,
            FriendlyName: "USB Printing Support",
            ParentInstanceId: rootId,
            ChildInstanceIds: new[] { usbPrintId }));

        AddNode(new PnpDeviceNode(
            InstanceId: usbPrintId,
            DevInst: (uint)Math.Abs(usbPrintId.GetHashCode()),
            IsPresent: isPresent,
            StatusFlags: statusFlags,
            ProblemNumber: 0,
            ContainerId: containerId,
            FriendlyName: "Canon G2010 series",
            ParentInstanceId: mi01Id,
            ChildInstanceIds: new[] { printEnumId }));

        AddNode(new PnpDeviceNode(
            InstanceId: printEnumId,
            DevInst: (uint)Math.Abs(printEnumId.GetHashCode()),
            IsPresent: isPresent,
            StatusFlags: statusFlags,
            ProblemNumber: 0,
            ContainerId: containerId,
            FriendlyName: friendlyQueueName,
            ParentInstanceId: usbPrintId,
            ChildInstanceIds: Array.Empty<string>()));

        SetRegistryPort(mi01Id, usbPort);
    }

    public PnpOperationResult<IReadOnlyList<string>> GetUsbDeviceInstanceIds(bool presentOnly)
    {
        RecordCallerThread();
        try
        {
            if (SimulatedEnumerationDelayMs > 0)
            {
                Thread.Sleep(SimulatedEnumerationDelayMs);
            }

            lock (_lock)
            {
                if (InjectedListConfigRet != CfgMgr32Constants.CR_SUCCESS)
                {
                    return new PnpOperationResult<IReadOnlyList<string>>(
                        InjectedListConfigRet,
                        null,
                        $"Injected list error: {CfgMgr32Constants.FormatConfigRet(InjectedListConfigRet)}");
                }

                var list = _nodes.Values
                    .Where(n => n.InstanceId.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase))
                    .Where(n => !presentOnly || n.IsPresent)
                    .Select(n => n.InstanceId)
                    .ToList();

                return new PnpOperationResult<IReadOnlyList<string>>(CfgMgr32Constants.CR_SUCCESS, list);
            }
        }
        finally
        {
            EndCallerThread();
        }
    }

    public PnpOperationResult<PnpDeviceNode> InspectDeviceNode(string instanceId, bool allowPhantom = false)
    {
        RecordCallerThread();
        try
        {
            lock (_lock)
            {
                if (_injectedNodeErrors.TryGetValue(instanceId, out uint errCr) && errCr != CfgMgr32Constants.CR_SUCCESS)
                {
                    return new PnpOperationResult<PnpDeviceNode>(
                        errCr,
                        null,
                        $"Injected node error for '{instanceId}': {CfgMgr32Constants.FormatConfigRet(errCr)}");
                }

                if (!_nodes.TryGetValue(instanceId, out var node))
                {
                    return new PnpOperationResult<PnpDeviceNode>(
                        CfgMgr32Constants.CR_NO_SUCH_DEVNODE,
                        null,
                        $"Node '{instanceId}' not found.");
                }

                if (!node.IsPresent && !allowPhantom)
                {
                    return new PnpOperationResult<PnpDeviceNode>(
                        CfgMgr32Constants.CR_NO_SUCH_DEVNODE,
                        null,
                        $"Node '{instanceId}' is phantom/offline.");
                }

                return new PnpOperationResult<PnpDeviceNode>(CfgMgr32Constants.CR_SUCCESS, node);
            }
        }
        finally
        {
            EndCallerThread();
        }
    }

    public PnpOperationResult<bool> IsDeviceNodePresentAndStarted(string instanceId)
    {
        RecordCallerThread();
        try
        {
            var hook = CustomPreSwitchPresenceCheck;
            if (hook is not null)
            {
                return hook(instanceId);
            }

            lock (_lock)
            {
                if (!_nodes.TryGetValue(instanceId, out var node) || !node.IsPresent)
                {
                    return new PnpOperationResult<bool>(CfgMgr32Constants.CR_NO_SUCH_DEVNODE, false);
                }

                return new PnpOperationResult<bool>(CfgMgr32Constants.CR_SUCCESS, node.IsStarted && !node.HasProblem);
            }
        }
        finally
        {
            EndCallerThread();
        }
    }

    public PnpOperationResult<string> GetCorroboratedRegistryUsbPort(string mi01InstanceId)
    {
        RecordCallerThread();
        try
        {
            lock (_lock)
            {
                if (_registryPortsByMi01.TryGetValue(mi01InstanceId, out string? port))
                {
                    return new PnpOperationResult<string>(CfgMgr32Constants.CR_SUCCESS, port);
                }

                return new PnpOperationResult<string>(
                    CfgMgr32Constants.CR_NO_SUCH_VALUE,
                    null,
                    $"No registry port found for '{mi01InstanceId}'.");
            }
        }
        finally
        {
            EndCallerThread();
        }
    }
}

/// <summary>
/// Configurable in-memory mock of IPrintSpoolerGateway with call counters and fault injection.
/// Guarantees zero calls to the real Windows Print Spooler during tests.
/// </summary>
public sealed class FakePrintSpoolerGateway : IPrintSpoolerGateway
{
    private readonly object _lock = new();
    private readonly List<SpoolerQueueInfo> _queues = new();

    public string? CurrentDefaultPrinter { get; set; } = "Canon G2010 series (Copy 4)";
    public int SetDefaultPrinterCallCount { get; private set; }
    public string? LastSetDefaultPrinterTarget { get; private set; }
    public int BroadcastCallCount { get; private set; }
    public int TotalCallCount { get; private set; }
    public HashSet<int> ObservedCallingThreadIds { get; } = new();

    public int InjectedSetDefaultWin32Error { get; set; }
    public int InjectedGetDefaultWin32Error { get; set; }
    public string? OverrideReadBackDefaultPrinter { get; set; }
    public bool SimulateBroadcastTimeout { get; set; }
    public Action? OnBeforeSetDefaultPrinter { get; set; }

    private void RecordCallerThreadLocked()
    {
        TotalCallCount++;
        ObservedCallingThreadIds.Add(Environment.CurrentManagedThreadId);
    }

    public void Reset()
    {
        lock (_lock)
        {
            _queues.Clear();
            CurrentDefaultPrinter = "Canon G2010 series (Copy 4)";
            SetDefaultPrinterCallCount = 0;
            LastSetDefaultPrinterTarget = null;
            BroadcastCallCount = 0;
            TotalCallCount = 0;
            ObservedCallingThreadIds.Clear();
            InjectedSetDefaultWin32Error = 0;
            InjectedGetDefaultWin32Error = 0;
            OverrideReadBackDefaultPrinter = null;
            SimulateBroadcastTimeout = false;
            OnBeforeSetDefaultPrinter = null;
        }
    }

    public void AddOrUpdateQueue(string queueName, string portName, bool workOffline = false, bool pendingDeletion = false)
    {
        lock (_lock)
        {
            _queues.RemoveAll(q => string.Equals(q.QueueName, queueName, StringComparison.OrdinalIgnoreCase));
            uint attrs = workOffline ? WinSpoolConstants.PRINTER_ATTRIBUTE_WORK_OFFLINE : 0u;
            uint status = pendingDeletion ? WinSpoolConstants.PRINTER_STATUS_PENDING_DELETION : 0u;
            _queues.Add(new SpoolerQueueInfo(queueName, portName, attrs, status));
        }
    }

    public SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>> EnumerateLocalQueues()
    {
        lock (_lock)
        {
            RecordCallerThreadLocked();
            return new SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>>(
                true,
                _queues.ToList(),
                0,
                SpoolerErrorCategory.None);
        }
    }

    public SpoolerOperationResult<string?> GetDefaultPrinter()
    {
        lock (_lock)
        {
            RecordCallerThreadLocked();
            if (InjectedGetDefaultWin32Error == WinSpoolConstants.ERROR_FILE_NOT_FOUND)
            {
                return new SpoolerOperationResult<string?>(
                    true,
                    null,
                    WinSpoolConstants.ERROR_FILE_NOT_FOUND,
                    SpoolerErrorCategory.NoCurrentDefaultPrinter);
            }

            if (InjectedGetDefaultWin32Error != 0)
            {
                var cat = WinSpoolGateway.ClassifyWin32Error("GetDefaultPrinterW", InjectedGetDefaultWin32Error);
                return new SpoolerOperationResult<string?>(
                    false,
                    null,
                    InjectedGetDefaultWin32Error,
                    cat,
                    $"Injected GetDefaultPrinterW error {InjectedGetDefaultWin32Error}");
            }

            return new SpoolerOperationResult<string?>(
                true,
                CurrentDefaultPrinter,
                0,
                SpoolerErrorCategory.None);
        }
    }

    public SpoolerOperationResult<bool> SetDefaultPrinter(string queueName)
    {
        OnBeforeSetDefaultPrinter?.Invoke();

        lock (_lock)
        {
            RecordCallerThreadLocked();
            SetDefaultPrinterCallCount++;
            LastSetDefaultPrinterTarget = queueName;

            if (InjectedSetDefaultWin32Error != 0)
            {
                var cat = WinSpoolGateway.ClassifyWin32Error("SetDefaultPrinterW", InjectedSetDefaultWin32Error);
                return new SpoolerOperationResult<bool>(
                    false,
                    false,
                    InjectedSetDefaultWin32Error,
                    cat,
                    $"Injected SetDefaultPrinterW error {InjectedSetDefaultWin32Error}");
            }

            CurrentDefaultPrinter = OverrideReadBackDefaultPrinter ?? queueName;
            return new SpoolerOperationResult<bool>(true, true, 0, SpoolerErrorCategory.None);
        }
    }

    public bool BroadcastDefaultPrinterChangeNonBlocking(out int win32ErrorCode)
    {
        lock (_lock)
        {
            RecordCallerThreadLocked();
            BroadcastCallCount++;
            if (SimulateBroadcastTimeout)
            {
                win32ErrorCode = 1460; // ERROR_TIMEOUT
                return false;
            }
            win32ErrorCode = 0;
            return true;
        }
    }
}

/// <summary>
/// Configurable in-memory mock of IWindowsPrinterPolicyInspector (zero Registry writes).
/// </summary>
public sealed class FakePolicyInspector : IWindowsPrinterPolicyInspector
{
    private readonly object _lock = new();
    public object? RawRegistryValue { get; set; } = 1;
    public bool SimulateReadError { get; set; }
    public int RegistryWriteCallCount => 0;
    public int TotalCallCount { get; private set; }
    public HashSet<int> ObservedCallingThreadIds { get; } = new();

    public LegacyDefaultPrinterPolicyState InspectLegacyDefaultPrinterMode(out string diagnosticText)
    {
        lock (_lock)
        {
            TotalCallCount++;
            ObservedCallingThreadIds.Add(Environment.CurrentManagedThreadId);
        }

        if (SimulateReadError)
        {
            diagnosticText = "Policy Status: Unknown (Simulated Access Denied)";
            return LegacyDefaultPrinterPolicyState.PolicyStateUnknown;
        }

        return RegistryPolicyInspector.ClassifyPolicyValue(RawRegistryValue, out diagnosticText);
    }
}

