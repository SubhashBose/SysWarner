using System.Diagnostics;
using Microsoft.Win32;

namespace SysWarner;

/// <summary>
/// LibreHardwareMonitor reads CPU temperatures through the PawnIO kernel driver. SysWarner ships the
/// official PawnIO_setup.exe next to its exe and can install/update/uninstall it.
/// </summary>
internal static class PawnIoInfo
{
    public const string DownloadPage = "https://pawnio.eu/";
    public const string SetupFileName = "PawnIO_setup.exe";
    public const string Publisher = "namazso"; // Authenticode signer organization (O=)

    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO";

    public static string SetupPath => Path.Combine(AppInfo.ExeDir, SetupFileName);

    /// <summary>Installed version, detected the same way LibreHardwareMonitor does.</summary>
    public static Version? GetInstalledVersion() =>
        Version.TryParse(ReadUninstallValue("DisplayVersion"), out var version) ? Normalize(version) : null;

    /// <summary>e.g. <c>"C:\Program Files\PawnIO\uninstall.exe" -uninstall -silent</c></summary>
    public static string? GetQuietUninstallString() => ReadUninstallValue("QuietUninstallString");

    /// <summary>Version of the PawnIO_setup.exe next to SysWarner.exe, or null if it isn't there.</summary>
    public static Version? GetBundledVersion()
    {
        try
        {
            if (!File.Exists(SetupPath))
                return null;
            var info = FileVersionInfo.GetVersionInfo(SetupPath);
            return Version.TryParse(info.ProductVersion ?? info.FileVersion, out var version) ? Normalize(version) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Makes "2.2.0" and "2.2.0.0" compare equal.</summary>
    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    private static string? ReadUninstallValue(string name)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = root.OpenSubKey(UninstallKey);
                if (key?.GetValue(name) is string value && value.Length > 0)
                    return value;
            }
            catch (Exception)
            {
                // Unreadable registry view; try the next one.
            }
        }
        return null;
    }
}
