using System.Windows;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.UI;

/// <summary>
/// Technical Diagnostics &amp; State Transition Log Window.
/// </summary>
public partial class LogWindow : Window
{
    private readonly DeviceChangeCoordinator _coordinator;
    private readonly IDiagnosticLogger _logger;
    private readonly LocalizationService _localization;

    public LogWindow(
        DeviceChangeCoordinator coordinator,
        IDiagnosticLogger logger,
        LocalizationService localization)
    {
        InitializeComponent();
        _coordinator = coordinator;
        _logger = logger;
        _localization = localization;

        _coordinator.StatusChanged += OnStatusChanged;
        _localization.LanguageChanged += OnLanguageChanged;

        Loaded += (_, _) =>
        {
            ApplyLocalization();
            RefreshTelemetry(_coordinator.CurrentStatus);
            RefreshLogs();
        };

        Closed += (_, _) =>
        {
            _coordinator.StatusChanged -= OnStatusChanged;
            _localization.LanguageChanged -= OnLanguageChanged;
        };
    }

    private void OnLanguageChanged(object? sender, AppLanguage e) => Dispatcher.InvokeAsync(ApplyLocalization);

    private void OnStatusChanged(object? sender, CoordinatorStatusSnapshot snapshot)
    {
        Dispatcher.InvokeAsync(() =>
        {
            RefreshTelemetry(snapshot);
            RefreshLogs();
        });
    }

    private void ApplyLocalization()
    {
        Title = _localization.T("บันทึกการทำงาน (LOG) — รายละเอียดทางเทคนิค", "Activity Logs (LOG) — Technical Diagnostics");
        TechHardwareHeader.Text = _localization.T("ข้อมูลฮาร์ดแวร์ PnP (Stage A & B)", "PnP Hardware Telemetry (Stage A & B)");
        TechSpoolerHeader.Text = _localization.T("Spooler & นโยบาย Windows", "Spooler & Windows Policy");
        RefreshLogBtn.Content = _localization.T("รีเฟรช LOG", "Refresh LOG");
        LogListHeaderText.Text = _localization.DiagnosticLogsHeader;
    }

    private void RefreshTelemetry(CoordinatorStatusSnapshot snap)
    {
        TechRootCountText.Text = $"Roots: {snap.PresentPhysicalRootCount} | Serial: {snap.ConnectedUsbSerial ?? "(None)"}";
        TechRootInstanceText.Text = $"Root Instance ID: {snap.ConnectedRootInstanceId ?? "(None)"}";
        TechContainerIdText.Text = $"ContainerId: {snap.ConnectedContainerId?.ToString() ?? "(None)"}";
        TechPortOfflineText.Text = $"USB Port: {snap.ResolvedUsbPort ?? "N/A"} | WorkOffline: {snap.IsQueueWorkOffline?.ToString() ?? "N/A"}";
        TechDiagCodeText.Text = $"Code: {snap.DiagnosticCode} (DetGen={snap.DetectionGeneration}, CfgGen={snap.ConfigGeneration})";
        TechPolicyText.Text = snap.PolicyStatusText;
    }

    private void RefreshLogs()
    {
        var entries = _logger.GetRecentEntries(100);
        DiagnosticLogsListBox.ItemsSource = entries
            .Select(e =>
                $"{e.TimestampUtc.ToLocalTime():HH:mm:ss.fff} [{e.EventType}] {e.StateFrom}->{e.StateTo} | " +
                $"Roots={e.PresentPhysicalRootCount} | Serial={e.UsbSerial ?? "-"} | Queue={e.ResolvedQueueName ?? "-"} | " +
                $"Code={e.DiagnosticCode ?? "-"} | {e.Message}")
            .ToList();
    }

    private void OnRefreshLogsClick(object sender, RoutedEventArgs e)
    {
        RefreshTelemetry(_coordinator.CurrentStatus);
        RefreshLogs();
    }
}

