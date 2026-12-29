using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace BuildFinch;

sealed class SingleInstance : IDisposable
{
    const byte ShowWindow = 1;
    readonly Mutex marker;
    readonly string name;
    readonly CancellationTokenSource stopping = new();
    Task listener = Task.CompletedTask;

    // Only the first process keeps a handle. The OS removes the marker even
    // after a crash, without requiring a particular thread to release it.
    SingleInstance(Mutex marker, string name)
    {
        this.marker = marker;
        this.name = name;
    }

    internal static string Name
    {
        get
        {
            // Keep the Unix socket path short. Windows pipe names span logon sessions.
            var user = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName)), 0, 8);
            if (!OperatingSystem.IsWindows()) return $"QuantumOps-{user}";
            using var process = Process.GetCurrentProcess();
            return $"QuantumOps-{user}-{process.SessionId}";
        }
    }

    internal static SingleInstance? StartOrActivate(string name, int timeoutMs = 5000)
    {
        var options = new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = OperatingSystem.IsWindows() };
        using var deadline = new CancellationTokenSource(timeoutMs);
        while (true)
        {
            var marker = new Mutex(false, name, options, out var first);
            if (first) return new SingleInstance(marker, name);
            marker.Dispose();

            // A simultaneous launch can reach this point before the pipe exists.
            // Check the marker again between attempts in case the owner exits.
            if (deadline.IsCancellationRequested)
                throw new TimeoutException("BuildFinch is running but did not respond to activation.");
            try
            {
                using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                    PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                client.Connect(200);
                // The server must have accepted the connection before a short-lived
                // launcher writes and exits, particularly during a Windows cold start.
                var ready = new byte[1];
                if (client.ReadAsync(ready, deadline.Token).AsTask().GetAwaiter().GetResult() != 1 ||
                    ready[0] != ShowWindow) continue;
                if (OperatingSystem.IsWindows() && GetNamedPipeServerProcessId(client.SafePipeHandle, out var pid))
                    AllowSetForegroundWindow(pid);
                client.WriteByte(ShowWindow);
                return null;
            }
            catch (TimeoutException) { }
            catch (OperationCanceledException) { }
            catch (IOException) { Thread.Sleep(25); }
        }
    }

    internal void Listen(Action activate) => listener = Task.Run(() => ListenAsync(activate, stopping.Token));

    async Task ListenAsync(Action activate, CancellationToken stop)
    {
        var command = new byte[1];
        byte[] ready = [1];
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                while (!stop.IsCancellationRequested)
                {
                    await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    deadline.CancelAfter(TimeSpan.FromSeconds(1));
                    await server.WriteAsync(ready, deadline.Token).ConfigureAwait(false);
                    if (await server.ReadAsync(command, deadline.Token).ConfigureAwait(false) == 1 &&
                        command[0] == ShowWindow)
                        activate();
                    server.Disconnect();
                }
            }
            catch (OperationCanceledException) { /* Shutdown or an idle client. */ }
            catch (IOException) { await Task.Delay(25).ConfigureAwait(false); }
        }
    }

    public void Dispose()
    {
        stopping.Cancel();
        try { listener.GetAwaiter().GetResult(); }
        finally
        {
            stopping.Dispose();
            marker.Dispose();
        }
    }

    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(uint processId);
}
