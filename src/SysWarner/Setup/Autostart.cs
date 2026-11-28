using Microsoft.Win32;

namespace SysWarner.Setup;

internal enum AutostartScope
{
    CurrentUser, // HKCU Run: no admin needed
    AllUsers,    // HKLM Run: admin needed (done via the elevated helper)
}

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Task Manager's "Startup apps" on/off flags. Cleared too, so nothing is left behind.
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public static string? GetExePath(AutostartScope scope)
    {
        try
        {
            using var key = Root(scope).OpenSubKey(RunKey);
            return AppInfo.ExeFromCommandLine(key?.GetValue(AppInfo.RunValueName) as string);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static void Enable(AutostartScope scope, string exePath)
    {
        using (var key = Root(scope).CreateSubKey(RunKey, writable: true))
            key.SetValue(AppInfo.RunValueName, $"\"{exePath}\"", RegistryValueKind.String);
        RemoveApprovedFlag(scope); // a stale "disabled in Task Manager" flag would silently block it
    }

    public static void Disable(AutostartScope scope)
    {
        using (var key = Root(scope).OpenSubKey(RunKey, writable: true))
            key?.DeleteValue(AppInfo.RunValueName, throwOnMissingValue: false);
        RemoveApprovedFlag(scope);
    }

    private static void RemoveApprovedFlag(AutostartScope scope)
    {
        using var key = Root(scope).OpenSubKey(ApprovedKey, writable: true);
        key?.DeleteValue(AppInfo.RunValueName, throwOnMissingValue: false);
    }

    private static RegistryKey Root(AutostartScope scope) =>
        scope == AutostartScope.CurrentUser ? Registry.CurrentUser : Registry.LocalMachine;

    /// <summary>Other users normally can't open files inside someone else's profile folder.</summary>
    public static bool IsInsideAUserProfile(string path)
    {
        string? profilesRoot = Path.GetDirectoryName(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\'));
        return profilesRoot is not null &&
               Path.GetFullPath(path).StartsWith(profilesRoot.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
