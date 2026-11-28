using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace SysWarner.Service;

/// <summary>
/// Streams the latest snapshot as one JSON line per second to every connected tray app.
/// The pipe is outbound-only; logged-in users may read it but not create rogue instances of it.
/// </summary>
internal sealed class PipeServer(Func<SensorSnapshot?> latest)
{
    private const int MaxClients = 16; // one per logged-in user is plenty

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = CreatePipe();
            }
            catch (IOException) // all instances busy
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
                continue;
            }

            try
            {
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (Exception)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                    return;
                continue;
            }

            _ = ServeClientAsync(pipe, ct);
        }
    }

    private async Task ServeClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        try
        {
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
            while (!ct.IsCancellationRequested && pipe.IsConnected)
            {
                if (latest() is { } snapshot)
                    await writer.WriteLineAsync(JsonSerializer.Serialize(snapshot).AsMemory(), ct).ConfigureAwait(false);
                await Task.Delay(1000, ct).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Client went away or service is stopping.
        }
        finally
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static NamedPipeServerStream CreatePipe()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        // Note: ReadWrite does not include CreateNewInstance, so users cannot squat extra instances.
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            AppInfo.PipeName, PipeDirection.Out, MaxClients, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, inBufferSize: 0, outBufferSize: 4096, security);
    }
}
