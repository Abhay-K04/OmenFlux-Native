using System;
using OmenFLUX.Models;

namespace OmenFLUX.Services
{
    public sealed record HarmonicPalettePreset(string Name, RgbColor[] Colors);

    /// <summary>
    /// Exact port of OmenFLUX Chroma Studio harmonic palette generator (pastel, radiant tint,
    /// zone tactical accent, and vivid/neon colorways) plus curated 6 palette chips.
    /// </summary>
    public static class PaletteGenerator
    {
        private static readonly Random Rng = new();

        public static readonly HarmonicPalettePreset[] CuratedPalettes =
        {
            new("Cyberpunk", new RgbColor[] { new(255, 0, 110), new(0, 240, 255), new(255, 220, 0), new(140, 0, 255) }),
            new("Synthwave", new RgbColor[] { new(255, 40, 120), new(180, 0, 255), new(0, 180, 255), new(255, 140, 0) }),
            new("Aurora", new RgbColor[] { new(0, 255, 140), new(0, 230, 255), new(140, 0, 255), new(0, 255, 180) }),
            new("Matrix", new RgbColor[] { new(0, 255, 70), new(0, 230, 40), new(0, 255, 90), new(0, 200, 30) }),
            new("Solar Flame", new RgbColor[] { new(255, 30, 0), new(255, 100, 0), new(255, 180, 0), new(220, 20, 0) }),
            new("Deep Ice", new RgbColor[] { new(0, 229, 255), new(130, 220, 255), new(255, 255, 255), new(0, 120, 255) })
        };

        public static RgbColor[] GenerateHarmonicPalette()
        {
            double baseH = Rng.NextDouble() * 360.0;
            int mode = Rng.Next(0, 5);
            double styleRoll = Rng.NextDouble();

            string style = styleRoll < 0.35
                ? "pastel"
                : styleRoll < 0.60
                    ? "radiant_tint"
                    : styleRoll < 0.75
                        ? "zone_accent"
                        : "vivid";

            var palette = new RgbColor[4];
            for (int i = 0; i < 4; i++)
            {
                double h = mode switch
                {
                    0 => (baseH + i * 35.0) % 360.0,
                    1 => (baseH + (i % 3) * 120.0) % 360.0,
                    2 => (baseH + (i % 2 == 0 ? 0.0 : 180.0) + (i >= 2 ? 30.0 : 0.0)) % 360.0,
                    3 => (baseH + i * 90.0) % 360.0,
                    _ => (baseH + (i == 0 ? 0.0 : i == 1 ? 150.0 : i == 2 ? 210.0 : 35.0)) % 360.0
                };

                double s, v;
                if (style == "pastel")
                {
                    s = 0.20 + Rng.NextDouble() * 0.28;
                    v = 0.95 + Rng.NextDouble() * 0.05;
                }
                else if (style == "radiant_tint")
                {
                    s = 0.40 + Rng.NextDouble() * 0.25;
                    v = 0.92 + Rng.NextDouble() * 0.08;
                }
                else if (style == "zone_accent")
                {
                    if (i == 0)
                    {
                        s = 0.85 + Rng.NextDouble() * 0.15;
                        v = 0.95 + Rng.NextDouble() * 0.05;
                    }
                    else
                    {
                        s = 0.22 + Rng.NextDouble() * 0.28;
                        v = 0.94 + Rng.NextDouble() * 0.06;
                    }
                }
                else
                {
                    s = 0.80 + Rng.NextDouble() * 0.20;
                    v = 0.90 + Rng.NextDouble() * 0.10;
                }

                palette[i] = RgbColor.FromHsvDegrees(h, s, v);
            }

            return palette;
        }

        public static (EffectType Effect, double Speed) PickRandomDynamicEffect()
        {
            EffectType[] dynamicEffects =
            {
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

            EffectType chosen = dynamicEffects[Rng.Next(dynamicEffects.Length)];
            double speed = Math.Round(0.8 + Rng.NextDouble() * 1.5, 1);
            return (chosen, speed);
        }
    }
}
