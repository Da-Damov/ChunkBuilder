using System;

namespace ChunkEditor
{
    /// <summary>
    /// Простой шум Перлина для генерации рельефа.
    /// Создаёт плавные переходы высот для реалистичных гор и холмов.
    /// </summary>
    public class SimpleNoise
    {
        private readonly int[] _permutation;

        public SimpleNoise(int seed)
        {
            var random = new Random(seed);
            _permutation = new int[512];
            var p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;

            // Перемешиваем массив
            for (int i = 255; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (p[i], p[j]) = (p[j], p[i]);
            }

            for (int i = 0; i < 512; i++)
                _permutation[i] = p[i & 255];
        }

        private double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
        private double Lerp(double a, double b, double t) => a + t * (b - a);

        private double Grad(int hash, double x, double y)
        {
            int h = hash & 3;
            double u = h < 2 ? x : y;
            double v = h < 2 ? y : x;
            return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
        }

        public double Noise2D(double x, double y)
        {
            int X = (int)Math.Floor(x) & 255;
            int Y = (int)Math.Floor(y) & 255;

            x -= Math.Floor(x);
            y -= Math.Floor(y);

            double u = Fade(x);
            double v = Fade(y);

            int A = _permutation[X] + Y;
            int B = _permutation[X + 1] + Y;

            return Lerp(
                Lerp(Grad(_permutation[A], x, y), Grad(_permutation[B], x - 1, y), u),
                Lerp(Grad(_permutation[A + 1], x, y - 1), Grad(_permutation[B + 1], x - 1, y - 1), u),
                v
            );
        }

        /// <summary>
        /// Многооктавный шум для более реалистичного рельефа.
        /// Несколько слоёв шума с разной частотой создают детализированный ландшафт.
        /// </summary>
        public double FractalNoise(double x, double y, int octaves, double frequency, double amplitude)
        {
            double total = 0;
            double amp = amplitude;
            double freq = frequency;

            for (int i = 0; i < octaves; i++)
            {
                total += Noise2D(x * freq, y * freq) * amp;
                amp *= 0.5;
                freq *= 2.0;
            }

            return total;
        }
    }
}