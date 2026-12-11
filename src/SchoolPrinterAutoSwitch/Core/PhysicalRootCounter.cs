using System.Text.RegularExpressions;

namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Stage A Physical Root Device Counter and Stage B Hardware Serial Validator (Section 4.1, NEW-H-01, AUD05-M-01).
/// </summary>
public sealed class PhysicalRootCounter
{
    public const string CanonG2010VidPidPrefix = @"USB\VID_04A9&PID_183A\";

    /// <summary>
    /// Stage A Root Pattern: matches every physical Canon PIXMA G2010 root composite device
    /// (including hub-synthesized '&' third segments), while excluding all MI_00/MI_01 child interface nodes.
    /// </summary>
    private static readonly Regex StageARootPattern = new(
        @"^USB\\VID_04A9&PID_183A\\[^\\]+$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Stage B Hardware Serial Pattern: 4 to 32 alphanumeric characters, no '&'.
    /// </summary>
    private static readonly Regex StageBHardwareSerialPattern = new(
        @"^[A-Za-z0-9]{4,32}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly IPnpDeviceEnumerator _pnpEnumerator;

    public PhysicalRootCounter(IPnpDeviceEnumerator pnpEnumerator)
    {
        _pnpEnumerator = pnpEnumerator ?? throw new ArgumentNullException(nameof(pnpEnumerator));
    }

    public static bool IsCanonG2010RootInstanceId(string? instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return false;
        }

        return StageARootPattern.IsMatch(instanceId.Trim());
    }

    /// <summary>
    /// Stage A: Counts all present physical Canon PIXMA G2010 root composite devices BEFORE serial validation.
    /// Does NOT exclude a present root merely because DN_STARTED is not yet set.
    /// Treats uncertain/failed PnP list retrieval as a fail-closed condition.
    /// </summary>
    public PhysicalRootCountResult CountPresentPhysicalRoots()
    {
        var listResult = _pnpEnumerator.GetUsbDeviceInstanceIds(presentOnly: true);
        if (!listResult.IsSuccess || listResult.Value is null)
        {
            return new PhysicalRootCountResult(
                IsEnumerationReliable: false,
                ConfigRet: listResult.ConfigRet == CfgMgr32Constants.CR_SUCCESS
                    ? CfgMgr32Constants.CR_FAILURE
                    : listResult.ConfigRet,
                PresentPhysicalRootCount: 0,
                PresentRootInstanceIds: Array.Empty<string>(),
                FailureReason: listResult.DiagnosticMessage ?? $"Failed to enumerate live USB devices: {listResult.FormattedConfigRet}");
        }

        var candidateRootIds = listResult.Value
            .Where(IsCanonG2010RootInstanceId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var confirmedPresentRoots = new List<string>(candidateRootIds.Count);

        foreach (var candidateId in candidateRootIds)
        {
            var inspectResult = _pnpEnumerator.InspectDeviceNode(candidateId, allowPhantom: false);
            if (inspectResult.ConfigRet == CfgMgr32Constants.CR_NO_SUCH_DEVNODE)
            {
                // Device is phantom/disconnected; not present on the live USB bus.
                continue;
            }

            if (!inspectResult.IsSuccess || inspectResult.Value is null)
            {
                // Fail-closed on uncertain device node inspection during root counting.
                return new PhysicalRootCountResult(
                    IsEnumerationReliable: false,
                    ConfigRet: inspectResult.ConfigRet,
                    PresentPhysicalRootCount: confirmedPresentRoots.Count,
                    PresentRootInstanceIds: confirmedPresentRoots,
                    FailureReason: $"Uncertain root node status for '{candidateId}': {inspectResult.FormattedConfigRet}");
            }

            if (inspectResult.Value.IsPresent)
            {
                // Count every present physical root candidate regardless of whether DN_STARTED is set yet.
                confirmedPresentRoots.Add(inspectResult.Value.InstanceId);
            }
        }

        return new PhysicalRootCountResult(
            IsEnumerationReliable: true,
            ConfigRet: CfgMgr32Constants.CR_SUCCESS,
            PresentPhysicalRootCount: confirmedPresentRoots.Count,
            PresentRootInstanceIds: confirmedPresentRoots);
    }

    /// <summary>
    /// Stage B: Validates the third segment of a single present root instance ID as a genuine hardware USB serial number.
    /// </summary>
    public static bool TryValidateHardwareSerial(
        string rootInstanceId,
        out string rawThirdSegment,
        out string normalizedSerial,
        out string failureReason)
    {
        rawThirdSegment = string.Empty;
        normalizedSerial = string.Empty;
        failureReason = string.Empty;

        if (!IsCanonG2010RootInstanceId(rootInstanceId))
        {
            failureReason = "InstanceId does not match Canon PIXMA G2010 root pattern.";
            return false;
        }

        int secondBackslash = rootInstanceId.IndexOf('\\', rootInstanceId.IndexOf('\\') + 1);
        if (secondBackslash < 0 || secondBackslash + 1 >= rootInstanceId.Length)
        {
            failureReason = "Missing serial segment in USB root InstanceId.";
            return false;
        }

        rawThirdSegment = rootInstanceId[(secondBackslash + 1)..].Trim();

        if (rawThirdSegment.Contains('&'))
        {
            failureReason = $"Root InstanceId '{rootInstanceId}' contains a Windows hub-synthesized ID ('{rawThirdSegment}') rather than a hardware USB serial number.";
            return false;
        }

        if (!StageBHardwareSerialPattern.IsMatch(rawThirdSegment))
        {
            failureReason = $"Serial segment '{rawThirdSegment}' does not satisfy hardware serial format ^[A-Za-z0-9]{{4,32}}$.";
            return false;
        }

        normalizedSerial = rawThirdSegment.ToUpperInvariant();
        return true;
    }
}

