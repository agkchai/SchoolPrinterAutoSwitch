using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Built-in LAN Print Server providing:
/// 1) Raw TCP/IP Print Port (default 9100) for Windows/macOS/Linux Standard TCP/IP Printer Ports
/// 2) Lightweight HTTP Web Print &amp; Status Portal (default 9180) requiring no Admin URLACL
/// Strictly enforces fail-closed dispatching: jobs are only sent when the connected Canon G2010 is Active and online.
/// </summary>
public sealed class BuiltInLanPrintServer : IDisposable
{
    private const int MaxPayloadBytes = 64 * 1024 * 1024; // 64 MB cap per job

    private readonly object _syncRoot = new();
    private readonly Func<CoordinatorStatusSnapshot> _getStatusSnapshot;
    private readonly Func<string> _getLocalIpAddress;
    private readonly ILanPrintJobDispatcher _dispatcher;
    private readonly IDiagnosticLogger _logger;
    private readonly bool _isDryRunEnabled;
    private readonly Func<IReadOnlyList<LanPeerInfo>>? _getPeers;

    private TcpListener? _rawListener;
    private TcpListener? _httpListener;
    private CancellationTokenSource? _cts;
    private Task? _rawAcceptTask;
    private Task? _httpAcceptTask;

    private int _rawTcpPort;
    private int _httpPortalPort;
    private bool _isRunning;
    private bool _isDisposed;
    private long _jobsProcessed;
    private long _jobsRejected;
    private string? _lastJobMessage;

    public event EventHandler<LanPrintServerStatus>? StatusChanged;

    public BuiltInLanPrintServer(
        Func<CoordinatorStatusSnapshot> getStatusSnapshot,
        Func<string> getLocalIpAddress,
        ILanPrintJobDispatcher dispatcher,
        IDiagnosticLogger logger,
        bool isDryRunEnabled = false,
        Func<IReadOnlyList<LanPeerInfo>>? getPeers = null)
    {
        _getStatusSnapshot = getStatusSnapshot ?? throw new ArgumentNullException(nameof(getStatusSnapshot));
        _getLocalIpAddress = getLocalIpAddress ?? throw new ArgumentNullException(nameof(getLocalIpAddress));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _isDryRunEnabled = isDryRunEnabled;
        _getPeers = getPeers;
    }

    public LanPrintServerStatus GetStatus()
    {
        var snap = _getStatusSnapshot();
        lock (_syncRoot)
        {
            return new LanPrintServerStatus(
                IsRunning: _isRunning,
                RawTcpPort: _rawTcpPort,
                HttpPortalPort: _httpPortalPort,
                LocalIpAddress: _getLocalIpAddress(),
                ActiveTargetQueue: snap.State == ApplicationState.Active ? snap.ResolvedQueueName : null,
                ActiveTargetRoom: snap.State == ApplicationState.Active ? snap.RegisteredRoomName : null,
                JobsProcessed: Interlocked.Read(ref _jobsProcessed),
                JobsRejected: Interlocked.Read(ref _jobsRejected),
                LastJobMessage: _lastJobMessage);
        }
    }

    public (bool IsSuccess, string Message) Start(int rawTcpPort = 9100, int httpPortalPort = 9180)
    {
        lock (_syncRoot)
        {
            if (_isDisposed)
            {
                return (false, "Print server is disposed.");
            }

            if (_isRunning)
            {
                return (true, $"LAN Print Server is already running (Raw:{_rawTcpPort}, Web:{_httpPortalPort}).");
            }

            try
            {
                _cts = new CancellationTokenSource();
                _rawListener = new TcpListener(IPAddress.Any, rawTcpPort);
                _rawListener.Start();
                _rawTcpPort = ((IPEndPoint)_rawListener.LocalEndpoint).Port;

                _httpListener = new TcpListener(IPAddress.Any, httpPortalPort);
                _httpListener.Start();
                _httpPortalPort = ((IPEndPoint)_httpListener.LocalEndpoint).Port;

                _isRunning = true;
                _lastJobMessage = $"Listening on Raw TCP:{_rawTcpPort} and Web Portal:{_httpPortalPort}";

                var token = _cts.Token;
                _rawAcceptTask = Task.Run(() => AcceptLoopAsync(_rawListener, HandleRawClientAsync, token), token);
                _httpAcceptTask = Task.Run(() => AcceptLoopAsync(_httpListener, HandleHttpClientAsync, token), token);
            }
            catch (Exception ex)
            {
                StopInternalLocked();
                return (false, $"Failed to start LAN Print Server: {ex.Message}");
            }
        }

        var status = GetStatus();
        _logger.Log(new DiagnosticLogEntry
        {
            EventType = "LAN_PRINT_SERVER_STARTED",
            DiagnosticCode = "LAN_SERVER_STARTED",
            Message = $"Built-in LAN Print Server started on {status.LocalIpAddress} (Raw TCP:{status.RawTcpPort}, Web:{status.HttpPortalPort})."
        });
        StatusChanged?.Invoke(this, status);
        return (true, $"Started LAN Print Server on {status.LocalIpAddress} (Raw:{status.RawTcpPort}, Web:{status.HttpPortalPort}).");
    }

