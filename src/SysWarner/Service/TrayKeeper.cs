using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;

namespace SysWarner.Service;

/// <summary>
/// "Keep SysWarner running": while that setting is on, starts the tray app in every logged-on user's
/// session, as that user (their normal, non-elevated token), at logon and whenever it has been closed.
/// The tray app gets no extra rights this way; only the service (LocalSystem) may start programs for other
/// users, and standard users can't stop the service.
/// </summary>
internal sealed class TrayKeeper
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);
    /// <summary>Limits restarts if a started copy keeps exiting straight away.</summary>
    private static readonly TimeSpan MinTimeBetweenStarts = TimeSpan.FromSeconds(30);

    private readonly object _lock = new();
    private readonly Dictionary<int, DateTime> _lastStart = [];
    private readonly HashSet<int> _loggingOff = []; // don't start anything in a session that is ending
    private readonly SemaphoreSlim _wake = new(0);

    /// <summary>Called by the service for logon/logoff/connect events.</summary>
    public void OnSessionChange(SessionChangeDescription change)
    {
        lock (_lock)
        {
            switch (change.Reason)
            {
                case SessionChangeReason.SessionLogon:
                    _loggingOff.Remove(change.SessionId);
                    _lastStart.Remove(change.SessionId);
                    break;
                case SessionChangeReason.SessionLogoff:
                    _loggingOff.Add(change.SessionId);
                    return; // nothing to check
            }
        }
        _wake.Release(); // check now instead of waiting for the next round
    }

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (AppSettings.Load().KeepRunning)
                    CheckSessions();
            }
            catch (Exception)
            {
                // Try again next round.
            }

            try
            {
                await _wake.WaitAsync(CheckInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void CheckSessions()
    {
        var sessions = UserSessions();
        lock (_lock)
        {
            _loggingOff.IntersectWith(sessions);
            foreach (int id in _lastStart.Keys.Except(sessions).ToList())
                _lastStart.Remove(id);
        }

        var now = DateTime.UtcNow;
        foreach (int session in sessions)
        {
            lock (_lock)
            {
                if (_loggingOff.Contains(session))
                    continue;
                if (_lastStart.TryGetValue(session, out var last) && now - last < MinTimeBetweenStarts)
                    continue;
            }
            if (IsTrayRunning(session))
                continue;
            if (StartTray(session))
                lock (_lock)
                    _lastStart[session] = now;
        }
    }

    /// <summary>True if this copy of SysWarner.exe (same path) runs in the session.</summary>
    private static bool IsTrayRunning(int session)
    {
        string name = Path.GetFileNameWithoutExtension(AppInfo.ExePath);
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == session && AppInfo.SamePath(process.MainModule?.FileName, AppInfo.ExePath))
                        return true;
                }
                catch (Exception)
                {
                    // Exited meanwhile, or can't be inspected: not ours.
                }
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ Win32

    /// <summary>Sessions with a logged-on user: active (incl. locked) or disconnected (Remote Desktop).</summary>
    private static HashSet<int> UserSessions()
    {
        var result = new HashSet<int>();
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var buffer, out int count))
            return result;
        try
        {
            int size = Marshal.SizeOf<WTS_SESSION_INFO>();
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WTS_SESSION_INFO>(buffer + i * size);
                if (info.SessionId != 0 && info.State is WTSActive or WTSDisconnected)
                    result.Add(info.SessionId);
            }
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
        return result;
    }

    /// <summary>Starts SysWarner.exe in the session as the logged-on user. False if there's no user token (yet).</summary>
    private static bool StartTray(int session)
    {
        if (!WTSQueryUserToken(session, out var token))
            return false;
        IntPtr environment = IntPtr.Zero;
        try
        {
            if (!CreateEnvironmentBlock(out environment, token, false))
                environment = IntPtr.Zero;

            var startup = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                lpDesktop = @"winsta0\default",
            };
            var commandLine = new StringBuilder($"\"{AppInfo.ExePath}\"");
            if (!CreateProcessAsUser(token, AppInfo.ExePath, commandLine, IntPtr.Zero, IntPtr.Zero, false,
                    CREATE_UNICODE_ENVIRONMENT, environment, AppInfo.ExeDir, ref startup, out var process))
                return false;
            CloseHandle(process.hThread);
            CloseHandle(process.hProcess);
            return true;
        }
        finally
        {
            if (environment != IntPtr.Zero)
                DestroyEnvironmentBlock(environment);
            CloseHandle(token);
        }
    }

    private const int WTSActive = 0;
    private const int WTSDisconnected = 4;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;

    [StructLayout(LayoutKind.Sequential)]
    private struct WTS_SESSION_INFO
    {
        public int SessionId;
        public IntPtr pWinStationName;
        public int State;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(int sessionId, out IntPtr token);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);

    [DllImport("userenv.dll", SetLastError = true)]
    private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    [DllImport("advapi32.dll", EntryPoint = "CreateProcessAsUserW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(IntPtr token, string applicationName, StringBuilder commandLine,
        IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint creationFlags,
        IntPtr environment, string currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
