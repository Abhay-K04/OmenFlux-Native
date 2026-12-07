using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OmenFLUX.Models;

namespace OmenFLUX.Services
{
    /// <summary>
    /// Manages JSON profiles stored in %APPDATA%\OmenGlow\profiles\ and the 20 curated presets.
    /// </summary>
    public sealed class ProfileManager
    {
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        private static readonly string[] LegacyDuplicates =
        {
            "Fire & Embers.json",
            "Fire  Embers.json",
            "Northern Lights.json",
            "Knight Rider.json",
            "Starfield Twinkle.json",
            "Rainbow Cycle.json",
            "Tokyo Cyber Glitch.json",
            "Emergency Strobe.json",
            "Reactive Typing.json",
            "Deep Ocean Abyss.json",
            "Matrix Green.json",
            "Ice Blizzard.json",
            "Toxic Biohazard.json",
            "Vaporwave Sunset.json",
            "Stealth Off.json"
        };

        public static readonly IReadOnlyList<Profile> DefaultPresets = new[]
        {
            Profile.Create("Apex Vanguard", "Apex Overdrive", 1.0, 1.0, new RgbColor[] { new(255, 215, 0), new(225, 0, 190), new(0, 240, 255), new(255, 35, 85) }),
            Profile.Create("Sakura Blossom", "Breathing", 0.8, 1.0, new RgbColor[] { new(255, 175, 205), new(255, 235, 242), new(215, 185, 255), new(175, 235, 250) }),
            Profile.Create("Quantum Prism", "Prismatic Aurora", 1.0, 1.0, new RgbColor[] { new(145, 255, 215), new(245, 165, 255), new(155, 225, 255), new(255, 225, 165) }),
            Profile.Create("OMEN Crimson", "Breathing", 1.0, 1.0, new RgbColor[] { new(255, 0, 30), new(255, 15, 0), new(200, 0, 20), new(255, 0, 50) }),
            Profile.Create("Cyberpunk 2077", "Color Wave", 1.2, 1.0, new RgbColor[] { new(255, 0, 110), new(0, 240, 255), new(255, 220, 0), new(140, 0, 255) }),
            Profile.Create("Neon Tokyo", "Prismatic Aurora", 1.1, 1.0, new RgbColor[] { new(255, 0, 128), new(128, 0, 255), new(0, 255, 200), new(255, 0, 80) }),
            Profile.Create("Abyssal Trench", "Plasma Pulse", 0.9, 1.0, new RgbColor[] { new(0, 180, 255), new(0, 80, 220), new(0, 240, 180), new(0, 40, 160) }),
            Profile.Create("Inferno Forge", "Solar Flare", 1.2, 1.0, new RgbColor[] { new(255, 20, 0), new(255, 90, 0), new(255, 170, 0), new(200, 10, 0) }),
            Profile.Create("Glacial Tundra", "Breathing", 0.8, 1.0, new RgbColor[] { new(220, 245, 255), new(0, 200, 255), new(80, 160, 255), new(180, 230, 255) }),
            Profile.Create("Acid Wasteland", "Color Wave", 1.3, 1.0, new RgbColor[] { new(160, 255, 0), new(80, 255, 20), new(220, 255, 0), new(30, 220, 40) }),
            Profile.Create("Synthwave 1984", "Spectrum Cycle", 1.0, 1.0, new RgbColor[] { new(255, 20, 147), new(138, 43, 226), new(255, 140, 0), new(0, 255, 240) }),
            Profile.Create("Event Horizon", "Cosmic Starlight", 1.0, 1.0, new RgbColor[] { new(20, 0, 70), new(90, 0, 180), new(0, 180, 255), new(130, 0, 255) }),
            Profile.Create("Solar Corona", "Solar Flare", 1.1, 1.0, new RgbColor[] { new(255, 215, 0), new(255, 255, 220), new(255, 140, 0), new(255, 80, 0) }),
            Profile.Create("Bioluminescence", "Breathing", 0.9, 1.0, new RgbColor[] { new(0, 255, 160), new(0, 220, 255), new(100, 255, 80), new(0, 190, 210) }),
            Profile.Create("Valkyrie Flight", "Color Wave", 1.1, 1.0, new RgbColor[] { new(255, 200, 80), new(0, 220, 230), new(230, 180, 50), new(80, 200, 255) }),
            Profile.Create("Ghost Recon", "Static", 1.0, 1.0, new RgbColor[] { new(40, 255, 40), new(10, 180, 30), new(30, 210, 20), new(60, 255, 50) }),
            Profile.Create("Hyperdrive Jump", "Binary Cascade", 1.5, 1.0, new RgbColor[] { new(255, 255, 255), new(0, 230, 255), new(0, 140, 255), new(180, 100, 255) }),
            Profile.Create("Blood Moon", "Heartbeat", 1.0, 1.0, new RgbColor[] { new(180, 0, 0), new(255, 10, 20), new(120, 0, 10), new(220, 0, 0) }),
            Profile.Create("Chroma Symphony", "Audio Pulse (Ambient)", 1.2, 1.0, new RgbColor[] { new(255, 0, 90), new(0, 210, 255), new(160, 0, 255), new(0, 255, 180) }),
            Profile.Create("Stealth (Blackout)", "Static", 1.0, 0.0, new RgbColor[] { new(0, 0, 0), new(0, 0, 0), new(0, 0, 0), new(0, 0, 0) })
        };