    public void Stop()
    {
        bool wasRunning;
        lock (_syncRoot)
        {
            wasRunning = _isRunning;
            StopInternalLocked();
        }

        if (wasRunning)
        {
            var status = GetStatus();
            _logger.Log(new DiagnosticLogEntry
            {
                EventType = "LAN_PRINT_SERVER_STOPPED",
                DiagnosticCode = "LAN_SERVER_STOPPED",
                Message = "Built-in LAN Print Server stopped."
            });
            StatusChanged?.Invoke(this, status);
        }
    }

    private void StopInternalLocked()
    {
        _isRunning = false;
        try { _cts?.Cancel(); } catch { }
        try { _rawListener?.Stop(); } catch { }
        try { _httpListener?.Stop(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _rawListener = null;
        _httpListener = null;
    }

    private async Task AcceptLoopAsync(
        TcpListener listener,
        Func<TcpClient, CancellationToken, Task> handler,
        CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                _ = Task.Run(() => handler(client, token), token);
            }
            catch (OperationCanceledException)
            {
                client?.Dispose();
                break;
            }
            catch (ObjectDisposedException)
            {
                client?.Dispose();
                break;
            }
            catch (SocketException) when (token.IsCancellationRequested)
            {
                client?.Dispose();
                break;
            }
            catch
            {
                client?.Dispose();
            }
        }
    }

    private async Task HandleRawClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            client.ReceiveTimeout = 15000;
            string remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";

