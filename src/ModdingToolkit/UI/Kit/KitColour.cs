using System;

namespace ModdingToolkit
{
    // No Unity types: the offline tests link this file.
    internal static class KitColour
    {
        /// <summary>RGB (0 to 1) to hue, saturation and light (0 to 1). Grey has hue 0 and saturation 0.</summary>
        internal static void ToHsl(float r, float g, float b, out float h, out float s, out float l)
        {
            float max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            l = (max + min) / 2f;
            h = 0f;
            s = 0f;
            if (d <= 0f) return;
            s = Math.Min(1f, d / (1f - Math.Abs(2f * l - 1f)));
            if (max == r) h = (g - b) / d;
            else if (max == g) h = (b - r) / d + 2f;
            else h = (r - g) / d + 4f;
            h /= 6f;
            if (h < 0f) h += 1f;
        }

        internal static void FromHsl(float h, float s, float l, out float r, out float g, out float b)
        {
            float a = s * Math.Min(l, 1f - l);
            r = Channel(0f, h, l, a);
            g = Channel(8f, h, l, a);
            b = Channel(4f, h, l, a);
        }

        private static float Channel(float n, float h, float l, float a)
        {
            float k = (n + h * 12f) % 12f;
            return Clamp01(l - a * Math.Max(-1f, Math.Min(1f, Math.Min(k - 3f, 9f - k))));
        }

        internal static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        internal static byte Byte(float v) => (byte)(Clamp01(v) * 255f + 0.5f);

        /// <summary>A point of the wheel (the middle is 0, 0, the rim is 1 away, x right, y up) to hue and saturation. Red is to the right.</summary>
        internal static void FromWheel(float x, float y, out float h, out float s)
        {
            h = (float)(Math.Atan2(y, x) / (2.0 * Math.PI));
            if (h < 0f) h += 1f;
            s = Math.Min(1f, (float)Math.Sqrt(x * x + y * y));
        }

        internal static void ToWheel(float h, float s, out float x, out float y)
        {
            double a = h * 2.0 * Math.PI;
            x = (float)Math.Cos(a) * s;
            y = (float)Math.Sin(a) * s;
        }

        /// <summary>Holds a point inside the wheel.</summary>
        internal static void Inside(ref float x, ref float y)
        {
            float d = (float)Math.Sqrt(x * x + y * y);
            if (d > 1f) { x /= d; y /= d; }
        }

        /// <summary>
        /// What of the disc doesn't change with the light: for each pixel, what each channel loses per unit of
        /// min(light, 1 - light), and the alpha. With it a redraw is a few sums a pixel (a 384 disc is drawn while a trigger is held).
        /// </summary>
        internal static float[] DiscShape(int size)
        {
            var shape = new float[size * size * 4];
            float half = size / 2f;
            int at = 0;
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++, at += 4)
                {
                    float x = (i + 0.5f - half) / half, y = (j + 0.5f - half) / half;
                    FromWheel(x, y, out float h, out float s);
                    for (int c = 0; c < 3; c++)
                    {
                        float k = ((c == 0 ? 0f : c == 1 ? 8f : 4f) + h * 12f) % 12f;
                        shape[at + c] = s * Math.Max(-1f, Math.Min(1f, Math.Min(k - 3f, 9f - k)));
                    }
                    shape[at + 3] = Clamp01(half - (float)Math.Sqrt(x * x + y * y) * half);
                }
            return shape;
        }

        /// <summary>The same bytes as <see cref="Disc(byte[], int, float)"/>, from the disc's <see cref="DiscShape"/>.</summary>
        internal static void Disc(byte[] rgba, float[] shape, float light)
        {
            float most = Math.Min(light, 1f - light);
            for (int at = 0; at < shape.Length; at += 4)
            {
                rgba[at] = Byte(light - most * shape[at]);
                rgba[at + 1] = Byte(light - most * shape[at + 1]);
                rgba[at + 2] = Byte(light - most * shape[at + 2]);
                rgba[at + 3] = Byte(shape[at + 3]);
            }
        }

        /// <summary>
        /// The wheel's disc at one light, as <paramref name="size"/> x <paramref name="size"/> RGBA bytes, the bottom line first;
        /// clear outside the circle, with a soft edge one pixel wide.
        /// </summary>
        internal static void Disc(byte[] rgba, int size, float light)
        {
            float half = size / 2f;
            int at = 0;
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++, at += 4)
                {
                    float x = (i + 0.5f - half) / half, y = (j + 0.5f - half) / half;
                    float edge = Clamp01(half - (float)Math.Sqrt(x * x + y * y) * half);
                    FromWheel(x, y, out float h, out float s);
                    FromHsl(h, s, light, out float r, out float g, out float b);
                    rgba[at] = Byte(r);
                    rgba[at + 1] = Byte(g);
                    rgba[at + 2] = Byte(b);
                    rgba[at + 3] = Byte(edge);
                }
        }
    }
}
