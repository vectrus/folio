using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;

namespace Folio.App;

/// <summary>
/// Keeps Folio to a single running window per user session: the first
/// launch becomes the "primary" instance and listens on a named pipe: any
/// later launch (e.g. double-clicking another .md file in Explorer) forwards
/// its file path(s) to the primary and exits immediately instead of opening
/// a second window. Best-effort - if the primary can't be reached for any
/// reason, the new launch just falls back to running as its own independent
/// instance rather than failing to open at all.
/// </summary>
public static class SingleInstance
{
    private const string MutexName = "Folio.SingleInstance.Mutex";
    private const string PipeName = "Folio.SingleInstance.Pipe";
    private const int AllowSetForegroundWindowAny = -1;

    private static Mutex? _mutex;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int dwProcessId);

    /// <summary>
    /// Returns true if this process should proceed as a normal instance
    /// (either the first one, or a fallback after failing to reach an
    /// existing one). Returns false if <paramref name="paths"/> was
    /// successfully forwarded to an already-running instance - the caller
    /// should shut down immediately without creating any UI.
    /// </summary>
    public static bool TryAcquire(string[] paths)
    {
        _mutex = new Mutex(initiallyOwned: true, name: MutexName, createdNew: out bool createdNew);

        if (createdNew)
        {
            return true;
        }

        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(timeout: 1000);

            using var writer = new StreamWriter(client, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true,
            };

            foreach (string path in paths)
            {
                writer.WriteLine(path);
            }

            // The primary instance is being asked to raise its window from a
            // background thread with no fresh user-input context of its
            // own; without this, Windows' focus-stealing prevention would
            // just flash its taskbar icon instead of actually bringing it
            // forward.
            AllowSetForegroundWindow(AllowSetForegroundWindowAny);

            return false;
        }
        catch
        {
            _mutex.Dispose();
            _mutex = null;
            return true;
        }
    }

    public static void StartListening(Action<string[]> onFilesRequested)
    {
        var thread = new Thread(() => ListenLoop(onFilesRequested))
        {
            IsBackground = true,
        };
        thread.Start();
    }

    private static void ListenLoop(Action<string[]> onFilesRequested)
    {
        while (true)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.In,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.CurrentUserOnly);
                server.WaitForConnection();

                using var reader = new StreamReader(server, Encoding.UTF8);
                var paths = new List<string>();
                string? line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        paths.Add(line);
                    }
                }

                onFilesRequested(paths.ToArray());
            }
            catch
            {
                // A single failed/interrupted connection shouldn't kill the
                // listener for the rest of the app's lifetime - back off
                // briefly and keep listening.
                Thread.Sleep(250);
            }
        }
    }
}
