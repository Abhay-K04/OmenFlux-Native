using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace OmenFLUX.Models
{
    public sealed class AppConfig
    {
        [JsonPropertyName("active_profile")]
        public string ActiveProfile { get; set; } = "Cyberpunk 2077";

        [JsonPropertyName("effect")]
        public string Effect { get; set; } = "Static";

        [JsonPropertyName("speed")]
        public double Speed { get; set; } = 1.0;

        [JsonPropertyName("brightness")]
        public double Brightness { get; set; } = 1.0;

        [JsonPropertyName("zone_colors")]
        public List<int[]> ZoneColorsRaw { get; set; } = new()
        {
            new[] { 255, 0, 110 },
            new[] { 0, 240, 255 },
            new[] { 255, 220, 0 },
            new[] { 140, 0, 255 }
        };

        [JsonPropertyName("owner")]
        public string Owner { get; set; } = "OmenFLUX";

        [JsonPropertyName("autostart")]
        public bool Autostart { get; set; } = false;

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
                        result[i] = new RgbColor(0, 229, 255);
                    }
                }
                return result;
            }
            set
            {
                ZoneColorsRaw = new List<int[]>(4);
                for (int i = 0; i < 4; i++)
                {
                    var c = (value != null && i < value.Length) ? value[i] : new RgbColor(0, 229, 255);
                    ZoneColorsRaw.Add(c.ToIntArray());
                }
            }
        }
    }
}
