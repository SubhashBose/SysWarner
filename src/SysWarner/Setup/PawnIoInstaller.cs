using System.ComponentModel;
using System.Diagnostics;

namespace SysWarner.Setup;

/// <summary>
/// Drives the official PawnIO setup silently. Admin only (called from <see cref="ElevatedActions"/>).
/// Methods return true if Windows must be restarted to finish.
/// </summary>
internal static class PawnIoInstaller
{
    private const int ErrorSuccessRebootRequired = 3010;
    private const int ErrorSuccessRestartRequired = 3011;

    public static bool InstallOrUpdate()
    {
        if (!File.Exists(PawnIoInfo.SetupPath))
            throw new FileNotFoundException(
                $"{PawnIoInfo.SetupFileName} was not found next to SysWarner.exe.", PawnIoInfo.SetupPath);

        // The service keeps the driver open; stop it while the driver changes, then restart it so it picks it up.
        bool serviceWasRunning = ServiceInstaller.StopIfRunning();
        try
        {
            bool reboot = false;
            if (PawnIoInfo.GetInstalledVersion() is not null)
                reboot |= RunUninstaller(); // the setup refuses to install over an existing copy
            reboot |= RunVerifiedCopy(PawnIoInfo.SetupPath, "-install -silent");
            return reboot;
        }
        finally
        {
            if (serviceWasRunning)
                ServiceInstaller.Start();
        }
    }

    public static bool Uninstall()
    {
        bool serviceWasRunning = ServiceInstaller.StopIfRunning();
        try
        {
            return RunUninstaller();
        }
        finally
        {
            if (serviceWasRunning)
                ServiceInstaller.Start();
        }
    }

    private static bool RunUninstaller()
    {
        // Prefer the uninstaller PawnIO registered in Program Files; fall back to our bundled setup.
        if (SplitCommandLine(PawnIoInfo.GetQuietUninstallString()) is var (exe, args) && File.Exists(exe))
            return RunVerifiedCopy(exe, args);
        if (File.Exists(PawnIoInfo.SetupPath))
            return RunVerifiedCopy(PawnIoInfo.SetupPath, "-uninstall -silent");
        throw new InvalidOperationException(
            $"Could not find the PawnIO uninstaller, and {PawnIoInfo.SetupFileName} is not next to SysWarner.exe.");
    }

    /// <summary>
    /// Copies the exe into this (admin) account's temp folder, verifies the copy's signature there and
    /// runs the copy. Nobody else can write to that folder, so the verified file is the file that runs.
    /// </summary>
    private static bool RunVerifiedCopy(string exe, string args)
    {
        string workDir = Path.Combine(Path.GetTempPath(), "SysWarner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        string copy = Path.Combine(workDir, PawnIoInfo.SetupFileName); // never "uninstall.exe": that name changes its behaviour
        try
        {
            File.Copy(exe, copy);
            Authenticode.EnsureSignedBy(copy, PawnIoInfo.Publisher);

            using var process = Process.Start(new ProcessStartInfo(copy, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = workDir,
            }) ?? throw new InvalidOperationException("Could not start PawnIO setup.");

            if (!process.WaitForExit(TimeSpan.FromMinutes(3)))
                throw new TimeoutException("PawnIO setup did not finish within 3 minutes.");

            return process.ExitCode switch
            {
                0 => false,
                ErrorSuccessRebootRequired or ErrorSuccessRestartRequired => true,
                var code => throw new Win32Exception(code,
                    $"PawnIO setup ({args}) failed: {new Win32Exception(code).Message} (code {code})."),
            };
        }
        finally
        {
            try
            {
                Directory.Delete(workDir, recursive: true);
            }
            catch (Exception)
            {
                // Best effort; it's in temp.
            }
        }
    }

    private static (string Exe, string Args)? SplitCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return null;
        string s = Environment.ExpandEnvironmentVariables(commandLine.Trim());
        if (s.StartsWith('"'))
        {
            int end = s.IndexOf('"', 1);
            return end > 1 ? (s[1..end], s[(end + 1)..].Trim()) : null;
        }
        int exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe >= 0 ? (s[..(exe + 4)], s[(exe + 4)..].Trim()) : null;
    }
}
