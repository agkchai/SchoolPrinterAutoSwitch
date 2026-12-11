using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using SchoolPrinterAutoSwitch.Core;
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;

namespace SchoolPrinterAutoSwitch.UI;

/// <summary>
/// Modernized Main Status Dashboard Window.
/// Displays at-a-glance printer readiness, prominent printer hero visual,
/// toggle switches for Auto Start / Printer Sharing / Print Server,
/// unified LAN status bar, and dropdown menu for Settings, Logs, About, and Exit.
/// Contains zero direct native P/Invoke calls.
/// </summary>
public partial class MainWindow : Window
{
    private readonly DeviceChangeCoordinator _coordinator;
    private readonly RoomRegistrationService _registrationService;
    private readonly IDiagnosticLogger _logger;
    private readonly LocalizationService _localization;
    private readonly IAutoStartService? _autoStartService;
    private readonly IWindowsPrinterShareService? _shareService;
    private readonly BuiltInLanPrintServer? _lanPrintServer;
    private readonly LanPeerMeshService? _peerMesh;
    private readonly IG2010DriverService? _driverService;

    private SettingsWindow? _settingsWindow;
    private LogWindow? _logWindow;
    private P2pPeersWindow? _peersWindow;
    private string _configuredShareName = "CanonG2010_LAN";
    private bool _suppressAutoStartEvent;
    private bool _suppressShareEvent;
    private bool _suppressServerEvent;
    private int _unreadChatCount;

    public bool AllowCloseToExit { get; set; }

    public MainWindow(
        DeviceChangeCoordinator coordinator,
        RoomRegistrationService registrationService,
        IDiagnosticLogger logger,
        LocalizationService? localization = null,
        IAutoStartService? autoStartService = null,
        IWindowsPrinterShareService? shareService = null,
        BuiltInLanPrintServer? lanPrintServer = null,
        LanPeerMeshService? peerMesh = null,
        IG2010DriverService? driverService = null)
    {
        InitializeComponent();

        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _registrationService = registrationService ?? throw new ArgumentNullException(nameof(registrationService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _localization = localization ?? new LocalizationService(isReadOnlyDryRun: true);
        _autoStartService = autoStartService;
        _shareService = shareService;
        _lanPrintServer = lanPrintServer;
        _peerMesh = peerMesh;
        _driverService = driverService;

        _coordinator.StatusChanged += OnCoordinatorStatusChanged;
        _localization.LanguageChanged += OnLanguageChanged;
        if (_lanPrintServer is not null)
        {
            _lanPrintServer.StatusChanged += OnLanServerStatusChanged;
        }
        if (_peerMesh is not null)
        {
            _peerMesh.PeersChanged += OnPeersChanged;
            _peerMesh.ChatMessageReceived += OnPeerChatReceived;
        }

        Loaded += (_, _) =>
        {
            ApplyStaticLocalization();
            RefreshHeroView(_coordinator.CurrentStatus);
            _ = RefreshServiceAndNetworkBarAsync();
        };
    }

    public void RefreshServiceStatusFromExternal()
    {
        _ = RefreshServiceAndNetworkBarAsync();
    }

    private void OnLanguageChanged(object? sender, AppLanguage language)
    {
        Dispatcher.InvokeAsync(() =>
        {
            ApplyStaticLocalization();
            RefreshHeroView(_coordinator.CurrentStatus);
            _ = RefreshServiceAndNetworkBarAsync();
        });
    }

    private void OnCoordinatorStatusChanged(object? sender, CoordinatorStatusSnapshot snapshot)
    {
        Dispatcher.InvokeAsync(() =>
        {
            RefreshHeroView(snapshot);
            if (snapshot.State is not (ApplicationState.DeviceDetected or ApplicationState.Resolving or ApplicationState.Ready or ApplicationState.Switching))
            {
                _ = RefreshServiceAndNetworkBarAsync();
            }
        });
    }

    private void OnLanServerStatusChanged(object? sender, LanPrintServerStatus status)
    {
        Dispatcher.InvokeAsync(() => _ = RefreshServiceAndNetworkBarAsync());
    }

    private void OnPeersChanged(object? sender, IReadOnlyList<LanPeerInfo> peers)
    {
        Dispatcher.InvokeAsync(() => UpdatePeerCountBadge(peers.Count));
    }

    private void OnPeerChatReceived(object? sender, PeerChatMessage msg)
    {
        if (msg.IsOutgoing)
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            if (_peersWindow is null || !_peersWindow.IsVisible)
            {
                _unreadChatCount++;
                UpdatePeerCountBadge(_peerMesh?.GetActivePeers().Count ?? 0);
            }
        });
    }

