using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolPrinterAutoSwitch.Core;
using Key = System.Windows.Input.Key;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace SchoolPrinterAutoSwitch.UI;

/// <summary>
/// Displays all peer computers discovered via P2P UDP broadcast on the school LAN,
/// allows sending print jobs directly, and provides QQ-Messenger-style LAN instant chat.
/// </summary>
public partial class P2pPeersWindow : Window
{
    private readonly LanPeerMeshService _peerMesh;
    private readonly LocalizationService _localization;
    private readonly Func<string> _getLocalIp;
    private IReadOnlyList<LanPeerInfo> _currentPeers = Array.Empty<LanPeerInfo>();

    public P2pPeersWindow(
        LanPeerMeshService peerMesh,
        LocalizationService localization,
        Func<string> getLocalIp)
    {
        InitializeComponent();
        _peerMesh = peerMesh;
        _localization = localization;
        _getLocalIp = getLocalIp;

        _peerMesh.PeersChanged += OnPeersChanged;
        _peerMesh.ChatMessageReceived += OnChatMessageReceived;
        _localization.LanguageChanged += OnLanguageChanged;

        Loaded += (_, _) =>
        {
            ApplyLocalization();
            RefreshPeersList(_peerMesh.GetActivePeers());
            RefreshChatHistory();
            _ = _peerMesh.BroadcastBeaconNowAsync();
        };

        Closed += (_, _) =>
        {
            _peerMesh.PeersChanged -= OnPeersChanged;
            _peerMesh.ChatMessageReceived -= OnChatMessageReceived;
            _localization.LanguageChanged -= OnLanguageChanged;
        };
    }

    private void OnLanguageChanged(object? sender, AppLanguage e) => Dispatcher.InvokeAsync(ApplyLocalization);

    private void OnPeersChanged(object? sender, IReadOnlyList<LanPeerInfo> peers) =>
        Dispatcher.InvokeAsync(() => RefreshPeersList(peers));

    private void OnChatMessageReceived(object? sender, PeerChatMessage msg) =>
        Dispatcher.InvokeAsync(RefreshChatHistory);

    private void ApplyLocalization()
    {
        Title = _localization.T("เครือข่าย P2P & แชทภายในโรงเรียน — LAN Messenger", "School P2P Mesh & LAN Messenger");
        P2pHeaderTitle.Text = _localization.T(
            "เครือข่าย P2P ภายในโรงเรียน (ค้นหาเครื่องพิมพ์ & แชทแบบ QQ Messenger)",
            "School P2P Mesh (LAN Printer Discovery & Instant Messenger)");
        P2pLocalInfoText.Text = _localization.T(
            $"เครื่องนี้: {Environment.MachineName} ({_getLocalIp()}) | Peer ID: {_peerMesh.LocalPeerId} | UDP Port: {_peerMesh.DiscoveryPort}",
            $"This PC: {Environment.MachineName} ({_getLocalIp()}) | Peer ID: {_peerMesh.LocalPeerId} | UDP Port: {_peerMesh.DiscoveryPort}");
        ScanPeersBtn.Content = _localization.T("🔍 สแกนหาเครื่องในวง LAN", "🔍 Scan LAN Peers");
        ActionHeaderText.Text = _localization.T("สั่งพิมพ์ไปยังเครื่องที่เลือก (P2P Direct Print)", "Send Print Job to Selected Peer (P2P)");
        SendTextBtn.Content = _localization.T("สั่งพิมพ์ข้อความ", "Print Text");
        SendFileBtn.Content = _localization.T("📄 เลือกไฟล์สั่งพิมพ์", "📄 Print File");
        OpenPeerWebBtn.Content = _localization.T("🌐 เปิดหน้าเว็บเครื่องนี้", "🌐 Open Web Portal");

        ChatHeaderText.Text = _localization.T("💬 แชทสื่อสารภายในวง LAN (QQ Messenger)", "💬 LAN Instant Messenger (QQ-Style)");
        QuickUrgentBtn.Content = _localization.T("🙏 ขอพิมพ์งานด่วน", "🙏 Urgent Print Request");
        QuickReadyBtn.Content = _localization.T("✅ พร้อมพิมพ์แล้ว", "✅ Printer Ready");
        QuickBusyBtn.Content = _localization.T("⏳ รอสักครู่ กำลังใช้งาน", "⏳ Busy, Please Wait");
        SendChatBtn.Content = _localization.T("ส่งข้อความ 💬", "Send 💬");
        UpdateChatTargetLabel();
    }

    private void RefreshPeersList(IReadOnlyList<LanPeerInfo> peers)
    {
        _currentPeers = peers;
        PeerCountText.Text = _localization.T($"พบเครื่องเพื่อนในวง LAN: {peers.Count} เครื่อง", $"Discovered LAN Peers: {peers.Count}");
        PeersListBox.ItemsSource = peers.Select(p =>
        {
            string srv = p.IsPrintServerRunning ? "Server:ON" : "Server:OFF";
            string room = string.IsNullOrWhiteSpace(p.RoomName) ? "-" : p.RoomName;
            string queue = string.IsNullOrWhiteSpace(p.QueueName) ? "-" : p.QueueName;
            return $"[{p.PrinterState}] {p.MachineName} ({p.IpAddress}:{p.HttpPortalPort}) | Room: {room} | Queue: {queue} | {srv}";
        }).ToList();
        UpdateChatTargetLabel();
    }

