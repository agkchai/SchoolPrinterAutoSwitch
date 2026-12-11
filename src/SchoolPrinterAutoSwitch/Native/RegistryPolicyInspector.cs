using Microsoft.Win32;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Native;

/// <summary>
/// Strictly read-only inspection of HKCU\Software\Microsoft\Windows NT\CurrentVersion\Windows\LegacyDefaultPrinterMode
/// (Section 10.1, H-03, NEW-M-05, AC-13).
/// Never modifies the Windows Registry.
/// </summary>
public sealed class RegistryPolicyInspector : IWindowsPrinterPolicyInspector
{
    private const string WindowsPrintKeyPath = @"Software\Microsoft\Windows NT\CurrentVersion\Windows";
    private const string LegacyModeValueName = "LegacyDefaultPrinterMode";

    public LegacyDefaultPrinterPolicyState InspectLegacyDefaultPrinterMode(out string diagnosticText)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(WindowsPrintKeyPath, writable: false);
            if (key is null)
            {
                diagnosticText = "MISSING REGISTRY VALUE — REQUIRES WINDOWS VERSION VALIDATION (HKCU Windows print key not found). Verify in Windows Settings -> Printers & scanners that 'Let Windows manage my default printer' is Off.";
                return LegacyDefaultPrinterPolicyState.MissingRegistryValueRequiresValidation;
            }

            object? rawValue = key.GetValue(LegacyModeValueName, defaultValue: null);
            return ClassifyPolicyValue(rawValue, out diagnosticText);
        }
        catch (Exception ex)
        {
            diagnosticText = $"Policy Status: Unknown (Read error: {ex.Message})";
            return LegacyDefaultPrinterPolicyState.PolicyStateUnknown;
        }
    }

    public static LegacyDefaultPrinterPolicyState ClassifyPolicyValue(object? rawValue, out string diagnosticText)
    {
        if (rawValue is null)
        {
            diagnosticText = "MISSING REGISTRY VALUE — REQUIRES WINDOWS VERSION VALIDATION: Please verify in Windows Settings -> Printers & scanners that 'Let Windows manage my default printer' is turned Off.";
            return LegacyDefaultPrinterPolicyState.MissingRegistryValueRequiresValidation;
        }

        if (rawValue is int intVal)
        {
            if (intVal == 1)
            {
                diagnosticText = "USER_MANAGED_DEFAULT (1): 'Let Windows manage my default printer' is OFF.";
                return LegacyDefaultPrinterPolicyState.UserManagedDefault_1;
            }

            if (intVal == 0)
            {
                diagnosticText = "WARNING — WINDOWS_MANAGED_DEFAULT_ENABLED (0): Windows setting 'Let Windows manage my default printer' is ON. Windows may override the default printer when you print to PDF or another queue.";
                return LegacyDefaultPrinterPolicyState.WindowsManagedDefaultEnabled_0;
            }
        }

        diagnosticText = $"Policy Status: Unknown value '{rawValue}'.";
        return LegacyDefaultPrinterPolicyState.PolicyStateUnknown;
    }
}

