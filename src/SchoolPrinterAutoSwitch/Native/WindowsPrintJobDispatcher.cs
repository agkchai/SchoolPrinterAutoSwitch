using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Runtime.InteropServices;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Native;

/// <summary>
/// Dispatches RAW byte streams (via winspool.drv) as well as text and images (via System.Drawing.Printing)
/// to a target local Windows Print Spooler queue.
/// </summary>
public sealed class WindowsPrintJobDispatcher : ILanPrintJobDispatcher
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DOC_INFO_1
    {
        public string? pDocName;
        public string? pOutputFile;
        public string? pDatatype;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool OpenPrinterW(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern int StartDocPrinterW(IntPtr hPrinter, int level, ref DOC_INFO_1 pDocInfo);

    [DllImport("winspool.drv", SetLastError = true, ExactSpelling = true)]
    private static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true, ExactSpelling = true)]
    private static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);

    [DllImport("winspool.drv", SetLastError = true, ExactSpelling = true)]
    private static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true, ExactSpelling = true)]
    private static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true, ExactSpelling = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    public (bool IsSuccess, string Message) SendRawBytes(string queueName, string documentName, byte[] data)
    {
        if (string.IsNullOrWhiteSpace(queueName))
        {
            return (false, "Target queue name is empty.");
        }

        if (data is null || data.Length == 0)
        {
            return (false, "Print payload is empty.");
        }

        if (!OpenPrinterW(queueName, out IntPtr hPrinter, IntPtr.Zero) || hPrinter == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            return (false, $"OpenPrinterW('{queueName}') failed (Win32={err}).");
        }

        try
        {
            var docInfo = new DOC_INFO_1
            {
                pDocName = string.IsNullOrWhiteSpace(documentName) ? "LAN Raw Print Job" : documentName,
                pOutputFile = null,
                pDatatype = "RAW"
            };

            int jobId = StartDocPrinterW(hPrinter, 1, ref docInfo);
            if (jobId <= 0)
            {
                int err = Marshal.GetLastWin32Error();
                return (false, $"StartDocPrinterW failed (Win32={err}).");
            }

            try
            {
                if (!StartPagePrinter(hPrinter))
                {
                    int err = Marshal.GetLastWin32Error();
                    return (false, $"StartPagePrinter failed (Win32={err}).");
                }

                try
                {
                    IntPtr unmanagedPtr = Marshal.AllocHGlobal(data.Length);
                    try
                    {
                        Marshal.Copy(data, 0, unmanagedPtr, data.Length);
                        if (!WritePrinter(hPrinter, unmanagedPtr, data.Length, out int written) || written != data.Length)
                        {
                            int err = Marshal.GetLastWin32Error();
                            return (false, $"WritePrinter failed (Win32={err}, written={written}/{data.Length}).");
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(unmanagedPtr);
                    }
                }
                finally
                {
                    EndPagePrinter(hPrinter);
                }
            }
            finally
            {
                EndDocPrinter(hPrinter);
            }

            return (true, $"Sent {data.Length} RAW bytes to '{queueName}' (JobId={jobId}).");
        }
        finally
        {
            ClosePrinter(hPrinter);
        }
    }

    public (bool IsSuccess, string Message) PrintText(string queueName, string documentName, string textContent)
    {
        if (string.IsNullOrWhiteSpace(queueName))
        {
            return (false, "Target queue name is empty.");
        }

        try
        {
            string remainingText = textContent ?? string.Empty;
            using var doc = new PrintDocument();
            doc.DocumentName = string.IsNullOrWhiteSpace(documentName) ? "LAN Text Print" : documentName;
            doc.PrinterSettings.PrinterName = queueName;
            doc.PrintController = new StandardPrintController();

            if (!doc.PrinterSettings.IsValid)
            {
                return (false, $"Printer '{queueName}' is not valid in Windows Print Spooler.");
            }

            using var font = new Font("Consolas", 10.5f);
            doc.PrintPage += (_, args) =>
            {
                if (args.Graphics is null)
                {
                    args.HasMorePages = false;
                    return;
                }

                args.Graphics.MeasureString(
                    remainingText,
                    font,
                    args.MarginBounds.Size,
                    StringFormat.GenericTypographic,
                    out int charsFitted,
                    out int _);

                string pageText = charsFitted > 0 && charsFitted < remainingText.Length
                    ? remainingText[..charsFitted]
                    : remainingText;

                args.Graphics.DrawString(
                    pageText,
                    font,
                    Brushes.Black,
                    args.MarginBounds,
                    StringFormat.GenericTypographic);

                remainingText = charsFitted > 0 && charsFitted < remainingText.Length
                    ? remainingText[charsFitted..]
                    : string.Empty;

                args.HasMorePages = remainingText.Length > 0;
            };

            doc.Print();
            return (true, $"Printed text document '{doc.DocumentName}' to '{queueName}'.");
        }
        catch (Exception ex)
        {
            return (false, $"Text print failed: {ex.Message}");
        }
    }

    public (bool IsSuccess, string Message) PrintImage(string queueName, string documentName, byte[] imageBytes)
    {
        if (string.IsNullOrWhiteSpace(queueName))
        {
            return (false, "Target queue name is empty.");
        }

        try
        {
            using var ms = new MemoryStream(imageBytes);
            using var image = Image.FromStream(ms);
            using var doc = new PrintDocument();
            doc.DocumentName = string.IsNullOrWhiteSpace(documentName) ? "LAN Image Print" : documentName;
            doc.PrinterSettings.PrinterName = queueName;
            doc.PrintController = new StandardPrintController();

            if (!doc.PrinterSettings.IsValid)
            {
                return (false, $"Printer '{queueName}' is not valid in Windows Print Spooler.");
            }

            doc.PrintPage += (_, args) =>
            {
                if (args.Graphics is null)
                {
                    args.HasMorePages = false;
                    return;
                }

                Rectangle bounds = args.MarginBounds;
                float ratio = Math.Min((float)bounds.Width / image.Width, (float)bounds.Height / image.Height);
                int drawWidth = Math.Max(1, (int)(image.Width * ratio));
                int drawHeight = Math.Max(1, (int)(image.Height * ratio));
                int x = bounds.Left + (bounds.Width - drawWidth) / 2;
                int y = bounds.Top + (bounds.Height - drawHeight) / 2;

                args.Graphics.DrawImage(image, new Rectangle(x, y, drawWidth, drawHeight));
                args.HasMorePages = false;
            };

            doc.Print();
            return (true, $"Printed image '{doc.DocumentName}' to '{queueName}'.");
        }
        catch (Exception ex)
        {
            return (false, $"Image print failed: {ex.Message}");
        }
    }
}

