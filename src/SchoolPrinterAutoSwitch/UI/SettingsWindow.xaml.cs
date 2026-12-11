using System.Windows;
using System.Windows.Controls;
using SchoolPrinterAutoSwitch.Core;
using MessageBox = System.Windows.MessageBox;

namespace SchoolPrinterAutoSwitch.UI;

/// <summary>
/// Settings &amp; Room Registration Window (moved out of the simplified MainWindow).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly DeviceChangeCoordinator _coordinator;
    private readonly RoomRegistrationService _registrationService;
    private readonly LocalizationService _localization;
    private readonly Func<string> _getShareName;
    private readonly Action<string> _setShareName;
    private readonly IG2010DriverService? _driverService;

    private IReadOnlyList<DiscoveredPrinterCandidate> _currentCandidates = Array.Empty<DiscoveredPrinterCandidate>();
    private IReadOnlyList<PrinterRegistration> _currentRegistrations = Array.Empty<PrinterRegistration>();
    private CancellationTokenSource? _discoveryCts;
    private long _uiDiscoveryVersion;
    private bool _hasCustomFeedback;

    public SettingsWindow(
        DeviceChangeCoordinator coordinator,
        RoomRegistrationService registrationService,
        LocalizationService localization,
        Func<string> getShareName,
        Action<string> setShareName,
        IG2010DriverService? driverService = null)
    {
        InitializeComponent();

        _coordinator = coordinator;
        _registrationService = registrationService;
        _localization = localization;
        _getShareName = getShareName;
        _setShareName = setShareName;
        _driverService = driverService;

        _coordinator.StatusChanged += OnCoordinatorStatusChanged;
        _registrationService.ConfigurationChanged += OnConfigurationChanged;
        _localization.LanguageChanged += OnLanguageChanged;

        Loaded += (_, _) =>
        {
            ShareNameInputBox.Text = _getShareName();
            ApplyLocalization();
            RefreshRegistrationsList();
            _ = RefreshCandidatesInBackgroundAsync();
            _ = RefreshDriverStatusAsync();
        };

        Closed += (_, _) =>
        {
            _coordinator.StatusChanged -= OnCoordinatorStatusChanged;
            _registrationService.ConfigurationChanged -= OnConfigurationChanged;
            _localization.LanguageChanged -= OnLanguageChanged;
            _discoveryCts?.Cancel();
            _discoveryCts?.Dispose();
        };
    }

    private void OnLanguageChanged(object? sender, AppLanguage e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            ApplyLocalization();
            RenderCandidatesList();
            RefreshRegistrationsList();
        });
    }

    private void OnCoordinatorStatusChanged(object? sender, CoordinatorStatusSnapshot snapshot)
    {
        Dispatcher.InvokeAsync(() =>
        {
            PauseResumeBtn.Content = snapshot.State == ApplicationState.Paused
                ? _localization.ResumeButtonText
                : _localization.PauseButtonText;
        });
    }

    private void OnConfigurationChanged(object? sender, ConfigurationSnapshot e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            RefreshRegistrationsList();
            _ = RefreshCandidatesInBackgroundAsync();
        });
    }

    private void ApplyLocalization()
    {
        Title = _localization.T("ตั้งค่าเริ่มต้น — ทะเบียนห้องเรียนและระบบ", "Initial Settings — Room Registration & System");
        ShareNameLabelText.Text = _localization.LabelShareName;
        ApplyShareNameButton.Content = _localization.T("บันทึกชื่อแชร์", "Save Share Name");
        ReVerifyBtn.Content = _localization.ReVerifyButtonText;
        PauseResumeBtn.Content = _coordinator.IsPaused ? _localization.ResumeButtonText : _localization.PauseButtonText;
        LanguageBtn.Content = _localization.LanguageToggleButtonText;

        DiscoveredHeaderText.Text = _localization.DiscoveredPrintersHeader;
        RefreshPnpBtn.Content = _localization.RefreshPnpListButtonText;
        RegHeaderText.Text = _localization.RegistrationWorkflowHeader;
        LabelSerialText.Text = _localization.LabelUsbSerial;
        LabelRoomText.Text = _localization.LabelRoomName;
        LabelQueueText.Text = _localization.LabelOwnedQueue;
        OverwriteConfirmCheckBox.Content = _localization.OverwriteConfirmCheckText;
        SaveRegBtn.Content = _localization.SaveRegistrationButtonText;
        DeleteRegBtn.Content = _localization.DeleteRegistrationButtonText;
        RestoreBakBtn.Content = _localization.RestoreBackupButtonText;
        CheckDriverBtn.Content = _localization.T("ตรวจสอบเวอร์ชั่นไดรเวอร์", "Check Driver Version");
        InstallDriverBtn.Content = _localization.T(
            "ติดตั้ง / ดาวน์โหลดไดรเวอร์ G2010",
            "Install / Download G2010 Driver");

        if (!_hasCustomFeedback)
        {
            FeedbackText.Text = _localization.DefaultRegistrationFeedback;
        }
    }

    private void RefreshRegistrationsList()
    {
        var snap = _registrationService.GetCurrentSnapshot();
        _currentRegistrations = snap.ByRoomName.Values
            .OrderBy(r => r.RoomName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        RegistrationsListBox.ItemsSource = _currentRegistrations
            .Select(r => _localization.IsThai
                ? $"[{r.VerificationStatus}] ห้อง: {r.RoomName} | ซีเรียล: {r.UsbSerial} | คิว: {r.OwnedQueueName} (พอร์ตล่าสุด: {r.LastVerifiedPort ?? "N/A"})"
                : $"[{r.VerificationStatus}] Room: {r.RoomName} | Serial: {r.UsbSerial} | Queue: {r.OwnedQueueName} (LastPort: {r.LastVerifiedPort ?? "N/A"})")
            .ToList();
    }

    private async Task RefreshCandidatesInBackgroundAsync()
    {
        long myVersion = Interlocked.Increment(ref _uiDiscoveryVersion);
        _discoveryCts?.Cancel();
        _discoveryCts?.Dispose();
        _discoveryCts = new CancellationTokenSource();
        var token = _discoveryCts.Token;

        IReadOnlyList<DiscoveredPrinterCandidate>? candidates;
        try
        {
            candidates = await _coordinator.DiscoverLiveAndHistoricalPrintersAsync(token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (candidates is null || token.IsCancellationRequested || myVersion != Interlocked.Read(ref _uiDiscoveryVersion))
        {
            return;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            if (token.IsCancellationRequested || myVersion != Interlocked.Read(ref _uiDiscoveryVersion))
            {
                return;
            }
            _currentCandidates = candidates;
            RenderCandidatesList();
        });
    }

    private void RenderCandidatesList()
    {
        CandidatesListBox.ItemsSource = _currentCandidates
            .Select(c =>
            {
                string conn = c.IsCurrentlyConnectedLive ? _localization.T("เชื่อมต่ออยู่", "LIVE") : _localization.T("ถอดสายอยู่", "OFFLINE");
                string queue = c.ResolvedOrHistoricalQueueName ?? _localization.T("(ไม่พบคิว)", "(No Queue)");
                string port = c.ResolvedOrHistoricalPort ?? "N/A";
                return $"[{conn}] Serial: {c.UsbSerial} | Queue: {queue} | Port: {port} | {c.StatusBadgeText}";
            })
            .ToList();
    }

    private void OnApplyShareNameClick(object sender, RoutedEventArgs e)
    {
        string cleaned = ShareNameInputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return;
        }
        _setShareName(cleaned);
        _hasCustomFeedback = true;
        FeedbackText.Text = _localization.T($"บันทึกชื่อแชร์ LAN เป็น '{cleaned}' แล้ว", $"Saved LAN Share Name: '{cleaned}'");
    }

    private void OnReVerifyClick(object sender, RoutedEventArgs e) =>
        _ = _coordinator.RunScanNowAsync("SETTINGS_MANUAL_REVERIFY", applyDebounce: false);

    private void OnPauseResumeClick(object sender, RoutedEventArgs e)
    {
        if (_coordinator.IsPaused)
        {
            _ = _coordinator.ResumeAutomaticSwitchingAsync();
        }
        else
        {
            _coordinator.PauseAutomaticSwitching();
        }
    }

    private void OnToggleLanguageClick(object sender, RoutedEventArgs e) => _localization.ToggleLanguage();

    private void OnRefreshCandidatesClick(object sender, RoutedEventArgs e) => _ = RefreshCandidatesInBackgroundAsync();

    private void OnCandidateSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int idx = CandidatesListBox.SelectedIndex;
        if (idx < 0 || idx >= _currentCandidates.Count)
        {
            return;
        }

        var c = _currentCandidates[idx];
        InputSerialTextBox.Text = c.UsbSerial;
        InputRoomTextBox.Text = c.ExistingRegistration?.RoomName ?? string.Empty;
        InputQueueTextBox.Text = c.ResolvedOrHistoricalQueueName ?? c.ExistingRegistration?.OwnedQueueName ?? string.Empty;
        OverwriteConfirmCheckBox.IsChecked = false;
    }

    private void OnRegistrationListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int idx = RegistrationsListBox.SelectedIndex;
        if (idx < 0 || idx >= _currentRegistrations.Count)
        {
            return;
        }

        var r = _currentRegistrations[idx];
        InputSerialTextBox.Text = r.UsbSerial;
        InputRoomTextBox.Text = r.RoomName;
        InputQueueTextBox.Text = r.OwnedQueueName;
        OverwriteConfirmCheckBox.IsChecked = false;
    }

    private void OnSaveRegistrationClick(object sender, RoutedEventArgs e)
    {
        string serial = InputSerialTextBox.Text.Trim();
        string room = InputRoomTextBox.Text.Trim();
        string queue = InputQueueTextBox.Text.Trim();
        bool allowOverwrite = OverwriteConfirmCheckBox.IsChecked == true;

        var status = _coordinator.CurrentStatus;
        bool isLiveAndResolved = status.PresentPhysicalRootCount == 1 &&
                                 string.Equals(status.ConnectedUsbSerial, serial, StringComparison.OrdinalIgnoreCase) &&
                                 !string.IsNullOrWhiteSpace(status.ResolvedQueueName);

        var (isSuccess, message, _) = _registrationService.RegisterOrUpdateRoom(
            serial,
            room,
            queue,
            isLiveConnectedAndVerified: isLiveAndResolved,
            verifiedPort: isLiveAndResolved ? status.ResolvedUsbPort : null,
            containerId: isLiveAndResolved ? status.ConnectedContainerId : null,
            allowOverwriteExistingSerial: allowOverwrite);

        _hasCustomFeedback = true;
        FeedbackText.Text = message;
        if (isSuccess)
        {
            OverwriteConfirmCheckBox.IsChecked = false;
        }
        else
        {
            MessageBox.Show(this, message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnDeleteRegistrationClick(object sender, RoutedEventArgs e)
    {
        string serial = InputSerialTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(serial))
        {
            return;
        }

        var confirm = MessageBox.Show(
            this,
            _localization.T($"ต้องการลบข้อมูลห้องของซีเรียล '{serial}' ใช่หรือไม่?", $"Delete room registration for USB Serial '{serial}'?"),
            _localization.T("ยืนยันการลบข้อมูล", "Confirm Deletion"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var (_, msg, _) = _registrationService.DeleteRegistration(serial);
        _hasCustomFeedback = true;
        FeedbackText.Text = msg;
    }

    private void OnRestoreBackupClick(object sender, RoutedEventArgs e)
    {
        var (_, msg, _) = _registrationService.RestoreFromValidatedBackup();
        _hasCustomFeedback = true;
        FeedbackText.Text = msg;
    }

    private async Task RefreshDriverStatusAsync()
    {
        if (_driverService is null)
        {
            return;
        }

        var st = await Task.Run(() => _driverService.CheckDriverStatus());
        await Dispatcher.InvokeAsync(() =>
        {
            if (st.IsInstalled)
            {
                string ver = string.IsNullOrWhiteSpace(st.InstalledVersion) ? "N/A" : st.InstalledVersion;
                DriverStatusText.Text = _localization.T(
                    $"✅ ไดรเวอร์ Canon G2010: ติดตั้งแล้ว ({st.InstalledDriverName} v{ver})",
                    $"✅ Canon G2010 Driver: Installed ({st.InstalledDriverName} v{ver})");
            }
            else
            {
                string sourceNote = st.HasBundledInstaller
                    ? _localization.T("พบไฟล์ติดตั้งในเครื่องพร้อมใช้งาน", "Bundled installer ready")
                    : _localization.T("กดปุ่มเพื่อดาวน์โหลดจาก Canon", "Click to download from Canon");
                DriverStatusText.Text = _localization.T(
                    $"⚠ ยังไม่พบไดรเวอร์ Canon G2010 ({sourceNote})",
                    $"⚠ Canon G2010 Driver Not Found ({sourceNote})");
            }
        });
    }

    private void OnCheckDriverClick(object sender, RoutedEventArgs e) => _ = RefreshDriverStatusAsync();

    private void OnInstallDriverClick(object sender, RoutedEventArgs e)
    {
        if (_driverService is null)
        {
            return;
        }

        var (ok, msg) = _driverService.LaunchBundledOrOpenDownloadPage();
        _hasCustomFeedback = true;
        FeedbackText.Text = msg;
        if (!ok)
        {
            MessageBox.Show(this, msg, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

