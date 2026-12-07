using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using OmenFLUX.Hardware;
using OmenFLUX.Models;

namespace OmenFLUX.Effects
{
    /// <summary>
    /// 30 FPS hardware lighting engine + 125 Hz key polling thread with all 15
    /// procedural effects (including exclusive Apex Overdrive), Hermite cubic
    /// cross-fade transitions, and 100ms deep power throttling when static.
    /// </summary>
    public sealed class AnimationEngine : IDisposable
    {
        private readonly SharedMemoryLighting _shm;
        private readonly object _lock = new();
        private readonly Random _rng = new();

        private volatile bool _active;
        private volatile bool _paused;
        private Thread? _renderThread;
        private Thread? _keyThread;
        private bool _timerPeriodSet;
        private bool _disposed;

        private EffectType _effect = EffectType.Static;
        private double _speed = 1.0;
        private double _brightness = 1.0;
        private RgbColor[] _zoneColors =
        {
            new(255, 0, 80),
            new(0, 200, 255),
            new(140, 0, 255),
            new(0, 255, 170)
        };

        private RgbColor[] _lastRenderedFrame;
        private RgbColor[] _transitionStartFrame;
        private double _transitionStartTime;
        private const double TransitionDuration = 0.35; // 350ms Hermite smoothstep
        private const int TargetFps = 30;

        // Effect internal states
        private readonly double[] _zonePressTimes = new double[4];
        private readonly double[] _starIntensities = { 0.1, 0.1, 0.1, 0.1 };
        private readonly double[] _starTargets = { 0.1, 0.1, 0.1, 0.1 };
        private double _nextStarTick;
        private double _overdriveHeat;
        private double _lastHeatTick;

        public event Action<RgbColor[]>? FrameRendered;

        private static readonly Dictionary<int, int> KeyZoneMap = BuildKeyZoneMap();
        private static readonly int[] ReactiveVirtualKeys;

        static AnimationEngine()
        {
            ReactiveVirtualKeys = new int[KeyZoneMap.Count];
            int i = 0;
            foreach (int vk in KeyZoneMap.Keys)
                ReactiveVirtualKeys[i++] = vk;
        }

        private static Dictionary<int, int> BuildKeyZoneMap()
        {
            var map = new Dictionary<int, int>
            {
                // Zone 0: WASD ONLY
                [0x57] = 0, [0x41] = 0, [0x53] = 0, [0x44] = 0,

                // Zone 1: Left non-WASD
                [0x1B] = 1,
                [0x70] = 1, [0x71] = 1, [0x72] = 1, [0x73] = 1,
                [0xC0] = 1,
                [0x31] = 1, [0x32] = 1, [0x33] = 1, [0x34] = 1,
                [0x09] = 1,
                [0x51] = 1, [0x45] = 1,
                [0x14] = 1,
                [0xA0] = 1,
                [0x5A] = 1, [0x58] = 1, [0x43] = 1,
                [0xA2] = 1,
                [0x5B] = 1, [0x5C] = 1,
                [0xA4] = 1,
                [0xE2] = 1,

                // Zone 2: Center / Middle
                [0x74] = 2, [0x75] = 2, [0x76] = 2, [0x77] = 2, [0x78] = 2, [0x79] = 2,
                [0x35] = 2, [0x36] = 2, [0x37] = 2, [0x38] = 2, [0x39] = 2, [0x30] = 2,
                [0x52] = 2, [0x54] = 2, [0x59] = 2, [0x55] = 2, [0x49] = 2, [0x4F] = 2,
                [0x46] = 2, [0x47] = 2, [0x48] = 2, [0x4A] = 2, [0x4B] = 2, [0x4C] = 2,
                [0x56] = 2, [0x42] = 2, [0x4E] = 2, [0x4D] = 2,
                [0xBC] = 2, [0xBE] = 2, [0x20] = 2, [0xA5] = 2, [0x5D] = 2,

                // Zone 3: Right / Navigation / Arrows / Enter
                [0x7A] = 3, [0x7B] = 3,
                [0xBD] = 3, [0xBB] = 3,
                [0x08] = 3,
                [0x50] = 3,
                [0xDB] = 3, [0xDD] = 3, [0xDC] = 3,
                [0xBA] = 3, [0xDE] = 3,
                [0x0D] = 3,
                [0xBF] = 3,
                [0xA1] = 3, [0xA3] = 3,
                [0x26] = 3, [0x28] = 3, [0x25] = 3, [0x27] = 3,
                [0x21] = 3, [0x22] = 3, [0x23] = 3, [0x24] = 3,
                [0x2C] = 3, [0x2D] = 3, [0x2E] = 3,
                [0x13] = 3
            };

            for (int vk = 0x60; vk < 0x70; vk++)
                map[vk] = 3;

            return map;
        }

