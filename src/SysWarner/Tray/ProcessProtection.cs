using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SysWarner.Tray;

/// <summary>
/// While "Keep SysWarner running" is on: the tray process denies its own user the right to end it, so
/// Task Manager's End task and <c>taskkill /f</c> fail with "Access is denied" for standard users.
/// Administrators and SYSTEM keep full access. A determined user can still close it in other ways
/// (e.g. logging off); the service then starts it again.
/// </summary>
internal static class ProcessProtection
{
    private const string FullAccess = "0x1FFFFF"; // PROCESS_ALL_ACCESS
    // SYNCHRONIZE | READ_CONTROL | PROCESS_QUERY_LIMITED_INFORMATION: enough for Task Manager to list it.
    private const string QueryOnly = "0x121000";
    private const string ReadControl = "0x20000";
    // "OWNER RIGHTS": replaces the owner's implicit right to change the permissions back.
    private const string OwnerRights = "S-1-3-4";

    private static bool _protected; // the process starts with Windows' default permissions

    public static void Apply(bool protect)
    {
        if (protect == _protected)
            return;
        try
        {
            string user = WindowsIdentity.GetCurrent().User!.Value;
            string sddl = protect
                ? $"D:P(A;;{FullAccess};;;SY)(A;;{FullAccess};;;BA)(A;;{QueryOnly};;;{user})(A;;{ReadControl};;;{OwnerRights})"
                : $"D:P(A;;{FullAccess};;;SY)(A;;{FullAccess};;;BA)(A;;{FullAccess};;;{user})";
            var descriptor = new RawSecurityDescriptor(sddl);
            var binary = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(binary, 0);
            // The GetCurrentProcess() pseudo-handle always has full access, so this works both ways.
            if (SetKernelObjectSecurity(GetCurrentProcess(), DACL_SECURITY_INFORMATION, binary))
                _protected = protect;
        }
        catch (Exception)
        {
            // Not critical: the service still restarts the tray app if it's ended.
        }
    }

    private const uint DACL_SECURITY_INFORMATION = 0x00000004;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetKernelObjectSecurity(IntPtr handle, uint securityInformation, byte[] securityDescriptor);
}
