using System.Text.RegularExpressions;

namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Implements Stage B and the 9-Step Live Hierarchy & Queue Resolution Pipeline (Section 4.3, Section 5).
/// </summary>
public sealed class PhysicalDeviceIdentityResolver
{
    private static readonly Regex Mi01Pattern = new(
        @"^USB\\VID_04A9&PID_183A&MI_01\\[^\\]+$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex UsbPrintPattern = new(
        @"^USBPRINT\\CANONG2010_SERIES\\[^\\]+$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex UsbPortSuffixPattern = new(
        @"&(USB\d{3,})$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SwdPrintEnumPattern = new(
        @"^SWD\\PRINTENUM\\[^\\]+$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly IPnpDeviceEnumerator _pnpEnumerator;
    private readonly IPrintSpoolerGateway _spoolerGateway;
    private readonly PhysicalRootCounter _rootCounter;

    public PhysicalDeviceIdentityResolver(
        IPnpDeviceEnumerator pnpEnumerator,
        IPrintSpoolerGateway spoolerGateway,
        PhysicalRootCounter rootCounter)
    {
        _pnpEnumerator = pnpEnumerator ?? throw new ArgumentNullException(nameof(pnpEnumerator));
        _spoolerGateway = spoolerGateway ?? throw new ArgumentNullException(nameof(spoolerGateway));
        _rootCounter = rootCounter ?? throw new ArgumentNullException(nameof(rootCounter));
    }

    /// <summary>
    /// Executes Stage A root counting, Stage B serial validation, and the 9-step live PnP + Spooler + Ownership verification.
    /// </summary>
    public ResolutionEvaluation EvaluateSinglePass(ConfigurationSnapshot configSnapshot, bool isFinalAttempt)
    {
        // Stage A: Count all present physical Canon G2010 root nodes before serial validation
        var rootCountResult = _rootCounter.CountPresentPhysicalRoots();
        if (!rootCountResult.IsEnumerationReliable)
        {
            return new ResolutionEvaluation(
                Status: isFinalAttempt ? ResolutionStatus.IdentityUnresolved : ResolutionStatus.TransientIncompleteRetryable,
                PresentPhysicalRootCount: rootCountResult.PresentPhysicalRootCount,
                RawSerialSegment: null,
                ValidatedUsbSerial: null,
                RootInstanceId: null,
                Mi01InstanceId: null,
                UsbPrintInstanceId: null,
                PrintQueueInstanceId: null,
                ContainerId: null,
                ResolvedPortName: null,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: rootCountResult.ConfigRet,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "PNP_ENUMERATION_UNCERTAIN",
                UserFacingMessage: rootCountResult.FailureReason ?? "Unable to reliably enumerate USB devices.");
        }

        if (rootCountResult.PresentPhysicalRootCount == 0)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.NoDeviceConnected,
                PresentPhysicalRootCount: 0,
                RawSerialSegment: null,
                ValidatedUsbSerial: null,
                RootInstanceId: null,
                Mi01InstanceId: null,
                UsbPrintInstanceId: null,
                PrintQueueInstanceId: null,
                ContainerId: null,
                ResolvedPortName: null,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "NO_CANON_G2010_CONNECTED",
                UserFacingMessage: "No Canon PIXMA G2010 printer is currently connected.");
        }

