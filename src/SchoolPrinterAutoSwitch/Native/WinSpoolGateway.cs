using System.Runtime.InteropServices;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Native;

/// <summary>
/// Production Win32 Print Spooler gateway (winspool.drv) implementing:
/// - EnumPrintersW (PRINTER_ENUM_LOCAL, Level 2 PRINTER_INFO_2)
/// - Dynamic two-call GetDefaultPrinterW buffer sizing
/// - SetDefaultPrinterW
/// - Per-operation Win32 error classification (122, 1722, 1727, 1726, 2, 1801, 1905, 5)
/// - Safe non-blocking SendMessageTimeoutW (500 ms, SMTO_ABORTIFHUNG | SMTO_NORMAL)
/// (Section 9.2, 9.3, 12.1, M-03, NEW-M-01).
/// </summary>
public sealed class WinSpoolGateway : IPrintSpoolerGateway
{
    private const uint PRINTER_ENUM_LOCAL = 0x00000002;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint SMTO_NORMAL = 0x0000;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PRINTER_INFO_2
    {
        public string? pServerName;
        public string? pPrinterName;
        public string? pShareName;
        public string? pPortName;
        public string? pDriverName;
        public string? pComment;
        public string? pLocation;
        public IntPtr pDevMode;
        public string? pSepFile;
        public string? pPrintProcessor;
        public string? pDatatype;
        public string? pParameters;
        public IntPtr pSecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint cJobs;
        public uint AveragePPM;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool EnumPrintersW(
        uint Flags,
        string? Name,
        uint Level,
        IntPtr pPrinterEnum,
        uint cbBuf,
        out uint pcbNeeded,
        out uint pcReturned);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool GetDefaultPrinterW(
        [Out] char[]? pszBuffer,
        ref uint pcchBuffer);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool SetDefaultPrinterW(string pszPrinter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd,
        uint Msg,
        IntPtr wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out IntPtr lpdwResult);

    public SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>> EnumerateLocalQueues()
    {
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            bool firstOk = EnumPrintersW(
                PRINTER_ENUM_LOCAL,
                null,
                2,
                IntPtr.Zero,
                0,
                out uint bytesNeeded,
                out _);

            int firstErr = Marshal.GetLastWin32Error();
            if (firstOk && bytesNeeded == 0)
            {
                return new SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>>(
                    true,
                    Array.Empty<SpoolerQueueInfo>(),
                    0,
                    SpoolerErrorCategory.None);
            }

            if (!firstOk && firstErr != WinSpoolConstants.ERROR_INSUFFICIENT_BUFFER)
            {
                var cat = ClassifyWin32Error("EnumPrintersW", firstErr);
                return new SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>>(
                    false,
                    null,
                    firstErr,
                    cat,
                    $"EnumPrintersW sizing call failed with Win32 error {firstErr} ({cat}).");
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)bytesNeeded);
            try
            {
                if (!EnumPrintersW(
                        PRINTER_ENUM_LOCAL,
                        null,
                        2,
                        buffer,
                        bytesNeeded,
                        out _,
                        out uint countReturned))
                {
                    int secondErr = Marshal.GetLastWin32Error();
                    if (secondErr == WinSpoolConstants.ERROR_INSUFFICIENT_BUFFER && attempt == 1)
                    {
                        continue;
                    }

                    var cat = ClassifyWin32Error("EnumPrintersW", secondErr);
                    return new SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>>(
                        false,
                        null,
                        secondErr,
                        cat,
                        $"EnumPrintersW retrieval failed with Win32 error {secondErr} ({cat}).");
                }

                var queues = new List<SpoolerQueueInfo>((int)countReturned);
                int structSize = Marshal.SizeOf<PRINTER_INFO_2>();
                IntPtr current = buffer;

                for (uint i = 0; i < countReturned; i++)
                {
                    var info = Marshal.PtrToStructure<PRINTER_INFO_2>(current);
                    if (!string.IsNullOrWhiteSpace(info.pPrinterName))
                    {
                        queues.Add(new SpoolerQueueInfo(
                            QueueName: info.pPrinterName.Trim(),
                            PortName: info.pPortName?.Trim() ?? string.Empty,
                            Attributes: info.Attributes,
                            Status: info.Status,
                            IsShared: (info.Attributes & WinSpoolConstants.PRINTER_ATTRIBUTE_SHARED) != 0,
                            ShareName: info.pShareName?.Trim()));
                    }
                    current = IntPtr.Add(current, structSize);
                }

                return new SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>>(
                    true,
                    queues,
                    0,
                    SpoolerErrorCategory.None);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        return new SpoolerOperationResult<IReadOnlyList<SpoolerQueueInfo>>(
            false,
            null,
            WinSpoolConstants.ERROR_INSUFFICIENT_BUFFER,
            SpoolerErrorCategory.InternalBufferResize,
            "EnumPrintersW buffer resize failed after 2 attempts.");
    }

    /// <summary>
    /// Dynamic two-call GetDefaultPrinterW buffer sizing (Section 9.2, AC-17).
    /// </summary>
    public SpoolerOperationResult<string?> GetDefaultPrinter()
    {
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            uint pcchBuffer = 0;
            bool call1 = GetDefaultPrinterW(null, ref pcchBuffer);
            int err1 = Marshal.GetLastWin32Error();

            if (!call1 && err1 == WinSpoolConstants.ERROR_FILE_NOT_FOUND)
            {
                // Valid state: No default printer is currently configured in HKCU
                return new SpoolerOperationResult<string?>(
                    true,
                    null,
                    WinSpoolConstants.ERROR_FILE_NOT_FOUND,
                    SpoolerErrorCategory.NoCurrentDefaultPrinter);
            }

            if (!call1 && err1 != WinSpoolConstants.ERROR_INSUFFICIENT_BUFFER)
            {
                var cat = ClassifyWin32Error("GetDefaultPrinterW", err1);
                return new SpoolerOperationResult<string?>(
                    false,
                    null,
                    err1,
                    cat,
                    $"GetDefaultPrinterW sizing call failed with Win32 error {err1} ({cat}).");
            }

            if (pcchBuffer == 0)
            {
                return new SpoolerOperationResult<string?>(
                    true,
                    null,
                    0,
                    SpoolerErrorCategory.NoCurrentDefaultPrinter);
            }

            char[] buffer = new char[pcchBuffer];
            if (!GetDefaultPrinterW(buffer, ref pcchBuffer))
            {
                int err2 = Marshal.GetLastWin32Error();
                if (err2 == WinSpoolConstants.ERROR_INSUFFICIENT_BUFFER && attempt == 1)
                {
                    continue;
                }

                if (err2 == WinSpoolConstants.ERROR_FILE_NOT_FOUND)
                {
                    return new SpoolerOperationResult<string?>(
                        true,
                        null,
                        err2,
                        SpoolerErrorCategory.NoCurrentDefaultPrinter);
                }

                var cat = ClassifyWin32Error("GetDefaultPrinterW", err2);
                return new SpoolerOperationResult<string?>(
                    false,
                    null,
                    err2,
                    cat,
                    $"GetDefaultPrinterW retrieval failed with Win32 error {err2} ({cat}).");
            }

            int length = (int)pcchBuffer > 0 && buffer[pcchBuffer - 1] == '\0'
                ? (int)pcchBuffer - 1
                : Array.IndexOf(buffer, '\0');

            string printerName = length >= 0
                ? new string(buffer, 0, length)
                : new string(buffer).TrimEnd('\0');

            return new SpoolerOperationResult<string?>(
                true,
                printerName,
                0,
                SpoolerErrorCategory.None);
        }

        return new SpoolerOperationResult<string?>(
            false,
            null,
            WinSpoolConstants.ERROR_INSUFFICIENT_BUFFER,
            SpoolerErrorCategory.InternalBufferResize,
            "GetDefaultPrinterW buffer resize failed after 2 attempts.");
    }

