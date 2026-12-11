namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Outcome of an execution pass in DefaultPrinterSwitchingService.
/// </summary>
public sealed record SwitchExecutionResult(
    bool IsSuccess,
    bool WasCanceledByGenerationOrPresence,
    bool WasIdempotentNoOp,
    bool WasDryRun,
    string? DefaultPrinterBefore,
    string? DefaultPrinterAfter,
    int Win32ErrorCode,
    string DiagnosticCode,
    string Message);

/// <summary>
/// Enforces all 9 mandatory preconditions for switching the Windows Default Printer,
/// performs the final pre-switch presence and generation check, executes SetDefaultPrinterW (or Dry-Run),
/// independently verifies via GetDefaultPrinterW read-back, and broadcasts WM_SETTINGCHANGE non-blockingly (Section 9, WP-05).
/// </summary>
public sealed class DefaultPrinterSwitchingService
{
    private readonly IPnpDeviceEnumerator _pnpEnumerator;
    private readonly IPrintSpoolerGateway _spoolerGateway;
    private readonly IDiagnosticLogger _logger;

    public bool IsDryRunEnabled { get; set; }

    public DefaultPrinterSwitchingService(
        IPnpDeviceEnumerator pnpEnumerator,
        IPrintSpoolerGateway spoolerGateway,
        IDiagnosticLogger logger,
        bool isDryRunEnabled = false)
    {
        _pnpEnumerator = pnpEnumerator ?? throw new ArgumentNullException(nameof(pnpEnumerator));
        _spoolerGateway = spoolerGateway ?? throw new ArgumentNullException(nameof(spoolerGateway));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        IsDryRunEnabled = isDryRunEnabled;
    }

