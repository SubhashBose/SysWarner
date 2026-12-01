using System.ServiceProcess;

namespace SysWarner.Service;

/// <summary>
/// Runs as LocalSystem in session 0: reads sensors, serves them over the pipe, and (if enabled) keeps the
/// tray app running for logged-on users. No UI.
/// </summary>
internal sealed class SensorService : ServiceBase
{
    private CancellationTokenSource? _cts;
    private Task? _worker;
    private volatile SensorSnapshot? _latest;
    private readonly TrayKeeper _trayKeeper = new();

    public SensorService()
    {
        ServiceName = AppInfo.ServiceName;
        CanStop = true;
        CanShutdown = true;
        CanHandleSessionChangeEvent = true; // logon/logoff, for "Keep SysWarner running"
        // AutoLog would register an Event Log source in the registry and leave it behind on removal.
        AutoLog = false;
    }

    protected override void OnStart(string[] args)
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _worker = Task.WhenAll(
            Task.Run(() => SensorLoopAsync(ct)),
            Task.Run(() => new PipeServer(() => _latest).RunAsync(ct)),
            Task.Run(() => _trayKeeper.RunAsync(ct)));
    }

    protected override void OnSessionChange(SessionChangeDescription changeDescription) =>
        _trayKeeper.OnSessionChange(changeDescription);

    protected override void OnStop() => StopWorker();

    protected override void OnShutdown() => StopWorker();

    private void StopWorker()
    {
        _cts?.Cancel();
        try
        {
            _worker?.Wait(TimeSpan.FromSeconds(10));
        }
        catch (AggregateException)
        {
            // Cancellation exceptions are expected here.
        }
    }

    private async Task SensorLoopAsync(CancellationToken ct)
    {
        SensorReader? reader = null;
        SensorOptions? options = null;
        DateTime? settingsStamp = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    // Re-open the sensors when the GPU/drive choices in the settings file change.
                    var stamp = AppSettings.LastWriteUtc;
                    if (options is null || stamp != settingsStamp)
                    {
                        settingsStamp = stamp;
                        var wanted = SensorOptions.From(AppSettings.Load());
                        if (wanted != options)
                        {
                            options = wanted;
                            reader?.Dispose();
                            reader = null;
                        }
                    }

                    reader ??= new SensorReader(options);
                    _latest = reader.Read();
                }
                catch (Exception ex)
                {
                    _latest = SensorSnapshot.Failed("sensor error: " + ex.Message);
                    reader?.Dispose();
                    reader = null; // re-open on the next round
                }

                try
                {
                    await Task.Delay(1000, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            reader?.Dispose();
        }
    }
}
