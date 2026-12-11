using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Native;

/// <summary>
/// Manages Windows Print Spooler network sharing (Set-Printer + File and Printer Sharing firewall rule)
/// and discovers the host's active LAN IPv4 address for UNC sharing paths.
/// </summary>
public sealed class WindowsPrinterShareService : IWindowsPrinterShareService
{
    private readonly IPrintSpoolerGateway _spoolerGateway;
    private readonly bool _isReadOnlyDryRun;

    public WindowsPrinterShareService(IPrintSpoolerGateway spoolerGateway, bool isReadOnlyDryRun = false)
    {
        _spoolerGateway = spoolerGateway ?? throw new ArgumentNullException(nameof(spoolerGateway));
        _isReadOnlyDryRun = isReadOnlyDryRun;
    }

    public string GetMachineName() => Environment.MachineName;

    public string GetLocalLanIpAddress()
    {
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(ni =>
                    ni.OperationalStatus == OperationalStatus.Up &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();

            // Prefer interfaces that have a default IPv4 gateway
            foreach (var ni in interfaces)
            {
                var ipProps = ni.GetIPProperties();
                bool hasGateway = ipProps.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(System.Net.IPAddress.Any));

                if (!hasGateway)
                {
                    continue;
                }

                var ipv4 = ipProps.UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork &&
                                         !System.Net.IPAddress.IsLoopback(u.Address));
                if (ipv4 is not null)
                {
                    return ipv4.Address.ToString();
                }
            }