        if (rootCountResult.PresentPhysicalRootCount > 1)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.MultipleDevicesBlocked,
                PresentPhysicalRootCount: rootCountResult.PresentPhysicalRootCount,
                RawSerialSegment: null,
                ValidatedUsbSerial: null,
                RootInstanceId: string.Join("; ", rootCountResult.PresentRootInstanceIds),
                Mi01InstanceId: null,
                UsbPrintInstanceId: null,
                PrintQueueInstanceId: null,
                ContainerId: null,
                ResolvedPortName: null,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "MULTIPLE_CANON_G2010_DETECTED",
                UserFacingMessage: $"Detected {rootCountResult.PresentPhysicalRootCount} Canon PIXMA G2010 printers connected simultaneously. Automatic switching is blocked. Please leave only 1 Canon G2010 connected.");
        }

        // Exactly 1 present physical root device exists -> Proceed to Stage B
        string singleRootInstanceId = rootCountResult.PresentRootInstanceIds[0];
        if (!PhysicalRootCounter.TryValidateHardwareSerial(
                singleRootInstanceId,
                out string rawSegment,
                out string validatedSerial,
                out string serialFailureReason))
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: null,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: null,
                UsbPrintInstanceId: null,
                PrintQueueInstanceId: null,
                ContainerId: null,
                ResolvedPortName: null,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "INVALID_OR_SYNTHESIZED_USB_SERIAL",
                UserFacingMessage: serialFailureReason);
        }

        // Step 1: Locate Present Root Devnode & check DN_STARTED / DN_HAS_PROBLEM
        var rootNodeResult = _pnpEnumerator.InspectDeviceNode(singleRootInstanceId, allowPhantom: false);
        if (!rootNodeResult.IsSuccess || rootNodeResult.Value is null)
        {
            return CreatePnpIncompleteOrUnresolved(
                isFinalAttempt,
                validatedSerial,
                singleRootInstanceId,
                null,
                null,
                null,
                null,
                rootNodeResult.ConfigRet,
                "ROOT_DEVNODE_LOOKUP_FAILED",
                $"Root device node '{singleRootInstanceId}' vanished or failed inspection: {rootNodeResult.FormattedConfigRet}");
        }

        var rootNode = rootNodeResult.Value;
        if (!rootNode.IsPresent || !rootNode.IsStarted || rootNode.HasProblem)
        {
            return CreatePnpIncompleteOrUnresolved(
                isFinalAttempt,
                validatedSerial,
                singleRootInstanceId,
                null,
                null,
                null,
                rootNode.ContainerId,
                CfgMgr32Constants.CR_SUCCESS,
                rootNode.HasProblem ? "ROOT_DEVNODE_HAS_PROBLEM" : "ROOT_DEVNODE_NOT_STARTED",
                $"Root USB composite device '{singleRootInstanceId}' is not ready (Started={rootNode.IsStarted}, HasProblem={rootNode.HasProblem}).");
        }

        // Step 2: Read Root ContainerId
        if (rootNode.ContainerId is null || rootNode.ContainerId == Guid.Empty)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: null,
                UsbPrintInstanceId: null,
                PrintQueueInstanceId: null,
                ContainerId: null,
                ResolvedPortName: null,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "MISSING_ROOT_CONTAINER_ID",
                UserFacingMessage: $"Root device '{singleRootInstanceId}' does not have a valid DEVPKEY_Device_ContainerId.");
        }

        Guid rootContainerId = rootNode.ContainerId.Value;

        // Step 3: Traverse direct children of rootNode to find unique MI_01 Printing Support child
        var matchingMi01Nodes = new List<PnpDeviceNode>();
        foreach (var childId in rootNode.ChildInstanceIds)
        {
            if (!Mi01Pattern.IsMatch(childId))
            {
                continue;
            }

            var childRes = _pnpEnumerator.InspectDeviceNode(childId, allowPhantom: false);
            if (!childRes.IsSuccess || childRes.Value is null)
            {
                return CreatePnpIncompleteOrUnresolved(
                    isFinalAttempt,
                    validatedSerial,
                    singleRootInstanceId,
                    childId,
                    null,
                    null,
                    rootContainerId,
                    childRes.ConfigRet,
                    "MI01_CHILD_LOOKUP_FAILED",
                    $"Failed to inspect MI_01 child '{childId}': {childRes.FormattedConfigRet}");
            }

            var childNode = childRes.Value;
            if (!string.Equals(childNode.ParentInstanceId, rootNode.InstanceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (childNode.ContainerId != rootContainerId)
            {
                return new ResolutionEvaluation(
                    Status: ResolutionStatus.IdentityUnresolved,
                    PresentPhysicalRootCount: 1,
                    RawSerialSegment: rawSegment,
                    ValidatedUsbSerial: validatedSerial,
                    RootInstanceId: singleRootInstanceId,
                    Mi01InstanceId: childNode.InstanceId,
                    UsbPrintInstanceId: null,
                    PrintQueueInstanceId: null,
                    ContainerId: rootContainerId,
                    ResolvedPortName: null,
                    ResolvedQueueName: null,
                    WorkOffline: null,
                    MatchedRegistration: null,
                    CollidingRegistration: null,
                    LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                    LastWin32ErrorCode: 0,
                    DiagnosticCode: "MI01_CONTAINER_ID_MISMATCH",
                    UserFacingMessage: $"MI_01 node '{childNode.InstanceId}' ContainerId '{childNode.ContainerId}' does not match root ContainerId '{rootContainerId}'.");
            }

            if (childNode.IsPresent && childNode.IsStarted && !childNode.HasProblem)
            {
                matchingMi01Nodes.Add(childNode);
            }
        }

        if (matchingMi01Nodes.Count != 1)
        {
            return CreatePnpIncompleteOrUnresolved(
                isFinalAttempt,
                validatedSerial,
                singleRootInstanceId,
                null,
                null,
                null,
                rootContainerId,
                CfgMgr32Constants.CR_SUCCESS,
                matchingMi01Nodes.Count == 0 ? "MI01_CHILD_NOT_READY" : "AMBIGUOUS_MI01_CHILDREN",
                $"Expected 1 active MI_01 Printing Support child for '{singleRootInstanceId}', found {matchingMi01Nodes.Count}.");
        }

        var mi01Node = matchingMi01Nodes[0];

        // Step 4: Traverse direct children of MI_01 to locate unique active USBPRINT\CANONG2010_SERIES child
        var matchingUsbPrintNodes = new List<PnpDeviceNode>();
        foreach (var childId in mi01Node.ChildInstanceIds)
        {
            if (!UsbPrintPattern.IsMatch(childId))
            {
                continue;
            }

            var childRes = _pnpEnumerator.InspectDeviceNode(childId, allowPhantom: false);
            if (!childRes.IsSuccess || childRes.Value is null)
            {
                return CreatePnpIncompleteOrUnresolved(
                    isFinalAttempt,
                    validatedSerial,
                    singleRootInstanceId,
                    mi01Node.InstanceId,
                    childId,
                    null,
                    rootContainerId,
                    childRes.ConfigRet,
                    "USBPRINT_CHILD_LOOKUP_FAILED",
                    $"Failed to inspect USBPRINT child '{childId}': {childRes.FormattedConfigRet}");
            }

            var childNode = childRes.Value;
            if (!string.Equals(childNode.ParentInstanceId, mi01Node.InstanceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (childNode.ContainerId != rootContainerId)
            {
                return new ResolutionEvaluation(
                    Status: ResolutionStatus.IdentityUnresolved,
                    PresentPhysicalRootCount: 1,
                    RawSerialSegment: rawSegment,
                    ValidatedUsbSerial: validatedSerial,
                    RootInstanceId: singleRootInstanceId,
                    Mi01InstanceId: mi01Node.InstanceId,
                    UsbPrintInstanceId: childNode.InstanceId,
                    PrintQueueInstanceId: null,
                    ContainerId: rootContainerId,
                    ResolvedPortName: null,
                    ResolvedQueueName: null,
                    WorkOffline: null,
                    MatchedRegistration: null,
                    CollidingRegistration: null,
                    LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                    LastWin32ErrorCode: 0,
                    DiagnosticCode: "USBPRINT_CONTAINER_ID_MISMATCH",
                    UserFacingMessage: $"USBPRINT node '{childNode.InstanceId}' ContainerId does not match root ContainerId.");
            }

            if (childNode.IsPresent && childNode.IsStarted && !childNode.HasProblem)
            {
                matchingUsbPrintNodes.Add(childNode);
            }
        }

        if (matchingUsbPrintNodes.Count != 1)
        {
            return CreatePnpIncompleteOrUnresolved(
                isFinalAttempt,
                validatedSerial,
                singleRootInstanceId,
                mi01Node.InstanceId,
                null,
                null,
                rootContainerId,
                CfgMgr32Constants.CR_SUCCESS,
                matchingUsbPrintNodes.Count == 0 ? "USBPRINT_CHILD_NOT_READY" : "AMBIGUOUS_USBPRINT_CHILDREN",
                $"Expected 1 active USBPRINT child under '{mi01Node.InstanceId}', found {matchingUsbPrintNodes.Count}.");
        }

        var usbPrintNode = matchingUsbPrintNodes[0];

        // Step 5: Resolve & Cross-Check Active USB00x Virtual Port
        var portMatch = UsbPortSuffixPattern.Match(usbPrintNode.InstanceId);
        if (!portMatch.Success)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: null,
                ContainerId: rootContainerId,
                ResolvedPortName: null,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "USBPRINT_PORT_TOKEN_MISSING",
                UserFacingMessage: $"Could not extract USB00x port token from '{usbPrintNode.InstanceId}'.");
        }

        string pnpUsbPort = portMatch.Groups[1].Value.ToUpperInvariant();
        var regPortResult = _pnpEnumerator.GetCorroboratedRegistryUsbPort(mi01Node.InstanceId);
        if (!regPortResult.IsSuccess || string.IsNullOrWhiteSpace(regPortResult.Value))
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: null,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: regPortResult.ConfigRet,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "PORT_REGISTRY_CORROBORATION_FAILED",
                UserFacingMessage: regPortResult.DiagnosticMessage ?? $"Could not corroborate USB port '{pnpUsbPort}' in DeviceClasses Registry.");
        }

        string registryUsbPort = regPortResult.Value.Trim().ToUpperInvariant();
        if (!string.Equals(pnpUsbPort, registryUsbPort, StringComparison.OrdinalIgnoreCase))
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: null,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "PORT_MAPPING_MISMATCH",
                UserFacingMessage: $"PnP USBPRINT port '{pnpUsbPort}' disagrees with DeviceClasses Registry port '{registryUsbPort}'.");
        }

        // Step 6: Traverse to SWD\PRINTENUM PrintQueue Child
        var matchingPrintQueueNodes = new List<PnpDeviceNode>();
        foreach (var childId in usbPrintNode.ChildInstanceIds)
        {
            if (!SwdPrintEnumPattern.IsMatch(childId))
            {
                continue;
            }

            var childRes = _pnpEnumerator.InspectDeviceNode(childId, allowPhantom: false);
            if (!childRes.IsSuccess || childRes.Value is null)
            {
                return CreatePnpIncompleteOrUnresolved(
                    isFinalAttempt,
                    validatedSerial,
                    singleRootInstanceId,
                    mi01Node.InstanceId,
                    usbPrintNode.InstanceId,
                    childId,
                    rootContainerId,
                    childRes.ConfigRet,
                    "PRINTENUM_CHILD_LOOKUP_FAILED",
                    $"Failed to inspect SWD\\PRINTENUM child '{childId}': {childRes.FormattedConfigRet}");
            }

            var childNode = childRes.Value;
            if (!string.Equals(childNode.ParentInstanceId, usbPrintNode.InstanceId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (childNode.ContainerId != rootContainerId)
            {
                return new ResolutionEvaluation(
                    Status: ResolutionStatus.IdentityUnresolved,
                    PresentPhysicalRootCount: 1,
                    RawSerialSegment: rawSegment,
                    ValidatedUsbSerial: validatedSerial,
                    RootInstanceId: singleRootInstanceId,
                    Mi01InstanceId: mi01Node.InstanceId,
                    UsbPrintInstanceId: usbPrintNode.InstanceId,
                    PrintQueueInstanceId: childNode.InstanceId,
                    ContainerId: rootContainerId,
                    ResolvedPortName: pnpUsbPort,
                    ResolvedQueueName: null,
                    WorkOffline: null,
                    MatchedRegistration: null,
                    CollidingRegistration: null,
                    LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                    LastWin32ErrorCode: 0,
                    DiagnosticCode: "PRINTENUM_CONTAINER_ID_MISMATCH",
                    UserFacingMessage: $"SWD\\PRINTENUM node '{childNode.InstanceId}' ContainerId does not match root ContainerId.");
            }

            if (childNode.IsPresent && childNode.IsStarted && !childNode.HasProblem)
            {
                matchingPrintQueueNodes.Add(childNode);
            }
        }

        if (matchingPrintQueueNodes.Count != 1)
        {
            return CreatePnpIncompleteOrUnresolved(
                isFinalAttempt,
                validatedSerial,
                singleRootInstanceId,
                mi01Node.InstanceId,
                usbPrintNode.InstanceId,
                null,
                rootContainerId,
                CfgMgr32Constants.CR_SUCCESS,
                matchingPrintQueueNodes.Count == 0 ? "PRINTENUM_CHILD_NOT_READY" : "AMBIGUOUS_PRINTENUM_CHILDREN",
                $"Expected 1 active SWD\\PRINTENUM child under '{usbPrintNode.InstanceId}', found {matchingPrintQueueNodes.Count}.");
        }

        var printQueueNode = matchingPrintQueueNodes[0];
        string? pnpQueueFriendlyName = printQueueNode.FriendlyName?.Trim();
        if (string.IsNullOrWhiteSpace(pnpQueueFriendlyName))
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "MISSING_PRINTENUM_FRIENDLY_NAME",
                UserFacingMessage: $"SWD\\PRINTENUM node '{printQueueNode.InstanceId}' has no FriendlyName.");
        }

        // Step 7: Match & Validate Windows Print Spooler Queue (M-05)
        var spoolerQueuesResult = _spoolerGateway.EnumerateLocalQueues();
        if (!spoolerQueuesResult.IsSuccess || spoolerQueuesResult.Value is null)
        {
            bool retryableSpooler = !isFinalAttempt &&
                                    spoolerQueuesResult.ErrorCategory == SpoolerErrorCategory.TransientSpoolerUnavailable;
            return new ResolutionEvaluation(
                Status: retryableSpooler ? ResolutionStatus.TransientIncompleteRetryable : ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: spoolerQueuesResult.Win32ErrorCode,
                DiagnosticCode: "SPOOLER_ENUMERATION_FAILED",
                UserFacingMessage: spoolerQueuesResult.ErrorMessage ?? $"Print Spooler queue enumeration failed (Win32={spoolerQueuesResult.Win32ErrorCode}).");
        }

        // Reject any pooled / multi-port queue that references our target port
        bool hasPooledPortReference = spoolerQueuesResult.Value.Any(q =>
            q.IsPooledOrMultiPort &&
            q.PortName.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(token => string.Equals(token, pnpUsbPort, StringComparison.OrdinalIgnoreCase)));

        if (hasPooledPortReference)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "POOLED_OR_MULTIPORT_QUEUE_REJECTED",
                UserFacingMessage: $"A Windows Print Spooler queue on port '{pnpUsbPort}' uses printer pooling / multiple ports, which is prohibited.");
        }

        var matchingQueues = spoolerQueuesResult.Value
            .Where(q => !q.IsPooledOrMultiPort &&
                        string.Equals(q.PortName.Trim(), pnpUsbPort, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matchingQueues.Count != 1)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: null,
                WorkOffline: null,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "AMBIGUOUS_OR_MISSING_SPOOLER_QUEUE",
                UserFacingMessage: $"Expected exactly 1 non-pooled Windows printer queue on port '{pnpUsbPort}', found {matchingQueues.Count}.");
        }

        var matchedQueue = matchingQueues[0];
        string resolvedQueueName = matchedQueue.QueueName.Trim();

        if (!string.Equals(resolvedQueueName, pnpQueueFriendlyName, StringComparison.OrdinalIgnoreCase))
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: resolvedQueueName,
                WorkOffline: matchedQueue.IsWorkOffline,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "PNP_SPOOLER_QUEUE_NAME_MISMATCH",
                UserFacingMessage: $"PnP PrintQueue FriendlyName '{pnpQueueFriendlyName}' does not match Spooler queue '{resolvedQueueName}' on port '{pnpUsbPort}'.");
        }

        if (matchedQueue.IsPendingDeletion)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: resolvedQueueName,
                WorkOffline: matchedQueue.IsWorkOffline,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "QUEUE_PENDING_DELETION",
                UserFacingMessage: $"Printer queue '{resolvedQueueName}' is pending deletion in Windows Print Spooler.");
        }

        // Step 8: Enforce Cross-Registration Queue Ownership & Drift Rules (NEW-H-03, NEW-M-08)
        if (configSnapshot.IsCorruptQuarantined)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.IdentityUnresolved,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: resolvedQueueName,
                WorkOffline: matchedQueue.IsWorkOffline,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "CONFIGURATION_QUARANTINED",
                UserFacingMessage: configSnapshot.QuarantineErrorMessage ?? "Configuration file is quarantined due to corruption.");
        }

        if (configSnapshot.ByOwnedQueueName.TryGetValue(resolvedQueueName, out var queueOwner) &&
            !string.Equals(queueOwner.UsbSerial, validatedSerial, StringComparison.OrdinalIgnoreCase))
        {
            configSnapshot.BySerial.TryGetValue(validatedSerial, out var connectedReg);
            return new ResolutionEvaluation(
                Status: ResolutionStatus.QueueCollisionWithRegisteredRoom,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: resolvedQueueName,
                WorkOffline: matchedQueue.IsWorkOffline,
                MatchedRegistration: connectedReg,
                CollidingRegistration: queueOwner,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "QUEUE_COLLISION_WITH_REGISTERED_ROOM",
                UserFacingMessage: $"Queue ownership collision: Connected printer Serial '{validatedSerial}' resolved to Windows queue '{resolvedQueueName}', which is already owned by Room '{queueOwner.RoomName}' (Serial '{queueOwner.UsbSerial}'). Automatic switching is blocked.");
        }

        if (!configSnapshot.BySerial.TryGetValue(validatedSerial, out var registration))
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.UnregisteredDevice,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: resolvedQueueName,
                WorkOffline: matchedQueue.IsWorkOffline,
                MatchedRegistration: null,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "UNREGISTERED_USB_SERIAL",
                UserFacingMessage: $"Connected Canon PIXMA G2010 (Serial: {validatedSerial}, Queue: {resolvedQueueName}, Port: {pnpUsbPort}) is not registered to a room yet.");
        }

        // Check for queue rename / recreation drift against registration.OwnedQueueName (NEW-M-08)
        if (!string.Equals(registration.OwnedQueueName, resolvedQueueName, StringComparison.OrdinalIgnoreCase))
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.RegisteredQueueNameDrift,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: resolvedQueueName,
                WorkOffline: matchedQueue.IsWorkOffline,
                MatchedRegistration: registration,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "REGISTERED_QUEUE_NAME_DRIFT",
                UserFacingMessage: $"Printer for '{registration.RoomName}' (Serial {validatedSerial}) is now using Windows queue '{resolvedQueueName}' instead of registered queue '{registration.OwnedQueueName}'. Please confirm queue rebinding.");
        }

        // Check VerificationStatus (VERIFIED vs. UNVERIFIED_OFFLINE) (M-01, Section 6.1)
        if (registration.VerificationStatus != VerificationStatus.Verified)
        {
            return new ResolutionEvaluation(
                Status: ResolutionStatus.UnverifiedOfflineRegistration,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: resolvedQueueName,
                WorkOffline: matchedQueue.IsWorkOffline,
                MatchedRegistration: registration,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "UNVERIFIED_OFFLINE_REGISTRATION",
                UserFacingMessage: $"Physical printer Serial '{validatedSerial}' (Queue: '{resolvedQueueName}') was pre-registered offline to room '{registration.RoomName}'. Please confirm this live room binding to enable automatic switching.");
        }

        // Step 9: Enforce Fail-Closed WorkOffline Verification (NEW-M-01)
        if (matchedQueue.IsWorkOffline)
        {
            return new ResolutionEvaluation(
                Status: isFinalAttempt
                    ? ResolutionStatus.QueueWorkOfflineFailedClosed
                    : ResolutionStatus.TransientWorkOfflineRetryable,
                PresentPhysicalRootCount: 1,
                RawSerialSegment: rawSegment,
                ValidatedUsbSerial: validatedSerial,
                RootInstanceId: singleRootInstanceId,
                Mi01InstanceId: mi01Node.InstanceId,
                UsbPrintInstanceId: usbPrintNode.InstanceId,
                PrintQueueInstanceId: printQueueNode.InstanceId,
                ContainerId: rootContainerId,
                ResolvedPortName: pnpUsbPort,
                ResolvedQueueName: resolvedQueueName,
                WorkOffline: true,
                MatchedRegistration: registration,
                CollidingRegistration: null,
                LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
                LastWin32ErrorCode: 0,
                DiagnosticCode: "QUEUE_WORK_OFFLINE",
                UserFacingMessage: $"Windows printer queue '{resolvedQueueName}' for room '{registration.RoomName}' is currently set to Work Offline. Automatic switching was blocked to prevent printing to an offline queue.");
        }

        return new ResolutionEvaluation(
            Status: ResolutionStatus.ReadyToSwitch,
            PresentPhysicalRootCount: 1,
            RawSerialSegment: rawSegment,
            ValidatedUsbSerial: validatedSerial,
            RootInstanceId: singleRootInstanceId,
            Mi01InstanceId: mi01Node.InstanceId,
            UsbPrintInstanceId: usbPrintNode.InstanceId,
            PrintQueueInstanceId: printQueueNode.InstanceId,
            ContainerId: rootContainerId,
            ResolvedPortName: pnpUsbPort,
            ResolvedQueueName: resolvedQueueName,
            WorkOffline: false,
            MatchedRegistration: registration,
            CollidingRegistration: null,
            LastConfigRet: CfgMgr32Constants.CR_SUCCESS,
            LastWin32ErrorCode: 0,
            DiagnosticCode: "RESOLUTION_VERIFIED",
            UserFacingMessage: $"Verified physical printer '{validatedSerial}' for room '{registration.RoomName}' on queue '{resolvedQueueName}' ({pnpUsbPort}).");
    }

    private static ResolutionEvaluation CreatePnpIncompleteOrUnresolved(
        bool isFinalAttempt,
        string validatedSerial,
        string rootInstanceId,
        string? mi01InstanceId,
        string? usbPrintInstanceId,
        string? printQueueInstanceId,
        Guid? containerId,
        uint configRet,
        string diagnosticCode,
        string message)
    {
        return new ResolutionEvaluation(
            Status: isFinalAttempt ? ResolutionStatus.IdentityUnresolved : ResolutionStatus.TransientIncompleteRetryable,
            PresentPhysicalRootCount: 1,
            RawSerialSegment: validatedSerial,
            ValidatedUsbSerial: validatedSerial,
            RootInstanceId: rootInstanceId,
            Mi01InstanceId: mi01InstanceId,
            UsbPrintInstanceId: usbPrintInstanceId,
            PrintQueueInstanceId: printQueueInstanceId,
            ContainerId: containerId,
            ResolvedPortName: null,
            ResolvedQueueName: null,
            WorkOffline: null,
            MatchedRegistration: null,
            CollidingRegistration: null,
            LastConfigRet: configRet,
            LastWin32ErrorCode: 0,
            DiagnosticCode: diagnosticCode,
            UserFacingMessage: message);
    }
}

