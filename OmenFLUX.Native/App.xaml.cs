using System;
using System.Linq;
using System.Windows;
using OmenFLUX.Effects;
using OmenFLUX.Hardware;
using OmenFLUX.Models;
using OmenFLUX.Services;

namespace OmenFLUX
{
    public partial class App : Application
    {
        private SingleInstanceService? _singleInstance;
        private SharedMemoryLighting? _shm;
        private OlsHandoverManager? _handover;
        private ProfileManager? _profiles;
        private StateManager? _state;
        private AnimationEngine? _engine;
        private TrayService? _tray;
        private MainWindow? _studioWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try
            {
                NativeMethods.SetCurrentProcessExplicitAppUserModelID("omenflux.keyboard.rgb.studio.v2");
            }
            catch { }

            string[] args = e.Args ?? Array.Empty<string>();
            bool backgroundMode = args.Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase));

            // Handle one-shot CLI operations (--take-control, --release, --profile, --set-colors)
            if (HandleOneShotCli(args))
            {
                Shutdown(0);
                return;
            }

            // Single-instance check: activate existing background instance if already running
            _singleInstance = new SingleInstanceService();
            if (!_singleInstance.TryAcquirePrimary())
            {
                if (!backgroundMode)
                    SingleInstanceService.SignalExistingInstance();
                Shutdown(0);
                return;
            }

            // Initialize core hardware, profiles, state, and animation services
            _shm = new SharedMemoryLighting();
            _profiles = new ProfileManager();
            _state = new StateManager();
            _handover = new OlsHandoverManager();
            _engine = new AnimationEngine(_shm);

            // Restore saved lighting configuration
            RgbColor[] savedColors = _state.State.ZoneColors;
            _engine.SetAllColors(savedColors);
            _engine.SetEffect(EffectTypeExtensions.ParseEffectType(_state.State.Effect));
            _engine.Speed = _state.State.Speed;
            _engine.Brightness = _state.State.Brightness;
            _engine.Start();

            // Restore control ownership (defaults to OmenFLUX)
            string savedOwner = _state.State.Owner ?? "OmenFLUX";
            bool omenOwns = savedOwner.Equals("OmenFLUX", StringComparison.OrdinalIgnoreCase)
                            || savedOwner.Equals("OmenPulse", StringComparison.OrdinalIgnoreCase)
                            || savedOwner.Equals("OmenGlow", StringComparison.OrdinalIgnoreCase);

            if (omenOwns)
            {
                try
                {
                    var wmi = new WmiBiosLighting();
                    if (wmi.IsAvailable())
                        wmi.SetZoneColors(savedColors);
                }
                catch { }

                _handover.TakeControl();
                _engine.Resume();
            }
            else
            {
                _engine.Pause();
                _handover.HandoverToOls();
            }

            // Sync autostart registry entry if enabled in state
            if (_state.State.Autostart && !_state.IsAutostartRegistered())
                _state.SetAutostart(true);

            // Start native Windows System Tray
            _tray = new TrayService(
                onOpenStudio: () => Dispatcher.Invoke(ShowStudioWindow),
                onTakeControl: () => Dispatcher.Invoke(TakeControlFromTray),
                onReleaseOls: () => Dispatcher.Invoke(ReleaseToOlsFromTray),
                onLoadPreset: name => Dispatcher.Invoke(() => LoadPresetFromTray(name)),
                onExit: () => Dispatcher.Invoke(ShutdownCleanly),
                getPresetNames: () => _profiles.ListProfiles());
            _tray.Start();

            _singleInstance.ActivateRequested += () => Dispatcher.Invoke(ShowStudioWindow);

            // Create main Studio window (show immediately unless launched with --background)
            _studioWindow = new MainWindow(_shm, _handover, _engine, _profiles, _state, _tray, ShutdownCleanly);
            MainWindow = _studioWindow;

            if (!backgroundMode)
            {
                ShowStudioWindow();
            }
        }

        private void ShowStudioWindow()
        {
            if (_studioWindow == null) return;

            if (!_studioWindow.IsVisible)
            {
                _studioWindow.Show();
            }

            if (_studioWindow.WindowState == WindowState.Minimized)
            {
                _studioWindow.WindowState = WindowState.Maximized;
            }

            _studioWindow.Activate();
            _studioWindow.Topmost = true;
            _studioWindow.Topmost = false;
            _studioWindow.Focus();
        }

        private void TakeControlFromTray()
        {
            if (_handover == null || _engine == null || _state == null) return;
            _handover.TakeControl();
            _engine.Resume();
            _state.State.Owner = "OmenFLUX";
            _state.SaveState();
            _studioWindow?.SyncUiFromServices();
        }

        private void ReleaseToOlsFromTray()
        {
            if (_handover == null || _engine == null || _state == null) return;
            _engine.Pause();
            _handover.HandoverToOls();
            _state.State.Owner = "OMEN Light Studio";
            _state.SaveState();
            _studioWindow?.SyncUiFromServices();
        }

        private void LoadPresetFromTray(string presetName)
        {
            if (_profiles == null || _engine == null || _handover == null || _state == null) return;
            Profile? prof = _profiles.LoadProfile(presetName);
            if (prof == null) return;

            _engine.SetAllColors(prof.ZoneColors);
            _engine.SetEffect(EffectTypeExtensions.ParseEffectType(prof.Effect));
            _engine.Speed = prof.Speed;
            _engine.Brightness = prof.Brightness;
            _handover.TakeControl();
            _engine.Resume();

            _state.State.ActiveProfile = prof.Name;
            _state.State.Effect = _engine.Effect.ToDisplayName();
            _state.State.Speed = _engine.Speed;
            _state.State.Brightness = _engine.Brightness;
            _state.State.ZoneColors = _engine.GetZoneColors();
            _state.State.Owner = "OmenFLUX";
            _state.SaveState();

            _studioWindow?.SyncUiFromServices();
        }

        public void ShutdownCleanly()
        {
            try { _studioWindow?.AllowRealClose(); } catch { }
            try { _tray?.Dispose(); } catch { }
            try { _engine?.Dispose(); } catch { }
            try { _handover?.HandoverToOls(); } catch { }
            try { _handover?.Dispose(); } catch { }
            try { _shm?.Dispose(); } catch { }
            try { _singleInstance?.Dispose(); } catch { }
            Shutdown(0);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _tray?.Dispose(); } catch { }
            try { _engine?.Dispose(); } catch { }
            try { _handover?.EnsureOlsResumed(); } catch { }
            try { _handover?.Dispose(); } catch { }
            try { _shm?.Dispose(); } catch { }
            try { _singleInstance?.Dispose(); } catch { }
            base.OnExit(e);
        }

        private static bool HandleOneShotCli(string[] args)
        {
            if (args.Length == 0) return false;

            if (args.Any(a => a.Equals("--take-control", StringComparison.OrdinalIgnoreCase)))
            {
                using var handover = new OlsHandoverManager();
                handover.TakeControl();
                return true;
            }

            if (args.Any(a => a.Equals("--release", StringComparison.OrdinalIgnoreCase)))
            {
                using var handover = new OlsHandoverManager();
                handover.HandoverToOls();
                return true;
            }

            int profileIdx = Array.FindIndex(args, a => a.Equals("--profile", StringComparison.OrdinalIgnoreCase));
            if (profileIdx >= 0 && profileIdx + 1 < args.Length)
            {
                string name = args[profileIdx + 1];
                var pm = new ProfileManager();
                Profile? prof = pm.LoadProfile(name);
                if (prof != null)
                {
                    using var handover = new OlsHandoverManager();
                    using var shm = new SharedMemoryLighting();
                    handover.TakeControl();
                    shm.WriteColors(prof.ZoneColors);
                }
                return true;
            }

            int colorsIdx = Array.FindIndex(args, a => a.Equals("--set-colors", StringComparison.OrdinalIgnoreCase));
            if (colorsIdx >= 0 && colorsIdx + 4 < args.Length)
            {
                var parsed = new RgbColor[4];
                for (int i = 0; i < 4; i++)
                {
                    string[] parts = args[colorsIdx + 1 + i].Split(',');
                    if (parts.Length >= 3 &&
                        int.TryParse(parts[0].Trim(), out int r) &&
                        int.TryParse(parts[1].Trim(), out int g) &&
                        int.TryParse(parts[2].Trim(), out int b))
                    {
                        parsed[i] = RgbColor.FromInts(r, g, b);
                    }
                }
                using var handover = new OlsHandoverManager();
                using var shm = new SharedMemoryLighting();
                handover.TakeControl();
                shm.WriteColors(parsed);
                return true;
            }

            return false;
        }
    }
}