            try
            {
                using var stream = client.GetStream();
                using var ms = new MemoryStream();
                byte[] buffer = new byte[16384];
                int totalRead = 0;

                while (!token.IsCancellationRequested)
                {
                    int read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                    if (read <= 0)
                    {
                        break;
                    }

                    totalRead += read;
                    if (totalRead > MaxPayloadBytes)
                    {
                        RecordJobOutcome(false, $"Rejected RAW job from {remoteIp}: exceeded 64 MB limit.", "LAN_SERVER_JOB_TOO_LARGE");
                        return;
                    }

                    ms.Write(buffer, 0, read);
                }

                byte[] payload = ms.ToArray();
                if (payload.Length == 0)
                {
                    return;
                }

                if (!TryGetActiveQueue(out string queueName, out string roomName, out string rejectReason))
                {
                    RecordJobOutcome(false, $"Rejected RAW job from {remoteIp}: {rejectReason}", "LAN_SERVER_JOB_REJECTED_NOT_ACTIVE");
                    return;
                }

                if (_isDryRunEnabled)
                {
                    RecordJobOutcome(true, $"[DRY RUN] Simulated RAW job ({payload.Length} bytes) from {remoteIp} -> '{queueName}' ({roomName}).", "LAN_SERVER_DRY_RUN_JOB");
                    return;
                }

                var result = _dispatcher.SendRawBytes(queueName, $"LAN Raw Job ({remoteIp})", payload);
                RecordJobOutcome(result.IsSuccess, $"{remoteIp} -> {result.Message}", result.IsSuccess ? "LAN_SERVER_RAW_JOB_SENT" : "LAN_SERVER_JOB_FAILED");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                RecordJobOutcome(false, $"RAW client error ({remoteIp}): {ex.Message}", "LAN_SERVER_RAW_ERROR");
            }
        }
    }

    private async Task HandleHttpClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            client.ReceiveTimeout = 15000;
            string remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";

            try
            {
                using var stream = client.GetStream();
                var (method, path, headers, body) = await ReadHttpRequestAsync(stream, token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(method))
                {
                    return;
                }

                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(path, "/peers", StringComparison.OrdinalIgnoreCase))
                {
                    var peers = _getPeers?.Invoke() ?? Array.Empty<LanPeerInfo>();
                    string json = JsonSerializer.Serialize(peers);
                    await WriteHttpResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), token).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(path, "/status", StringComparison.OrdinalIgnoreCase))
                {
                    var st = GetStatus();
                    var snap = _getStatusSnapshot();
                    string json = JsonSerializer.Serialize(new
                    {
                        isRunning = st.IsRunning,
                        printerState = snap.State.ToString(),
                        roomName = st.ActiveTargetRoom,
                        queueName = st.ActiveTargetQueue,
                        rawTcpPort = st.RawTcpPort,
                        httpPortalPort = st.HttpPortalPort,
                        jobsProcessed = st.JobsProcessed,
                        jobsRejected = st.JobsRejected,
                        lastJobMessage = st.LastJobMessage
                    });
                    await WriteHttpResponseAsync(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), token).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(path, "/print", StringComparison.OrdinalIgnoreCase))
                {
                    var (ok, msg) = ProcessHttpPrintPost(remoteIp, headers, body);
                    string htmlResult = BuildWebPortalHtml(ok ? msg : null, ok ? null : msg);
                    await WriteHttpResponseAsync(stream, ok ? 200 : 400, ok ? "OK" : "Bad Request", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(htmlResult), token).ConfigureAwait(false);
                    return;
                }

                string html = BuildWebPortalHtml(null, null);
                await WriteHttpResponseAsync(stream, 200, "OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
            }
        }
    }

    private (bool IsSuccess, string Message) ProcessHttpPrintPost(
        string remoteIp,
        Dictionary<string, string> headers,
        byte[] body)
    {
        if (!TryGetActiveQueue(out string queueName, out string roomName, out string rejectReason))
        {
            RecordJobOutcome(false, $"Rejected Web job from {remoteIp}: {rejectReason}", "LAN_SERVER_JOB_REJECTED_NOT_ACTIVE");
            return (false, rejectReason);
        }

        headers.TryGetValue("content-type", out string? contentType);
        contentType ??= string.Empty;

        if (contentType.Contains("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            string? boundary = ExtractBoundary(contentType);
            if (string.IsNullOrWhiteSpace(boundary))
            {
                return (false, "Invalid multipart/form-data boundary.");
            }

            if (TryExtractMultipartFile(body, boundary, out string fileName, out byte[] fileBytes))
            {
                if (fileBytes.Length == 0)
                {
                    return (false, "Uploaded file is empty.");
                }

                string ext = Path.GetExtension(fileName).ToLowerInvariant();
                if (_isDryRunEnabled)
                {
                    string dryMsg = $"[DRY RUN] Simulated Web file print '{fileName}' ({fileBytes.Length} bytes) from {remoteIp} -> '{queueName}' ({roomName}).";
                    RecordJobOutcome(true, dryMsg, "LAN_SERVER_DRY_RUN_JOB");
                    return (true, dryMsg);
                }

                (bool ok, string msg) res = ext switch
                {
                    ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" => _dispatcher.PrintImage(queueName, fileName, fileBytes),
                    ".txt" or ".csv" or ".log" => _dispatcher.PrintText(queueName, fileName, Encoding.UTF8.GetString(fileBytes)),
                    ".prn" or ".raw" => _dispatcher.SendRawBytes(queueName, fileName, fileBytes),
                    _ => (false, $"Unsupported file type '{ext}'. Supported: .png, .jpg, .bmp, .txt, .prn, .raw")
                };

                RecordJobOutcome(res.ok, $"{remoteIp} ({fileName}) -> {res.msg}", res.ok ? "LAN_SERVER_WEB_JOB_SENT" : "LAN_SERVER_JOB_FAILED");
                return res;
            }
        }

        // Fallback: plain text form body
        string rawBody = Encoding.UTF8.GetString(body);
        if (rawBody.StartsWith("text=", StringComparison.OrdinalIgnoreCase))
        {
            string text = WebUtility.UrlDecode(rawBody[5..]);
            if (string.IsNullOrWhiteSpace(text))
            {
                return (false, "Text content is empty.");
            }

            if (_isDryRunEnabled)
            {
                string dryMsg = $"[DRY RUN] Simulated Web text print ({text.Length} chars) from {remoteIp} -> '{queueName}'.";
                RecordJobOutcome(true, dryMsg, "LAN_SERVER_DRY_RUN_JOB");
                return (true, dryMsg);
            }

            var res = _dispatcher.PrintText(queueName, $"LAN Web Note ({remoteIp})", text);
            RecordJobOutcome(res.IsSuccess, $"{remoteIp} -> {res.Message}", res.IsSuccess ? "LAN_SERVER_WEB_JOB_SENT" : "LAN_SERVER_JOB_FAILED");
            return res;
        }

        return (false, "No printable file or text payload found.");
    }

    private bool TryGetActiveQueue(out string queueName, out string roomName, out string rejectReason)
    {
        var snap = _getStatusSnapshot();
        if (snap.State != ApplicationState.Active ||
            string.IsNullOrWhiteSpace(snap.ResolvedQueueName) ||
            snap.IsQueueWorkOffline != false)
        {
            queueName = string.Empty;
            roomName = string.Empty;
            rejectReason = $"No active online Canon G2010 printer (Current state: {snap.State}).";
            return false;
        }

        queueName = snap.ResolvedQueueName;
        roomName = snap.RegisteredRoomName ?? "(Unknown Room)";
        rejectReason = string.Empty;
        return true;
    }

    private void RecordJobOutcome(bool isSuccess, string message, string diagnosticCode)
    {
        if (isSuccess)
        {
            Interlocked.Increment(ref _jobsProcessed);
        }
        else
        {
            Interlocked.Increment(ref _jobsRejected);
        }

        lock (_syncRoot)
        {
            _lastJobMessage = message;
        }

        _logger.Log(new DiagnosticLogEntry
        {
            EventType = diagnosticCode,
            DiagnosticCode = diagnosticCode,
            Message = message
        });

        StatusChanged?.Invoke(this, GetStatus());
    }

    private string BuildWebPortalHtml(string? successBanner, string? errorBanner)
    {
        var st = GetStatus();
        var snap = _getStatusSnapshot();
        bool isActive = snap.State == ApplicationState.Active && !string.IsNullOrWhiteSpace(st.ActiveTargetQueue);
        string statusColor = isActive ? "#15803D" : "#B45309";
        string statusText = isActive
            ? $"พร้อมรับงานพิมพ์ — ห้อง: {WebUtility.HtmlEncode(st.ActiveTargetRoom)} | คิว: {WebUtility.HtmlEncode(st.ActiveTargetQueue)}"
            : $"ยังไม่พร้อมพิมพ์ (สถานะ: {WebUtility.HtmlEncode(snap.State.ToString())})";

        string alertHtml = string.Empty;
        if (!string.IsNullOrWhiteSpace(successBanner))
        {
            alertHtml = $"<div style='background:#DCFCE7;color:#166534;padding:12px;border-radius:6px;margin-bottom:14px;'>✅ {WebUtility.HtmlEncode(successBanner)}</div>";
        }
        else if (!string.IsNullOrWhiteSpace(errorBanner))
        {
            alertHtml = $"<div style='background:#FEE2E2;color:#991B1B;padding:12px;border-radius:6px;margin-bottom:14px;'>❌ {WebUtility.HtmlEncode(errorBanner)}</div>";
        }

        var peers = _getPeers?.Invoke() ?? Array.Empty<LanPeerInfo>();
        string peersHtml = peers.Count == 0
            ? "<div style='color:#64748B;font-size:13px;'>ยังไม่มีเครื่องเพื่อนในวง LAN ที่ออนไลน์อยู่</div>"
            : string.Join("", peers.Select(p =>
                $"<div style='padding:6px 0;border-bottom:1px solid #E2E8F0;font-size:13px;'>" +
                $"<b>{WebUtility.HtmlEncode(p.MachineName)}</b> ({WebUtility.HtmlEncode(p.IpAddress)}) — " +
                $"สถานะ: <b>{WebUtility.HtmlEncode(p.PrinterState)}</b> | ห้อง: {WebUtility.HtmlEncode(p.RoomName ?? "-")} " +
                (p.IsPrintServerRunning ? $"| <a href='http://{WebUtility.HtmlEncode(p.IpAddress)}:{p.HttpPortalPort}/'>เปิดหน้าเว็บ</a>" : "") +
                $"</div>"));

        return $@"<!DOCTYPE html>
<html lang='th'>
<head>
<meta charset='utf-8'>
<meta name='viewport' content='width=device-width,initial-scale=1'>
<title>School Printer LAN Server</title>
<style>
body {{ font-family: 'Segoe UI', Tahoma, sans-serif; background:#F1F5F9; color:#0F172A; margin:0; padding:20px; }}
.card {{ max-width:680px; margin:0 auto; background:#fff; border-radius:10px; padding:22px; box-shadow:0 2px 10px rgba(0,0,0,0.08); }}
.badge {{ display:inline-block; background:{statusColor}; color:#fff; padding:6px 12px; border-radius:6px; font-weight:600; margin-bottom:14px; }}
h2 {{ margin-top:0; }}
.box {{ border:1px solid #CBD5E1; border-radius:8px; padding:14px; margin-top:14px; }}
button {{ background:#1D4ED8; color:#fff; border:none; padding:10px 18px; border-radius:6px; cursor:pointer; font-size:14px; font-weight:600; }}
textarea, input[type=file] {{ width:100%; box-sizing:border-box; margin:8px 0 12px 0; }}
</style>
</head>
<body>
<div class='card'>
  <h2>🖨️ School Printer LAN Server</h2>
  <div class='badge'>{statusText}</div>
  {alertHtml}
  <div><b>Raw TCP/IP Port:</b> {st.LocalIpAddress}:{st.RawTcpPort} &nbsp;|&nbsp; <b>Jobs OK:</b> {st.JobsProcessed} &nbsp;|&nbsp; <b>Rejected:</b> {st.JobsRejected}</div>

  <div class='box'>
    <h3>ส่งไฟล์พิมพ์ผ่านเว็บ (รองรับ .png, .jpg, .bmp, .txt, .prn, .raw)</h3>
    <form method='POST' action='/print' enctype='multipart/form-data'>
      <input type='file' name='file' required>
      <button type='submit'>สั่งพิมพ์ไฟล์นี้</button>
    </form>
  </div>

  <div class='box'>
    <h3>พิมพ์ข้อความด่วน (Quick Text Print)</h3>
    <form method='POST' action='/print'>
      <textarea name='text' rows='4' placeholder='พิมพ์ข้อความที่ต้องการสั่งพิมพ์...' required></textarea>
      <button type='submit'>สั่งพิมพ์ข้อความ</button>
    </form>
  </div>

  <div class='box'>
    <h3>🌐 เครื่องเพื่อนในเครือข่าย P2P ({peers.Count} เครื่อง)</h3>
    {peersHtml}
  </div>
</div>
</body>
</html>";
    }

    private static async Task<(string Method, string Path, Dictionary<string, string> Headers, byte[] Body)> ReadHttpRequestAsync(
        NetworkStream stream,
        CancellationToken token)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var bufferMs = new MemoryStream();
        byte[] chunk = new byte[4096];
        int headerEndIndex = -1;

        while (headerEndIndex < 0 && bufferMs.Length < 65536)
        {
            int read = await stream.ReadAsync(chunk, 0, chunk.Length, token).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }
            bufferMs.Write(chunk, 0, read);
            headerEndIndex = FindBytes(bufferMs.GetBuffer(), (int)bufferMs.Length, "\r\n\r\n"u8);
        }

        if (headerEndIndex < 0)
        {
            return (string.Empty, string.Empty, headers, Array.Empty<byte>());
        }

        byte[] allBytes = bufferMs.ToArray();
        string headerText = Encoding.ASCII.GetString(allBytes, 0, headerEndIndex);
        string[] lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
        {
            return (string.Empty, string.Empty, headers, Array.Empty<byte>());
        }

        string[] requestLine = lines[0].Split(' ');
        string method = requestLine.Length > 0 ? requestLine[0] : string.Empty;
        string path = requestLine.Length > 1 ? requestLine[1] : "/";

        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon > 0)
            {
                string key = lines[i][..colon].Trim();
                string val = lines[i][(colon + 1)..].Trim();
                headers[key] = val;
            }
        }

        int bodyStart = headerEndIndex + 4;
        int alreadyReadBody = allBytes.Length - bodyStart;
        int contentLength = headers.TryGetValue("content-length", out string? clStr) && int.TryParse(clStr, out int cl)
            ? Math.Min(cl, MaxPayloadBytes)
            : 0;

        if (contentLength <= 0)
        {
            return (method, path, headers, Array.Empty<byte>());
        }

        byte[] body = new byte[contentLength];
        int copied = Math.Min(alreadyReadBody, contentLength);
        if (copied > 0)
        {
            Buffer.BlockCopy(allBytes, bodyStart, body, 0, copied);
        }

        while (copied < contentLength)
        {
            int read = await stream.ReadAsync(body, copied, contentLength - copied, token).ConfigureAwait(false);
            if (read <= 0)
            {
                break;
            }
            copied += read;
        }

        return (method, path, headers, body);
    }

    private static async Task WriteHttpResponseAsync(
        NetworkStream stream,
        int statusCode,
        string reason,
        string contentType,
        byte[] body,
        CancellationToken token)
    {
        string header = $"HTTP/1.1 {statusCode} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        byte[] headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes, 0, headerBytes.Length, token).ConfigureAwait(false);
        await stream.WriteAsync(body, 0, body.Length, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private static string? ExtractBoundary(string contentType)
    {
        foreach (string part in contentType.Split(';'))
        {
            string trimmed = part.Trim();
            if (trimmed.StartsWith("boundary=", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed[9..].Trim('"');
            }
        }
        return null;
    }

    private static bool TryExtractMultipartFile(byte[] body, string boundary, out string fileName, out byte[] fileBytes)
    {
        fileName = "upload.bin";
        fileBytes = Array.Empty<byte>();

        byte[] boundaryBytes = Encoding.ASCII.GetBytes("--" + boundary);
        int partStart = FindBytes(body, body.Length, boundaryBytes);
        if (partStart < 0)
        {
            return false;
        }

        int partHeaderEnd = FindBytes(body, body.Length, "\r\n\r\n"u8, partStart);
        if (partHeaderEnd < 0)
        {
            return false;
        }

        string partHeaders = Encoding.UTF8.GetString(body, partStart, partHeaderEnd - partStart);
        int fnIdx = partHeaders.IndexOf("filename=\"", StringComparison.OrdinalIgnoreCase);
        if (fnIdx >= 0)
        {
            int fnStart = fnIdx + 10;
            int fnEnd = partHeaders.IndexOf('"', fnStart);
            if (fnEnd > fnStart)
            {
                fileName = Path.GetFileName(partHeaders[fnStart..fnEnd]);
            }
        }

        int dataStart = partHeaderEnd + 4;
        int nextBoundary = FindBytes(body, body.Length, boundaryBytes, dataStart);
        if (nextBoundary < 0)
        {
            return false;
        }

        int dataEnd = nextBoundary;
        if (dataEnd >= 2 && body[dataEnd - 2] == '\r' && body[dataEnd - 1] == '\n')
        {
            dataEnd -= 2;
        }

        int len = Math.Max(0, dataEnd - dataStart);
        fileBytes = new byte[len];
        Buffer.BlockCopy(body, dataStart, fileBytes, 0, len);
        return true;
    }

    private static int FindBytes(byte[] haystack, int length, ReadOnlySpan<byte> needle, int startIndex = 0)
    {
        if (needle.Length == 0 || length < needle.Length)
        {
            return -1;
        }

        for (int i = startIndex; i <= length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }
            if (match)
            {
                return i;
            }
        }
        return -1;
    }

    public void Dispose()
    {
        lock (_syncRoot)
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            StopInternalLocked();
        }
    }
}