            // Fallback to any Up non-loopback IPv4 address
            foreach (var ni in interfaces)
            {
                var ipv4 = ni.GetIPProperties().UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork &&
                                         !System.Net.IPAddress.IsLoopback(u.Address));
                if (ipv4 is not null)
                {
                    return ipv4.Address.ToString();
                }
            }
        }
        catch
        {
            // Fall back to loopback below.
        }

        return "127.0.0.1";
    }

    public PrinterShareStatus GetShareStatus(string queueName)
    {
        if (string.IsNullOrWhiteSpace(queueName))
        {
            return new PrinterShareStatus(false, string.Empty, false, null, null, "Queue name is empty.");
        }

        var queuesResult = _spoolerGateway.EnumerateLocalQueues();
        if (!queuesResult.IsSuccess || queuesResult.Value is null)
        {
            return new PrinterShareStatus(
                false,
                queueName,
                false,
                null,
                null,
                queuesResult.ErrorMessage ?? "Failed to enumerate local printer queues.");
        }

        var queue = queuesResult.Value.FirstOrDefault(q =>
            string.Equals(q.QueueName.Trim(), queueName.Trim(), StringComparison.OrdinalIgnoreCase));

        if (queue is null)
        {
            return new PrinterShareStatus(false, queueName, false, null, null, $"Queue '{queueName}' not found.");
        }

        string? shareName = string.IsNullOrWhiteSpace(queue.ShareName) ? null : queue.ShareName.Trim();
        string? uncPath = queue.IsShared && !string.IsNullOrWhiteSpace(shareName)
            ? $@"\\{GetLocalLanIpAddress()}\{shareName}"
            : null;

        return new PrinterShareStatus(
            IsSuccess: true,
            QueueName: queue.QueueName,
            IsShared: queue.IsShared,
            ShareName: shareName,
            UncPath: uncPath);
    }

    public (bool IsSuccess, bool RequiresElevation, string Message) SetPrinterShared(
        string queueName,
        bool shared,
        string shareName)
    {
        if (_isReadOnlyDryRun)
        {
            return (false, false, "[DRY RUN] Windows Printer Sharing changes are disabled in Dry-Run mode.");
        }

        if (string.IsNullOrWhiteSpace(queueName))
        {
            return (false, false, "Queue name cannot be empty.");
        }

        string sanitizedShareName = SanitizeShareName(string.IsNullOrWhiteSpace(shareName) ? queueName : shareName);
        if (shared && string.IsNullOrWhiteSpace(sanitizedShareName))
        {
            return (false, false, "Share name cannot be empty.");
        }

        string escapedQueue = queueName.Trim().Replace("'", "''");
        string escapedShare = sanitizedShareName.Replace("'", "''");
        string errFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"spas_share_{Guid.NewGuid():N}.err");
        string escapedErrFile = errFile.Replace("'", "''");

        string psScript = shared
            ? $"try {{ Set-Printer -Name '{escapedQueue}' -Shared $true -ShareName '{escapedShare}' -ErrorAction Stop; Enable-NetFirewallRule -DisplayGroup 'File and Printer Sharing' -ErrorAction SilentlyContinue }} catch {{ $_.Exception.Message | Out-File -FilePath '{escapedErrFile}' -Encoding utf8; exit 1 }}"
            : $"try {{ Set-Printer -Name '{escapedQueue}' -Shared $false -ErrorAction Stop }} catch {{ $_.Exception.Message | Out-File -FilePath '{escapedErrFile}' -Encoding utf8; exit 1 }}";

        // Attempt directly first (succeeds if process is already elevated)
        var directResult = RunPowerShellEncoded(psScript, elevate: false, errFile);
        if (directResult.ExitCode == 0)
        {
            string ip = GetLocalLanIpAddress();
            return shared
                ? (true, false, $@"Windows Printer Sharing enabled: \\{ip}\{sanitizedShareName}")
                : (true, false, $"Windows Printer Sharing disabled for '{queueName}'.");
        }

        // If permission/CIM access denied, prompt UAC elevation
        if (directResult.Stderr.Contains("Access", StringComparison.OrdinalIgnoreCase) ||
            directResult.Stderr.Contains("denied", StringComparison.OrdinalIgnoreCase) ||
            directResult.Stderr.Contains("CIM", StringComparison.OrdinalIgnoreCase) ||
            directResult.Stderr.Contains("0x80070005", StringComparison.OrdinalIgnoreCase) ||
            directResult.Stderr.Contains("Permission", StringComparison.OrdinalIgnoreCase))
        {
            var elevatedResult = RunPowerShellEncoded(psScript, elevate: true, errFile);
            if (elevatedResult.CanceledByUser)
            {
                return (false, true, "Administrator permission (UAC) was canceled by user.");
            }

            if (elevatedResult.ExitCode == 0)
            {
                string ip = GetLocalLanIpAddress();
                return shared
                    ? (true, true, $@"Windows Printer Sharing enabled (elevated): \\{ip}\{sanitizedShareName}")
                    : (true, true, $"Windows Printer Sharing disabled (elevated) for '{queueName}'.");
            }

            string elevErr = string.IsNullOrWhiteSpace(elevatedResult.Stderr)
                ? $"ExitCode={elevatedResult.ExitCode}"
                : elevatedResult.Stderr;
            return (false, true, $"Failed to update Windows Printer Sharing: {elevErr}");
        }

        string directErr = string.IsNullOrWhiteSpace(directResult.Stderr)
            ? $"ExitCode={directResult.ExitCode}"
            : directResult.Stderr;
        return (false, false, $"Failed to update Windows Printer Sharing: {directErr}");
    }

    public static string SanitizeShareName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return "CanonG2010_LAN";
        }

        char[] invalid = { '\\', '/', ':', '*', '?', '"', '<', '>', '|' };
        var cleaned = new string(rawName.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
        return cleaned.Length > 80 ? cleaned[..80] : cleaned;
    }

    private static (int ExitCode, string Stdout, string Stderr, bool CanceledByUser) RunPowerShellEncoded(
        string script,
        bool elevate,
        string errorTempFile)
    {
        try
        {
            string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                UseShellExecute = elevate,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            if (elevate)
            {
                psi.Verb = "runas";
            }
            else
            {
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
            }

            using var process = Process.Start(psi);
            if (process is null)
            {
                return (-1, string.Empty, "Failed to start powershell.exe", false);
            }

            string stdout = elevate ? string.Empty : process.StandardOutput.ReadToEnd();
            string stderr = elevate ? string.Empty : process.StandardError.ReadToEnd();
            process.WaitForExit(15000);

            if (System.IO.File.Exists(errorTempFile))
            {
                string fileErr = System.IO.File.ReadAllText(errorTempFile).Trim();
                try { System.IO.File.Delete(errorTempFile); } catch { }
                if (!string.IsNullOrWhiteSpace(fileErr))
                {
                    stderr = fileErr;
                }
            }

            return (process.ExitCode, stdout, stderr, false);
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            try { System.IO.File.Delete(errorTempFile); } catch { }
            return (-1, string.Empty, "UAC prompt canceled by user.", true);
        }
        catch (Exception ex)
        {
            try { System.IO.File.Delete(errorTempFile); } catch { }
            return (-1, string.Empty, ex.Message, false);
        }
    }
}

