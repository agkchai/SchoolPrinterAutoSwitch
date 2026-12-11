using System.Drawing;
using System.Windows.Forms;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.UI;

/// <summary>
/// Manages the Windows System Tray NotifyIcon, context menu (with Thai/English language switcher),
/// and non-deceptive status balloon notifications (Section 15, WP-08, NEW-M-03).
/// </summary>
public sealed class SystemTrayService : IDisposable
{
    private readonly LocalizationService _localization;
    private readonly Icon _appTrayIcon;
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _openStatusMenuItem;
    private readonly ToolStripMenuItem _reVerifyMenuItem;
    private readonly ToolStripMenuItem _pauseResumeMenuItem;
    private readonly ToolStripMenuItem _autoStartMenuItem;
    private readonly ToolStripMenuItem _lanServerMenuItem;
    private readonly ToolStripMenuItem _switchLanguageMenuItem;
    private readonly ToolStripMenuItem _exitMenuItem;

    private CoordinatorStatusSnapshot? _lastSnapshot;
    private ApplicationState _lastNotifiedState = ApplicationState.Idle;
    private string? _lastNotifiedDiagnosticCode;
    private bool _isDisposed;

    public event EventHandler? OpenMainWindowRequested;
    public event EventHandler? ReVerifyNowRequested;
    public event EventHandler? TogglePauseResumeRequested;
    public event EventHandler? ToggleAutoStartRequested;
    public event EventHandler? ToggleLanServerRequested;
    public event EventHandler? ExitApplicationRequested;

    public SystemTrayService(LocalizationService? localization = null)
    {
        _localization = localization ?? new LocalizationService(isReadOnlyDryRun: true);
        _localization.LanguageChanged += OnLanguageChanged;

        var contextMenu = new ContextMenuStrip();

        _openStatusMenuItem = new ToolStripMenuItem();
        _openStatusMenuItem.Font = new Font(_openStatusMenuItem.Font, FontStyle.Bold);
        _openStatusMenuItem.Click += (_, _) => OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);

        _reVerifyMenuItem = new ToolStripMenuItem();
        _reVerifyMenuItem.Click += (_, _) => ReVerifyNowRequested?.Invoke(this, EventArgs.Empty);

        _pauseResumeMenuItem = new ToolStripMenuItem();
        _pauseResumeMenuItem.Click += (_, _) => TogglePauseResumeRequested?.Invoke(this, EventArgs.Empty);

        _autoStartMenuItem = new ToolStripMenuItem();
        _autoStartMenuItem.Click += (_, _) => ToggleAutoStartRequested?.Invoke(this, EventArgs.Empty);

        _lanServerMenuItem = new ToolStripMenuItem();
        _lanServerMenuItem.Click += (_, _) => ToggleLanServerRequested?.Invoke(this, EventArgs.Empty);

        _switchLanguageMenuItem = new ToolStripMenuItem();
        _switchLanguageMenuItem.Click += (_, _) => _localization.ToggleLanguage();

        _exitMenuItem = new ToolStripMenuItem();
        _exitMenuItem.Click += (_, _) => ExitApplicationRequested?.Invoke(this, EventArgs.Empty);

