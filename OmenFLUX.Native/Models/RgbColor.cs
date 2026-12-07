using System;
using System.Globalization;
using WpfColor = System.Windows.Media.Color;

namespace OmenFLUX.Models
{
    public readonly record struct RgbColor(byte R, byte G, byte B)
    {
        public static RgbColor FromInts(int r, int g, int b)
            => new RgbColor(
                (byte)Math.Clamp(r, 0, 255),
                (byte)Math.Clamp(g, 0, 255),
                (byte)Math.Clamp(b, 0, 255));

        public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

        public string ToRgbString() => $"RGB({R}, {G}, {B})";

        public WpfColor ToWpfColor(byte alpha = 255) => WpfColor.FromArgb(alpha, R, G, B);

        public int[] ToIntArray() => new[] { (int)R, (int)G, (int)B };

        public static bool TryParseHex(string? hex, out RgbColor color)
        {
            color = default;
            if (string.IsNullOrWhiteSpace(hex)) return false;

            string trimmed = hex.Trim();
            if (trimmed.StartsWith('#')) trimmed = trimmed[1..];
            if (trimmed.Length != 6) return false;

            if (byte.TryParse(trimmed[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
                byte.TryParse(trimmed[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
                byte.TryParse(trimmed[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            {
                color = new RgbColor(r, g, b);
                return true;
            }
            return false;
        }

        public static RgbColor FromHsv(double hueNormalized, double saturation, double value)
        {
            double h = ((hueNormalized % 1.0) + 1.0) % 1.0;
            double s = Math.Clamp(saturation, 0.0, 1.0);
            double v = Math.Clamp(value, 0.0, 1.0);

            if (s <= 0.0001)
            {
                byte gray = (byte)Math.Clamp((int)Math.Round(v * 255.0), 0, 255);
                return new RgbColor(gray, gray, gray);
            }

            double sector = h * 6.0;
            int i = (int)Math.Floor(sector);
            double f = sector - i;
            double p = v * (1.0 - s);
            double q = v * (1.0 - s * f);
            double t = v * (1.0 - s * (1.0 - f));

            (double r, double g, double b) = (i % 6) switch
            {
                0 => (v, t, p),
                1 => (q, v, p),
                2 => (p, v, t),
                3 => (p, q, v),
                4 => (t, p, v),
                _ => (v, p, q),
            };

            return new RgbColor(
                (byte)Math.Clamp((int)Math.Round(r * 255.0), 0, 255),
                (byte)Math.Clamp((int)Math.Round(g * 255.0), 0, 255),
                (byte)Math.Clamp((int)Math.Round(b * 255.0), 0, 255));
        }

        public static RgbColor FromHsvDegrees(double hueDegrees, double saturation, double value)
            => FromHsv(hueDegrees / 360.0, saturation, value);

        public (double H, double S, double V) ToHsv()
        {
            double r = R / 255.0;
            double g = G / 255.0;
            double b = B / 255.0;

            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;

            double h = 0.0;
            if (delta > 0.00001)
            {
                if (Math.Abs(max - r) < 0.00001)
                    h = ((g - b) / delta + (g < b ? 6.0 : 0.0)) / 6.0;
                else if (Math.Abs(max - g) < 0.00001)
                    h = ((b - r) / delta + 2.0) / 6.0;
                else
                    h = ((r - g) / delta + 4.0) / 6.0;
            }

            double s = max <= 0.00001 ? 0.0 : delta / max;
            return (h, s, max);
        }

        public (double HDegrees, double S, double V) ToHsvDegrees()
        {
            var (h, s, v) = ToHsv();
            return (h * 360.0, s, v);
        }

        public static RgbColor Lerp(RgbColor a, RgbColor b, double t)
        {
            t = Math.Clamp(t, 0.0, 1.0);
            return new RgbColor(
                (byte)Math.Clamp((int)(a.R + (b.R - a.R) * t), 0, 255),
                (byte)Math.Clamp((int)(a.G + (b.G - a.G) * t), 0, 255),
                (byte)Math.Clamp((int)(a.B + (b.B - a.B) * t), 0, 255));
        }
    }
}
