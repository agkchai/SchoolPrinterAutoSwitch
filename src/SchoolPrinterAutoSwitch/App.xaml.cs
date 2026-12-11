using System.Windows;
using System.Windows.Interop;
using SchoolPrinterAutoSwitch.Core;
using SchoolPrinterAutoSwitch.Infrastructure;
using SchoolPrinterAutoSwitch.Native;
using SchoolPrinterAutoSwitch.UI;
using MessageBox = System.Windows.MessageBox;

namespace SchoolPrinterAutoSwitch;

/// <summary>
/// WPF Application entry point orchestrating single-instance protection, ready-handshake,
/// dependency injection wiring, System Tray integration, and clean shutdown (WP-01, WP-08, WP-10).
/// Strictly isolates Dry-Run mode from creating or modifying persistent files (DEV02-F-01)
/// and defers PnP/Spooler initialization off the WPF UI thread (DEV02-F-02).
/// </summary>
public partial class App : System.Windows.Application
{
    private StructuredDiagnosticLogger? _logger;
    private SingleInstanceManager? _singleInstance;
    private Win32DeviceNotificationSink? _notificationSink;
    private DeviceChangeCoordinator? _coordinator;
    private SystemTrayService? _trayService;
    private MainWindow? _mainWindow;
    private BuiltInLanPrintServer? _lanPrintServer;
    private LanPeerMeshService? _peerMesh;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool isDryRun = e.Args.Any(a => string.Equals(a, "--dry-run", StringComparison.OrdinalIgnoreCase));
        bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        // DEV02-F-01: In Dry-Run mode, use in-memory logging only (no directory/file creation, no retention cleanup)
        _logger = new StructuredDiagnosticLogger(isDryRunInMemoryOnly: isDryRun);
        if (!isDryRun)
        {
            _logger.RunRetentionCleanup();
        }

