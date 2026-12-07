using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using OmenFLUX.Models;

namespace OmenFLUX.Services
{
    /// <summary>
    /// Persists active lighting state in %APPDATA%\OmenFLUX\config.json
    /// and manages Windows Registry HKCU Run autostart key.
    /// </summary>
    public sealed class StateManager
    {
        private const string RegRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "OmenFLUX";
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public string ConfigDir { get; }
        public string StateFile { get; }
        public AppConfig State { get; private set; }

        public StateManager()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            ConfigDir = Path.Combine(appData, "OmenFLUX");
            Directory.CreateDirectory(ConfigDir);
            StateFile = Path.Combine(ConfigDir, "config.json");

            if (!File.Exists(StateFile))
            {
                string[] legacyDirs =
                {
                    Path.Combine(appData, "OmenPulse"),
                    Path.Combine(appData, "OmenGlow")
                };
                foreach (string ldir in legacyDirs)
                {
                    string src = Path.Combine(ldir, "config.json");
                    if (File.Exists(src))
                    {
                        try
                        {
                            File.Copy(src, StateFile, overwrite: false);
                            break;
                        }
                        catch { }
                    }
                }
            }

            State = LoadState();
        }

        public AppConfig LoadState()
        {
            if (File.Exists(StateFile))
            {
                try
                {
                    string json = File.ReadAllText(StateFile);
                    AppConfig? loaded = JsonSerializer.Deserialize<AppConfig>(json);
                    if (loaded != null) return loaded;
                }
                catch { }
            }
            return new AppConfig();
        }

        public bool SaveState()
        {
            try
            {
                string json = JsonSerializer.Serialize(State, JsonOptions);
                File.WriteAllText(StateFile, json);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool IsAutostartRegistered()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegRunKey, writable: false);
                object? val = key?.GetValue(AppName);
                return val != null && !string.IsNullOrWhiteSpace(val.ToString());
            }
            catch
            {
                return false;
            }
        }

        public bool SetAutostart(bool enable)
        {
            try
            {
                string exePath = Environment.ProcessPath ?? string.Empty;
                if (string.IsNullOrWhiteSpace(exePath))
                    return false;

                string cmd = $"\"{exePath}\" --background";

                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegRunKey, writable: true);
                if (key == null) return false;

                foreach (string legacyApp in new[] { "OmenPulse", "OmenGlow", "OmenSpectrix" })
                {
                    try { key.DeleteValue(legacyApp, throwOnMissingValue: false); } catch { }
                }

                if (enable)
                {
                    key.SetValue(AppName, cmd, RegistryValueKind.String);
                }
                else
                {
                    key.DeleteValue(AppName, throwOnMissingValue: false);
                }

                State.Autostart = enable;
                SaveState();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