    public SpoolerOperationResult<bool> SetDefaultPrinter(string queueName)
    {
        if (string.IsNullOrWhiteSpace(queueName))
        {
            return new SpoolerOperationResult<bool>(
                false,
                false,
                WinSpoolConstants.ERROR_INVALID_PRINTER_NAME,
                SpoolerErrorCategory.PermanentQueueInvalidity,
                "Queue name cannot be empty.");
        }

        if (SetDefaultPrinterW(queueName))
        {
            return new SpoolerOperationResult<bool>(
                true,
                true,
                0,
                SpoolerErrorCategory.None);
        }

        int err = Marshal.GetLastWin32Error();
        var category = ClassifyWin32Error("SetDefaultPrinterW", err);
        return new SpoolerOperationResult<bool>(
            false,
            false,
            err,
            category,
            $"SetDefaultPrinterW('{queueName}') failed with Win32 error {err} (0x{err:X}) [{category}].");
    }

    public bool BroadcastDefaultPrinterChangeNonBlocking(out int win32ErrorCode)
    {
        IntPtr res = SendMessageTimeoutW(
            HWND_BROADCAST,
            WM_SETTINGCHANGE,
            IntPtr.Zero,
            "windows",
            SMTO_ABORTIFHUNG | SMTO_NORMAL,
            500,
            out _);

        if (res != IntPtr.Zero)
        {
            win32ErrorCode = 0;
            return true;
        }

        win32ErrorCode = Marshal.GetLastWin32Error();
        return false;
    }

    /// <summary>
    /// Per-operation Win32 Spooler error classification (Section 12.1).
    /// </summary>
    public static SpoolerErrorCategory ClassifyWin32Error(string operationName, int win32ErrorCode)
    {
        return win32ErrorCode switch
        {
            0 => SpoolerErrorCategory.None,
            WinSpoolConstants.ERROR_INSUFFICIENT_BUFFER => SpoolerErrorCategory.InternalBufferResize,
            WinSpoolConstants.RPC_S_SERVER_UNAVAILABLE or WinSpoolConstants.RPC_S_CALL_FAILED_DNE =>
                SpoolerErrorCategory.TransientSpoolerUnavailable,
            WinSpoolConstants.RPC_S_CALL_FAILED =>
                SpoolerErrorCategory.AmbiguousRpcFailure,
            WinSpoolConstants.ERROR_FILE_NOT_FOUND when string.Equals(operationName, "GetDefaultPrinterW", StringComparison.Ordinal) =>
                SpoolerErrorCategory.NoCurrentDefaultPrinter,
            WinSpoolConstants.ERROR_INVALID_PRINTER_NAME or WinSpoolConstants.ERROR_PRINTER_DELETED =>
                SpoolerErrorCategory.PermanentQueueInvalidity,
            WinSpoolConstants.ERROR_ACCESS_DENIED =>
                SpoolerErrorCategory.PermanentPermissionFailure,
            _ => SpoolerErrorCategory.UnclassifiedSpoolerFailure
        };
    }
}