        _singleInstance = new SingleInstanceManager(_logger);
        if (!_singleInstance.TryAcquirePrimaryInstance())
        {
            bool activated = _singleInstance.WaitForPrimaryAndSignalActivation(timeoutMs: 3000);
            if (!activated)
            {
                MessageBox.Show(
                    "School Printer Auto Switch is already starting or not responding.",
                    "School Printer Auto Switch",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            _singleInstance.Dispose();
            _logger.Dispose();
            Shutdown(0);
            return;
        }

        // DEV02-F-01: In Dry-Run mode, use read-only configuration mode (no directory/file creation, no corrupt quarantine rename)
        var configStore = new JsonConfigurationStore(isReadOnlyDryRun: isDryRun);
        var pnpEnumerator = new CfgMgr32PnpEnumerator();
        var spoolerGateway = new WinSpoolGateway();
        var policyInspector = new RegistryPolicyInspector();
        _notificationSink = new Win32DeviceNotificationSink();

        var rootCounter = new PhysicalRootCounter(pnpEnumerator);
        var identityResolver = new PhysicalDeviceIdentityResolver(pnpEnumerator, spoolerGateway, rootCounter);
        var registrationService = new RoomRegistrationService(configStore, _logger);
        var switchingService = new DefaultPrinterSwitchingService(pnpEnumerator, spoolerGateway, _logger, isDryRunEnabled: isDryRun);

        _coordinator = new DeviceChangeCoordinator(
            pnpEnumerator,
            spoolerGateway,
            policyInspector,
            identityResolver,
            registrationService,
            switchingService,
            _logger,
            _notificationSink);

        var localization = new LocalizationService(isReadOnlyDryRun: isDryRun);
        var autoStartService = new WindowsAutoStartService(isReadOnlyDryRun: isDryRun);
        var shareService = new WindowsPrinterShareService(spoolerGateway, isReadOnlyDryRun: isDryRun);
        var jobDispatcher = new WindowsPrintJobDispatcher();
        var driverService = new WindowsG2010DriverService();
        _lanPrintServer = new BuiltInLanPrintServer(
            () => _coordinator.CurrentStatus,
            () => shareService.GetLocalLanIpAddress(),
            jobDispatcher,
            _logger,
            isDryRunEnabled: isDryRun,
            getPeers: () => _peerMesh?.GetActivePeers() ?? Array.Empty<LanPeerInfo>());

        _peerMesh = new LanPeerMeshService(
            () => _coordinator.CurrentStatus,
            () => _lanPrintServer.GetStatus(),
            () => shareService.GetLocalLanIpAddress(),
            _logger);
        _peerMesh.Start();

        _trayService = new SystemTrayService(localization);
        _trayService.UpdateServiceStates(autoStartService.IsAutoStartEnabled(), _lanPrintServer.GetStatus().IsRunning);

        _mainWindow = new MainWindow(
            _coordinator,
            registrationService,
            _logger,
            localization,
            autoStartService,
            shareService,
            _lanPrintServer,
            _peerMesh,
            driverService);

        // Ensure underlying Win32 HWND is created so WndProc hook & InstanceReady_Event are active before signaling ready
        var helper = new WindowInteropHelper(_mainWindow);
        IntPtr hwnd = helper.EnsureHandle();
        _notificationSink.AttachToWindowHandle(hwnd);

        _coordinator.StatusChanged += (_, snap) =>
        {
            Dispatcher.InvokeAsync(() => _trayService?.UpdateFromSnapshot(snap));
            _ = _peerMesh?.BroadcastBeaconNowAsync();
        };

        _trayService.OpenMainWindowRequested += (_, _) => Dispatcher.InvokeAsync(ActivateMainWindow);
        _trayService.ReVerifyNowRequested += (_, _) => _ = _coordinator.RunScanNowAsync("TRAY_MANUAL_REVERIFY", applyDebounce: false);
        _trayService.TogglePauseResumeRequested += (_, _) =>
        {
            if (_coordinator.IsPaused)
            {
                _ = _coordinator.ResumeAutomaticSwitchingAsync();
            }
            else
            {
                _coordinator.PauseAutomaticSwitching();
            }
        };
        _trayService.ToggleAutoStartRequested += (_, _) =>
        {
            bool target = !autoStartService.IsAutoStartEnabled();
            autoStartService.SetAutoStartEnabled(target);
            Dispatcher.InvokeAsync(() =>
            {
                _trayService?.UpdateServiceStates(autoStartService.IsAutoStartEnabled(), _lanPrintServer?.GetStatus().IsRunning ?? false);
                _mainWindow?.RefreshServiceStatusFromExternal();
            });
        };
        _trayService.ToggleLanServerRequested += (_, _) =>
        {
            if (_lanPrintServer is null)
            {
                return;
            }
            if (_lanPrintServer.GetStatus().IsRunning)
            {
                _lanPrintServer.Stop();
            }
            else
            {
                _lanPrintServer.Start();
            }
            Dispatcher.InvokeAsync(() =>
            {
                _trayService?.UpdateServiceStates(autoStartService.IsAutoStartEnabled(), _lanPrintServer.GetStatus().IsRunning);
            });
        };
        _lanPrintServer.StatusChanged += (_, st) =>
        {
            Dispatcher.InvokeAsync(() =>
            {
                _trayService?.UpdateServiceStates(autoStartService.IsAutoStartEnabled(), st.IsRunning);
            });
            _ = _peerMesh?.BroadcastBeaconNowAsync();
        };
        _peerMesh.ChatMessageReceived += (_, msg) =>
        {
            if (!msg.IsOutgoing)
            {
                Dispatcher.InvokeAsync(() =>
                    _trayService?.ShowInfoBalloon(
                        localization.T($"💬 ข้อความจาก {msg.SenderMachineName}", $"💬 Message from {msg.SenderMachineName}"),
                        msg.Content));
            }
        };
        _trayService.ExitApplicationRequested += (_, _) => Dispatcher.InvokeAsync(ExitCleanly);

        _singleInstance.SecondInstanceActivationRequested += (_, _) => Dispatcher.InvokeAsync(ActivateMainWindow);

        // Signal InstanceReady_Event AFTER window handle and activation listener are initialized (NEW-M-05)
        _singleInstance.SignalPrimaryInstanceReady();

        if (!startMinimized)
        {
            _mainWindow.Show();
        }

        _coordinator.StartPeriodicDriftMonitor(intervalMs: 15000);

        // DEV02-F-02: Initialize Windows policy, default printer read, and initial USB scan asynchronously off the UI thread
        _ = _coordinator.InitializeAsync(triggerInitialScan: true);
    }

    private void ActivateMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    private void ExitCleanly()
    {
        if (_mainWindow is not null)
        {
            _mainWindow.AllowCloseToExit = true;
            _mainWindow.Close();
        }

        _peerMesh?.Dispose();
        _lanPrintServer?.Dispose();
        _trayService?.Dispose();
        _coordinator?.Dispose();
        _notificationSink?.Dispose();
        _singleInstance?.Dispose();
        _logger?.Dispose();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _peerMesh?.Dispose();
        _lanPrintServer?.Dispose();
        _trayService?.Dispose();
        _coordinator?.Dispose();
        _notificationSink?.Dispose();
        _singleInstance?.Dispose();
        _logger?.Dispose();
        base.OnExit(e);
    }
}