    private void UpdatePeerCountBadge(int count)
    {
        string unreadSuffix = _unreadChatCount > 0 ? $" (💬 {_unreadChatCount})" : string.Empty;
        OpenPeersButton.Content = _localization.T(
            $"🌐 P2P : {count} เครื่อง{unreadSuffix}",
            $"🌐 P2P : {count} Peers{unreadSuffix}");
    }

    private void ApplyStaticLocalization()
    {
        Title = "SchoolPrinterAutoSwitch v2.0.0";
        HeaderSubtitleText.Text = _localization.HeaderSubtitle;
        HeaderTaglineText.Text = _localization.HeaderTagline;
        LanguageToggleButton.Content = _localization.LanguageToggleButtonText;
        LanguageToggleButton.ToolTip = _localization.LanguageToggleTooltip;
        MenuDropdownButton.Content = _localization.MenuButtonText;
        MenuSettingsItem.Header = $"⚙ {_localization.MenuSettingsText}";
        MenuPeersItem.Header = $"🌐 {_localization.T("เครือข่าย P2P (เครื่องในวง LAN)", "P2P Network (LAN Peers)")}";
        MenuDriverItem.Header = $"🖨 {_localization.T("ตรวจสอบ/ติดตั้งไดรเวอร์ G2010", "Check / Install G2010 Driver")}";
        MenuLogsItem.Header = $"📄 {_localization.MenuLogsText}";
        MenuAboutItem.Header = $"ℹ {_localization.MenuAboutText}";
        MenuExitItem.Header = $"⏻ {_localization.MenuExitText}";

        HeroPrinterHeaderText.Text = _localization.HeroPrinterTitle;
        CardAutoStartTitleText.Text = _localization.CardAutoStartTitle;
        CardAutoStartDescText.Text = _localization.CardAutoStartDesc;
        CardSharingTitleText.Text = _localization.CardSharingTitle;
        CardSharingDescText.Text = _localization.CardSharingDesc;
        CardServerTitleText.Text = _localization.CardServerTitle;
        CardServerDescText.Text = _localization.CardServerDesc;
        OpenWebPortalButton.Content = _localization.T("เปิดเว็บ", "Web UI");

        NetworkBarTitleText.Text = $"📊 {_localization.NetworkBarTitle}";
        HideToTrayButton.Content = _localization.HideToTrayButtonText;
        ConfirmLiveBindingButton.Content = _localization.ConfirmLiveBindingButtonText;
        ConfirmQueueRebindButton.Content = _localization.ConfirmQueueRebindButtonText;
    }

