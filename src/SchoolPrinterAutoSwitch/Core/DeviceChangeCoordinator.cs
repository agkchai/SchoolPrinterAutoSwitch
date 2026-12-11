namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Central 11-state coordinator implementing dual-generation cancellation (DetectionGeneration + ConfigGeneration),
/// 800 ms debounce (2,500 ms max burst cap), 6 x 500 ms bounded retries, fail-closed WorkOffline blocking,
/// registration mutation ACTIVE invalidation, and ActiveStateDriftMonitor (WM_SETTINGCHANGE + 15s periodic poll).
/// All PnP and Spooler operations are dispatched to background worker threads and serialized via a single-reader gate (DEV02-F-02).
/// </summary>
public sealed class DeviceChangeCoordinator : IDisposable
{
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _scanExecutionGate = new(1, 1);
    private readonly IPnpDeviceEnumerator _pnpEnumerator;
    private readonly IPrintSpoolerGateway _spoolerGateway;
    private readonly IWindowsPrinterPolicyInspector _policyInspector;
    private readonly PhysicalDeviceIdentityResolver _resolver;
    private readonly RoomRegistrationService _registrationService;
    private readonly DefaultPrinterSwitchingService _switchingService;
    private readonly IDiagnosticLogger _logger;
    private readonly IDeviceNotificationSink? _notificationSink;

    private long _detectionGeneration;
    private long _discoveryGeneration;
    private CancellationTokenSource? _activeScanCts;
    private DateTimeOffset? _debounceBurstStartedUtc;
    private System.Threading.Timer? _driftPollTimer;
    private bool _isPaused;
    private bool _isDisposed;

    private CoordinatorStatusSnapshot _currentStatus;
    private string? _activeVerifiedSerial;
    private string? _activeVerifiedRootInstanceId;
    private string? _activeVerifiedQueueName;
    private string? _activeVerifiedRoomName;

    public int DebounceDelayMs { get; set; } = 800;
    public int MaxDebounceWindowMs { get; set; } = 2500;
    public int MaxRetryAttempts { get; set; } = 6;
    public int RetryIntervalMs { get; set; } = 500;

    public event EventHandler<CoordinatorStatusSnapshot>? StatusChanged;

