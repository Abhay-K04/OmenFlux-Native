using System;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.Json;
using OmenFLUX.Models;

namespace OmenFLUX.Hardware
{
    /// <summary>
    /// Shared Memory interface for HP OMEN Light Studio interop.
    /// Reads and writes 4-zone RGB lighting data via the 'FourZoneLightingData'
    /// memory-mapped file and 'OmenLightStudioMemoryMappedFileHelper' mutex.
    /// </summary>
    public sealed class SharedMemoryLighting : IDisposable
    {
        private const string MmfName = "FourZoneLightingData";
        private const string MutexName = "OmenLightStudioMemoryMappedFileHelper";
        private const long MmfCapacity = 655360; // 0xA0000 bytes, matching LightStudio

        private readonly object _ioLock = new();
        private MemoryMappedFile? _mmf;
        private MemoryMappedViewAccessor? _accessor;
        private IntPtr _mutexHandle = IntPtr.Zero;

        private RgbColor[]? _lastWrittenColors;
        private double _lastWrittenSeconds;
        private bool _disposed;

        private bool EnsureOpen()
        {
            if (_mmf != null && _accessor != null)
                return true;

            try
            {
                _mmf = MemoryMappedFile.CreateOrOpen(MmfName, MmfCapacity, MemoryMappedFileAccess.ReadWrite);
                _accessor = _mmf.CreateViewAccessor(0, 4096, MemoryMappedFileAccess.ReadWrite);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private IntPtr GetMutex()
        {
            if (_mutexHandle != IntPtr.Zero)
                return _mutexHandle;

            IntPtr h = NativeMethods.OpenMutexW(NativeMethods.SYNCHRONIZE, false, MutexName);
            if (h != IntPtr.Zero)
                _mutexHandle = h;
            return _mutexHandle;
        }

        public RgbColor[]? ReadCurrentColors()
        {
            lock (_ioLock)
            {
                if (_disposed || !EnsureOpen() || _accessor == null)
                    return null;

                IntPtr hMutex = GetMutex();
                bool acquired = false;
                if (hMutex != IntPtr.Zero)
                {
                    uint res = NativeMethods.WaitForSingleObject(hMutex, 100);
                    acquired = res == NativeMethods.WAIT_OBJECT_0;
                }

                try
                {
                    uint length = _accessor.ReadUInt32(0);
                    if (length == 0 || length >= 2048)
                        return null;

                    byte[] payloadBytes = new byte[length];
                    _accessor.ReadArray(4, payloadBytes, 0, (int)length);
                    string payload = Encoding.ASCII.GetString(payloadBytes);

                    using JsonDocument doc = JsonDocument.Parse(payload);
                    if (!doc.RootElement.TryGetProperty("FourZoneColors", out JsonElement arr) ||
                        arr.ValueKind != JsonValueKind.Array)
                    {
                        return null;
                    }

                    var hwColors = new RgbColor[4];
                    int idx = 0;
                    foreach (JsonElement elem in arr.EnumerateArray())
                    {
                        if (idx >= 4) break;
                        string? s = elem.GetString();
                        if (!string.IsNullOrEmpty(s))
                        {
                            string[] parts = s.Split(',');
                            if (parts.Length >= 3 &&
                                int.TryParse(parts[0].Trim(), out int r) &&
                                int.TryParse(parts[1].Trim(), out int g) &&
                                int.TryParse(parts[2].Trim(), out int b))
                            {
                                hwColors[idx] = RgbColor.FromInts(r, g, b);
                            }
                        }
                        idx++;
                    }

                    // Hardware MMF -> Logical mapping:
                    // MMF[3] = WASD (Logical 0), MMF[2] = Left (1), MMF[1] = Middle (2), MMF[0] = Right (3)
                    return new[] { hwColors[3], hwColors[2], hwColors[1], hwColors[0] };
                }
                catch
                {
                    return null;
                }
                finally
                {
                    if (acquired && hMutex != IntPtr.Zero)
                        NativeMethods.ReleaseMutex(hMutex);
                }
            }
        }

        public bool WriteColors(RgbColor[] colors, int lightbarType = -1, uint timeoutMs = 35)
        {
            if (colors == null || colors.Length != 4)
                throw new ArgumentException("Exactly 4 zone colors are required.", nameof(colors));

            lock (_ioLock)
            {
                if (_disposed)
                    return false;

                double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                if (_lastWrittenColors != null &&
                    ColorsEqual(colors, _lastWrittenColors) &&
                    (now - _lastWrittenSeconds) < 0.60)
                {
                    return true;
                }

                if (!EnsureOpen() || _accessor == null)
                    return false;

                // Map logical [WASD, Left, Middle, Right] -> hardware MMF [Right, Middle, Left, WASD]
                string[] colorStrings =
                {
                    $"{colors[3].R}, {colors[3].G}, {colors[3].B}",
                    $"{colors[2].R}, {colors[2].G}, {colors[2].B}",
                    $"{colors[1].R}, {colors[1].G}, {colors[1].B}",
                    $"{colors[0].R}, {colors[0].G}, {colors[0].B}"
                };

                string json = JsonSerializer.Serialize(new
                {
                    FourZoneColors = colorStrings,
                    Type = lightbarType
                });
                byte[] payload = Encoding.ASCII.GetBytes(json);

                IntPtr hMutex = GetMutex();
                bool acquired = false;
                if (hMutex != IntPtr.Zero)
                {
                    uint res = NativeMethods.WaitForSingleObject(hMutex, timeoutMs);
                    if (res != NativeMethods.WAIT_OBJECT_0)
                        return false;
                    acquired = true;
                }

                try
                {
                    _accessor.Write(0, (uint)payload.Length);
                    _accessor.WriteArray(4, payload, 0, payload.Length);
                    _accessor.Flush();

                    _lastWrittenColors = new[] { colors[0], colors[1], colors[2], colors[3] };
                    _lastWrittenSeconds = now;
                    return true;
                }
                catch
                {
                    return false;
                }
                finally
                {
                    if (acquired && hMutex != IntPtr.Zero)
                        NativeMethods.ReleaseMutex(hMutex);
                }
            }
        }

        private static bool ColorsEqual(RgbColor[] a, RgbColor[] b)
            => a[0] == b[0] && a[1] == b[1] && a[2] == b[2] && a[3] == b[3];

        public void Dispose()
        {
            lock (_ioLock)
            {
                if (_disposed) return;
                _disposed = true;

                if (_mutexHandle != IntPtr.Zero)
                {
                    try { NativeMethods.CloseHandle(_mutexHandle); } catch { }
                    _mutexHandle = IntPtr.Zero;
                }

                try { _accessor?.Dispose(); } catch { }
                _accessor = null;

                try { _mmf?.Dispose(); } catch { }
                _mmf = null;
            }
        }
    }
}