        public AnimationEngine(SharedMemoryLighting shm)
        {
            _shm = shm;
            _lastRenderedFrame = CloneColors(_zoneColors);
            _transitionStartFrame = CloneColors(_zoneColors);
            _lastHeatTick = NowSeconds();

            try
            {
                if (NativeMethods.timeBeginPeriod(1) == 0)
                    _timerPeriodSet = true;
            }
            catch { }
        }

        public EffectType Effect
        {
            get { lock (_lock) return _effect; }
            set { SetEffect(value); }
        }

        public double Speed
        {
            get { lock (_lock) return _speed; }
            set { lock (_lock) _speed = Math.Clamp(value, 0.1, 5.0); }
        }

        public double Brightness
        {
            get { lock (_lock) return _brightness; }
            set { lock (_lock) _brightness = Math.Clamp(value, 0.0, 1.0); }
        }

        public RgbColor[] GetZoneColors()
        {
            lock (_lock) return CloneColors(_zoneColors);
        }

        public RgbColor[] GetLatestRenderedColors()
        {
            lock (_lock) return CloneColors(_lastRenderedFrame);
        }

        public void TriggerTransition()
        {
            lock (_lock)
            {
                _transitionStartFrame = CloneColors(_lastRenderedFrame);
                _transitionStartTime = NowSeconds();
            }
        }

        public void SetEffect(EffectType effect)
        {
            lock (_lock)
            {
                if (_effect != effect)
                {
                    _effect = effect;
                    _transitionStartFrame = CloneColors(_lastRenderedFrame);
                    _transitionStartTime = NowSeconds();
                }
            }
        }

        public void SetZoneColor(int zoneIdx, RgbColor color)
        {
            if (zoneIdx < 0 || zoneIdx >= 4) return;
            lock (_lock)
            {
                _zoneColors[zoneIdx] = color;
                _transitionStartFrame = CloneColors(_lastRenderedFrame);
                _transitionStartTime = NowSeconds();
            }
        }

        public void SetAllColors(RgbColor[] colors)
        {
            if (colors == null || colors.Length == 0) return;
            lock (_lock)
            {
                for (int i = 0; i < 4; i++)
                {
                    _zoneColors[i] = i < colors.Length ? colors[i] : new RgbColor(255, 255, 255);
                }
                _transitionStartFrame = CloneColors(_lastRenderedFrame);
                _transitionStartTime = NowSeconds();
            }
        }

        public void TriggerKeyPress(int zone)
        {
            if (zone < 0 || zone >= 4) return;
            double now = NowSeconds();
            lock (_lock)
            {
                _zonePressTimes[zone] = now;
                _transitionStartTime = 0.0;
                if (_effect == EffectType.ApexOverdrive)
                    _overdriveHeat = Math.Min(1.0, _overdriveHeat + 0.25);
            }
        }

        public void Start()
        {
            if (_active) return;
            _active = true;
            _paused = false;

            _renderThread = new Thread(RunLoop)
            {
                IsBackground = true,
                Name = "OmenFLUXAnimation"
            };
            _renderThread.Start();

            _keyThread = new Thread(RunKeyLoop)
            {
                IsBackground = true,
                Name = "OmenFLUXKeyDetection"
            };
            _keyThread.Start();
        }

        public void Stop()
        {
            _active = false;
            try
            {
                if (_renderThread != null && _renderThread.IsAlive)
                    _renderThread.Join(1000);
            }
            catch { }
            _renderThread = null;

            try
            {
                if (_keyThread != null && _keyThread.IsAlive)
                    _keyThread.Join(1000);
            }
            catch { }
            _keyThread = null;
        }

