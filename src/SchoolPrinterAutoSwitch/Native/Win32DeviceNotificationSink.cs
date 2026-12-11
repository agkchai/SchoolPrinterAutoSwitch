using System.Runtime.InteropServices;
using System.Windows.Interop;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Native;

/// <summary>
/// Hooks WPF HwndSource WndProc to receive WM_DEVICECHANGE and WM_SETTINGCHANGE notifications
/// on the UI message loop and forwards non-blocking signals to DeviceChangeCoordinator.
/// </summary>
public sealed class Win32DeviceNotificationSink : IDeviceNotificationSink
{
    private const int WM_DEVICECHANGE = 0x0219;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int DBT_DEVNODES_CHANGED = 0x0007;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const int DBT_DEVTYP_DEVICEINTERFACE = 0x00000005;
    private const int DEVICE_NOTIFY_WINDOW_HANDLE = 0x00000000;

    // GUID_DEVINTERFACE_USB_DEVICE = {A5DCBF10-6530-11D2-901F-00C04FB951ED}
    private static readonly Guid GUID_DEVINTERFACE_USB_DEVICE = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");

    [StructLayout(LayoutKind.Sequential)]
    private struct DEV_BROADCAST_DEVICEINTERFACE
    {
        public int dbcc_size;
        public int dbcc_devicetype;
        public int dbcc_reserved;
        public Guid dbcc_classguid;
        public short dbcc_name;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr RegisterDeviceNotificationW(
        IntPtr hRecipient,
        ref DEV_BROADCAST_DEVICEINTERFACE NotificationFilter,
        uint Flags);

    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern bool UnregisterDeviceNotification(IntPtr Handle);

    private HwndSource? _hwndSource;
    private IntPtr _notificationHandle = IntPtr.Zero;
    private bool _isDisposed;

    public event EventHandler<string>? UsbDeviceChangeNotificationReceived;
    public event EventHandler<string>? WindowsSettingChangeNotificationReceived;

    public void AttachToWindowHandle(IntPtr hwnd)
    {
        if (_isDisposed || hwnd == IntPtr.Zero)
        {
            return;
        }

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);

        var dbi = new DEV_BROADCAST_DEVICEINTERFACE
        {
            dbcc_size = Marshal.SizeOf<DEV_BROADCAST_DEVICEINTERFACE>(),
            dbcc_devicetype = DBT_DEVTYP_DEVICEINTERFACE,
            dbcc_reserved = 0,
            dbcc_classguid = GUID_DEVINTERFACE_USB_DEVICE
        };

        _notificationHandle = RegisterDeviceNotificationW(hwnd, ref dbi, DEVICE_NOTIFY_WINDOW_HANDLE);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_DEVICECHANGE)
        {
            int eventType = wParam.ToInt32();
            if (eventType is DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE or DBT_DEVNODES_CHANGED)
            {
                string reason = eventType switch
                {
                    DBT_DEVICEARRIVAL => "WM_DEVICECHANGE(DBT_DEVICEARRIVAL)",
                    DBT_DEVICEREMOVECOMPLETE => "WM_DEVICECHANGE(DBT_DEVICEREMOVECOMPLETE)",
                    _ => "WM_DEVICECHANGE(DBT_DEVNODES_CHANGED)"
                };
                UsbDeviceChangeNotificationReceived?.Invoke(this, reason);
            }
        }
        else if (msg == WM_SETTINGCHANGE)
        {
            WindowsSettingChangeNotificationReceived?.Invoke(this, "WM_SETTINGCHANGE");
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }
        _isDisposed = true;

        if (_notificationHandle != IntPtr.Zero)
        {
            try
            {
                UnregisterDeviceNotification(_notificationHandle);
            }
            catch
            {
            }
            _notificationHandle = IntPtr.Zero;
        }

        if (_hwndSource is not null)
        {
            try
            {
                _hwndSource.RemoveHook(WndProc);
            }
            catch
            {
            }
            _hwndSource = null;
        }
    }
}