        contextMenu.Items.Add(_openStatusMenuItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(_reVerifyMenuItem);
        contextMenu.Items.Add(_pauseResumeMenuItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(_autoStartMenuItem);
        contextMenu.Items.Add(_lanServerMenuItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(_switchLanguageMenuItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(_exitMenuItem);

        _appTrayIcon = LoadTrayIcon();
        _notifyIcon = new NotifyIcon
        {
            Icon = _appTrayIcon,
            Text = _localization.GetLocalizedTrayTooltip(ApplicationState.Idle, null, null),
            ContextMenuStrip = contextMenu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenMainWindowRequested?.Invoke(this, EventArgs.Empty);

        ApplyMenuLocalization();
    }

    private static Icon LoadTrayIcon()
    {
        try
        {
            using var stream = typeof(SystemTrayService).Assembly
                .GetManifestResourceStream("SchoolPrinterAutoSwitch.Assets.app.ico");
            if (stream is not null)
            {
                return new Icon(stream, new Size(32, 32));
            }
        }
        catch
        {
            // Fall back to default system icon if resource loading fails.
        }

        return SystemIcons.Application;
    }

    private void OnLanguageChanged(object? sender, AppLanguage language)
    {
        if (_isDisposed)
        {
            return;
        }

        ApplyMenuLocalization();
        if (_lastSnapshot is not null)
        {
            _notifyIcon.Text = _localization.GetLocalizedTrayTooltip(
                _lastSnapshot.State,
                _lastSnapshot.RegisteredRoomName,
                _lastSnapshot.ResolvedQueueName);
        }
    }

    private void ApplyMenuLocalization()
    {
        _openStatusMenuItem.Text = _localization.TrayOpenMainWindow;
        _reVerifyMenuItem.Text = _localization.TrayReVerifyNow;
        bool isPaused = _lastSnapshot?.State == ApplicationState.Paused;
        _pauseResumeMenuItem.Text = isPaused ? _localization.TrayResumeSwitching : _localization.TrayPauseSwitching;
        _autoStartMenuItem.Text = _localization.TrayAutoStart;
        _lanServerMenuItem.Text = _localization.TrayLanServer;
        _switchLanguageMenuItem.Text = _localization.TraySwitchLanguage;
        _exitMenuItem.Text = _localization.TrayExit;
    }

    public void UpdateServiceStates(bool isAutoStartEnabled, bool isLanServerRunning)
    {
        if (_isDisposed)
        {
            return;
        }
        _autoStartMenuItem.Checked = isAutoStartEnabled;
        _lanServerMenuItem.Checked = isLanServerRunning;
    }

    public void ShowInfoBalloon(string title, string body)
    {
        if (_isDisposed)
        {
            return;
        }
        _notifyIcon.ShowBalloonTip(4000, title, body, ToolTipIcon.Info);
    }

    public void UpdateFromSnapshot(CoordinatorStatusSnapshot snapshot)
    {
        if (_isDisposed)
        {
            return;
        }

        _lastSnapshot = snapshot;
        _notifyIcon.Text = _localization.GetLocalizedTrayTooltip(snapshot.State, snapshot.RegisteredRoomName, snapshot.ResolvedQueueName);
        _pauseResumeMenuItem.Text = snapshot.State == ApplicationState.Paused
            ? _localization.TrayResumeSwitching
            : _localization.TrayPauseSwitching;

        _notifyIcon.Icon = _appTrayIcon;

        // Never emit a "Ready to Print" notification during DEVICE_DETECTED, RESOLVING, or SWITCHING (NEW-M-03)
        if (snapshot.State == _lastNotifiedState &&
            string.Equals(snapshot.DiagnosticCode, _lastNotifiedDiagnosticCode, StringComparison.Ordinal))
        {
            return;
        }

        _lastNotifiedState = snapshot.State;
        _lastNotifiedDiagnosticCode = snapshot.DiagnosticCode;

        var (title, body) = _localization.GetTrayBalloonText(snapshot);

        switch (snapshot.State)
        {
            case ApplicationState.Active:
                _notifyIcon.ShowBalloonTip(3000, title, body, ToolTipIcon.Info);
                break;

            case ApplicationState.MultipleDevicesBlocked:
                _notifyIcon.ShowBalloonTip(4000, title, body, ToolTipIcon.Error);
                break;

            case ApplicationState.UnknownDevice:
                _notifyIcon.ShowBalloonTip(4000, title, body, ToolTipIcon.Warning);
                break;

            case ApplicationState.IdentityUnresolved:
            case ApplicationState.SwitchFailed:
                _notifyIcon.ShowBalloonTip(4000, title, body, ToolTipIcon.Error);
                break;
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }
        _isDisposed = true;
        _localization.LanguageChanged -= OnLanguageChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        if (!ReferenceEquals(_appTrayIcon, SystemIcons.Application))
        {
            _appTrayIcon.Dispose();
        }
    }
}
