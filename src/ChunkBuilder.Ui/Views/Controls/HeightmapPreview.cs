using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ChunkBuilder.Views.Controls;

/// <summary>
/// Рисует heightmap из Core средствами Avalonia: 2D-срез и 3D-изометрию в WriteableBitmap,
/// вывод через DrawingContext. Данные рельефа и координатная математика остаются в Core;
/// здесь только выбор цвета и проекция на экран.
/// </summary>
public sealed class HeightmapPreview : Control
{
    public static readonly StyledProperty<Heightmap?> MapProperty =
        AvaloniaProperty.Register<HeightmapPreview, Heightmap?>(nameof(Map));

    public static readonly StyledProperty<bool> Is3DProperty =
        AvaloniaProperty.Register<HeightmapPreview, bool>(nameof(Is3D));

    private static readonly Color WaterColor = Color.Parse("#2E6DB4");
    private static readonly Color GrassColor = Color.Parse("#4C8B3A");
    private static readonly Color SandColor = Color.Parse("#D8C27A");
    private static readonly Color SnowColor = Color.Parse("#EDF2F7");
    private static readonly Color UnknownColor = Color.Parse("#8A8F98");
    private static readonly IBrush HintBrush = new SolidColorBrush(Color.Parse("#8A8F98"));

    private Heightmap? builtMap;
    private Size builtSize;
    private bool built3D;
    private WriteableBitmap? bitmap2D;
    private WriteableBitmap? bitmap3D;

    public HeightmapPreview()
    {
        ClipToBounds = true;
    }