        public void Pause() => _paused = true;

        public void Resume()
        {
            _paused = false;
            TriggerTransition();
        }

        private void RunKeyLoop()
        {
            while (_active)
            {
                EffectType currentEffect;
                lock (_lock) currentEffect = _effect;

                if (_paused || (currentEffect != EffectType.Reactive && currentEffect != EffectType.ApexOverdrive))
                {
                    Thread.Sleep(40);
                    continue;
                }

                double now = NowSeconds();
                for (int i = 0; i < ReactiveVirtualKeys.Length; i++)
                {
                    int vk = ReactiveVirtualKeys[i];
                    short st = NativeMethods.GetAsyncKeyState(vk);
                    if ((st & 0x8000) != 0)
                    {
                        if (KeyZoneMap.TryGetValue(vk, out int z) && z >= 0 && z < 4)
                        {
                            lock (_lock)
                            {
                                _zonePressTimes[z] = now;
                                _transitionStartTime = 0.0;
                                if (_effect == EffectType.ApexOverdrive)
                                    _overdriveHeat = Math.Min(1.0, _overdriveHeat + 0.18);
                            }
                        }
                    }
                }
                Thread.Sleep(8); // 125 Hz polling
            }
        }

        private void RunLoop()
        {
            double startTime = NowSeconds();
            double interval = 1.0 / TargetFps;

            while (_active)
            {
                double loopStart = NowSeconds();
                double elapsed = loopStart - startTime;

                if (!_paused)
                {
                    RgbColor[] colors;
                    lock (_lock)
                    {
                        colors = ComputeFrame(elapsed);
                    }

                    _shm.WriteColors(colors);

                    try
                    {
                        FrameRendered?.Invoke(colors);
                    }
                    catch { }
                }
                else
                {
                    RgbColor[]? olsColors = _shm.ReadCurrentColors();
                    if (olsColors != null)
                    {
                        lock (_lock) _lastRenderedFrame = CloneColors(olsColors);
                        try { FrameRendered?.Invoke(olsColors); } catch { }
                    }
                }

                bool isStaticSettled;
                lock (_lock)
                {
                    bool isTransitioning = _transitionStartTime > 0 &&
                                           (NowSeconds() - _transitionStartTime) < TransitionDuration;
                    isStaticSettled = _effect == EffectType.Static && !isTransitioning;
                }

                if (isStaticSettled)
                {
                    Thread.Sleep(100); // Deep power optimization for CPU C-states
                }
                else
                {
                    double workDuration = NowSeconds() - loopStart;
                    double sleepSec = interval - workDuration;
                    if (sleepSec > 0.002)
                        Thread.Sleep((int)((sleepSec - 0.001) * 1000.0));

                    while ((NowSeconds() - loopStart) < interval && _active)
                        Thread.Yield();
                }
            }
        }

        private RgbColor[] ComputeFrame(double t)
        {
            RgbColor[] rawFrame = ComputeRawFrame(t);
            double now = NowSeconds();

            if (_transitionStartTime > 0)
            {
                double elapsedTrans = now - _transitionStartTime;
                if (elapsedTrans < TransitionDuration)
                {
                    double p = Math.Clamp(elapsedTrans / TransitionDuration, 0.0, 1.0);
                    double ease = p * p * (3.0 - 2.0 * p); // Hermite cubic smoothstep
                    var blended = new RgbColor[4];
                    for (int i = 0; i < 4; i++)
                        blended[i] = RgbColor.Lerp(_transitionStartFrame[i], rawFrame[i], ease);

                    _lastRenderedFrame = blended;
                    return blended;
                }
                _transitionStartTime = 0.0;
            }

            _lastRenderedFrame = rawFrame;
            return rawFrame;
        }

