using System;
using System.Collections.Generic;

namespace OmenFLUX.Models
{
    public enum EffectType
    {
        Static,
        Breathing,
        ColorWave,
        Spectrum,
        Heartbeat,
        Scanner,
        Aurora,
        Plasma,
        Glitch,
        Starlight,
        Cascade,
        SolarFlare,
        AudioPulse,
        Reactive,
        ApexOverdrive
    }

    public static class EffectTypeExtensions
    {
        public static readonly IReadOnlyList<EffectType> StandardDeckEffects = new[]
        {
            EffectType.Static,
            EffectType.Breathing,
            EffectType.ColorWave,
            EffectType.Spectrum,
            EffectType.Heartbeat,
            EffectType.Scanner,
            EffectType.Aurora,
            EffectType.Plasma,
            EffectType.Glitch,
            EffectType.Starlight,
            EffectType.Cascade,
            EffectType.SolarFlare,
            EffectType.AudioPulse,
            EffectType.Reactive
        };

        public static string ToDisplayName(this EffectType effect) => effect switch
        {
            EffectType.Static => "Static",
            EffectType.Breathing => "Breathing",
            EffectType.ColorWave => "Color Wave",
            EffectType.Spectrum => "Spectrum Cycle",
            EffectType.Heartbeat => "Heartbeat",
            EffectType.Scanner => "Knight Rider Scanner",
            EffectType.Aurora => "Prismatic Aurora",
            EffectType.Plasma => "Plasma Pulse",
            EffectType.Glitch => "Cyber Glitch",
            EffectType.Starlight => "Cosmic Starlight",
            EffectType.Cascade => "Binary Cascade",
            EffectType.SolarFlare => "Solar Flare",
            EffectType.AudioPulse => "Audio Pulse (Ambient)",
            EffectType.Reactive => "Reactive Ripple",
            EffectType.ApexOverdrive => "Apex Overdrive",
            _ => "Static"
        };

        public static string ToIconGlyph(this EffectType effect) => effect switch
        {
            EffectType.Static => "💡",
            EffectType.Breathing => "🫁",
            EffectType.ColorWave => "🌊",
            EffectType.Spectrum => "🌈",
            EffectType.Heartbeat => "💓",
            EffectType.Scanner => "🚨",
            EffectType.Aurora => "🌌",
            EffectType.Plasma => "🔮",
            EffectType.Glitch => "⚡",
            EffectType.Starlight => "✨",
            EffectType.Cascade => "🟢",
            EffectType.SolarFlare => "🔥",
            EffectType.AudioPulse => "🎼",
            EffectType.Reactive => "⌨️",
            EffectType.ApexOverdrive => "⚡",
            _ => "✨"
        };

        private static readonly Dictionary<string, EffectType> LegacyAliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Rainbow Cycle"] = EffectType.Spectrum,
            ["Fire & Embers"] = EffectType.SolarFlare,
            ["Fire  Embers"] = EffectType.SolarFlare,
            ["Northern Lights"] = EffectType.Aurora,
            ["Emergency Strobe"] = EffectType.Glitch,
            ["Emergency Glitch"] = EffectType.Glitch,
            ["Starfield Twinkle"] = EffectType.Starlight,
            ["Starlight Twinkle"] = EffectType.Starlight,
            ["Matrix Green"] = EffectType.Cascade,
            ["Digital Cascade"] = EffectType.Cascade,
            ["Reactive Typing"] = EffectType.Reactive,
            ["Vanguard Protocol"] = EffectType.ApexOverdrive,
            ["Apex Protocol"] = EffectType.ApexOverdrive,
            ["Vanguard"] = EffectType.ApexOverdrive,
            ["Apex Overdrive"] = EffectType.ApexOverdrive
        };

        public static EffectType ParseEffectType(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return EffectType.Static;

            string trimmed = name.Trim();
            foreach (EffectType eff in Enum.GetValues<EffectType>())
            {
                if (string.Equals(eff.ToDisplayName(), trimmed, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(eff.ToString(), trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return eff;
                }
            }

            if (LegacyAliases.TryGetValue(trimmed, out EffectType alias))
                return alias;

            return EffectType.Static;
        }
    }
}