    public Heightmap? Map
    {
        get => GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    public bool Is3D
    {
        get => GetValue(Is3DProperty);
        set => SetValue(Is3DProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MapProperty || change.Property == Is3DProperty)
        {
            InvalidateCache();
            InvalidateVisual();
        }
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        InvalidateCache();
        InvalidateVisual();
    }

    private void InvalidateCache()
    {
        builtMap = null;
        bitmap2D = null;
        bitmap3D = null;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var bounds = new Rect(Bounds.Size);
        if (bounds.Width < 4 || bounds.Height < 4)
            return;

        Heightmap? map = Map;
        if (map is null || map.Width <= 0 || map.Depth <= 0)
        {
            DrawHint(context, bounds);
            return;
        }

        if (Is3D)
            Draw3D(context, bounds, map);
        else
            Draw2D(context, bounds, map);
    }

    private void DrawHint(DrawingContext context, Rect bounds)
    {
        var text = new FormattedText("Превью появится после расчёта heightmap",
            CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, HintBrush);
        context.DrawText(text, new Point(
            Math.Max(4, (bounds.Width - text.Width) / 2),
            Math.Max(4, (bounds.Height - text.Height) / 2)));
    }

    #region 2D

    private void Draw2D(DrawingContext context, Rect bounds, Heightmap map)
    {
        if (bitmap2D is null || !ReferenceEquals(builtMap, map) || builtSize != bounds.Size || built3D)
        {
            bitmap2D = BuildBitmap(map);
            builtMap = map;
            builtSize = bounds.Size;
            built3D = false;
        }

        context.DrawImage(bitmap2D, new Rect(0, 0, map.Width, map.Depth), bounds);
    }

    private static WriteableBitmap BuildBitmap(Heightmap map)
    {
        var bitmap = new WriteableBitmap(new PixelSize(map.Width, map.Depth),
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (ILockedFramebuffer frame = bitmap.Lock())
        {
            int stride = frame.RowBytes;
            var row = new byte[stride];
            for (int z = 0; z < map.Depth; z++)
            {
                Array.Clear(row);
                for (int x = 0; x < map.Width; x++)
                {
                    int index = map.Index(x, z);
                    Color color = SampleColor(map, map.SurfaceY[index], map.TopBlockId[index]);
                    int offset = x * 4;
                    row[offset + 0] = color.B;
                    row[offset + 1] = color.G;
                    row[offset + 2] = color.R;
                    row[offset + 3] = color.A;
                }

                Marshal.Copy(row, 0, IntPtr.Add(frame.Address, z * stride), stride);
            }
        }

        return bitmap;
    }

    #endregion

    #region 3D

    private void Draw3D(DrawingContext context, Rect bounds, Heightmap map)
    {
        if (bitmap3D is null || !ReferenceEquals(builtMap, map) || builtSize != bounds.Size || !built3D)
        {
            bitmap3D = Build3DBitmap(bounds, map);
            builtMap = map;
            builtSize = bounds.Size;
            built3D = true;
        }

        if (bitmap3D is null)
            return;
        context.DrawImage(bitmap3D,
            new Rect(0, 0, bitmap3D.PixelSize.Width, bitmap3D.PixelSize.Height), bounds);
    }

    private static WriteableBitmap? Build3DBitmap(Rect bounds, Heightmap map)
    {
        int pixelWidth = (int)Math.Ceiling(bounds.Width);
        int pixelHeight = (int)Math.Ceiling(bounds.Height);
        if (pixelWidth <= 0 || pixelHeight <= 0)
            return null;

        var pixels = new byte[pixelWidth * pixelHeight * 4];

        int width = map.Width;
        int depth = map.Depth;
        int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(width, depth) / 96.0));
        int xs = (width + stride - 1) / stride;
        int zs = (depth + stride - 1) / stride;
        int range = Math.Max(1, map.MaxY - map.MinY);

        double maxWidth = pixelWidth / (xs + zs + 2.0);
        double maxHeight = Math.Max(1, (pixelHeight - range * 0.15 - 20) * 2.0 / Math.Max(1, xs + zs));
        double halfWidth = Math.Max(1, Math.Min(maxWidth, maxHeight));
        double halfHeight = halfWidth * 0.5;
        double heightScale = Math.Clamp(
            (pixelHeight - (xs + zs) * halfHeight - 18) / range, 0.15, 2.0);
        double originX = (zs - 1) * halfWidth + (pixelWidth - (xs + zs - 2) * halfWidth) / 2.0;
        double originY = range * heightScale + 6;

        for (int sum = 0; sum <= xs + zs - 2; sum++)
        {
            int xStart = Math.Max(0, sum - (zs - 1));
            int xEnd = Math.Min(xs - 1, sum);
            for (int xi = xStart; xi <= xEnd; xi++)
            {
                int zi = sum - xi;
                int mapX = Math.Min(width - 1, xi * stride);
                int mapZ = Math.Min(depth - 1, zi * stride);
                int index = map.Index(mapX, mapZ);
                int surface = map.SurfaceY[index];
                Color baseColor = SampleColor(map, surface, map.TopBlockId[index]);
                bool water = surface < map.WaterLevel;

                double cx = (xi - zi) * halfWidth + originX;
                double cy = (xi + zi) * halfHeight - (surface - map.MinY) * heightScale + originY;
                double extrusion = Math.Clamp((surface - map.MinY) * heightScale * 0.5 + 2, 2, 14);

                Color topColor = water ? WithAlpha(baseColor, 220) : baseColor;
                Color leftColor = water ? WithAlpha(Shade(baseColor, 0.6), 190) : Shade(baseColor, 0.62);
                Color rightColor = water ? WithAlpha(Shade(baseColor, 0.75), 200) : Shade(baseColor, 0.8);

                FillPolygon(pixels, pixelWidth, pixelHeight, leftColor,
                    new Point(cx - halfWidth, cy),
                    new Point(cx, cy + halfHeight),
                    new Point(cx, cy + halfHeight + extrusion),
                    new Point(cx - halfWidth, cy + extrusion));
                FillPolygon(pixels, pixelWidth, pixelHeight, rightColor,
                    new Point(cx, cy + halfHeight),
                    new Point(cx + halfWidth, cy),
                    new Point(cx + halfWidth, cy + extrusion),
                    new Point(cx, cy + halfHeight + extrusion));
                FillPolygon(pixels, pixelWidth, pixelHeight, topColor,
                    new Point(cx, cy - halfHeight),
                    new Point(cx + halfWidth, cy),
                    new Point(cx, cy + halfHeight),
                    new Point(cx - halfWidth, cy));
            }
        }

        var bitmap = new WriteableBitmap(new PixelSize(pixelWidth, pixelHeight),
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (ILockedFramebuffer frame = bitmap.Lock())
        {
            int rowBytes = pixelWidth * 4;
            var row = new byte[rowBytes];
            for (int y = 0; y < pixelHeight; y++)
            {
                Array.Copy(pixels, y * rowBytes, row, 0, rowBytes);
                Marshal.Copy(row, 0, IntPtr.Add(frame.Address, y * frame.RowBytes), rowBytes);
            }
        }

        return bitmap;
    }

    /// <summary>Заливка выпуклого многоугольника построчно с alpha-смешиванием.</summary>
    private static void FillPolygon(byte[] pixels, int width, int height, Color color, params Point[] points)
    {
        double minY = double.MaxValue;
        double maxY = double.MinValue;
        foreach (Point point in points)
        {
            minY = Math.Min(minY, point.Y);
            maxY = Math.Max(maxY, point.Y);
        }

        int y0 = Math.Max(0, (int)Math.Floor(minY));
        int y1 = Math.Min(height - 1, (int)Math.Ceiling(maxY));
        for (int y = y0; y <= y1; y++)
        {
            double scanY = y + 0.5;
            double xMin = double.MaxValue;
            double xMax = double.MinValue;
            for (int i = 0; i < points.Length; i++)
            {
                Point a = points[i];
                Point b = points[(i + 1) % points.Length];
                if ((a.Y <= scanY && b.Y > scanY) || (b.Y <= scanY && a.Y > scanY))
                {
                    double t = (scanY - a.Y) / (b.Y - a.Y);
                    double x = a.X + t * (b.X - a.X);
                    xMin = Math.Min(xMin, x);
                    xMax = Math.Max(xMax, x);
                }
            }

            if (xMin > xMax)
                continue;

            int x0 = Math.Max(0, (int)Math.Round(xMin));
            int x1 = Math.Min(width - 1, (int)Math.Round(xMax));
            for (int x = x0; x <= x1; x++)
                BlendPixel(pixels, (y * width + x) * 4, color);
        }
    }

    private static void BlendPixel(byte[] pixels, int offset, Color color)
    {
        if (color.A == 255)
        {
            pixels[offset + 0] = color.B;
            pixels[offset + 1] = color.G;
            pixels[offset + 2] = color.R;
            pixels[offset + 3] = 255;
            return;
        }

        double alpha = color.A / 255.0;
        double keep = 1.0 - alpha;
        pixels[offset + 0] = (byte)(color.B * alpha + pixels[offset + 0] * keep);
        pixels[offset + 1] = (byte)(color.G * alpha + pixels[offset + 1] * keep);
        pixels[offset + 2] = (byte)(color.R * alpha + pixels[offset + 2] * keep);
        pixels[offset + 3] = (byte)Math.Min(255, color.A + pixels[offset + 3] * keep);
    }

    #endregion

    #region Цвета

    private static Color SampleColor(Heightmap map, int surface, ushort topBlockId)
    {
        Color top = TopColor(topBlockId);
        double norm = map.MaxY > map.MinY
            ? (double)(surface - map.MinY) / (map.MaxY - map.MinY)
            : 0.5;
        Color shaded = Shade(top, 0.55 + 0.45 * Math.Clamp(norm, 0, 1));

        if (surface >= map.WaterLevel)
            return shaded;

        double depth = Math.Min(1.0, (map.WaterLevel - surface) / 6.0);
        return Blend(shaded, WaterColor, 0.35 + 0.55 * depth);
    }

    private static Color TopColor(ushort id) => id switch
    {
        WorldGenerator.Grass => GrassColor,
        WorldGenerator.Sand => SandColor,
        WorldGenerator.Snow => SnowColor,
        _ => UnknownColor
    };

    private static Color Shade(Color color, double factor) => Color.FromArgb(
        color.A,
        (byte)Math.Clamp(color.R * factor, 0, 255),
        (byte)Math.Clamp(color.G * factor, 0, 255),
        (byte)Math.Clamp(color.B * factor, 0, 255));

    private static Color Blend(Color from, Color to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromArgb(
            (byte)(from.A + (to.A - from.A) * amount),
            (byte)(from.R + (to.R - from.R) * amount),
            (byte)(from.G + (to.G - from.G) * amount),
            (byte)(from.B + (to.B - from.B) * amount));
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    #endregion
}
