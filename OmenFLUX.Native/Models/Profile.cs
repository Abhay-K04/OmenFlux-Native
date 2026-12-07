using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OmenFLUX.Models
{
    public sealed class Profile
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "Custom";

        [JsonPropertyName("effect")]
        public string Effect { get; set; } = "Static";

        [JsonPropertyName("speed")]
        public double Speed { get; set; } = 1.0;

        [JsonPropertyName("brightness")]
        public double Brightness { get; set; } = 1.0;

        [JsonPropertyName("zone_colors")]
        public List<int[]> ZoneColorsRaw { get; set; } = new()
        {
            new[] { 255, 0, 80 },
            new[] { 0, 200, 255 },
            new[] { 140, 0, 255 },
            new[] { 0, 255, 170 }
        };

        [JsonIgnore]
        public RgbColor[] ZoneColors
        {
            get
            {
                var result = new RgbColor[4];
                for (int i = 0; i < 4; i++)
                {
                    if (ZoneColorsRaw != null && i < ZoneColorsRaw.Count && ZoneColorsRaw[i]?.Length >= 3)
                    {
                        result[i] = RgbColor.FromInts(ZoneColorsRaw[i][0], ZoneColorsRaw[i][1], ZoneColorsRaw[i][2]);
                    }
                    else
                    {
                        result[i] = new RgbColor(255, 255, 255);
                    }
                }
                return result;
            }
            set
            {
                ZoneColorsRaw = new List<int[]>(4);
                for (int i = 0; i < 4; i++)
                {
                    var c = (value != null && i < value.Length) ? value[i] : new RgbColor(255, 255, 255);
                    ZoneColorsRaw.Add(c.ToIntArray());
                }
            }
        }

        public static Profile Create(string name, string effect, double speed, double brightness, RgbColor[] colors)
        {
            var p = new Profile
            {
                Name = name,
                Effect = effect,
                Speed = speed,
                Brightness = brightness
            };
            p.ZoneColors = colors;
            return p;
        }
    }
}
