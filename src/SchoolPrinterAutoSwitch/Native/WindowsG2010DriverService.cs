using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using SchoolPrinterAutoSwitch.Core;

namespace SchoolPrinterAutoSwitch.Native;

/// <summary>
/// Inspects Windows Print Driver Registry for Canon PIXMA G2010 driver installation and version,
/// and launches either the locally bundled win-g2010-1_3-n_mcd.exe or the official Canon Thailand download page.
/// </summary>
public sealed class WindowsG2010DriverService : IG2010DriverService
{
    public const string OfficialCanonUrl = "https://th.canon/th/support/0100913012";
    public const string DriverExeFileName = "win-g2010-1_3-n_mcd.exe";

    private static readonly string[] DriverRegistryRoots =
    {
        @"SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64\Drivers\Version-3",
        @"SYSTEM\CurrentControlSet\Control\Print\Environments\Windows x64\Drivers\Version-4",
        @"SYSTEM\CurrentControlSet\Control\Print\Environments\Windows NT x86\Drivers\Version-3"
    };

    private readonly string _baseDirectory;

    public WindowsG2010DriverService(string? baseDirectory = null)
    {
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
    }

    public G2010DriverStatus CheckDriverStatus()
    {
        string? installedName = null;
        string? installedVersion = null;

        try
        {
            foreach (string rootPath in DriverRegistryRoots)
            {
                using var rootKey = Registry.LocalMachine.OpenSubKey(rootPath, writable: false);
                if (rootKey is null)
                {
                    continue;
                }

                foreach (string driverName in rootKey.GetSubKeyNames())
                {
                    if (!driverName.Contains("G2010", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    installedName = driverName;
                    using var driverKey = rootKey.OpenSubKey(driverName, writable: false);
                    object? verObj = driverKey?.GetValue("DriverVersion");
                    if (verObj is long rawVer)
                    {
                        installedVersion = FormatDriverVersion(rawVer);
                    }
                    else if (verObj is int rawIntVer)
                    {
                        installedVersion = FormatDriverVersion(rawIntVer);
                    }
                    break;
                }

                if (installedName is not null)
                {
                    break;
                }
            }
        }
        catch
        {
            // Non-fatal: return uninstalled status if registry is inaccessible.
        }

        string? bundledPath = FindBundledInstaller();
        return new G2010DriverStatus(
            IsInstalled: installedName is not null,
            InstalledDriverName: installedName,
            InstalledVersion: installedVersion,
            HasBundledInstaller: bundledPath is not null,
            BundledInstallerPath: bundledPath,
            OfficialDownloadUrl: OfficialCanonUrl);
    }

    public (bool IsSuccess, string Message) LaunchBundledOrOpenDownloadPage()
    {
        string? bundledPath = FindBundledInstaller();
        if (bundledPath is not null)
        {
            try
            {
                Process.Start(new ProcessStartInfo(bundledPath) { UseShellExecute = true });
                return (true, $"Launched bundled Canon G2010 installer: {bundledPath}");
            }
            catch (Exception ex)
            {
                return (false, $"Failed to launch bundled installer: {ex.Message}");
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo(OfficialCanonUrl) { UseShellExecute = true });
            return (true, $"Opened official Canon Thailand download page ({OfficialCanonUrl}) for {DriverExeFileName}.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to open download page: {ex.Message}");
        }
    }

    private string? FindBundledInstaller()
    {
        string[] candidates =
        {
            Path.Combine(_baseDirectory, "drivers", DriverExeFileName),
            Path.Combine(_baseDirectory, DriverExeFileName)
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string FormatDriverVersion(long qword)
    {
        ushort major = (ushort)((qword >> 48) & 0xFFFF);
        ushort minor = (ushort)((qword >> 32) & 0xFFFF);
        ushort build = (ushort)((qword >> 16) & 0xFFFF);
        ushort rev = (ushort)(qword & 0xFFFF);
        return $"{major}.{minor}.{build}.{rev}";
    }
}