    public DeviceChangeCoordinator(
        IPnpDeviceEnumerator pnpEnumerator,
        IPrintSpoolerGateway spoolerGateway,
        IWindowsPrinterPolicyInspector policyInspector,
        PhysicalDeviceIdentityResolver resolver,
        RoomRegistrationService registrationService,
        DefaultPrinterSwitchingService switchingService,
        IDiagnosticLogger logger,
        IDeviceNotificationSink? notificationSink = null)
    {
        _pnpEnumerator = pnpEnumerator ?? throw new ArgumentNullException(nameof(pnpEnumerator));
        _spoolerGateway = spoolerGateway ?? throw new ArgumentNullException(nameof(spoolerGateway));
        _policyInspector = policyInspector ?? throw new ArgumentNullException(nameof(policyInspector));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _registrationService = registrationService ?? throw new ArgumentNullException(nameof(registrationService));
        _switchingService = switchingService ?? throw new ArgumentNullException(nameof(switchingService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _notificationSink = notificationSink;

        // Lightweight constructor (DEV02-F-02): no synchronous Registry, PnP, or Spooler queries on the UI thread
        var configSnap = _registrationService.GetCurrentSnapshot();

        _currentStatus = new CoordinatorStatusSnapshot(
            State: ApplicationState.Idle,
            UiStatusLabel: GetUiStatusLabel(ApplicationState.Idle, null, null),
            TrayTooltipText: GetTrayTooltipText(ApplicationState.Idle, null, null),
            DetectionGeneration: 0,
            ConfigGeneration: configSnap.ConfigGeneration,
            PresentPhysicalRootCount: 0,
            ConnectedUsbSerial: null,
            ConnectedRootInstanceId: null,
            ConnectedContainerId: null,
            RegisteredRoomName: null,
            RegistrationVerificationStatus: null,
            OwnedQueueName: null,
            ResolvedUsbPort: null,
            ResolvedQueueName: null,
            IsQueueWorkOffline: null,
            CurrentWindowsDefaultPrinter: null,
            PolicyState: LegacyDefaultPrinterPolicyState.PolicyStateUnknown,
            PolicyStatusText: "Initializing Windows printer policy...",
            DiagnosticCode: "INITIALIZED",
            DetailMessage: "Ready. Waiting for Canon PIXMA G2010 USB printer connection.",
            PendingDriftNewQueueName: null,
            TimestampUtc: DateTimeOffset.UtcNow);

        _registrationService.ConfigurationChanged += OnConfigurationChanged;

        if (_notificationSink is not null)
        {
            _notificationSink.UsbDeviceChangeNotificationReceived += OnUsbDeviceChangeNotification;
            _notificationSink.WindowsSettingChangeNotificationReceived += OnWindowsSettingChangeNotification;
        }
    }

    public CoordinatorStatusSnapshot CurrentStatus
    {
        get
        {
            lock (_stateLock)
            {
                return _currentStatus;
            }
        }
    }

    public long CurrentDetectionGeneration => Interlocked.Read(ref _detectionGeneration);
    public long CurrentDiscoveryGeneration => Interlocked.Read(ref _discoveryGeneration);

    public bool IsPaused
    {
        get
        {
            lock (_stateLock)
            {
                return _isPaused;
            }
        }
    }

    /// <summary>
    /// Asynchronously initializes Windows printer policy and current default printer off the UI thread,
    /// and optionally triggers the initial USB scan (DEV02-F-02).
    /// </summary>
    public Task InitializeAsync(bool triggerInitialScan = true)
    {
        return Task.Run(async () =>
        {
            if (_isDisposed)
            {
                return;
            }

            var policyState = _policyInspector.InspectLegacyDefaultPrinterMode(out string policyText);
            var currentDefault = _spoolerGateway.GetDefaultPrinter().Value;

            lock (_stateLock)
            {
                if (_isDisposed)
                {
                    return;
                }

                _currentStatus = _currentStatus with
                {
                    CurrentWindowsDefaultPrinter = currentDefault,
                    PolicyState = policyState,
                    PolicyStatusText = policyText,
                    TimestampUtc = DateTimeOffset.UtcNow
                };
                StatusChanged?.Invoke(this, _currentStatus);
            }

            if (triggerInitialScan)
            {
                await TriggerUsbDeviceChangeAsync("APPLICATION_STARTUP_SCAN", skipDebounce: true).ConfigureAwait(false);
            }
        });
    }

    public void StartPeriodicDriftMonitor(int intervalMs = 15000)
    {
        _driftPollTimer?.Dispose();
        _driftPollTimer = new System.Threading.Timer(_ => CheckActiveStateDriftAndHealth(), null, intervalMs, intervalMs);
    }

    /// <summary>
    /// Enqueues an asynchronous debounced USB scan on a background worker thread (DEV02-F-02).
    /// Never runs PnP or Spooler operations synchronously on the caller/UI thread, even when skipDebounce is true.
    /// </summary>
    public Task TriggerUsbDeviceChangeAsync(string triggerReason, bool skipDebounce = false)
    {
        CancellationToken token;
        long detectionGen;
        int effectiveDebounceMs;

        lock (_stateLock)
        {
            if (_isDisposed)
            {
                return Task.CompletedTask;
            }

            detectionGen = Interlocked.Increment(ref _detectionGeneration);
            Interlocked.Increment(ref _discoveryGeneration);
            _activeScanCts?.Cancel();
            _activeScanCts?.Dispose();
            _activeScanCts = new CancellationTokenSource();
            token = _activeScanCts.Token;

            if (_isPaused)
            {
                return Task.CompletedTask;
            }

            var now = DateTimeOffset.UtcNow;
            if (skipDebounce || DebounceDelayMs <= 0)
            {
                effectiveDebounceMs = 0;
                _debounceBurstStartedUtc = null;
            }
            else
            {
                _debounceBurstStartedUtc ??= now;
                double elapsedBurstMs = (now - _debounceBurstStartedUtc.Value).TotalMilliseconds;
                double remainingCapMs = Math.Max(0, MaxDebounceWindowMs - elapsedBurstMs);
                effectiveDebounceMs = (int)Math.Min(DebounceDelayMs, remainingCapMs);
            }

            TransitionStateLocked(
                ApplicationState.DeviceDetected,
                detectionGen,
                _registrationService.CurrentConfigGeneration,
                "USB_EVENT_DETECTED",
                $"USB change detected ({triggerReason}). Waiting for USB enumeration...",
                preserveDeviceContext: false);
        }

        // Always dispatch the scan pipeline onto a background ThreadPool worker (DEV02-F-02)
        return Task.Run(() => ExecuteScanPipelineAsync(detectionGen, effectiveDebounceMs, triggerReason, token));
    }

    /// <summary>
    /// Executes an asynchronous scan cycle on a background worker and awaits its completion.
    /// </summary>
    public async Task<CoordinatorStatusSnapshot> RunScanNowAsync(string triggerReason, bool applyDebounce = false)
    {
        await TriggerUsbDeviceChangeAsync(triggerReason, skipDebounce: !applyDebounce).ConfigureAwait(false);
        return CurrentStatus;
    }

    public void PauseAutomaticSwitching()
    {
        lock (_stateLock)
        {
            _isPaused = true;
            long detGen = Interlocked.Increment(ref _detectionGeneration);
            Interlocked.Increment(ref _discoveryGeneration);
            _activeScanCts?.Cancel();
            ClearActiveAssociationLocked();

            TransitionStateLocked(
                ApplicationState.Paused,
                detGen,
                _registrationService.CurrentConfigGeneration,
                "USER_PAUSED",
                "Automatic default printer switching is paused by user.",
                preserveDeviceContext: true);
        }
    }

    public Task ResumeAutomaticSwitchingAsync()
    {
        lock (_stateLock)
        {
            _isPaused = false;
            _debounceBurstStartedUtc = null;
        }

        return TriggerUsbDeviceChangeAsync("USER_RESUMED_AUTOMATIC_SWITCHING", skipDebounce: true);
    }

    /// <summary>
    /// Checks while in ACTIVE state whether the Windows Default Printer was changed externally
    /// or the active device/queue disappeared (Section 10.2, NEW-M-05, NEW-M-08, AC-14).
    /// Never enters an automatic switching loop on external drift: transitions to SWITCH_FAILED (EXTERNAL_DEFAULT_PRINTER_DRIFT).
    /// </summary>
    public CoordinatorStatusSnapshot CheckActiveStateDriftAndHealth()
    {
        string? activeQueue;
        string? activeRootId;
        string? activeRoom;
        long detGen;
        long cfgGen;

        lock (_stateLock)
        {
            if (_isDisposed || _isPaused || _currentStatus.State != ApplicationState.Active)
            {
                return _currentStatus;
            }

            activeQueue = _activeVerifiedQueueName;
            activeRootId = _activeVerifiedRootInstanceId;
            activeRoom = _activeVerifiedRoomName;
            detGen = _currentStatus.DetectionGeneration;
            cfgGen = _registrationService.CurrentConfigGeneration;
        }

        if (string.IsNullOrWhiteSpace(activeQueue) || string.IsNullOrWhiteSpace(activeRootId))
        {
            return CurrentStatus;
        }

        // 1. Verify the physical root device is still connected and started
        var presence = _pnpEnumerator.IsDeviceNodePresentAndStarted(activeRootId);
        if (!presence.IsSuccess || presence.Value != true)
        {
            var rootCount = _rootCounterCheck();
            if (rootCount == 0)
            {
                lock (_stateLock)
                {
                    if (_currentStatus.State == ApplicationState.Active)
                    {
                        ClearActiveAssociationLocked();
                        TransitionStateLocked(
                            ApplicationState.Idle,
                            detGen,
                            cfgGen,
                            "ACTIVE_DEVICE_DISCONNECTED",
                            "Connected Canon PIXMA G2010 was unplugged. Current Windows Default Printer is retained.",
                            preserveDeviceContext: false);
                    }
                    return _currentStatus;
                }
            }
        }

        // 2. Query current Windows Default Printer via dynamic two-call GetDefaultPrinterW
        var defaultResult = _spoolerGateway.GetDefaultPrinter();
        string? currentDefault = defaultResult.Value?.Trim();

        if (!defaultResult.IsSuccess ||
            !string.Equals(currentDefault, activeQueue, StringComparison.OrdinalIgnoreCase))
        {
            lock (_stateLock)
            {
                if (_currentStatus.State == ApplicationState.Active)
                {
                    ClearActiveAssociationLocked();
                    _currentStatus = _currentStatus with
                    {
                        CurrentWindowsDefaultPrinter = currentDefault
                    };

                    TransitionStateLocked(
                        ApplicationState.SwitchFailed,
                        detGen,
                        cfgGen,
                        "EXTERNAL_DEFAULT_PRINTER_DRIFT",
                        $"Default printer was changed externally to '{currentDefault ?? "(none)"}'. Click 'Re-Verify Current Printer Now' to restore '{activeQueue}' for room '{activeRoom}'.",
                        preserveDeviceContext: true);
                }
                return _currentStatus;
            }
        }

        return CurrentStatus;
    }

    /// <summary>
    /// Asynchronously discovers Live Connected and Offline Historical PnP Canon G2010 devices on a background worker thread,
    /// returning null if superseded by a newer discovery request, DetectionGeneration, or ConfigGeneration (DEV02-F-02).
    /// </summary>
    public async Task<IReadOnlyList<DiscoveredPrinterCandidate>?> DiscoverLiveAndHistoricalPrintersAsync(
        CancellationToken cancellationToken = default)
    {
        long expectedDiscoveryGen = Interlocked.Increment(ref _discoveryGeneration);
        long expectedDetectionGen = CurrentDetectionGeneration;
        long expectedConfigGen = _registrationService.CurrentConfigGeneration;

        return await Task.Run(() =>
        {
            if (cancellationToken.IsCancellationRequested ||
                expectedDiscoveryGen != Interlocked.Read(ref _discoveryGeneration) ||
                expectedDetectionGen != CurrentDetectionGeneration ||
                expectedConfigGen != _registrationService.CurrentConfigGeneration)
            {
                return null;
            }

            var list = DiscoverLiveAndHistoricalPrinters();

            if (cancellationToken.IsCancellationRequested ||
                expectedDiscoveryGen != Interlocked.Read(ref _discoveryGeneration) ||
                expectedDetectionGen != CurrentDetectionGeneration ||
                expectedConfigGen != _registrationService.CurrentConfigGeneration)
            {
                return null;
            }

            return list;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Enumerates both Live Connected and Offline Historical PnP Canon G2010 devices for the Room Registration UI (WP-04, M-01).
    /// </summary>
    public IReadOnlyList<DiscoveredPrinterCandidate> DiscoverLiveAndHistoricalPrinters()
    {
        var snapshot = _registrationService.GetCurrentSnapshot();
        var liveEvaluation = _resolver.EvaluateSinglePass(snapshot, isFinalAttempt: true);
        var presentIdsResult = _pnpEnumerator.GetUsbDeviceInstanceIds(presentOnly: true);
        var allIdsResult = _pnpEnumerator.GetUsbDeviceInstanceIds(presentOnly: false);

        var presentSet = new HashSet<string>(
            presentIdsResult.Value ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        var allCandidateRoots = (allIdsResult.Value ?? Array.Empty<string>())
            .Concat(presentSet)
            .Where(PhysicalRootCounter.IsCanonG2010RootInstanceId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var results = new List<DiscoveredPrinterCandidate>();

        foreach (var rootId in allCandidateRoots)
        {
            if (!PhysicalRootCounter.TryValidateHardwareSerial(rootId, out _, out string serial, out _))
            {
                continue;
            }

            bool isPresent = presentSet.Contains(rootId);
            var nodeRes = _pnpEnumerator.InspectDeviceNode(rootId, allowPhantom: !isPresent);
            bool isLive = isPresent && nodeRes.IsSuccess && nodeRes.Value is { IsPresent: true };

            snapshot.BySerial.TryGetValue(serial, out var existingReg);

            string? port = existingReg?.LastVerifiedPort;
            string? queue = existingReg?.OwnedQueueName ?? existingReg?.LastVerifiedQueueName;
            bool? workOffline = null;
            Guid? containerId = nodeRes.Value?.ContainerId;

            if (isLive &&
                string.Equals(liveEvaluation.ValidatedUsbSerial, serial, StringComparison.OrdinalIgnoreCase))
            {
                port = liveEvaluation.ResolvedPortName ?? port;
                queue = liveEvaluation.ResolvedQueueName ?? queue;
                workOffline = liveEvaluation.WorkOffline;
                containerId = liveEvaluation.ContainerId ?? containerId;
            }

            string badge = isLive
                ? existingReg switch
                {
                    { VerificationStatus: VerificationStatus.Verified } => $"LIVE — VERIFIED ({existingReg.RoomName})",
                    { VerificationStatus: VerificationStatus.UnverifiedOffline } => $"LIVE — NEEDS CONFIRMATION ({existingReg.RoomName})",
                    _ => "LIVE — UNREGISTERED"
                }
                : existingReg switch
                {
                    { VerificationStatus: VerificationStatus.Verified } => $"OFFLINE (Historical PnP) — VERIFIED ({existingReg.RoomName})",
                    { VerificationStatus: VerificationStatus.UnverifiedOffline } => $"OFFLINE (Historical PnP) — UNVERIFIED PRE-REGISTRATION ({existingReg.RoomName})",
                    _ => "OFFLINE (Historical Windows PnP Record) — UNREGISTERED"
                };

            results.Add(new DiscoveredPrinterCandidate(
                UsbSerial: serial,
                RootInstanceId: rootId,
                IsCurrentlyConnectedLive: isLive,
                ContainerId: containerId,
                ResolvedOrHistoricalPort: port,
                ResolvedOrHistoricalQueueName: queue,
                IsQueueWorkOffline: workOffline,
                ExistingRegistration: existingReg,
                StatusBadgeText: badge));
        }

        return results
            .OrderByDescending(c => c.IsCurrentlyConnectedLive)
            .ThenBy(c => c.UsbSerial, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private int _rootCounterCheck()
    {
        var countRes = new PhysicalRootCounter(_pnpEnumerator).CountPresentPhysicalRoots();
        return countRes.IsEnumerationReliable ? countRes.PresentPhysicalRootCount : -1;
    }

    private async Task ExecuteScanPipelineAsync(
        long expectedDetectionGen,
        int debounceMs,
        string triggerReason,
        CancellationToken token)
    {
        bool gateAcquired = false;
        try
        {
            if (debounceMs > 0)
            {
                await Task.Delay(debounceMs, token).ConfigureAwait(false);
            }

            // Serialize scans via single-reader async gate so two PnP/Spooler traversals never overlap (DEV02-F-02)
            await _scanExecutionGate.WaitAsync(token).ConfigureAwait(false);
            gateAcquired = true;

            lock (_stateLock)
            {
                if (IsStaleGeneration(expectedDetectionGen, token) || _isPaused)
                {
                    return;
                }
                _debounceBurstStartedUtc = null;
            }

            long expectedConfigGen = _registrationService.CurrentConfigGeneration;
            var configSnapshot = _registrationService.GetCurrentSnapshot();

            lock (_stateLock)
            {
                if (IsStaleGeneration(expectedDetectionGen, expectedConfigGen, token) || _isPaused)
                {
                    return;
                }

                TransitionStateLocked(
                    ApplicationState.Resolving,
                    expectedDetectionGen,
                    expectedConfigGen,
                    "RESOLVING_STARTED",
                    "Verifying Canon PIXMA G2010 physical identity, 4-layer PnP tree, and Print Spooler queue...",
                    preserveDeviceContext: false);
            }

            int totalAttempts = Math.Max(1, MaxRetryAttempts);
            ResolutionEvaluation? finalEval = null;

            for (int attempt = 1; attempt <= totalAttempts; attempt++)
            {
                if (IsStaleGeneration(expectedDetectionGen, expectedConfigGen, token) || IsPaused)
                {
                    return;
                }

                bool isFinalAttempt = attempt == totalAttempts;
                var eval = _resolver.EvaluateSinglePass(configSnapshot, isFinalAttempt);
                finalEval = eval;

                if (IsStaleGeneration(expectedDetectionGen, expectedConfigGen, token) || IsPaused)
                {
                    return;
                }

                if (eval.Status is ResolutionStatus.TransientIncompleteRetryable or ResolutionStatus.TransientWorkOfflineRetryable &&
                    !isFinalAttempt)
                {
                    _logger.Log(new DiagnosticLogEntry
                    {
                        DetectionGen = expectedDetectionGen,
                        ConfigGen = expectedConfigGen,
                        EventType = "RESOLVING_RETRY_POLL",
                        StateFrom = ApplicationState.Resolving.ToString(),
                        StateTo = ApplicationState.Resolving.ToString(),
                        PresentPhysicalRootCount = eval.PresentPhysicalRootCount,
                        UsbSerial = eval.ValidatedUsbSerial,
                        RootInstanceId = eval.RootInstanceId,
                        ResolvedPort = eval.ResolvedPortName,
                        ResolvedQueueName = eval.ResolvedQueueName,
                        WorkOffline = eval.WorkOffline,
                        CfgMgrConfigRetHex = $"0x{eval.LastConfigRet:X8}",
                        CfgMgrConfigRetDec = eval.LastConfigRet,
                        Win32ErrorCode = eval.LastWin32ErrorCode,
                        DiagnosticCode = eval.DiagnosticCode,
                        Message = $"Attempt {attempt}/{totalAttempts}: {eval.UserFacingMessage}"
                    });

                    if (RetryIntervalMs > 0)
                    {
                        await Task.Delay(RetryIntervalMs, token).ConfigureAwait(false);
                    }
                    continue;
                }

                break;
            }

            if (finalEval is null || IsStaleGeneration(expectedDetectionGen, expectedConfigGen, token) || IsPaused)
            {
                return;
            }

            ApplyResolutionOutcome(finalEval, configSnapshot, expectedDetectionGen, expectedConfigGen, token);
        }
        catch (OperationCanceledException)
        {
            // Expected when superseded by a newer DetectionGeneration or ConfigGeneration
        }
        catch (ObjectDisposedException)
        {
            // Expected if coordinator is disposed while waiting
        }
        finally
        {
            if (gateAcquired)
            {
                try
                {
                    _scanExecutionGate.Release();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    private void ApplyResolutionOutcome(
        ResolutionEvaluation eval,
        ConfigurationSnapshot configSnapshot,
        long expectedDetectionGen,
        long expectedConfigGen,
        CancellationToken token)
    {
        var policyState = _policyInspector.InspectLegacyDefaultPrinterMode(out string policyText);
        var currentDefault = _spoolerGateway.GetDefaultPrinter().Value;

        if (eval.Status != ResolutionStatus.ReadyToSwitch)
        {
            ApplicationState targetState = eval.Status switch
            {
                ResolutionStatus.NoDeviceConnected => ApplicationState.Idle,
                ResolutionStatus.MultipleDevicesBlocked => ApplicationState.MultipleDevicesBlocked,
                ResolutionStatus.UnregisteredDevice => ApplicationState.UnknownDevice,
                ResolutionStatus.UnverifiedOfflineRegistration => ApplicationState.UnknownDevice,
                ResolutionStatus.QueueWorkOfflineFailedClosed => ApplicationState.SwitchFailed,
                ResolutionStatus.IdentityUnresolved => ApplicationState.IdentityUnresolved,
                ResolutionStatus.RegisteredQueueNameDrift => ApplicationState.IdentityUnresolved,
                ResolutionStatus.QueueCollisionWithRegisteredRoom => ApplicationState.IdentityUnresolved,
                _ => ApplicationState.IdentityUnresolved
            };

            lock (_stateLock)
            {
                if (IsStaleGeneration(expectedDetectionGen, expectedConfigGen, token) || _isPaused)
                {
                    return;
                }

                ClearActiveAssociationLocked();
                UpdateStatusSnapshotFromEvaluationLocked(
                    targetState,
                    eval,
                    expectedDetectionGen,
                    expectedConfigGen,
                    currentDefault,
                    policyState,
                    policyText);
            }
            return;
        }

        // Transition RESOLVING -> READY -> SWITCHING
        lock (_stateLock)
        {
            if (IsStaleGeneration(expectedDetectionGen, expectedConfigGen, token) || _isPaused)
            {
                return;
            }

            UpdateStatusSnapshotFromEvaluationLocked(
                ApplicationState.Ready,
                eval,
                expectedDetectionGen,
                expectedConfigGen,
                currentDefault,
                policyState,
                policyText);

            UpdateStatusSnapshotFromEvaluationLocked(
                ApplicationState.Switching,
                eval,
                expectedDetectionGen,
                expectedConfigGen,
                currentDefault,
                policyState,
                policyText);
        }

        var switchResult = _switchingService.ExecuteVerifiedSwitch(
            eval,
            configSnapshot,
            expectedDetectionGen,
            expectedConfigGen,
            () => CurrentDetectionGeneration,
            () => _registrationService.CurrentConfigGeneration,
            () => IsPaused);

        if (switchResult.WasCanceledByGenerationOrPresence)
        {
            // Check whether device was unplugged before switch
            var rootCount = _rootCounterCheck();
            lock (_stateLock)
            {
                if (expectedDetectionGen == Interlocked.Read(ref _detectionGeneration) && !_isPaused)
                {
                    ClearActiveAssociationLocked();
                    TransitionStateLocked(
                        rootCount == 0 ? ApplicationState.Idle : ApplicationState.Resolving,
                        expectedDetectionGen,
                        expectedConfigGen,
                        switchResult.DiagnosticCode,
                        switchResult.Message,
                        preserveDeviceContext: false);
                }
            }
            return;
        }

        lock (_stateLock)
        {
            if (IsStaleGeneration(expectedDetectionGen, expectedConfigGen, token) || _isPaused)
            {
                return;
            }

            if (switchResult.IsSuccess)
            {
                _activeVerifiedSerial = eval.ValidatedUsbSerial;
                _activeVerifiedRootInstanceId = eval.RootInstanceId;
                _activeVerifiedQueueName = eval.ResolvedQueueName;
                _activeVerifiedRoomName = eval.MatchedRegistration?.RoomName;

                // DEV02-F-01: Never persist port-move metadata during Dry-Run (a simulated switch is not a real verified state change)
                if (!switchResult.WasDryRun &&
                    !_switchingService.IsDryRunEnabled &&
                    eval.ValidatedUsbSerial is not null &&
                    eval.ResolvedQueueName is not null &&
                    eval.ResolvedPortName is not null)
                {
                    _registrationService.RecordVerifiedPortMoveMetadata(
                        eval.ValidatedUsbSerial,
                        eval.ResolvedQueueName,
                        eval.ResolvedPortName);
                }

                string stateFrom = _currentStatus.State.ToString();
                _currentStatus = new CoordinatorStatusSnapshot(
                    State: ApplicationState.Active,
                    UiStatusLabel: GetUiStatusLabel(ApplicationState.Active, eval.MatchedRegistration?.RoomName, eval.ResolvedQueueName),
                    TrayTooltipText: GetTrayTooltipText(ApplicationState.Active, eval.MatchedRegistration?.RoomName, eval.ResolvedQueueName),
                    DetectionGeneration: expectedDetectionGen,
                    ConfigGeneration: expectedConfigGen,
                    PresentPhysicalRootCount: 1,
                    ConnectedUsbSerial: eval.ValidatedUsbSerial,
                    ConnectedRootInstanceId: eval.RootInstanceId,
                    ConnectedContainerId: eval.ContainerId,
                    RegisteredRoomName: eval.MatchedRegistration?.RoomName,
                    RegistrationVerificationStatus: eval.MatchedRegistration?.VerificationStatus,
                    OwnedQueueName: eval.MatchedRegistration?.OwnedQueueName,
                    ResolvedUsbPort: eval.ResolvedPortName,
                    ResolvedQueueName: eval.ResolvedQueueName,
                    IsQueueWorkOffline: false,
                    CurrentWindowsDefaultPrinter: switchResult.DefaultPrinterAfter,
                    PolicyState: policyState,
                    PolicyStatusText: policyText,
                    DiagnosticCode: switchResult.DiagnosticCode,
                    DetailMessage: switchResult.Message,
                    PendingDriftNewQueueName: null,
                    TimestampUtc: DateTimeOffset.UtcNow);

                _logger.Log(new DiagnosticLogEntry
                {
                    DetectionGen = expectedDetectionGen,
                    ConfigGen = expectedConfigGen,
                    EventType = switchResult.DiagnosticCode,
                    StateFrom = stateFrom,
                    StateTo = ApplicationState.Active.ToString(),
                    PresentPhysicalRootCount = 1,
                    UsbSerial = eval.ValidatedUsbSerial,
                    RootInstanceId = eval.RootInstanceId,
                    Mi01InstanceId = eval.Mi01InstanceId,
                    UsbPrintInstanceId = eval.UsbPrintInstanceId,
                    PrintQueueInstanceId = eval.PrintQueueInstanceId,
                    ContainerId = eval.ContainerId?.ToString(),
                    ResolvedPort = eval.ResolvedPortName,
                    ResolvedQueueName = eval.ResolvedQueueName,
                    OwnedQueueName = eval.MatchedRegistration?.OwnedQueueName,
                    RoomName = eval.MatchedRegistration?.RoomName,
                    VerificationStatus = eval.MatchedRegistration?.VerificationStatus.ToString(),
                    WorkOffline = false,
                    DefaultPrinterBefore = switchResult.DefaultPrinterBefore,
                    DefaultPrinterAfter = switchResult.DefaultPrinterAfter,
                    DiagnosticCode = switchResult.DiagnosticCode,
                    Message = switchResult.Message
                });

                StatusChanged?.Invoke(this, _currentStatus);
            }
            else
            {
                ClearActiveAssociationLocked();
                string stateFrom = _currentStatus.State.ToString();
                _currentStatus = new CoordinatorStatusSnapshot(
                    State: ApplicationState.SwitchFailed,
                    UiStatusLabel: GetUiStatusLabel(ApplicationState.SwitchFailed, eval.MatchedRegistration?.RoomName, eval.ResolvedQueueName),
                    TrayTooltipText: GetTrayTooltipText(ApplicationState.SwitchFailed, eval.MatchedRegistration?.RoomName, eval.ResolvedQueueName),
                    DetectionGeneration: expectedDetectionGen,
                    ConfigGeneration: expectedConfigGen,
                    PresentPhysicalRootCount: 1,
                    ConnectedUsbSerial: eval.ValidatedUsbSerial,
                    ConnectedRootInstanceId: eval.RootInstanceId,
                    ConnectedContainerId: eval.ContainerId,
                    RegisteredRoomName: eval.MatchedRegistration?.RoomName,
                    RegistrationVerificationStatus: eval.MatchedRegistration?.VerificationStatus,
                    OwnedQueueName: eval.MatchedRegistration?.OwnedQueueName,
                    ResolvedUsbPort: eval.ResolvedPortName,
                    ResolvedQueueName: eval.ResolvedQueueName,
                    IsQueueWorkOffline: eval.WorkOffline,
                    CurrentWindowsDefaultPrinter: switchResult.DefaultPrinterAfter ?? switchResult.DefaultPrinterBefore ?? currentDefault,
                    PolicyState: policyState,
                    PolicyStatusText: policyText,
                    DiagnosticCode: switchResult.DiagnosticCode,
                    DetailMessage: switchResult.Message,
                    PendingDriftNewQueueName: null,
                    TimestampUtc: DateTimeOffset.UtcNow);

                _logger.Log(new DiagnosticLogEntry
                {
                    DetectionGen = expectedDetectionGen,
                    ConfigGen = expectedConfigGen,
                    EventType = "SWITCH_FAILED",
                    StateFrom = stateFrom,
                    StateTo = ApplicationState.SwitchFailed.ToString(),
                    PresentPhysicalRootCount = 1,
                    UsbSerial = eval.ValidatedUsbSerial,
                    RootInstanceId = eval.RootInstanceId,
                    ResolvedPort = eval.ResolvedPortName,
                    ResolvedQueueName = eval.ResolvedQueueName,
                    OwnedQueueName = eval.MatchedRegistration?.OwnedQueueName,
                    RoomName = eval.MatchedRegistration?.RoomName,
                    DefaultPrinterBefore = switchResult.DefaultPrinterBefore,
                    DefaultPrinterAfter = switchResult.DefaultPrinterAfter,
                    Win32ErrorCode = switchResult.Win32ErrorCode,
                    DiagnosticCode = switchResult.DiagnosticCode,
                    Message = switchResult.Message
                });

                StatusChanged?.Invoke(this, _currentStatus);
            }
        }
    }

    private void OnConfigurationChanged(object? sender, ConfigurationSnapshot newSnapshot)
    {
        // Section 6.2 Rule 3 & Section 7.2 (NEW-M-04, NEW-M-07):
        // Immediately exit ACTIVE, invalidate active association, cancel any in-flight scan, and trigger a fresh scan.
        lock (_stateLock)
        {
            if (_isDisposed)
            {
                return;
            }

            Interlocked.Increment(ref _discoveryGeneration);
            ClearActiveAssociationLocked();
            if (!_isPaused && _currentStatus.State == ApplicationState.Active)
            {
                TransitionStateLocked(
                    ApplicationState.Resolving,
                    Interlocked.Read(ref _detectionGeneration),
                    newSnapshot.ConfigGeneration,
                    "ACTIVE_INVALIDATED_BY_CONFIG_CHANGE",
                    "Registration configuration changed while ACTIVE. Re-evaluating connected printer...",
                    preserveDeviceContext: true);
            }
        }

        _ = TriggerUsbDeviceChangeAsync("CONFIGURATION_MUTATION", skipDebounce: true);
    }

    private void OnUsbDeviceChangeNotification(object? sender, string reason)
    {
        _ = TriggerUsbDeviceChangeAsync(reason, skipDebounce: false);
    }

    private void OnWindowsSettingChangeNotification(object? sender, string settingName)
    {
        // Dispatch off the WndProc UI thread (DEV02-F-02)
        _ = Task.Run(() => CheckActiveStateDriftAndHealth());
    }

    private bool IsStaleGeneration(long expectedDetectionGen, CancellationToken token)
    {
        return token.IsCancellationRequested ||
               expectedDetectionGen != Interlocked.Read(ref _detectionGeneration);
    }

    private bool IsStaleGeneration(long expectedDetectionGen, long expectedConfigGen, CancellationToken token)
    {
        return token.IsCancellationRequested ||
               expectedDetectionGen != Interlocked.Read(ref _detectionGeneration) ||
               expectedConfigGen != _registrationService.CurrentConfigGeneration;
    }

    private void ClearActiveAssociationLocked()
    {
        _activeVerifiedSerial = null;
        _activeVerifiedRootInstanceId = null;
        _activeVerifiedQueueName = null;
        _activeVerifiedRoomName = null;
    }

    private void UpdateStatusSnapshotFromEvaluationLocked(
        ApplicationState targetState,
        ResolutionEvaluation eval,
        long detectionGen,
        long configGen,
        string? currentDefaultPrinter,
        LegacyDefaultPrinterPolicyState policyState,
        string policyText)
    {
        string stateFrom = _currentStatus.State.ToString();
        string? roomName = eval.MatchedRegistration?.RoomName;
        string? queueName = eval.ResolvedQueueName;

        _currentStatus = new CoordinatorStatusSnapshot(
            State: targetState,
            UiStatusLabel: GetUiStatusLabel(targetState, roomName, queueName),
            TrayTooltipText: GetTrayTooltipText(targetState, roomName, queueName),
            DetectionGeneration: detectionGen,
            ConfigGeneration: configGen,
            PresentPhysicalRootCount: eval.PresentPhysicalRootCount,
            ConnectedUsbSerial: eval.ValidatedUsbSerial,
            ConnectedRootInstanceId: eval.RootInstanceId,
            ConnectedContainerId: eval.ContainerId,
            RegisteredRoomName: roomName,
            RegistrationVerificationStatus: eval.MatchedRegistration?.VerificationStatus,
            OwnedQueueName: eval.MatchedRegistration?.OwnedQueueName,
            ResolvedUsbPort: eval.ResolvedPortName,
            ResolvedQueueName: queueName,
            IsQueueWorkOffline: eval.WorkOffline,
            CurrentWindowsDefaultPrinter: currentDefaultPrinter,
            PolicyState: policyState,
            PolicyStatusText: policyText,
            DiagnosticCode: eval.DiagnosticCode,
            DetailMessage: eval.UserFacingMessage,
            PendingDriftNewQueueName: eval.Status == ResolutionStatus.RegisteredQueueNameDrift ? eval.ResolvedQueueName : null,
            TimestampUtc: DateTimeOffset.UtcNow);

        _logger.Log(new DiagnosticLogEntry
        {
            DetectionGen = detectionGen,
            ConfigGen = configGen,
            EventType = "STATE_TRANSITION",
            StateFrom = stateFrom,
            StateTo = targetState.ToString(),
            PresentPhysicalRootCount = eval.PresentPhysicalRootCount,
            UsbSerial = eval.ValidatedUsbSerial,
            RootInstanceId = eval.RootInstanceId,
            Mi01InstanceId = eval.Mi01InstanceId,
            UsbPrintInstanceId = eval.UsbPrintInstanceId,
            PrintQueueInstanceId = eval.PrintQueueInstanceId,
            ContainerId = eval.ContainerId?.ToString(),
            ResolvedPort = eval.ResolvedPortName,
            ResolvedQueueName = eval.ResolvedQueueName,
            OwnedQueueName = eval.MatchedRegistration?.OwnedQueueName,
            RoomName = roomName,
            VerificationStatus = eval.MatchedRegistration?.VerificationStatus.ToString(),
            WorkOffline = eval.WorkOffline,
            DefaultPrinterBefore = currentDefaultPrinter,
            CfgMgrConfigRetHex = $"0x{eval.LastConfigRet:X8}",
            CfgMgrConfigRetDec = eval.LastConfigRet,
            Win32ErrorCode = eval.LastWin32ErrorCode,
            DiagnosticCode = eval.DiagnosticCode,
            Message = eval.UserFacingMessage
        });

        StatusChanged?.Invoke(this, _currentStatus);
    }

    private void TransitionStateLocked(
        ApplicationState targetState,
        long detectionGen,
        long configGen,
        string diagnosticCode,
        string detailMessage,
        bool preserveDeviceContext)
    {
        string stateFrom = _currentStatus.State.ToString();
        string? roomName = preserveDeviceContext ? _currentStatus.RegisteredRoomName : null;
        string? queueName = preserveDeviceContext ? _currentStatus.ResolvedQueueName : null;

        _currentStatus = _currentStatus with
        {
            State = targetState,
            UiStatusLabel = GetUiStatusLabel(targetState, roomName, queueName),
            TrayTooltipText = GetTrayTooltipText(targetState, roomName, queueName),
            DetectionGeneration = detectionGen,
            ConfigGeneration = configGen,
            PresentPhysicalRootCount = preserveDeviceContext ? _currentStatus.PresentPhysicalRootCount : 0,
            ConnectedUsbSerial = preserveDeviceContext ? _currentStatus.ConnectedUsbSerial : null,
            ConnectedRootInstanceId = preserveDeviceContext ? _currentStatus.ConnectedRootInstanceId : null,
            ConnectedContainerId = preserveDeviceContext ? _currentStatus.ConnectedContainerId : null,
            RegisteredRoomName = roomName,
            RegistrationVerificationStatus = preserveDeviceContext ? _currentStatus.RegistrationVerificationStatus : null,
            OwnedQueueName = preserveDeviceContext ? _currentStatus.OwnedQueueName : null,
            ResolvedUsbPort = preserveDeviceContext ? _currentStatus.ResolvedUsbPort : null,
            ResolvedQueueName = queueName,
            IsQueueWorkOffline = preserveDeviceContext ? _currentStatus.IsQueueWorkOffline : null,
            DiagnosticCode = diagnosticCode,
            DetailMessage = detailMessage,
            PendingDriftNewQueueName = preserveDeviceContext ? _currentStatus.PendingDriftNewQueueName : null,
            TimestampUtc = DateTimeOffset.UtcNow
        };

        _logger.Log(new DiagnosticLogEntry
        {
            DetectionGen = detectionGen,
            ConfigGen = configGen,
            EventType = "STATE_TRANSITION",
            StateFrom = stateFrom,
            StateTo = targetState.ToString(),
            PresentPhysicalRootCount = _currentStatus.PresentPhysicalRootCount,
            UsbSerial = _currentStatus.ConnectedUsbSerial,
            RootInstanceId = _currentStatus.ConnectedRootInstanceId,
            ResolvedPort = _currentStatus.ResolvedUsbPort,
            ResolvedQueueName = _currentStatus.ResolvedQueueName,
            OwnedQueueName = _currentStatus.OwnedQueueName,
            RoomName = _currentStatus.RegisteredRoomName,
            DiagnosticCode = diagnosticCode,
            Message = detailMessage
        });

        StatusChanged?.Invoke(this, _currentStatus);
    }

    public static string GetUiStatusLabel(ApplicationState state, string? roomName, string? queueName)
    {
        return state switch
        {
            ApplicationState.Idle => "Idle — No Printer Connected",
            ApplicationState.DeviceDetected => "Resolving Printer — Do Not Print Yet (Waiting for USB...)",
            ApplicationState.Resolving => "Resolving Printer — Do Not Print Yet (Verifying Identity & Queue...)",
            ApplicationState.Ready => "Resolving Printer — Do Not Print Yet (Verified — Preparing Switch)",
            ApplicationState.Switching => "Switching Printer — Please Wait (Updating Default Printer...)",
            ApplicationState.Active => $"Active — Ready to Print (Room: {roomName ?? "Unknown"} / {queueName ?? "Unknown"})",
            ApplicationState.UnknownDevice => "Action Needed — Unregistered Printer (or Unverified Pre-Registration)",
            ApplicationState.IdentityUnresolved => "Blocked — Printer Identity or Queue Mapping Unresolved",
            ApplicationState.MultipleDevicesBlocked => "Blocked — Multiple Canon G2010 Printers Connected",
            ApplicationState.SwitchFailed => "Error — Failed to Switch Default Printer",
            ApplicationState.Paused => "Paused — Automatic Switching Disabled",
            _ => state.ToString()
        };
    }

    public static string GetTrayTooltipText(ApplicationState state, string? roomName, string? queueName)
    {
        string raw = state switch
        {
            ApplicationState.Idle => "School Printer: Idle (No Printer)",
            ApplicationState.DeviceDetected or ApplicationState.Resolving or ApplicationState.Ready => "School Printer: Resolving — Wait Before Printing",
            ApplicationState.Switching => "School Printer: Switching — Please Wait",
            ApplicationState.Active => $"School Printer: Active — {roomName} ({queueName})",
            ApplicationState.UnknownDevice => "School Printer: Action Needed (Register/Confirm)",
            ApplicationState.IdentityUnresolved => "School Printer: Blocked (Identity/Queue Conflict)",
            ApplicationState.MultipleDevicesBlocked => "School Printer: Blocked (>1 Canon G2010 Connected)",
            ApplicationState.SwitchFailed => "School Printer: Error (Switch Failed)",
            ApplicationState.Paused => "School Printer: Paused",
            _ => "School Printer Auto Switch"
        };

        // WinForms NotifyIcon.Text limit is 63 chars on standard shell API
        return raw.Length <= 63 ? raw : raw[..60] + "...";
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            _driftPollTimer?.Dispose();
            _activeScanCts?.Cancel();
            _activeScanCts?.Dispose();
            _scanExecutionGate.Dispose();
        }

        _registrationService.ConfigurationChanged -= OnConfigurationChanged;
        if (_notificationSink is not null)
        {
            _notificationSink.UsbDeviceChangeNotificationReceived -= OnUsbDeviceChangeNotification;
            _notificationSink.WindowsSettingChangeNotificationReceived -= OnWindowsSettingChangeNotification;
        }
    }
}
