using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using SysWarner.Setup;

namespace SysWarner.Tray;

/// <summary>Background connection to the service's pipe; reconnects automatically.</summary>
internal sealed class SensorClient : IDisposable
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(5);

    private sealed record Received(SensorSnapshot Snapshot, DateTime AtUtc);

    private readonly CancellationTokenSource _cts = new();
    private volatile Received? _last;
    private volatile string _status = "connecting…";

    public SensorClient() => _ = Task.Run(() => RunAsync(_cts.Token));

    /// <summary>Latest snapshot, or null if none arrived recently.</summary>
    public SensorSnapshot? Latest =>
        _last is { } r && DateTime.UtcNow - r.AtUtc < MaxAge ? r.Snapshot : null;

    public string Status => _status;

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", AppInfo.PipeName, PipeDirection.In, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(2000, ct).ConfigureAwait(false);

                if (!IsGenuineServer(pipe))
                {
                    _status = "rejected a pipe not owned by the SysWarner service";
                }
                else
                {
                    _status = "connected";
                    using var reader = new StreamReader(pipe, Encoding.UTF8);
                    while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
                    {
                        if (JsonSerializer.Deserialize<SensorSnapshot>(line) is { } snapshot)
                            _last = new Received(snapshot, DateTime.UtcNow);
                    }
                    _status = "service disconnected";
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (TimeoutException)
            {
                _status = "service not running";
            }
            catch (Exception ex)
            {
                _status = ex.Message;
            }

            try
            {
                await Task.Delay(3000, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Only trust the pipe if it is served by the installed SysWarner service process.</summary>
    private static bool IsGenuineServer(NamedPipeClientStream pipe) =>
        GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint serverPid) &&
        ServiceInstaller.GetProcessId() == serverPid;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);
}
