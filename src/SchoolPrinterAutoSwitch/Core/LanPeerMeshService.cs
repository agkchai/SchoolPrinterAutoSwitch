using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace SchoolPrinterAutoSwitch.Core;

/// <summary>
/// Peer-to-Peer (P2P) LAN Discovery &amp; Communication Mesh Service.
/// Every computer running SchoolPrinterAutoSwitch broadcasts its presence and printer readiness
/// over UDP (default port 9185) and listens for other peer computers on the same LAN,
/// enabling any peer to see all available school printers and send print jobs directly.
/// </summary>
public sealed class LanPeerMeshService : IDisposable
{
    private const int DefaultDiscoveryPort = 9185;
    private static readonly TimeSpan PeerExpiryTimeout = TimeSpan.FromSeconds(15);

    private sealed record PeerBeaconPayload(
        string Protocol,
        string PeerId,
        string MachineName,
        string IpAddress,
        int HttpPortalPort,
        int RawTcpPort,
        bool IsPrintServerRunning,
        string PrinterState,
        string? RoomName,
        string? QueueName,
        string? UsbSerial);

    private sealed record PeerChatPacket(
        string Protocol,
        string MessageId,
        string SenderPeerId,
        string SenderMachineName,
        string SenderIpAddress,
        string? TargetPeerId,
        string Content,
        DateTimeOffset TimestampUtc);

    private readonly object _syncRoot = new();
    private readonly Func<CoordinatorStatusSnapshot> _getStatusSnapshot;
    private readonly Func<LanPrintServerStatus> _getServerStatus;
    private readonly Func<string> _getLocalIpAddress;
    private readonly IDiagnosticLogger _logger;
    private readonly ConcurrentDictionary<string, LanPeerInfo> _peers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PeerChatMessage> _chatHistory = new();
    private readonly ConcurrentDictionary<string, byte> _seenMessageIds = new(StringComparer.Ordinal);

    private UdpClient? _udpClient;
    private CancellationTokenSource? _cts;
    private int _discoveryPort;
    private bool _isRunning;
    private bool _isDisposed;

    public string LocalPeerId { get; } = Guid.NewGuid().ToString("N")[..12];

    public event EventHandler<IReadOnlyList<LanPeerInfo>>? PeersChanged;
    public event EventHandler<LanPeerInfo>? PeerCameOnline;
    public event EventHandler<PeerChatMessage>? ChatMessageReceived;