    private void RefreshChatHistory()
    {
        var messages = _peerMesh.GetChatHistory();
        ChatHistoryListBox.ItemsSource = messages.Select(m =>
        {
            string who = m.IsOutgoing
                ? _localization.T("เรา", "Me")
                : $"{m.SenderMachineName}";
            string targetNote = m.IsOutgoing && !string.IsNullOrWhiteSpace(m.TargetPeerId) ? " (Direct)" : string.Empty;
            return $"[{m.TimestampUtc.ToLocalTime():HH:mm:ss}] {who}{targetNote}: {m.Content}";
        }).ToList();

        if (ChatHistoryListBox.Items.Count > 0)
        {
            ChatHistoryListBox.ScrollIntoView(ChatHistoryListBox.Items[^1]);
        }
    }

    private LanPeerInfo? GetSelectedPeer()
    {
        int idx = PeersListBox.SelectedIndex;
        return idx >= 0 && idx < _currentPeers.Count ? _currentPeers[idx] : null;
    }

    private void UpdateChatTargetLabel()
    {
        var peer = GetSelectedPeer();
        ChatTargetText.Text = peer is null
            ? _localization.T("ผู้รับ: ทุกคนในวง LAN (Broadcast) — หรือคลิกเลือกเครื่องด้านซ้าย", "To: Everyone on LAN (Broadcast) — or select a peer on the left")
            : _localization.T($"ผู้รับ: {peer.MachineName} ({peer.IpAddress})", $"To: {peer.MachineName} ({peer.IpAddress})");
    }

    private void OnPeerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var peer = GetSelectedPeer();
        PeerActionStatusText.Text = peer is null ? string.Empty : $"{peer.MachineName} ({peer.IpAddress})";
        UpdateChatTargetLabel();
    }

    private void OnScanNowClick(object sender, RoutedEventArgs e)
    {
        _ = _peerMesh.BroadcastBeaconNowAsync();
        RefreshPeersList(_peerMesh.GetActivePeers());
    }

    private async Task SendChatAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var peer = GetSelectedPeer();
        var (ok, msg) = await _peerMesh.SendChatMessageAsync(peer, text);
        if (!ok)
        {
            MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnSendChatClick(object sender, RoutedEventArgs e)
    {
        string text = ChatInputTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        ChatInputTextBox.Clear();
        await SendChatAsync(text);
    }

    private async void OnChatInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            string text = ChatInputTextBox.Text.Trim();
            if (!string.IsNullOrWhiteSpace(text))
            {
                ChatInputTextBox.Clear();
                await SendChatAsync(text);
            }
        }
    }

    private async void OnQuickUrgentClick(object sender, RoutedEventArgs e) =>
        await SendChatAsync(_localization.T("ขออนุญาตเชื่อมต่อเครื่องพิมพ์เพื่อพิมพ์งานด่วนครับ", "Requesting to connect to the printer for an urgent print job."));

    private async void OnQuickReadyClick(object sender, RoutedEventArgs e) =>
        await SendChatAsync(_localization.T("เปิดเครื่องพิมพ์พร้อมให้สั่งพิมพ์แล้วครับ", "Printer is connected and ready for your print job."));

    private async void OnQuickBusyClick(object sender, RoutedEventArgs e) =>
        await SendChatAsync(_localization.T("รอสักครู่นะครับ กำลังใช้งานเครื่องพิมพ์อยู่", "Please wait a moment, the printer is currently in use."));

    private async void OnSendTextClick(object sender, RoutedEventArgs e)
    {
        var peer = GetSelectedPeer();
        if (peer is null)
        {
            MessageBox.Show(this, _localization.T("กรุณาเลือกเครื่องปลายทางก่อน", "Please select a peer computer first."), Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string text = QuickTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        SendTextBtn.IsEnabled = false;
        try
        {
            var (ok, msg) = await _peerMesh.SendTextPrintToPeerAsync(peer, text);
            PeerActionStatusText.Text = msg;
            if (!ok)
            {
                MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            SendTextBtn.IsEnabled = true;
        }
    }

    private async void OnSendFileClick(object sender, RoutedEventArgs e)
    {
        var peer = GetSelectedPeer();
        if (peer is null)
        {
            MessageBox.Show(this, _localization.T("กรุณาเลือกเครื่องปลายทางก่อน", "Please select a peer computer first."), Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Printable Files (*.png;*.jpg;*.jpeg;*.bmp;*.txt;*.prn;*.raw)|*.png;*.jpg;*.jpeg;*.bmp;*.txt;*.prn;*.raw|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) != true)
        {
            return;
        }

        SendFileBtn.IsEnabled = false;
        try
        {
            var (ok, msg) = await _peerMesh.SendFilePrintToPeerAsync(peer, dlg.FileName);
            PeerActionStatusText.Text = msg;
            if (!ok)
            {
                MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            SendFileBtn.IsEnabled = true;
        }
    }

    private void OnOpenPeerWebClick(object sender, RoutedEventArgs e)
    {
        var peer = GetSelectedPeer();
        if (peer is null)
        {
            return;
        }

        if (!peer.IsPrintServerRunning)
        {
            MessageBox.Show(this, _localization.T("เครื่องนี้ยังไม่ได้เปิด Print Server", "This peer's Print Server is not running."), Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Process.Start(new ProcessStartInfo($"http://{peer.IpAddress}:{peer.HttpPortalPort}/") { UseShellExecute = true });
    }
}
