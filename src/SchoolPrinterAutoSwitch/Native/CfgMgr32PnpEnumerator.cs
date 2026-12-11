using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Native;

/// <summary>
/// Production Windows CfgMgr32.dll PnP enumerator and USBPRINT DeviceClasses Registry corroborator (Section 4.2, NEW-H-02).
/// Never uses Marshal.GetLastWin32Error() for CfgMgr32 calls; always returns and logs actual 32-bit CONFIGRET values.
/// </summary>
public sealed class CfgMgr32PnpEnumerator : IPnpDeviceEnumerator
{
    private const int MaxBufferResizeRetries = 3;
    private const uint DEVPROP_TYPE_GUID = 0x0000000D;
    private const uint DEVPROP_TYPE_STRING = 0x00000012;

    // DEVPKEY_Device_ContainerId = {8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C}, 2
    private static DEVPROPKEY DEVPKEY_Device_ContainerId = new()
    {
        fmtid = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"),
        pid = 2
    };

    // DEVPKEY_Device_FriendlyName = {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 14
    private static DEVPROPKEY DEVPKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 14
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_List_SizeW(
        out uint pulLen,
        string? pszFilter,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_ID_ListW(
        string? pszFilter,
        [Out] char[] Buffer,
        uint BufferLen,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(
        out uint pdnDevInst,
        string pDeviceID,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_Status(
        out uint pulStatus,
        out uint pulProblemNumber,
        uint dnDevInst,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Parent(
        out uint pdnDevInst,
        uint dnDevInst,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Child(
        out uint pdnDevInst,
        uint dnDevInst,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_Sibling(
        out uint pdnDevInst,
        uint dnDevInst,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_IDW(
        uint dnDevInst,
        [Out] char[] Buffer,
        uint BufferLen,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(
        uint dnDevInst,
        ref DEVPROPKEY PropertyKey,
        out uint PropertyType,
        [Out] byte[]? PropertyBuffer,
        ref uint PropertyBufferSize,
        uint ulFlags);

    public PnpOperationResult<IReadOnlyList<string>> GetUsbDeviceInstanceIds(bool presentOnly)
    {
        uint flags = presentOnly
            ? CfgMgr32Constants.LiveUsbEnumerationFlags
            : CfgMgr32Constants.HistoricalUsbEnumerationFlags;

        uint lastCr = CfgMgr32Constants.CR_FAILURE;

        for (int attempt = 1; attempt <= MaxBufferResizeRetries; attempt++)
        {
            lastCr = CM_Get_Device_ID_List_SizeW(out uint requiredChars, "USB", flags);
            if (lastCr != CfgMgr32Constants.CR_SUCCESS)
            {
                return new PnpOperationResult<IReadOnlyList<string>>(
                    lastCr,
                    null,
                    $"CM_Get_Device_ID_List_SizeW failed: {CfgMgr32Constants.FormatConfigRet(lastCr)}");
            }

            if (requiredChars <= 1)
            {
                return new PnpOperationResult<IReadOnlyList<string>>(
                    CfgMgr32Constants.CR_SUCCESS,
                    Array.Empty<string>());
            }

            char[] buffer = new char[requiredChars + 64];
            lastCr = CM_Get_Device_ID_ListW("USB", buffer, (uint)buffer.Length, flags);
            if (lastCr == CfgMgr32Constants.CR_BUFFER_SMALL)
            {
                continue;
            }

            if (lastCr != CfgMgr32Constants.CR_SUCCESS)
            {
                return new PnpOperationResult<IReadOnlyList<string>>(
                    lastCr,
                    null,
                    $"CM_Get_Device_ID_ListW failed: {CfgMgr32Constants.FormatConfigRet(lastCr)}");
            }

            var list = ParseMultiSz(buffer);
            return new PnpOperationResult<IReadOnlyList<string>>(
                CfgMgr32Constants.CR_SUCCESS,
                list);
        }

        return new PnpOperationResult<IReadOnlyList<string>>(
            lastCr,
            null,
            $"CM_Get_Device_ID_ListW exhausted {MaxBufferResizeRetries} buffer resize attempts: {CfgMgr32Constants.FormatConfigRet(lastCr)}");
    }

    public PnpOperationResult<PnpDeviceNode> InspectDeviceNode(string instanceId, bool allowPhantom = false)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return new PnpOperationResult<PnpDeviceNode>(
                CfgMgr32Constants.CR_INVALID_DEVNODE,
                null,
                "InstanceId is empty.");
        }

        bool isPresent = true;
        uint locateCr = CM_Locate_DevNodeW(out uint devInst, instanceId, CfgMgr32Constants.CM_LOCATE_DEVNODE_NORMAL);
        if (locateCr != CfgMgr32Constants.CR_SUCCESS)
        {
            if (!allowPhantom)
            {
                return new PnpOperationResult<PnpDeviceNode>(
                    locateCr,
                    null,
                    $"CM_Locate_DevNodeW(NORMAL) failed for '{instanceId}': {CfgMgr32Constants.FormatConfigRet(locateCr)}");
            }

            isPresent = false;
            locateCr = CM_Locate_DevNodeW(out devInst, instanceId, CfgMgr32Constants.CM_LOCATE_DEVNODE_PHANTOM);
            if (locateCr != CfgMgr32Constants.CR_SUCCESS)
            {
                return new PnpOperationResult<PnpDeviceNode>(
                    locateCr,
                    null,
                    $"CM_Locate_DevNodeW(PHANTOM) failed for '{instanceId}': {CfgMgr32Constants.FormatConfigRet(locateCr)}");
            }
        }

        uint statusFlags = 0;
        uint problemNumber = 0;
        uint statusCr = CM_Get_DevNode_Status(out statusFlags, out problemNumber, devInst, 0);
        if (statusCr == CfgMgr32Constants.CR_NO_SUCH_DEVNODE)
        {
            if (!allowPhantom)
            {
                return new PnpOperationResult<PnpDeviceNode>(
                    statusCr,
                    null,
                    $"Device node '{instanceId}' is not present (CR_NO_SUCH_DEVNODE).");
            }
            isPresent = false;
        }
        else if (statusCr != CfgMgr32Constants.CR_SUCCESS && !allowPhantom)
        {
            return new PnpOperationResult<PnpDeviceNode>(
                statusCr,
                null,
                $"CM_Get_DevNode_Status failed for '{instanceId}': {CfgMgr32Constants.FormatConfigRet(statusCr)}");
        }

        Guid? containerId = TryGetGuidProperty(devInst, ref DEVPKEY_Device_ContainerId);
        string? friendlyName = TryGetStringProperty(devInst, ref DEVPKEY_Device_FriendlyName);

        string? parentId = null;
        if (CM_Get_Parent(out uint parentDevInst, devInst, 0) == CfgMgr32Constants.CR_SUCCESS)
        {
            parentId = TryGetDeviceIdString(parentDevInst);
        }

        var children = new List<string>();
        uint childCr = CM_Get_Child(out uint currentChild, devInst, 0);
        if (childCr == CfgMgr32Constants.CR_SUCCESS)
        {
            while (true)
            {
                string? childId = TryGetDeviceIdString(currentChild);
                if (!string.IsNullOrWhiteSpace(childId))
                {
                    children.Add(childId);
                }

                uint siblingCr = CM_Get_Sibling(out uint nextSibling, currentChild, 0);
                if (siblingCr != CfgMgr32Constants.CR_SUCCESS)
                {
                    break;
                }
                currentChild = nextSibling;
            }
        }

        var node = new PnpDeviceNode(
            InstanceId: instanceId,
            DevInst: devInst,
            IsPresent: isPresent,
            StatusFlags: statusFlags,
            ProblemNumber: problemNumber,
            ContainerId: containerId,
            FriendlyName: friendlyName,
            ParentInstanceId: parentId,
            ChildInstanceIds: children);

        return new PnpOperationResult<PnpDeviceNode>(CfgMgr32Constants.CR_SUCCESS, node);
    }

    public PnpOperationResult<bool> IsDeviceNodePresentAndStarted(string instanceId)
    {
        uint locateCr = CM_Locate_DevNodeW(out uint devInst, instanceId, CfgMgr32Constants.CM_LOCATE_DEVNODE_NORMAL);
        if (locateCr != CfgMgr32Constants.CR_SUCCESS)
        {
            return new PnpOperationResult<bool>(
                locateCr,
                false,
                $"Pre-switch CM_Locate_DevNodeW failed: {CfgMgr32Constants.FormatConfigRet(locateCr)}");
        }

        uint statusCr = CM_Get_DevNode_Status(out uint status, out _, devInst, 0);
        if (statusCr != CfgMgr32Constants.CR_SUCCESS)
        {
            return new PnpOperationResult<bool>(
                statusCr,
                false,
                $"Pre-switch CM_Get_DevNode_Status failed: {CfgMgr32Constants.FormatConfigRet(statusCr)}");
        }

        bool startedAndHealthy = (status & CfgMgr32Constants.DN_STARTED) != 0 &&
                                 (status & CfgMgr32Constants.DN_HAS_PROBLEM) == 0;

        return new PnpOperationResult<bool>(CfgMgr32Constants.CR_SUCCESS, startedAndHealthy);
    }

    /// <summary>
    /// Read-only inspection of HKLM\SYSTEM\CurrentControlSet\Control\DeviceClasses\{28d78fad-5a12-11d1-ae5b-0000f803a8c2}
    /// to corroborate the active USB00x port for the given MI_01 instance ID (Section 4.3 Step 5).
    /// </summary>
    public PnpOperationResult<string> GetCorroboratedRegistryUsbPort(string mi01InstanceId)
    {
        const string usbPrintClassKeyPath = @"SYSTEM\CurrentControlSet\Control\DeviceClasses\{28d78fad-5a12-11d1-ae5b-0000f803a8c2}";
        try
        {
            using var classKey = Registry.LocalMachine.OpenSubKey(usbPrintClassKeyPath, writable: false);
            if (classKey is null)
            {
                return new PnpOperationResult<string>(
                    CfgMgr32Constants.CR_NO_SUCH_VALUE,
                    null,
                    $"Registry key HKLM\\{usbPrintClassKeyPath} not found.");
            }

            foreach (string subKeyName in classKey.GetSubKeyNames())
            {
                using var deviceKey = classKey.OpenSubKey(subKeyName, writable: false);
                string? deviceInstance = deviceKey?.GetValue("DeviceInstance")?.ToString();
                if (!string.Equals(deviceInstance, mi01InstanceId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using var hashKey = deviceKey?.OpenSubKey("#", writable: false);
                using var paramsKey = hashKey?.OpenSubKey("Device Parameters", writable: false);
                if (paramsKey is null)
                {
                    continue;
                }

                string baseName = paramsKey.GetValue("Base Name")?.ToString()?.Trim() ?? "USB";
                object? portNumberObj = paramsKey.GetValue("Port Number");
                if (portNumberObj is int portNumber && portNumber > 0)
                {
                    string formattedPort = $"{baseName.ToUpperInvariant()}{portNumber:D3}";
                    return new PnpOperationResult<string>(CfgMgr32Constants.CR_SUCCESS, formattedPort);
                }
            }

            return new PnpOperationResult<string>(
                CfgMgr32Constants.CR_NO_SUCH_VALUE,
                null,
                $"No matching DeviceClasses USBPRINT port entry found for MI_01 '{mi01InstanceId}'.");
        }
        catch (Exception ex)
        {
            return new PnpOperationResult<string>(
                CfgMgr32Constants.CR_FAILURE,
                null,
                $"Error reading USBPRINT DeviceClasses Registry: {ex.Message}");
        }
    }

    private static string? TryGetDeviceIdString(uint devInst)
    {
        char[] buffer = new char[512];
        uint cr = CM_Get_Device_IDW(devInst, buffer, (uint)buffer.Length, 0);
        if (cr != CfgMgr32Constants.CR_SUCCESS)
        {
            return null;
        }

        int nullIdx = Array.IndexOf(buffer, '\0');
        return nullIdx >= 0 ? new string(buffer, 0, nullIdx) : new string(buffer).TrimEnd('\0');
    }

    private static Guid? TryGetGuidProperty(uint devInst, ref DEVPROPKEY key)
    {
        uint size = 16;
        byte[] buffer = new byte[16];
        uint cr = CM_Get_DevNode_PropertyW(devInst, ref key, out uint propType, buffer, ref size, 0);
        if (cr == CfgMgr32Constants.CR_SUCCESS && propType == DEVPROP_TYPE_GUID && size == 16)
        {
            return new Guid(buffer);
        }
        return null;
    }

    private static string? TryGetStringProperty(uint devInst, ref DEVPROPKEY key)
    {
        uint size = 0;
        uint cr = CM_Get_DevNode_PropertyW(devInst, ref key, out uint propType, null, ref size, 0);
        if (cr != CfgMgr32Constants.CR_BUFFER_SMALL || size == 0)
        {
            return null;
        }

        byte[] buffer = new byte[size];
        cr = CM_Get_DevNode_PropertyW(devInst, ref key, out propType, buffer, ref size, 0);
        if (cr == CfgMgr32Constants.CR_SUCCESS && propType == DEVPROP_TYPE_STRING)
        {
            return Encoding.Unicode.GetString(buffer).TrimEnd('\0');
        }

        return null;
    }

    private static List<string> ParseMultiSz(char[] buffer)
    {
        var results = new List<string>();
        int start = 0;
        for (int i = 0; i < buffer.Length; i++)
        {
            if (buffer[i] == '\0')
            {
                int len = i - start;
                if (len == 0)
                {
                    break;
                }
                results.Add(new string(buffer, start, len));
                start = i + 1;
            }
        }
        return results;
    }
}