    public LanPeerMeshService(
        Func<CoordinatorStatusSnapshot> getStatusSnapshot,
        Func<LanPrintServerStatus> getServerStatus,
        Func<string> getLocalIpAddress,
        IDiagnosticLogger logger)
    {
        _getStatusSnapshot = getStatusSnapshot ?? throw new ArgumentNullException(nameof(getStatusSnapshot));
        _getServerStatus = getServerStatus ?? throw new ArgumentNullException(nameof(getServerStatus));
        _getLocalIpAddress = getLocalIpAddress ?? throw new ArgumentNullException(nameof(getLocalIpAddress));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool IsRunning
    {
        get { lock (_syncRoot) { return _isRunning; } }
    }

    public int DiscoveryPort
    {
        get { lock (_syncRoot) { return _discoveryPort; } }
    }

    public IReadOnlyList<LanPeerInfo> GetActivePeers()
    {
        PruneExpiredPeers();
        return _peers.Values
            .OrderByDescending(p => string.Equals(p.PrinterState, ApplicationState.Active.ToString(), StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p.RoomName ?? p.MachineName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public (bool IsSuccess, string Message) Start(int discoveryPort = DefaultDiscoveryPort)
    {
        lock (_syncRoot)
        {
            if (_isDisposed)
            {
                return (false, "Peer mesh service is disposed.");
            }
            if (_isRunning)
            {
                return (true, $"P2P Mesh already running on UDP {_discoveryPort}.");
            }

            try
            {
                _udpClient = new UdpClient(AddressFamily.InterNetwork);
                _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _udpClient.EnableBroadcast = true;
                _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, discoveryPort));

                _discoveryPort = ((IPEndPoint)_udpClient.Client.LocalEndPoint!).Port;
                _cts = new CancellationTokenSource();
                _isRunning = true;

                var token = _cts.Token;
                _ = Task.Run(() => ReceiveLoopAsync(token), token);
                _ = Task.Run(() => BroadcastLoopAsync(token), token);
            }
            catch (Exception ex)
            {
                StopInternalLocked();
                return (false, $"Failed to start P2P Mesh: {ex.Message}");
            }
        }

        _logger.Log(new DiagnosticLogEntry
        {
            EventType = "P2P_MESH_STARTED",
            DiagnosticCode = "P2P_MESH_STARTED",
            Message = $"P2P LAN Peer Mesh started on UDP port {_discoveryPort} (PeerId={LocalPeerId})."
        });
        return (true, $"P2P Mesh running on UDP {_discoveryPort}.");
    }

    public void Stop()
    {
        lock (_syncRoot)
        {
            StopInternalLocked();
        }
    }

    public async Task BroadcastBeaconNowAsync(int? targetPortOverride = null)
    {
        UdpClient? client;
        int port;
        lock (_syncRoot)
        {
            client = _udpClient;
            port = targetPortOverride ?? _discoveryPort;
            if (!_isRunning || client is null || port <= 0)
            {
                return;
            }
        }

        try
        {
            var snap = _getStatusSnapshot();
            var srv = _getServerStatus();
            var payload = new PeerBeaconPayload(
                Protocol: "SPAS-P2P-1",
                PeerId: LocalPeerId,
                MachineName: Environment.MachineName,
                IpAddress: _getLocalIpAddress(),
                HttpPortalPort: srv.HttpPortalPort > 0 ? srv.HttpPortalPort : 9180,
                RawTcpPort: srv.RawTcpPort > 0 ? srv.RawTcpPort : 9100,
                IsPrintServerRunning: srv.IsRunning,
                PrinterState: snap.State.ToString(),
                RoomName: snap.RegisteredRoomName,
                QueueName: snap.ResolvedQueueName ?? snap.OwnedQueueName,
                UsbSerial: snap.ConnectedUsbSerial);

            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
            await client.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, port)).ConfigureAwait(false);
        }
        catch
        {
            // Non-fatal: transient network unavailability should never crash the mesh.
        }
    }

    public IReadOnlyList<PeerChatMessage> GetChatHistory()
    {
        lock (_syncRoot)
        {
            return _chatHistory.ToList();
        }
    }

    public async Task<(bool IsSuccess, string Message)> SendChatMessageAsync(LanPeerInfo? targetPeer, string content, int? targetPortOverride = null)
    {
        string trimmed = content?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return (false, "Message cannot be empty.");
        }

        UdpClient? client;
        int port;
        lock (_syncRoot)
        {
            client = _udpClient;
            port = targetPortOverride ?? _discoveryPort;
            if (!_isRunning || client is null || port <= 0)
            {
                return (false, "P2P Mesh is not running.");
            }
        }

        string msgId = Guid.NewGuid().ToString("N")[..16];
        string localIp = _getLocalIpAddress();
        var now = DateTimeOffset.UtcNow;

