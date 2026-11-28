using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace SysWarner.Setup;

internal static class Elevation
{
    private const int ErrorCancelled = 1223; // user clicked "No" on the UAC prompt

    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>
    /// Re-launches this exe through UAC to perform one admin action.
    /// Returns the helper's exit code, or null if the user declined the UAC prompt.
    /// </summary>
    /// <remarks>
    /// The helper may run under a *different* account (a standard user typing an admin's password),
    /// so it must never touch HKCU; that belongs to the tray app's user.
    /// </remarks>
    public static async Task<int?> RunElevatedAsync(string action, string? argument = null)
    {
        string args = $"{AppInfo.ElevatedArg} {action}" + (argument is null ? "" : $" \"{argument}\"");
        var psi = new ProcessStartInfo(AppInfo.ExePath, args)
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        try
        {
            using var process = Process.Start(psi);
            if (process is null)
                return null;
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return null;
        }
    }
}
