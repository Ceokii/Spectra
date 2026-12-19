using UnityEngine;

namespace Spectra
{
    /// <summary>The seven spectral colours. Index 1..7 equals the gear of the shifter, 0 = neutral (white).</summary>
    public static class Spectrum
    {
        public const int Count = 7;

        static readonly Color[] Colors =
        {
            new Color(0.92f, 0.94f, 1.00f), // 0 neutral
            new Color(1.00f, 0.13f, 0.16f), // 1 red
            new Color(1.00f, 0.48f, 0.06f), // 2 orange
            new Color(1.00f, 0.86f, 0.10f), // 3 yellow
            new Color(0.18f, 0.95f, 0.32f), // 4 green
            new Color(0.10f, 0.88f, 1.00f), // 5 cyan
            new Color(0.16f, 0.32f, 1.00f), // 6 blue
            new Color(0.66f, 0.22f, 1.00f), // 7 violet
        };

        static readonly string[] NamesRu = { "НЕЙТРАЛЬ", "КРАСНЫЙ", "ОРАНЖЕВЫЙ", "ЖЁЛТЫЙ", "ЗЕЛЁНЫЙ", "ГОЛУБОЙ", "СИНИЙ", "ФИОЛЕТОВЫЙ" };

        public static Color Get(int index) => Colors[Mathf.Clamp(index, 0, Count)];

        /// <summary>HDR emissive version used by glowing materials.</summary>
        public static Color Glow(int index, float intensity = 4f)
        {
            var c = Get(index);
            return new Color(c.r * intensity, c.g * intensity, c.b * intensity, 1f);
        }

        public static string Name(int index) => NamesRu[Mathf.Clamp(index, 0, Count)];

        /// <summary>Hex for TMP rich text.</summary>
        public static string Hex(int index) => ColorUtility.ToHtmlStringRGB(Get(index));

        public static bool IsValid(int index) => index >= 1 && index <= Count;

        /// <summary>Opposite colour on the spectrum (inversion rule): n -> 8 - n.</summary>
        public static int Complement(int index) => Count + 1 - index;
    }
}