        var packet = new PeerChatPacket(
            Protocol: "SPAS-CHAT-1",
            MessageId: msgId,
            SenderPeerId: LocalPeerId,
            SenderMachineName: Environment.MachineName,
            SenderIpAddress: localIp,
            TargetPeerId: targetPeer?.PeerId,
            Content: trimmed,
            TimestampUtc: now);

        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(packet));

        try
        {
            // Send directly to target IP if specified, AND/OR broadcast on LAN
            if (targetPeer is not null && IPAddress.TryParse(targetPeer.IpAddress, out var targetIp))
            {
                await client.SendAsync(bytes, bytes.Length, new IPEndPoint(targetIp, port)).ConfigureAwait(false);
            }
            else
            {
                await client.SendAsync(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, port)).ConfigureAwait(false);
            }

            var outgoing = new PeerChatMessage(
                MessageId: msgId,
                SenderPeerId: LocalPeerId,
                SenderMachineName: Environment.MachineName,
                SenderIpAddress: localIp,
                TargetPeerId: targetPeer?.PeerId,
                Content: trimmed,
                TimestampUtc: now,
                IsOutgoing: true);

            AppendChatMessage(outgoing);
            ChatMessageReceived?.Invoke(this, outgoing);
            return (true, "Sent.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to send message: {ex.Message}");
        }
    }

    public void InjectOrProcessBeaconJson(string json, string? remoteIpFallback = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("Protocol", out var protoProp))
            {
                return;
            }

            string? proto = protoProp.GetString();
            if (string.Equals(proto, "SPAS-CHAT-1", StringComparison.Ordinal))
            {
                ProcessIncomingChatJson(json, remoteIpFallback);
                return;
            }

            if (!string.Equals(proto, "SPAS-P2P-1", StringComparison.Ordinal))
            {
                return;
            }

            var payload = JsonSerializer.Deserialize<PeerBeaconPayload>(json);
            if (payload is null ||
                string.IsNullOrWhiteSpace(payload.PeerId) ||
                string.Equals(payload.PeerId, LocalPeerId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string ip = string.IsNullOrWhiteSpace(payload.IpAddress) || payload.IpAddress == "127.0.0.1"
                ? (remoteIpFallback ?? "127.0.0.1")
                : payload.IpAddress;

            var peer = new LanPeerInfo(
                PeerId: payload.PeerId,
                MachineName: payload.MachineName,
                IpAddress: ip,
                HttpPortalPort: payload.HttpPortalPort,
                RawTcpPort: payload.RawTcpPort,
                IsPrintServerRunning: payload.IsPrintServerRunning,
                PrinterState: payload.PrinterState,
                RoomName: payload.RoomName,
                QueueName: payload.QueueName,
                UsbSerial: payload.UsbSerial,
                LastSeenUtc: DateTimeOffset.UtcNow);

            bool isNewPeer = !_peers.ContainsKey(peer.PeerId);
            _peers[peer.PeerId] = peer;
            PeersChanged?.Invoke(this, GetActivePeers());
            if (isNewPeer)
            {
                PeerCameOnline?.Invoke(this, peer);
            }
        }
        catch
        {
        }
    }

    private void ProcessIncomingChatJson(string json, string? remoteIpFallback)
    {
        var packet = JsonSerializer.Deserialize<PeerChatPacket>(json);
        if (packet is null ||
            string.IsNullOrWhiteSpace(packet.MessageId) ||
            string.Equals(packet.SenderPeerId, LocalPeerId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Ignore messages addressed to a specific other peer
        if (!string.IsNullOrWhiteSpace(packet.TargetPeerId) &&
            !string.Equals(packet.TargetPeerId, LocalPeerId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!_seenMessageIds.TryAdd(packet.MessageId, 0))
        {
            return;
        }

        string senderIp = string.IsNullOrWhiteSpace(packet.SenderIpAddress) || packet.SenderIpAddress == "127.0.0.1"
            ? (remoteIpFallback ?? "127.0.0.1")
            : packet.SenderIpAddress;

        var incoming = new PeerChatMessage(
            MessageId: packet.MessageId,
            SenderPeerId: packet.SenderPeerId,
            SenderMachineName: packet.SenderMachineName,
            SenderIpAddress: senderIp,
            TargetPeerId: packet.TargetPeerId,
            Content: packet.Content,
            TimestampUtc: packet.TimestampUtc,
            IsOutgoing: false);

        AppendChatMessage(incoming);
        _logger.Log(new DiagnosticLogEntry
        {
            EventType = "P2P_CHAT_RECEIVED",
            DiagnosticCode = "P2P_CHAT_RECEIVED",
            Message = $"Message from {incoming.SenderMachineName} ({incoming.SenderIpAddress}): {incoming.Content}"
        });
        ChatMessageReceived?.Invoke(this, incoming);
    }

    private void AppendChatMessage(PeerChatMessage msg)
    {
        lock (_syncRoot)
        {
            _chatHistory.Add(msg);
            if (_chatHistory.Count > 200)
            {
                _chatHistory.RemoveRange(0, _chatHistory.Count - 200);
            }
        }
    }

    public async Task<(bool IsSuccess, string Message)> SendTextPrintToPeerAsync(LanPeerInfo peer, string text)
    {
        if (!peer.IsPrintServerRunning)
        {
            return (false, $"Peer '{peer.MachineName}' Print Server is not running.");
        }

        try
        {
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(10) };
            using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("text", text) });
            var resp = await http.PostAsync($"http://{peer.IpAddress}:{peer.HttpPortalPort}/print", content).ConfigureAwait(false);
            return resp.IsSuccessStatusCode
                ? (true, $"Sent text print job to {peer.MachineName} ({peer.IpAddress}).")
                : (false, $"Peer {peer.MachineName} rejected print job (HTTP {(int)resp.StatusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to reach peer {peer.MachineName}: {ex.Message}");
        }
    }

    public async Task<(bool IsSuccess, string Message)> SendFilePrintToPeerAsync(LanPeerInfo peer, string filePath)
    {
        if (!peer.IsPrintServerRunning)
        {
            return (false, $"Peer '{peer.MachineName}' Print Server is not running.");
        }

        if (!File.Exists(filePath))
        {
            return (false, $"File not found: {filePath}");
        }

        try
        {
            byte[] fileBytes = await File.ReadAllBytesAsync(filePath).ConfigureAwait(false);
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(30) };
            using var form = new MultipartFormDataContent();
            using var fileContent = new ByteArrayContent(fileBytes);
            form.Add(fileContent, "file", Path.GetFileName(filePath));

            var resp = await http.PostAsync($"http://{peer.IpAddress}:{peer.HttpPortalPort}/print", form).ConfigureAwait(false);
            return resp.IsSuccessStatusCode
                ? (true, $"Sent '{Path.GetFileName(filePath)}' to {peer.MachineName} ({peer.IpAddress}).")
                : (false, $"Peer {peer.MachineName} rejected file (HTTP {(int)resp.StatusCode}).");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to send file to {peer.MachineName}: {ex.Message}");
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                if (_udpClient is null)
                {
                    break;
                }

                var result = await _udpClient.ReceiveAsync(token).ConfigureAwait(false);
                string json = Encoding.UTF8.GetString(result.Buffer);
                InjectOrProcessBeaconJson(json, result.RemoteEndPoint.Address.ToString());
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
            }
        }
    }

    private async Task BroadcastLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await BroadcastBeaconNowAsync().ConfigureAwait(false);
            if (PruneExpiredPeers())
            {
                PeersChanged?.Invoke(this, GetActivePeers());
            }

            try
            {
                await Task.Delay(3000, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private bool PruneExpiredPeers()
    {
        var cutoff = DateTimeOffset.UtcNow - PeerExpiryTimeout;
        bool removedAny = false;
        foreach (var kvp in _peers)
        {
            if (kvp.Value.LastSeenUtc < cutoff)
            {
                if (_peers.TryRemove(kvp.Key, out _))
                {
                    removedAny = true;
                }
            }
        }
        return removedAny;
    }

    private void StopInternalLocked()
    {
        _isRunning = false;
        try { _cts?.Cancel(); } catch { }
        try { _udpClient?.Close(); } catch { }
        try { _udpClient?.Dispose(); } catch { }
        try { _cts?.Dispose(); } catch { }
        _cts = null;
        _udpClient = null;
        _peers.Clear();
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

