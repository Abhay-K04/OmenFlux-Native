using System;
using System.Diagnostics;
using System.Threading;

namespace OmenFLUX.Hardware
{
    public enum ControlOwner
    {
        Ols,
        OmenFlux,
        Standalone
    }

    public static class ControlOwnerExtensions
    {
        public static string ToDisplayString(this ControlOwner owner) => owner switch
        {
            ControlOwner.Ols => "OMEN Light Studio",
            ControlOwner.OmenFlux => "OmenFLUX",
            ControlOwner.Standalone => "Standalone (OLS Not Running)",
            _ => "OmenFLUX"
        };

        public static bool IsOmenFluxControlled(this ControlOwner owner)
            => owner == ControlOwner.OmenFlux || owner == ControlOwner.Standalone;
    }

    /// <summary>
    /// Manages seamless handover of keyboard lighting ownership between
    /// OMEN Light Studio (LightStudio-background.exe) and OmenFLUX.
    /// </summary>
    public sealed class OlsHandoverManager : IDisposable
    {
        private readonly object _lock = new();
        private ControlOwner _currentOwner = ControlOwner.Ols;
        private int? _suspendedPid;
        private IntPtr _processHandle = IntPtr.Zero;
        private bool _isSuspended;
        private bool _watchdogActive;
        private Thread? _watchdogThread;
        private bool _disposed;

        public event Action<ControlOwner>? StateChanged;

        public ControlOwner CurrentOwner
        {
            get { lock (_lock) return _currentOwner; }
        }

        public OlsHandoverManager()
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => EnsureOlsResumed();
            StartWatchdog();
        }

        public void StartWatchdog()
        {
            lock (_lock)
            {
                if (_watchdogActive) return;
                _watchdogActive = true;
                _watchdogThread = new Thread(WatchdogLoop)
                {
                    IsBackground = true,
                    Name = "OmenFLUXOlsWatchdog"
                };
                _watchdogThread.Start();
            }
        }

        public void StopWatchdog()
        {
            _watchdogActive = false;
            try
            {
                if (_watchdogThread != null && _watchdogThread.IsAlive)
                    _watchdogThread.Join(1000);
            }
            catch { }
            _watchdogThread = null;
        }

        private void WatchdogLoop()
        {
            while (_watchdogActive)
            {
                try
                {
                    ControlOwner owner = CurrentOwner;
                    if (owner.IsOmenFluxControlled())
                    {
                        int? pid = GetOlsPid();
                        if (pid.HasValue)
                        {
                            bool needSuspend;
                            lock (_lock)
                            {
                                needSuspend = !_isSuspended || _suspendedPid != pid.Value;
                            }
                            if (needSuspend)
                            {
                                TakeControl();
                            }
                        }
                    }
                }
                catch { }
                Thread.Sleep(1500);
            }
        }

        public int? GetOlsPid()
        {
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.ProcessName.Contains("lightstudio-background", StringComparison.OrdinalIgnoreCase))
                        {
                            int pid = p.Id;
                            return pid;
                        }
                    }
                    catch { }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch { }
            return null;
        }

        public bool IsOlsRunning() => GetOlsPid().HasValue;

        public bool IsHelperRunning()
        {
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        if (p.ProcessName.Contains("lightstudiohelper", StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                    catch { }
                    finally
                    {
                        p.Dispose();
                    }
                }
            }
            catch { }
            return false;
        }

        public bool TakeControl()
        {
            int? pid = GetOlsPid();
            if (!pid.HasValue)
            {
                lock (_lock)
                {
                    _currentOwner = ControlOwner.Standalone;
                }
                StateChanged?.Invoke(ControlOwner.Standalone);
                return true;
            }

            lock (_lock)
            {
                // Avoid redundant NtSuspendProcess calls which stack suspend counts
                if (_isSuspended && _suspendedPid == pid.Value)
                {
                    _currentOwner = ControlOwner.OmenFlux;
                    return true;
                }

                IntPtr hProc = NativeMethods.OpenProcess(
                    NativeMethods.PROCESS_SUSPEND_RESUME | NativeMethods.PROCESS_QUERY_INFORMATION,
                    false,
                    pid.Value);

                if (hProc == IntPtr.Zero)
                    return false;

                int status = NativeMethods.NtSuspendProcess(hProc);
                if (status != 0)
                {
                    NativeMethods.CloseHandle(hProc);
                    return false;
                }

                if (_processHandle != IntPtr.Zero)
                {
                    try { NativeMethods.CloseHandle(_processHandle); } catch { }
                }

                _processHandle = hProc;
                _suspendedPid = pid.Value;
                _isSuspended = true;
                _currentOwner = ControlOwner.OmenFlux;
            }

            StateChanged?.Invoke(ControlOwner.OmenFlux);
            return true;
        }

        public bool HandoverToOls()
        {
            int? pid;
            lock (_lock)
            {
                pid = _suspendedPid ?? GetOlsPid();
                if (_processHandle != IntPtr.Zero)
                {
                    try
                    {
                        NativeMethods.NtResumeProcess(_processHandle);
                        NativeMethods.CloseHandle(_processHandle);
                    }
                    catch { }
                    _processHandle = IntPtr.Zero;
                }
            }

            if (pid.HasValue)
            {
                ResumeAllOlsThreads(pid.Value);
                try
                {
                    IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_SUSPEND_RESUME, false, pid.Value);
                    if (hProc != IntPtr.Zero)
                    {
                        try
                        {
                            NativeMethods.NtResumeProcess(hProc);
                        }
                        finally
                        {
                            NativeMethods.CloseHandle(hProc);
                        }
                    }
                }
                catch { }
            }

            ControlOwner nextOwner = IsOlsRunning() ? ControlOwner.Ols : ControlOwner.Standalone;
            lock (_lock)
            {
                _isSuspended = false;
                _suspendedPid = null;
                _currentOwner = nextOwner;
            }

            StateChanged?.Invoke(nextOwner);
            return true;
        }

        private static void ResumeAllOlsThreads(int pid)
        {
            try
            {
                using Process proc = Process.GetProcessById(pid);
                foreach (ProcessThread t in proc.Threads)
                {
                    IntPtr hThread = NativeMethods.OpenThread(NativeMethods.THREAD_SUSPEND_RESUME, false, (uint)t.Id);
                    if (hThread != IntPtr.Zero)
                    {
                        try
                        {
                            int safety = 0;
                            while (safety++ < 64)
                            {
                                uint prev = NativeMethods.ResumeThread(hThread);
                                if (prev <= 1 || prev == uint.MaxValue)
                                    break;
                            }
                        }
                        finally
                        {
                            NativeMethods.CloseHandle(hThread);
                        }
                    }
                }
            }
            catch { }
        }

        public void EnsureOlsResumed()
        {
            StopWatchdog();
            lock (_lock)
            {
                if (_processHandle != IntPtr.Zero)
                {
                    try
                    {
                        NativeMethods.NtResumeProcess(_processHandle);
                        NativeMethods.CloseHandle(_processHandle);
                    }
                    catch { }
                    _processHandle = IntPtr.Zero;
                }
                if (_suspendedPid.HasValue)
                {
                    ResumeAllOlsThreads(_suspendedPid.Value);
                    _suspendedPid = null;
                }
                _isSuspended = false;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            EnsureOlsResumed();
        }
    }
}
