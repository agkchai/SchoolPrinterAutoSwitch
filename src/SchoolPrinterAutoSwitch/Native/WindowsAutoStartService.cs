using Microsoft.Win32;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Native;

/// <summary>
/// Manages per-user Windows startup registration under HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
/// Launches the application with --minimized so it runs silently in the System Tray on login.
/// </summary>
public sealed class WindowsAutoStartService : IAutoStartService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SchoolPrinterAutoSwitch";

    private readonly bool _isReadOnlyDryRun;
    private readonly Func<string?> _executablePathProvider;

    public WindowsAutoStartService(bool isReadOnlyDryRun = false, Func<string?>? executablePathProvider = null)
    {
        _isReadOnlyDryRun = isReadOnlyDryRun;
        _executablePathProvider = executablePathProvider ?? (() => Environment.ProcessPath);
    }

    public bool IsAutoStartEnabled()
    {
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            string? val = runKey?.GetValue(ValueName)?.ToString();
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    public (bool IsSuccess, string Message) SetAutoStartEnabled(bool enabled)
    {
        if (_isReadOnlyDryRun)
        {
            return (false, "[DRY RUN] Auto-Start Registry modification is disabled in Dry-Run mode.");
        }

        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

            if (runKey is null)
            {
                return (false, "Unable to open HKCU Run registry key.");
            }

            if (enabled)
            {
                string? exePath = _executablePathProvider();
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    return (false, "Unable to determine executable path for Auto-Start.");
                }

                string command = $"\"{exePath}\" --minimized";
                runKey.SetValue(ValueName, command, RegistryValueKind.String);
                return (true, $"Auto-Start enabled: {command}");
            }
            else
            {
                if (runKey.GetValue(ValueName) is not null)
                {
                    runKey.DeleteValue(ValueName, throwOnMissingValue: false);
                }
                return (true, "Auto-Start disabled.");
            }
        }
        catch (Exception ex)
        {
            return (false, $"Failed to update Auto-Start setting: {ex.Message}");
        }
    }
}