    private void RefreshHeroView(CoordinatorStatusSnapshot snap)
    {
        // 1. Hero Status Pill & Subtext
        switch (snap.State)
        {
            case ApplicationState.Active:
                HeroStatusPill.Background = new SolidColorBrush(Color.FromRgb(22, 163, 74));
                HeroStatusPillText.Text = $"✓ {_localization.HeroActiveBadge}";
                HeroStatusSubText.Text = _localization.T("ระบบกำลังทำงานปกติ", "System operating normally");
                break;

            case ApplicationState.DeviceDetected:
            case ApplicationState.Resolving:
            case ApplicationState.Ready:
            case ApplicationState.Switching:
                HeroStatusPill.Background = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                HeroStatusPillText.Text = _localization.T("⏳ กำลังตรวจสอบ", "⏳ Checking...");
                HeroStatusSubText.Text = _localization.T("กรุณารอสักครู่ก่อนสั่งพิมพ์", "Please wait before printing");
                break;

            case ApplicationState.UnknownDevice:
                HeroStatusPill.Background = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                HeroStatusPillText.Text = $"⚠ {_localization.HeroActionBadge}";
                HeroStatusSubText.Text = _localization.T("กรุณาลงทะเบียนหรือยืนยันห้องเรียน", "Please register or confirm room");
                break;

            case ApplicationState.MultipleDevicesBlocked:
            case ApplicationState.IdentityUnresolved:
            case ApplicationState.SwitchFailed:
            case ApplicationState.Paused:
                HeroStatusPill.Background = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                HeroStatusPillText.Text = $"✕ {_localization.HeroBlockedBadge}";
                HeroStatusSubText.Text = snap.DetailMessage;
                break;

            default:
                HeroStatusPill.Background = new SolidColorBrush(Color.FromRgb(100, 116, 139));
                HeroStatusPillText.Text = $"○ {_localization.HeroWaitingBadge}";
                HeroStatusSubText.Text = _localization.T("กรุณาเสียบสาย USB เครื่องพิมพ์", "Connect Canon G2010 USB cable");
                break;
        }

        // 2. Printer Summary Card
        bool isConnected = snap.PresentPhysicalRootCount > 0;
        string displayQueue = snap.ResolvedQueueName
            ?? snap.OwnedQueueName
            ?? snap.CurrentWindowsDefaultPrinter
            ?? "Canon PIXMA G2010";
        HeroPrinterNameText.Text = displayQueue;

        if (snap.State == ApplicationState.Active)
        {
            HeroConnectedBadge.Background = new SolidColorBrush(Color.FromRgb(220, 252, 231));
            HeroConnectedBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(21, 128, 61));
            HeroConnectedBadgeText.Text = $"✓ {_localization.HeroConnectedPill}";
        }
        else if (isConnected)
        {
            HeroConnectedBadge.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
            HeroConnectedBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
            HeroConnectedBadgeText.Text = $"● {_localization.HeroConnectedPill}";
        }
        else
        {
            HeroConnectedBadge.Background = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            HeroConnectedBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
            HeroConnectedBadgeText.Text = $"○ {_localization.HeroDisconnectedPill}";
        }

        string portSuffix = string.IsNullOrWhiteSpace(snap.ResolvedUsbPort) ? string.Empty : $" ({snap.ResolvedUsbPort})";
        HeroUsbText.Text = $"🔌 {_localization.HeroConnectionUsb}{portSuffix}";
        HeroRoomText.Text = $"🏫 {_localization.HeroRoomLabel} {snap.RegisteredRoomName ?? _localization.T("(ยังไม่ได้ลงทะเบียน)", "(Unregistered)")}";
        HeroSerialText.Text = $"🖨 {_localization.HeroSerialLabel} {snap.ConnectedUsbSerial ?? "-"}";

        // Contextual 1-Click Confirm Buttons
        ConfirmLiveBindingButton.Visibility =
            snap.State == ApplicationState.UnknownDevice &&
            snap.RegistrationVerificationStatus == VerificationStatus.UnverifiedOffline
                ? Visibility.Visible
                : Visibility.Collapsed;

        ConfirmQueueRebindButton.Visibility =
            !string.IsNullOrWhiteSpace(snap.PendingDriftNewQueueName)
                ? Visibility.Visible
                : Visibility.Collapsed;