        private RgbColor[] ComputeRawFrame(double t)
        {
            double scaledT = t * _speed;
            double bri = Math.Clamp(_brightness, 0.0, 1.0);
            var frames = new RgbColor[4];

            switch (_effect)
            {
                case EffectType.Static:
                    for (int i = 0; i < 4; i++)
                        frames[i] = Scale(_zoneColors[i], bri);
                    return frames;

                case EffectType.Breathing:
                {
                    double factor = (Math.Sin(scaledT * Math.PI) + 1.0) / 2.0;
                    double curve = 0.05 + 0.95 * Math.Pow(factor, 1.6);
                    double finalBri = curve * bri;
                    for (int i = 0; i < 4; i++)
                        frames[i] = Scale(_zoneColors[i], finalBri);
                    return frames;
                }

                case EffectType.ColorWave:
                    for (int i = 0; i < 4; i++)
                    {
                        double phase = scaledT * 2.5 - i * 1.1;
                        double intensity = (Math.Sin(phase) + 1.0) / 2.0;
                        double curve = 0.1 + 0.9 * (intensity * intensity);
                        frames[i] = Scale(_zoneColors[i], curve * bri);
                    }
                    return frames;

                case EffectType.Spectrum:
                    for (int i = 0; i < 4; i++)
                    {
                        double hue = (scaledT * 0.22 + i * 0.14) % 1.0;
                        frames[i] = RgbColor.FromHsv(hue, 1.0, bri);
                    }
                    return frames;

                case EffectType.Heartbeat:
                {
                    const double period = 1.25;
                    for (int i = 0; i < 4; i++)
                    {
                        double pos = (((scaledT - i * 0.05) % period) + period) % period / period;
                        double pulse = 0.0;
                        if (pos >= 0.0 && pos < 0.15)
                            pulse = Math.Sin(pos / 0.15 * Math.PI);
                        else if (pos >= 0.20 && pos < 0.35)
                            pulse = 0.75 * Math.Sin((pos - 0.20) / 0.15 * Math.PI);

                        double curve = 0.06 + 0.94 * pulse;
                        frames[i] = Scale(_zoneColors[i], curve * bri);
                    }
                    return frames;
                }

                case EffectType.Scanner:
                {
                    double pos = (Math.Sin(scaledT * 2.8) + 1.0) / 2.0 * 3.0;
                    for (int i = 0; i < 4; i++)
                    {
                        double dist = Math.Abs(i - pos);
                        double intensity = Math.Pow(Math.Max(0.04, 1.0 - dist * 0.75), 2.2);
                        frames[i] = Scale(_zoneColors[i], intensity * bri);
                    }
                    return frames;
                }

                case EffectType.Aurora:
                    for (int i = 0; i < 4; i++)
                    {
                        double wave1 = (Math.Sin(scaledT * 1.2 + i * 0.8) + 1.0) / 2.0;
                        double wave2 = (Math.Sin(scaledT * 0.7 - i * 1.3) + 1.0) / 2.0;
                        double hue = (0.38 + wave1 * 0.20 + wave2 * 0.22) % 1.0;
                        double val = (0.20 + 0.80 * (wave1 * 0.6 + wave2 * 0.4)) * bri;
                        frames[i] = RgbColor.FromHsv(hue, 0.95, val);
                    }
                    return frames;

                case EffectType.Plasma:
                    for (int i = 0; i < 4; i++)
                    {
                        double v1 = Math.Sin(scaledT * 1.5 + i * 1.2);
                        double v2 = Math.Sin(scaledT * 2.3 - i * 1.7);
                        double v3 = Math.Sin((scaledT * 1.8 + i * 0.9) * 0.7);
                        double plasma = (v1 + v2 + v3 + 3.0) / 6.0;
                        var (h, s, _) = _zoneColors[i].ToHsv();
                        double hue = (h + (plasma - 0.5) * 0.25 + 1.0) % 1.0;
                        double val = (0.25 + 0.75 * Math.Pow(plasma, 1.5)) * bri;
                        frames[i] = RgbColor.FromHsv(hue, Math.Max(0.8, s), val);
                    }
                    return frames;

                case EffectType.Glitch:
                {
                    int beat = ((int)(scaledT * 8.0)) % 16;
                    bool isStrobe = beat is 0 or 2 or 7 or 8 or 13;
                    for (int i = 0; i < 4; i++)
                    {
                        if (isStrobe)
                        {
                            if ((beat + i) % 2 == 0)
                                frames[i] = RgbColor.FromInts((int)(255 * bri), (int)(255 * bri), (int)(255 * bri));
                            else
                                frames[i] = Scale(_zoneColors[i], bri);
                        }
                        else
                        {
                            frames[i] = Scale(_zoneColors[i], 0.2 * bri);
                        }
                    }
                    return frames;
                }

                case EffectType.Starlight:
                {
                    double now = NowSeconds();
                    if (now > _nextStarTick)
                    {
                        _nextStarTick = now + 0.12 + _rng.NextDouble() * 0.20;
                        int targetZone = _rng.Next(0, 4);
                        double[] choices = { 0.15, 0.85, 1.0 };
                        _starTargets[targetZone] = choices[_rng.Next(choices.Length)];
                    }

                    for (int i = 0; i < 4; i++)
                    {
                        _starIntensities[i] += (_starTargets[i] - _starIntensities[i]) * 0.16;
                        double lvl = Math.Clamp(_starIntensities[i], 0.08, 1.0);
                        double glint = Math.Max(0.0, (lvl - 0.7) / 0.3);
                        var c = _zoneColors[i];
                        frames[i] = RgbColor.FromInts(
                            (int)(Math.Min(255.0, c.R * lvl + 255.0 * glint) * bri),
                            (int)(Math.Min(255.0, c.G * lvl + 255.0 * glint) * bri),
                            (int)(Math.Min(255.0, c.B * lvl + 255.0 * glint) * bri));

                        if (_starTargets[i] > 0.5 && _starIntensities[i] > 0.75)
                            _starTargets[i] = 0.12;
                    }
                    return frames;
                }

                case EffectType.Cascade:
                    for (int i = 0; i < 4; i++)
                    {
                        double pos = (scaledT * 1.8 + i * 0.35) % 1.0;
                        double intensity = Math.Exp(-pos * 4.0);
                        double curve = 0.1 + 0.9 * intensity;
                        double glint = Math.Max(0.0, 1.0 - pos * 5.0);
                        var c = _zoneColors[i];
                        frames[i] = RgbColor.FromInts(
                            (int)(Math.Min(255.0, c.R * curve + 200.0 * glint) * bri),
                            (int)(Math.Min(255.0, c.G * curve + 255.0 * glint) * bri),
                            (int)(Math.Min(255.0, c.B * curve + 220.0 * glint) * bri));
                    }
                    return frames;

                case EffectType.SolarFlare:
                    for (int i = 0; i < 4; i++)
                    {
                        double flicker =
                            0.50 +
                            0.28 * Math.Sin(scaledT * 8.5 + i * 2.4) +
                            0.15 * Math.Sin(scaledT * 14.2 - i * 1.8) +
                            0.07 * Math.Sin(scaledT * 24.6 + i * 4.1);
                        double heat = Math.Clamp(flicker, 0.1, 1.0);
                        int r = (int)(255 * heat);
                        int g = (int)Math.Min(255.0, 30.0 + 190.0 * Math.Pow(heat, 1.8));
                        int b = (int)Math.Min(255.0, 10.0 + 60.0 * Math.Pow(heat, 3.0));
                        frames[i] = RgbColor.FromInts((int)(r * bri), (int)(g * bri), (int)(b * bri));
                    }
                    return frames;

                case EffectType.AudioPulse:
                {
                    const double period = 0.85;
                    double scaledPos = (scaledT % period) / period;
                    double bassThump = Math.Exp(-scaledPos * 6.0);
                    double midSwell = 0.4 * (Math.Sin(scaledT * 4.0) + 1.0) / 2.0;
                    double intensity = 0.12 + 0.88 * Math.Max(bassThump, midSwell);
                    for (int i = 0; i < 4; i++)
                        frames[i] = Scale(_zoneColors[i], intensity * bri);
                    return frames;
                }

                case EffectType.Reactive:
                {
                    double now = NowSeconds();
                    double decayRate = 3.6 * Math.Max(0.2, _speed);
                    double maxDuration = 1.4 / decayRate;
                    for (int i = 0; i < 4; i++)
                    {
                        double dt = now - _zonePressTimes[i];
                        double intensity = (dt >= 0.0 && dt < maxDuration) ? Math.Exp(-dt * decayRate) : 0.0;
                        frames[i] = Scale(_zoneColors[i], intensity * bri);
                    }
                    return frames;
                }

                case EffectType.ApexOverdrive:
                {
                    double now = NowSeconds();
                    double dtHeat = Math.Clamp(now - _lastHeatTick, 0.001, 0.1);
                    _lastHeatTick = now;
                    _overdriveHeat = Math.Max(0.0, _overdriveHeat - dtHeat * 0.35);
                    double heat = _overdriveHeat;

                    double speedMult = 1.0 + heat * 2.5;
                    double effT = scaledT * speedMult;

                    double laserPos = (Math.Sin(effT * 2.8) + 1.0) / 2.0 * 3.0;
                    double laserPos2 = (Math.Cos(effT * 3.6 + 0.5) + 1.0) / 2.0 * 3.0;

                    for (int i = 0; i < 4; i++)
                    {
                        var c = _zoneColors[i];
                        double ambWave = (Math.Sin(effT * 1.8 + i * 1.3) + 1.0) / 2.0;
                        double ambientFloor = 0.42 + 0.38 * ambWave;

                        double dist1 = Math.Abs(i - laserPos);
                        double beam1 = Math.Pow(Math.Max(0.0, 1.0 - dist1 * 0.75), 2.0);

                        double dist2 = Math.Abs(i - laserPos2);
                        double beam2 = Math.Pow(Math.Max(0.0, 1.0 - dist2 * 0.85), 2.2) * (0.3 + 0.7 * heat);

                        double dtPress = now - _zonePressTimes[i];
                        double pressSurge = (dtPress >= 0.0 && dtPress < 0.6) ? Math.Exp(-dtPress * 5.0) : 0.0;

                        double strobe = 0.0;
                        if (heat > 0.35)
                        {
                            double strobeFreq = 14.0 + heat * 18.0;
                            bool isOn = Math.Sin(effT * strobeFreq + i * 2.1) > 0.0;
                            strobe = (isOn ? 0.35 : 0.0) * ((heat - 0.35) / 0.65);
                        }

                        double totalLumen = Math.Min(1.8, ambientFloor + beam1 * 0.70 + beam2 * 0.50 + pressSurge * 0.90 + strobe);
                        double glint = Math.Max(0.0, totalLumen - 0.90) / 0.70;

                        if (i == 0)
                        {
                            frames[i] = RgbColor.FromInts(
                                (int)(Math.Min(255.0, c.R * totalLumen + 80.0 * glint) * bri),
                                (int)(Math.Min(255.0, c.G * totalLumen + 70.0 * glint + 30.0 * heat * pressSurge) * bri),
                                (int)(Math.Min(255.0, c.B * totalLumen + 200.0 * glint + 160.0 * heat * pressSurge) * bri));
                        }
                        else
                        {
                            double sparkBoost = 180.0 * glint * (0.4 + 0.6 * heat);
                            frames[i] = RgbColor.FromInts(
                                (int)(Math.Min(255.0, c.R * totalLumen + sparkBoost) * bri),
                                (int)(Math.Min(255.0, c.G * totalLumen + sparkBoost) * bri),
                                (int)(Math.Min(255.0, c.B * totalLumen + sparkBoost + 50.0 * pressSurge) * bri));
                        }
                    }
                    return frames;
                }

                default:
                    return CloneColors(_zoneColors);
            }
        }

        private static RgbColor Scale(RgbColor c, double factor)
            => RgbColor.FromInts((int)(c.R * factor), (int)(c.G * factor), (int)(c.B * factor));

        private static RgbColor[] CloneColors(RgbColor[] src)
            => new[] { src[0], src[1], src[2], src[3] };

        private static double NowSeconds()
            => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            if (_timerPeriodSet)
            {
                try { NativeMethods.timeEndPeriod(1); } catch { }
                _timerPeriodSet = false;
            }
        }
    }
}
