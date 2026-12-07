using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace OmenFLUX.Services
{
    /// <summary>
    /// Ensures only one OmenFLUX instance runs at a time using a Win32 Named Mutex
    /// and Named Pipe so re-launching activates the existing Studio window instantly.
    /// </summary>
    public sealed class SingleInstanceService : IDisposable
    {
        private const string MutexName = "Global\\OmenFLUX_Native_SingleInstance_V2";
        private const string PipeName = "OmenFLUX_Native_Activate_Pipe_V2";

        private Mutex? _mutex;
        private CancellationTokenSource? _cts;
        private bool _isPrimary;

        public event Action? ActivateRequested;

        public bool TryAcquirePrimary()
        {
            try
            {
                _mutex = new Mutex(true, MutexName, out bool createdNew);
                _isPrimary = createdNew;
                if (_isPrimary)
                {
                    StartPipeListener();
                }
                return _isPrimary;
            }
            catch
            {
                return true;
            }
        }

        public static void SignalExistingInstance()
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                client.Connect(600);
                using var writer = new StreamWriter(client);
                writer.WriteLine("SHOW");
                writer.Flush();
            }
            catch { }
        }

        private void StartPipeListener()
        {
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;

            Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(
                            PipeName,
                            PipeDirection.In,
                            1,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous);

                        await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                        using var reader = new StreamReader(server);
                        string? cmd = await reader.ReadLineAsync().ConfigureAwait(false);
                        if (string.Equals(cmd, "SHOW", StringComparison.OrdinalIgnoreCase))
                        {
                            ActivateRequested?.Invoke();
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch
                    {
                        await Task.Delay(250, ct).ConfigureAwait(false);
                    }
                }
            }, ct);
        }

        public void Dispose()
        {
            try { _cts?.Cancel(); } catch { }
            try { _cts?.Dispose(); } catch { }
            _cts = null;

            if (_mutex != null)
            {
                if (_isPrimary)
                {
                    try { _mutex.ReleaseMutex(); } catch { }
                }
                try { _mutex.Dispose(); } catch { }
                _mutex = null;
            }
        }
    }
}