        // Footer
        string modeText = snap.State == ApplicationState.Paused
            ? _localization.FooterPausedMode
            : _localization.FooterAutoMode;
        FooterLeftText.Text = $"● {modeText}  |  {_localization.T("อัปเดตล่าสุด", "Updated")} : {snap.TimestampUtc.ToLocalTime():dd/MM/yyyy HH:mm:ss}";
        FooterRightStateText.Text = snap.State == ApplicationState.Active
            ? _localization.HeroActiveBadge
            : snap.State.ToString();
    }

    private async Task RefreshServiceAndNetworkBarAsync()
    {
        var snap = _coordinator.CurrentStatus;
        string? targetQueue = snap.ResolvedQueueName ?? snap.OwnedQueueName ?? snap.CurrentWindowsDefaultPrinter;

        var data = await Task.Run(() =>
        {
            bool autoStart = _autoStartService?.IsAutoStartEnabled() ?? false;
            string lanIp = _shareService?.GetLocalLanIpAddress() ?? "127.0.0.1";
            PrinterShareStatus? shareStatus = (!string.IsNullOrWhiteSpace(targetQueue) && _shareService is not null)
                ? _shareService.GetShareStatus(targetQueue)
                : null;
            LanPrintServerStatus? serverStatus = _lanPrintServer?.GetStatus();
            return (autoStart, lanIp, shareStatus, serverStatus);
        });

        await Dispatcher.InvokeAsync(() =>
        {
            _suppressAutoStartEvent = true;
            AutoStartToggle.IsChecked = data.autoStart;
            _suppressAutoStartEvent = false;

            bool isShared = data.shareStatus is { IsSuccess: true, IsShared: true };
            if (isShared && !string.IsNullOrWhiteSpace(data.shareStatus?.ShareName))
            {
                _configuredShareName = data.shareStatus.ShareName;
            }

            _suppressShareEvent = true;
            WindowsShareToggle.IsChecked = isShared;
            _suppressShareEvent = false;

            bool isServerRunning = data.serverStatus?.IsRunning ?? false;
            _suppressServerEvent = true;
            LanServerToggle.IsChecked = isServerRunning;
            _suppressServerEvent = false;
            OpenWebPortalButton.Visibility = isServerRunning ? Visibility.Visible : Visibility.Collapsed;

            string rawPortText = isServerRunning ? $"{data.serverStatus!.RawTcpPort} / Web:{data.serverStatus.HttpPortalPort}" : "9100 (Off)";
            string shareText = isShared && !string.IsNullOrWhiteSpace(data.shareStatus?.UncPath)
                ? data.shareStatus.UncPath
                : _localization.T("ยังไม่ได้แชร์", "Not shared");

            NetworkBarDetailsText.Text = $"IP : {data.lanIp}   |   Port : {rawPortText}   |   Share : {shareText}";
            UpdatePeerCountBadge(_peerMesh?.GetActivePeers().Count ?? 0);

            bool hasLan = !string.Equals(data.lanIp, "127.0.0.1", StringComparison.Ordinal);
            if (hasLan)
            {
                LanBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(220, 252, 231));
                LanBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(21, 128, 61));
                LanBadgeText.Text = $"● {_localization.NetworkLanOkBadge}";
            }
            else
            {
                LanBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
                LanBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
                LanBadgeText.Text = $"● {_localization.NetworkLanOfflineBadge}";
            }
        });
    }

    private void OnMenuButtonClick(object sender, RoutedEventArgs e)
    {
        if (MenuDropdownButton.ContextMenu is null)
        {
            return;
        }
        MenuDropdownButton.ContextMenu.PlacementTarget = MenuDropdownButton;
        MenuDropdownButton.ContextMenu.Placement = PlacementMode.Bottom;
        MenuDropdownButton.ContextMenu.IsOpen = true;
    }

    private void OnToggleLanguageClick(object sender, RoutedEventArgs e) => _localization.ToggleLanguage();

    private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_settingsWindow is not null && _settingsWindow.IsVisible)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(
            _coordinator,
            _registrationService,
            _localization,
            () => _configuredShareName,
            newName => _configuredShareName = newName,
            _driverService)
        {
            Owner = this
        };
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private async void OnCheckDriverFromMenuClick(object sender, RoutedEventArgs e)
    {
        if (_driverService is null)
        {
            return;
        }

        var st = await Task.Run(() => _driverService.CheckDriverStatus());
        if (st.IsInstalled)
        {
            string ver = string.IsNullOrWhiteSpace(st.InstalledVersion) ? "N/A" : st.InstalledVersion;
            MessageBox.Show(
                this,
                _localization.T(
                    $"พบไดรเวอร์ Canon G2010 ติดตั้งอยู่ในเครื่องแล้ว\n\nชื่อไดรเวอร์: {st.InstalledDriverName}\nเวอร์ชั่น: {ver}",
                    $"Canon G2010 driver is already installed.\n\nDriver: {st.InstalledDriverName}\nVersion: {ver}"),
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        string prompt = st.HasBundledInstaller
            ? _localization.T(
                "ยังไม่พบไดรเวอร์ Canon G2010 ในเครื่องนี้\n\nพบไฟล์ติดตั้ง win-g2010-1_3-n_mcd.exe ในชุดโปรแกรม ต้องการเปิดติดตั้งทันทีหรือไม่?",
                "Canon G2010 driver is not installed on this PC.\n\nBundled installer win-g2010-1_3-n_mcd.exe was found. Launch installer now?")
            : _localization.T(
                $"ยังไม่พบไดรเวอร์ Canon G2010 ในเครื่องนี้\n\nต้องการเปิดหน้าเว็บ Canon Thailand ({st.OfficialDownloadUrl}) เพื่อดาวน์โหลดไฟล์ win-g2010-1_3-n_mcd.exe หรือไม่?",
                $"Canon G2010 driver is not installed on this PC.\n\nOpen Canon Thailand ({st.OfficialDownloadUrl}) to download win-g2010-1_3-n_mcd.exe?");

        var ask = MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ask == MessageBoxResult.Yes)
        {
            var (ok, msg) = _driverService.LaunchBundledOrOpenDownloadPage();
            if (!ok)
            {
                MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e)
    {
        if (_logWindow is not null && _logWindow.IsVisible)
        {
            _logWindow.Activate();
            return;
        }

        _logWindow = new LogWindow(_coordinator, _logger, _localization)
        {
            Owner = this
        };
        _logWindow.Closed += (_, _) => _logWindow = null;
        _logWindow.Show();
    }

    private void OnOpenPeersClick(object sender, RoutedEventArgs e)
    {
        if (_peerMesh is null)
        {
            return;
        }

        _unreadChatCount = 0;
        UpdatePeerCountBadge(_peerMesh.GetActivePeers().Count);

        if (_peersWindow is not null && _peersWindow.IsVisible)
        {
            _peersWindow.Activate();
            return;
        }

        _peersWindow = new P2pPeersWindow(
            _peerMesh,
            _localization,
            () => _shareService?.GetLocalLanIpAddress() ?? "127.0.0.1")
        {
            Owner = this
        };
        _peersWindow.Closed += (_, _) => _peersWindow = null;
        _peersWindow.Show();
    }

    private void OnOpenAboutClick(object sender, RoutedEventArgs e)
    {
        string aboutMsg = _localization.T(
            "SchoolPrinterAutoSwitch v2.0.0\n" +
            "อัปเดตล่าสุด: 11/12/2569 (2026-12-11)\n" +
            "ระบบจัดการและสลับเครื่องพิมพ์ Canon PIXMA G2010 อัตโนมัติสำหรับโรงเรียน\n\n" +
            "【ประวัติการอัปเดตและความสามารถทั้งหมดในเวอร์ชั่น 2.0.0】\n" +
            "1. สลับเครื่องพิมพ์อัตโนมัติ (ไม่ล็อกพอร์ต USB)\n" +
            "   • ยืนยันตัวตนจาก Hardware USB Serial Number จริง ย้ายช่องเสียบ USB ได้อิสระ\n" +
            "   • ป้องกันการสลับผิดคิว (Fail-Closed, ตรวจ WorkOffline และชื่อคิวเปลี่ยน)\n\n" +
            "2. ทำงานเบื้องหลังอัตโนมัติ (Auto Start & System Tray)\n" +
            "   • เปิดพร้อม Windows อัตโนมัติแบบซ่อนลงถาดระบบ (--minimized)\n" +
            "   • ควบคุมทุกฟังก์ชันได้จากไอคอน System Tray และสวิตช์หน้าหลัก\n\n" +
            "3. ระบบ Printer Server ในวง LAN (ครบทั้ง 2 รูปแบบ)\n" +
            "   • Windows Printer Sharing: เปิด/ปิดแชร์ผ่านเมนูโปรแกรม (\\\\IP\\ShareName)\n" +
            "   • Built-in Print Server: รองรับ Raw TCP Port 9100 และหน้าเว็บ http://IP:9180\n\n" +
            "4. เครือข่าย P2P และแชทภายในโรงเรียน (สไตล์ QQ Messenger)\n" +
            "   • สแกนหาเครื่องเพื่อนในวง LAN อัตโนมัติ (UDP Port 9185)\n" +
            "   • ส่งข้อความขอพิมพ์งานด่วน / ตอบกลับด่วน พร้อมแจ้งเตือน Popup มุมขวาล่าง\n" +
            "   • ส่งไฟล์รูปภาพ/ข้อความสั่งพิมพ์ข้ามเครื่องแบบ P2P ได้ทันที\n\n" +
            "5. ระบบตรวจสอบและติดตั้งไดรเวอร์ Canon G2010\n" +
            "   • ตรวจสอบเวอร์ชั่นไดรเวอร์ในเครื่องอัตโนมัติ\n" +
            "   • รองรับไฟล์ติดตั้ง win-g2010-1_3-n_mcd.exe ในชุดติดตั้งและลิงก์ Canon Thailand\n\n" +
            "6. หน้าตาโปรแกรมโฉมใหม่ (Modern UI v2.0.0)\n" +
            "   • แสดงสถานะพร้อมใช้งานแบบ At-a-Glance พร้อมภาพเครื่องพิมพ์และแถบ LAN รวม\n" +
            "   • แยกหน้าต่างตั้งค่าเริ่มต้น (ทะเบียนห้องเรียน), เครือข่าย P2P และ LOG ชัดเจน\n" +
            "   • รองรับภาษาไทย / English แบบเรียลไทม์",
            "SchoolPrinterAutoSwitch v2.0.0\n" +
            "Last Updated: 2026-12-11\n" +
            "Automatic Canon PIXMA G2010 Printer Management System for Schools\n\n" +
            "[What's New & Full Feature Summary in v2.0.0]\n" +
            "1. Automatic Switching (USB-Port Independent)\n" +
            "   • Verified via genuine Hardware USB Serial Number; works on any USB port\n" +
            "   • Fail-closed safety against WorkOffline, multi-printer, and queue drift\n\n" +
            "2. Background Auto-Start & System Tray\n" +
            "   • Launches minimized to System Tray automatically on Windows login\n\n" +
            "3. Dual LAN Printer Server\n" +
            "   • Windows Printer Sharing (\\\\IP\\ShareName) controlled from the app\n" +
            "   • Built-in Print Server: Raw TCP Port 9100 + Web Portal http://IP:9180\n\n" +
            "4. School P2P Mesh & QQ-Style LAN Messenger\n" +
            "   • Automatic LAN peer discovery (UDP Port 9185) and remote P2P printing\n" +
            "   • Instant messaging with quick-reply presets and Tray popup alerts\n\n" +
            "5. Canon G2010 Driver Version Checker & Installer\n" +
            "   • Detects installed G2010 driver version and launches bundled win-g2010-1_3-n_mcd.exe\n\n" +
            "6. Modern UI v2.0.0\n" +
            "   • At-a-glance hero printer dashboard, toggle switches, unified LAN bar\n" +
            "   • Dedicated Settings, P2P Messenger, and Diagnostics LOG windows (TH/EN)");

        MessageBox.Show(this, aboutMsg, _localization.MenuAboutText, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnExitApplicationClick(object sender, RoutedEventArgs e)
    {
        AllowCloseToExit = true;
        System.Windows.Application.Current.Shutdown();
    }

    private void OnHideToTrayClick(object sender, RoutedEventArgs e) => Hide();

    private async void OnAutoStartCheckedChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressAutoStartEvent || _autoStartService is null)
        {
            return;
        }

        bool enable = AutoStartToggle.IsChecked == true;
        var (ok, msg) = await Task.Run(() => _autoStartService.SetAutoStartEnabled(enable));
        if (!ok)
        {
            _suppressAutoStartEvent = true;
            AutoStartToggle.IsChecked = _autoStartService.IsAutoStartEnabled();
            _suppressAutoStartEvent = false;
            MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnWindowsShareToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressShareEvent || _shareService is null)
        {
            return;
        }

        var snap = _coordinator.CurrentStatus;
        string? targetQueue = snap.ResolvedQueueName ?? snap.OwnedQueueName ?? snap.CurrentWindowsDefaultPrinter;
        bool enableShare = WindowsShareToggle.IsChecked == true;

        if (string.IsNullOrWhiteSpace(targetQueue))
        {
            _suppressShareEvent = true;
            WindowsShareToggle.IsChecked = false;
            _suppressShareEvent = false;
            MessageBox.Show(
                this,
                _localization.T("กรุณาเชื่อมต่อเครื่องพิมพ์หรือเลือกคิวที่ต้องการแชร์ก่อน", "Please connect a printer or ensure a queue is available first."),
                Title,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        WindowsShareToggle.IsEnabled = false;
        try
        {
            var (ok, _, msg) = await Task.Run(() => _shareService.SetPrinterShared(targetQueue, enableShare, _configuredShareName));
            await RefreshServiceAndNetworkBarAsync();
            if (!ok)
            {
                MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            WindowsShareToggle.IsEnabled = true;
        }
    }

    private void OnLanServerToggled(object sender, RoutedEventArgs e)
    {
        if (_suppressServerEvent || _lanPrintServer is null)
        {
            return;
        }

        bool enable = LanServerToggle.IsChecked == true;
        if (enable)
        {
            var (ok, msg) = _lanPrintServer.Start();
            if (!ok)
            {
                _suppressServerEvent = true;
                LanServerToggle.IsChecked = false;
                _suppressServerEvent = false;
                MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        else
        {
            _lanPrintServer.Stop();
        }
    }

    private void OnOpenWebPortalClick(object sender, RoutedEventArgs e)
    {
        if (_lanPrintServer is null)
        {
            return;
        }

        var status = _lanPrintServer.GetStatus();
        if (!status.IsRunning)
        {
            return;
        }

        string url = $"http://127.0.0.1:{status.HttpPortalPort}/";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void OnConfirmLiveBindingClick(object sender, RoutedEventArgs e)
    {
        var snap = _coordinator.CurrentStatus;
        if (string.IsNullOrWhiteSpace(snap.ConnectedUsbSerial) ||
            string.IsNullOrWhiteSpace(snap.ResolvedQueueName))
        {
            return;
        }

        _registrationService.ConfirmLiveVerification(
            snap.ConnectedUsbSerial,
            snap.ResolvedQueueName,
            snap.ResolvedUsbPort ?? string.Empty,
            snap.ConnectedContainerId);
    }

    private void OnConfirmQueueRebindClick(object sender, RoutedEventArgs e)
    {
        var snap = _coordinator.CurrentStatus;
        if (string.IsNullOrWhiteSpace(snap.ConnectedUsbSerial) ||
            string.IsNullOrWhiteSpace(snap.PendingDriftNewQueueName))
        {
            return;
        }

        var confirm = MessageBox.Show(
            this,
            _localization.T(
                $"ต้องการอัปเดตคิวเครื่องพิมพ์ของห้อง '{snap.RegisteredRoomName}' (ซีเรียล {snap.ConnectedUsbSerial}) จาก '{snap.OwnedQueueName}' เป็น '{snap.PendingDriftNewQueueName}' ใช่หรือไม่?",
                $"Update registered queue for room '{snap.RegisteredRoomName}' (Serial {snap.ConnectedUsbSerial}) from '{snap.OwnedQueueName}' to '{snap.PendingDriftNewQueueName}'?"),
            _localization.T("ยืนยันการเปลี่ยนชื่อคิวเครื่องพิมพ์", "Confirm Queue Rebinding"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        _registrationService.ConfirmQueueRebinding(
            snap.ConnectedUsbSerial,
            snap.PendingDriftNewQueueName,
            snap.ResolvedUsbPort ?? string.Empty);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowCloseToExit)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _coordinator.StatusChanged -= OnCoordinatorStatusChanged;
        _localization.LanguageChanged -= OnLanguageChanged;
        if (_lanPrintServer is not null)
        {
            _lanPrintServer.StatusChanged -= OnLanServerStatusChanged;
        }
        if (_peerMesh is not null)
        {
            _peerMesh.PeersChanged -= OnPeersChanged;
            _peerMesh.ChatMessageReceived -= OnPeerChatReceived;
        }
        _settingsWindow?.Close();
        _logWindow?.Close();
        _peersWindow?.Close();
        base.OnClosing(e);
    }
}