    public SwitchExecutionResult ExecuteVerifiedSwitch(
        ResolutionEvaluation evaluation,
        ConfigurationSnapshot snapshot,
        long expectedDetectionGen,
        long expectedConfigGen,
        Func<long> getCurrentDetectionGen,
        Func<long> getCurrentConfigGen,
        Func<bool> isPaused)
    {
        // Precondition 1: Stage A Root Count == 1
        if (evaluation.PresentPhysicalRootCount != 1)
        {
            return Fail("PRECONDITION_1_ROOT_COUNT_INVALID", $"Cannot switch: PresentPhysicalRootCount is {evaluation.PresentPhysicalRootCount}.");
        }

        // Precondition 2: Stage B Hardware Serial Valid
        if (string.IsNullOrWhiteSpace(evaluation.ValidatedUsbSerial) ||
            string.IsNullOrWhiteSpace(evaluation.RootInstanceId) ||
            !PhysicalRootCounter.TryValidateHardwareSerial(evaluation.RootInstanceId, out _, out _, out _))
        {
            return Fail("PRECONDITION_2_SERIAL_INVALID", "Cannot switch: USB Serial Number is invalid or synthesized.");
        }

        // Precondition 3: Registration Exists & Is VERIFIED
        if (evaluation.MatchedRegistration is null ||
            evaluation.MatchedRegistration.VerificationStatus != VerificationStatus.Verified ||
            !snapshot.BySerial.TryGetValue(evaluation.ValidatedUsbSerial, out var snapshotReg) ||
            snapshotReg.VerificationStatus != VerificationStatus.Verified)
        {
            return Fail("PRECONDITION_3_REGISTRATION_NOT_VERIFIED", "Cannot switch: Registration is missing or UNVERIFIED_OFFLINE.");
        }

        // Precondition 4: 4-Layer PnP Hierarchy & ContainerId Verified
        if (string.IsNullOrWhiteSpace(evaluation.Mi01InstanceId) ||
            string.IsNullOrWhiteSpace(evaluation.UsbPrintInstanceId) ||
            string.IsNullOrWhiteSpace(evaluation.PrintQueueInstanceId) ||
            evaluation.ContainerId is null ||
            evaluation.ContainerId == Guid.Empty)
        {
            return Fail("PRECONDITION_4_PNP_HIERARCHY_INCOMPLETE", "Cannot switch: 4-layer PnP hierarchy or ContainerId is incomplete.");
        }

        // Precondition 5: Dual-Corroborated Single-Port Match
        if (string.IsNullOrWhiteSpace(evaluation.ResolvedPortName) ||
            string.IsNullOrWhiteSpace(evaluation.ResolvedQueueName))
        {
            return Fail("PRECONDITION_5_PORT_OR_QUEUE_MISSING", "Cannot switch: Resolved USB00x port or Spooler queue name is missing.");
        }

        string targetQueueName = evaluation.ResolvedQueueName.Trim();

        // Precondition 6: Queue Ownership & Name Consistency (NEW-H-03, NEW-M-08)
        if (!string.Equals(snapshotReg.OwnedQueueName, targetQueueName, StringComparison.OrdinalIgnoreCase))
        {
            return Fail("PRECONDITION_6_OWNED_QUEUE_DRIFT", $"Cannot switch: Resolved queue '{targetQueueName}' does not match registered OwnedQueueName '{snapshotReg.OwnedQueueName}'.");
        }

        if (snapshot.ByOwnedQueueName.TryGetValue(targetQueueName, out var ownerReg) &&
            !string.Equals(ownerReg.UsbSerial, evaluation.ValidatedUsbSerial, StringComparison.OrdinalIgnoreCase))
        {
            return Fail("PRECONDITION_6_QUEUE_COLLISION", $"Cannot switch: Queue '{targetQueueName}' is owned by another registered serial '{ownerReg.UsbSerial}'.");
        }

        // Precondition 7: Queue Online (WorkOffline == False) (NEW-M-01)
        if (evaluation.WorkOffline != false || evaluation.Status != ResolutionStatus.ReadyToSwitch)
        {
            return Fail("PRECONDITION_7_QUEUE_WORK_OFFLINE", $"Cannot switch: Queue '{targetQueueName}' is WorkOffline or not in ReadyToSwitch status.");
        }

        // Precondition 9: Application Operational State
        if (isPaused() || snapshot.IsCorruptQuarantined)
        {
            return new SwitchExecutionResult(
                IsSuccess: false,
                WasCanceledByGenerationOrPresence: true,
                WasIdempotentNoOp: false,
                WasDryRun: false,
                DefaultPrinterBefore: null,
                DefaultPrinterAfter: null,
                Win32ErrorCode: 0,
                DiagnosticCode: "PRECONDITION_9_PAUSED_OR_QUARANTINED",
                Message: "Switch aborted because automatic switching is paused or configuration is quarantined.");
        }

        // Precondition 8: Generation & Final Pre-Switch Presence Freshness (NEW-M-02)
        if (expectedDetectionGen != getCurrentDetectionGen() ||
            expectedConfigGen != getCurrentConfigGen())
        {
            return new SwitchExecutionResult(
                IsSuccess: false,
                WasCanceledByGenerationOrPresence: true,
                WasIdempotentNoOp: false,
                WasDryRun: false,
                DefaultPrinterBefore: null,
                DefaultPrinterAfter: null,
                Win32ErrorCode: 0,
                DiagnosticCode: "CANCELED_BY_NEWER_GENERATION",
                Message: "Switch aborted before SetDefaultPrinterW because DetectionGeneration or ConfigGeneration changed.");
        }

        var finalPresence = _pnpEnumerator.IsDeviceNodePresentAndStarted(evaluation.RootInstanceId);
        if (!finalPresence.IsSuccess || finalPresence.Value != true)
        {
            return new SwitchExecutionResult(
                IsSuccess: false,
                WasCanceledByGenerationOrPresence: true,
                WasIdempotentNoOp: false,
                WasDryRun: false,
                DefaultPrinterBefore: null,
                DefaultPrinterAfter: null,
                Win32ErrorCode: 0,
                DiagnosticCode: "FINAL_PRESENCE_CHECK_FAILED",
                Message: $"Switch aborted before SetDefaultPrinterW because root device '{evaluation.RootInstanceId}' is no longer present and started ({finalPresence.FormattedConfigRet}).");
        }

        // Re-check generation immediately after final presence check
        if (expectedDetectionGen != getCurrentDetectionGen() ||
            expectedConfigGen != getCurrentConfigGen() ||
            isPaused())
        {
            return new SwitchExecutionResult(
                IsSuccess: false,
                WasCanceledByGenerationOrPresence: true,
                WasIdempotentNoOp: false,
                WasDryRun: false,
                DefaultPrinterBefore: null,
                DefaultPrinterAfter: null,
                Win32ErrorCode: 0,
                DiagnosticCode: "CANCELED_AFTER_PRESENCE_CHECK",
                Message: "Switch aborted because generation changed immediately after final presence check.");
        }

        // Step 1: Read-Before via dynamic two-call GetDefaultPrinterW (Section 9.2, 9.3)
        var beforeResult = _spoolerGateway.GetDefaultPrinter();
        if (!beforeResult.IsSuccess)
        {
            return new SwitchExecutionResult(
                IsSuccess: false,
                WasCanceledByGenerationOrPresence: false,
                WasIdempotentNoOp: false,
                WasDryRun: false,
                DefaultPrinterBefore: null,
                DefaultPrinterAfter: null,
                Win32ErrorCode: beforeResult.Win32ErrorCode,
                DiagnosticCode: "READ_DEFAULT_PRINTER_BEFORE_FAILED",
                Message: beforeResult.ErrorMessage ?? $"GetDefaultPrinterW failed before switch (Win32={beforeResult.Win32ErrorCode}).");
        }

        string? defaultBefore = beforeResult.Value;

        // Step 2: Idempotent No-Op Check
        if (!string.IsNullOrWhiteSpace(defaultBefore) &&
            string.Equals(defaultBefore.Trim(), targetQueueName, StringComparison.OrdinalIgnoreCase))
        {
            return new SwitchExecutionResult(
                IsSuccess: true,
                WasCanceledByGenerationOrPresence: false,
                WasIdempotentNoOp: true,
                WasDryRun: IsDryRunEnabled,
                DefaultPrinterBefore: defaultBefore,
                DefaultPrinterAfter: defaultBefore,
                Win32ErrorCode: 0,
                DiagnosticCode: "ALREADY_DEFAULT",
                Message: $"Windows Default Printer is already set to '{targetQueueName}'. Zero SetDefaultPrinterW calls made.");
        }

        // Step 3: Dry-Run Gate
        if (IsDryRunEnabled)
        {
            return new SwitchExecutionResult(
                IsSuccess: true,
                WasCanceledByGenerationOrPresence: false,
                WasIdempotentNoOp: false,
                WasDryRun: true,
                DefaultPrinterBefore: defaultBefore,
                DefaultPrinterAfter: targetQueueName,
                Win32ErrorCode: 0,
                DiagnosticCode: "DRY_RUN_SWITCH_SIMULATED",
                Message: $"[DRY RUN] Would call SetDefaultPrinterW('{targetQueueName}'). Zero actual Spooler changes made.");
        }

        // Step 4: Execute Switch via SetDefaultPrinterW
        var setResult = _spoolerGateway.SetDefaultPrinter(targetQueueName);
        if (!setResult.IsSuccess)
        {
            // Section 12.1: If RPC_S_CALL_FAILED (1726) occurred mid-call, check GetDefaultPrinterW before failing
            if (setResult.ErrorCategory == SpoolerErrorCategory.AmbiguousRpcFailure)
            {
                var checkAfterAmbiguous = _spoolerGateway.GetDefaultPrinter();
                if (checkAfterAmbiguous.IsSuccess &&
                    string.Equals(checkAfterAmbiguous.Value?.Trim(), targetQueueName, StringComparison.OrdinalIgnoreCase))
                {
                    _spoolerGateway.BroadcastDefaultPrinterChangeNonBlocking(out _);
                    return new SwitchExecutionResult(
                        IsSuccess: true,
                        WasCanceledByGenerationOrPresence: false,
                        WasIdempotentNoOp: false,
                        WasDryRun: false,
                        DefaultPrinterBefore: defaultBefore,
                        DefaultPrinterAfter: checkAfterAmbiguous.Value,
                        Win32ErrorCode: 0,
                        DiagnosticCode: "SWITCH_RECOVERED_AFTER_AMBIGUOUS_RPC",
                        Message: $"SetDefaultPrinterW reported RPC 1726, but GetDefaultPrinterW verified '{targetQueueName}' took effect.");
                }
            }

            string errorCodeName = setResult.ErrorCategory switch
            {
                SpoolerErrorCategory.PermanentQueueInvalidity => "TARGET_QUEUE_INVALID_OR_DELETED",
                SpoolerErrorCategory.PermanentPermissionFailure => "SPOOLER_ACCESS_DENIED",
                SpoolerErrorCategory.TransientSpoolerUnavailable => "SPOOLER_SERVICE_UNAVAILABLE",
                _ => "SET_DEFAULT_PRINTER_FAILED"
            };

            return new SwitchExecutionResult(
                IsSuccess: false,
                WasCanceledByGenerationOrPresence: false,
                WasIdempotentNoOp: false,
                WasDryRun: false,
                DefaultPrinterBefore: defaultBefore,
                DefaultPrinterAfter: null,
                Win32ErrorCode: setResult.Win32ErrorCode,
                DiagnosticCode: errorCodeName,
                Message: setResult.ErrorMessage ?? $"SetDefaultPrinterW('{targetQueueName}') failed with Win32 error {setResult.Win32ErrorCode}.");
        }

        // Step 5: Independent Read-Back Verification via GetDefaultPrinterW
        var afterResult = _spoolerGateway.GetDefaultPrinter();
        if (!afterResult.IsSuccess || string.IsNullOrWhiteSpace(afterResult.Value))
        {
            return new SwitchExecutionResult(
                IsSuccess: false,
                WasCanceledByGenerationOrPresence: false,
                WasIdempotentNoOp: false,
                WasDryRun: false,
                DefaultPrinterBefore: defaultBefore,
                DefaultPrinterAfter: afterResult.Value,
                Win32ErrorCode: afterResult.Win32ErrorCode,
                DiagnosticCode: afterResult.Win32ErrorCode == WinSpoolConstants.ERROR_FILE_NOT_FOUND
                    ? "READBACK_NO_DEFAULT"
                    : "READBACK_QUERY_FAILED",
                Message: $"Post-switch GetDefaultPrinterW verification failed (Win32={afterResult.Win32ErrorCode}).");
        }

        string defaultAfter = afterResult.Value.Trim();
        if (!string.Equals(defaultAfter, targetQueueName, StringComparison.OrdinalIgnoreCase))
        {
            return new SwitchExecutionResult(
                IsSuccess: false,
                WasCanceledByGenerationOrPresence: false,
                WasIdempotentNoOp: false,
                WasDryRun: false,
                DefaultPrinterBefore: defaultBefore,
                DefaultPrinterAfter: defaultAfter,
                Win32ErrorCode: 0,
                DiagnosticCode: "DEFAULT_PRINTER_READBACK_MISMATCH",
                Message: $"Post-switch GetDefaultPrinterW returned '{defaultAfter}' instead of expected '{targetQueueName}'.");
        }

        // Step 6: Non-Blocking WM_SETTINGCHANGE Broadcast (500 ms, M-03)
        bool broadcastOk = _spoolerGateway.BroadcastDefaultPrinterChangeNonBlocking(out int broadcastWin32Err);
        if (!broadcastOk)
        {
            _logger.Log(new DiagnosticLogEntry
            {
                DetectionGen = expectedDetectionGen,
                ConfigGen = expectedConfigGen,
                EventType = "WM_SETTINGCHANGE_BROADCAST_TIMEOUT_WARNING",
                StateFrom = ApplicationState.Switching.ToString(),
                StateTo = ApplicationState.Active.ToString(),
                PresentPhysicalRootCount = 1,
                UsbSerial = evaluation.ValidatedUsbSerial,
                ResolvedQueueName = targetQueueName,
                DefaultPrinterBefore = defaultBefore,
                DefaultPrinterAfter = defaultAfter,
                Win32ErrorCode = broadcastWin32Err,
                DiagnosticCode = "BROADCAST_TIMEOUT_NON_FATAL",
                Message = $"SendMessageTimeoutW timed out after 500 ms (Win32={broadcastWin32Err}), but GetDefaultPrinterW verified switch to '{targetQueueName}'."
            });
        }

        return new SwitchExecutionResult(
            IsSuccess: true,
            WasCanceledByGenerationOrPresence: false,
            WasIdempotentNoOp: false,
            WasDryRun: false,
            DefaultPrinterBefore: defaultBefore,
            DefaultPrinterAfter: defaultAfter,
            Win32ErrorCode: 0,
            DiagnosticCode: "SWITCH_VERIFIED",
            Message: $"Switched Windows Default Printer from '{defaultBefore ?? "(none)"}' to '{defaultAfter}' for room '{snapshotReg.RoomName}'.");
    }

    private static SwitchExecutionResult Fail(string diagnosticCode, string message)
    {
        return new SwitchExecutionResult(
            IsSuccess: false,
            WasCanceledByGenerationOrPresence: false,
            WasIdempotentNoOp: false,
            WasDryRun: false,
            DefaultPrinterBefore: null,
            DefaultPrinterAfter: null,
            Win32ErrorCode: 0,
            DiagnosticCode: diagnosticCode,
            Message: message);
    }
}