        public string ProfilesDir { get; }

        public ProfileManager(string? profilesDir = null)
        {
            if (!string.IsNullOrWhiteSpace(profilesDir))
            {
                ProfilesDir = profilesDir;
            }
            else
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                ProfilesDir = Path.Combine(appData, "OmenGlow", "profiles");
            }

            Directory.CreateDirectory(ProfilesDir);
            EnsureDefaultPresets();
        }

        public void EnsureDefaultPresets()
        {
            foreach (string legacyFile in LegacyDuplicates)
            {
                string fp = Path.Combine(ProfilesDir, legacyFile);
                if (File.Exists(fp))
                {
                    try { File.Delete(fp); } catch { }
                }
            }

            foreach (Profile preset in DefaultPresets)
            {
                string fp = Path.Combine(ProfilesDir, $"{preset.Name}.json");
                if (!File.Exists(fp))
                {
                    SaveProfile(preset);
                }
                else if (preset.Name == "Apex Vanguard")
                {
                    Profile? existing = LoadProfile("Apex Vanguard");
                    if (existing == null || existing.Effect != "Apex Overdrive")
                    {
                        SaveProfile(preset);
                    }
                }
            }
        }

        public List<string> ListProfiles()
        {
            var names = new List<string>();
            try
            {
                foreach (string file in Directory.EnumerateFiles(ProfilesDir, "*.json"))
                {
                    names.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
            catch { }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        public List<Profile> GetAllProfiles()
        {
            var list = new List<Profile>();
            foreach (string name in ListProfiles())
            {
                Profile? p = LoadProfile(name);
                if (p != null) list.Add(p);
            }
            return list;
        }

        public Profile? LoadProfile(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            string fp = Path.Combine(ProfilesDir, $"{name}.json");

            if (!File.Exists(fp))
            {
                string? match = Directory.EnumerateFiles(ProfilesDir, "*.json")
                    .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase));
                if (match == null) return null;
                fp = match;
            }

            try
            {
                string json = File.ReadAllText(fp);
                return JsonSerializer.Deserialize<Profile>(json);
            }
            catch
            {
                return null;
            }
        }

        public bool SaveProfile(Profile profile)
        {
            try
            {
                string safeName = SanitizeFileName(profile.Name);
                if (string.IsNullOrWhiteSpace(safeName)) return false;
                profile.Name = safeName;

                string fp = Path.Combine(ProfilesDir, $"{safeName}.json");
                string json = JsonSerializer.Serialize(profile, JsonOptions);
                File.WriteAllText(fp, json);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool DeleteProfile(string name)
        {
            try
            {
                string fp = Path.Combine(ProfilesDir, $"{name}.json");
                if (File.Exists(fp))
                {
                    File.Delete(fp);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static string GetProfileIcon(string? name)
        {
            string n = (name ?? string.Empty).ToLowerInvariant();
            if (n.Contains("apex") || n.Contains("vanguard")) return "🛡️";
            if (n.Contains("sakura") || n.Contains("blossom")) return "🌸";
            if (n.Contains("quantum") || n.Contains("prism")) return "🔮";
            if (n.Contains("crimson") || n.Contains("omen")) return "💎";
            if (n.Contains("cyberpunk")) return "🌆";
            if (n.Contains("tokyo")) return "🗼";
            if (n.Contains("abyssal") || n.Contains("trench") || n.Contains("ocean")) return "🦑";
            if (n.Contains("inferno") || n.Contains("forge")) return "🌋";
            if (n.Contains("glacial") || n.Contains("tundra") || n.Contains("ice") || n.Contains("frost")) return "❄️";
            if (n.Contains("acid") || n.Contains("wasteland") || n.Contains("toxic") || n.Contains("biohazard")) return "☣️";
            if (n.Contains("synthwave") || n.Contains("1984") || n.Contains("sunset") || n.Contains("vaporwave")) return "🌇";
            if (n.Contains("horizon") || n.Contains("event")) return "🕳️";
            if (n.Contains("bioluminescence")) return "🌿";
            if (n.Contains("blood moon") || n.Contains("blood")) return "🌑";
            if (n.Contains("chroma") || n.Contains("chrome") || n.Contains("symphony")) return "🎼";
            if (n.Contains("ghost") || n.Contains("recon")) return "🎯";
            if (n.Contains("hyperdrive") || n.Contains("jump") || n.Contains("space")) return "🚀";
            if (n.Contains("valkyrie")) return "⚔️";
            if (n.Contains("solar") || n.Contains("corona")) return "☀️";
            if (n.Contains("reactive") || n.Contains("typing") || n.Contains("ripple")) return "⌨️";
            if (n.Contains("strobe") || n.Contains("emergency")) return "🚨";
            if (n.Contains("rainbow") || n.Contains("spectrum")) return "🌈";
            if (n.Contains("stealth") || n.Contains("off") || n.Contains("dark")) return "🌑";
            return "🎨";
        }

        private static string SanitizeFileName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string cleaned = new string(name.Trim().Where(c => !invalid.Contains(c)).ToArray());
            return cleaned;
        }
    }
}
