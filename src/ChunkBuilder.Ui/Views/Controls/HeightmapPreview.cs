using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ChunkBuilder.Views.Controls;

/// <summary>
/// Рисует heightmap из Core средствами Avalonia: 2D-срез и 3D-изометрию в WriteableBitmap,
/// вывод через DrawingContext. Данные рельефа и координатная математика остаются в Core;
/// здесь только выбор цвета и проекция на экран. 3D-вид вращается перетаскиванием и
/// масштабируется колесом (или кнопками «+»/«−»/«Сброс»).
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
    private static readonly Dictionary<ushort, Color> BlockColors = new();

    private const double DefaultYaw = Math.PI / 4;
    private const double DefaultPitch = Math.PI / 6;
    private const double MinZoom = 0.25;
    private const double MaxZoom = 8;

    private Heightmap? builtMap;
    private Size builtSize;
    private bool built3D;
    private WriteableBitmap? bitmap2D;
    private WriteableBitmap? bitmap3D;

    private double yaw = DefaultYaw;
    private double pitch = DefaultPitch;
    private double zoom = 1;
    private Point? dragOrigin;
    private double dragYaw;
    private double dragPitch;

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

    /// <summary>Сброс камеры 3D-вида к исходному изометрическому ракурсу.</summary>
    public void ResetView()
    {
        yaw = DefaultYaw;
        pitch = DefaultPitch;
        zoom = 1;
        InvalidateCache();
        InvalidateVisual();
    }

    public void ZoomIn() => ApplyZoom(1.25);

    public void ZoomOut() => ApplyZoom(1 / 1.25);

    private void ApplyZoom(double factor)
    {
        zoom = Math.Clamp(zoom * factor, MinZoom, MaxZoom);
        InvalidateCache();
        InvalidateVisual();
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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!Is3D)
            return;
        PointerPoint point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed && e.Pointer.Type != PointerType.Touch)
            return;
        dragOrigin = e.GetPosition(this);
        dragYaw = yaw;
        dragPitch = pitch;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!Is3D || dragOrigin is not { } origin)
            return;

        Point point = e.GetPosition(this);
        yaw = dragYaw + (point.X - origin.X) * 0.01;
        // Всегда смотрим сверху: отрицательный наклон показывал изнанку рельефа и давал артефакты.
        pitch = Math.Clamp(
            dragPitch - (point.Y - origin.Y) * 0.01,
            0.05,
            Math.PI / 2 - 0.05);
        InvalidateCache();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (dragOrigin is null)
            return;
        dragOrigin = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!Is3D)
            return;
        zoom = Math.Clamp(zoom * Math.Pow(1.2, e.Delta.Y), MinZoom, MaxZoom);
        InvalidateCache();
        InvalidateVisual();
        e.Handled = true;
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
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(bounds.Width));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(bounds.Height));
        if (bitmap2D is null || !ReferenceEquals(builtMap, map) || builtSize != bounds.Size || built3D)
        {
            bitmap2D = BuildBitmap(map, pixelWidth, pixelHeight);
            builtMap = map;
            builtSize = bounds.Size;
            built3D = false;
        }

        // Битмап уже размера контрола: масштабирования нет, поэтому нет и мыла.
        using (context.PushRenderOptions(new RenderOptions
               {
                   BitmapInterpolationMode = BitmapInterpolationMode.None
               }))
        {
            context.DrawImage(bitmap2D, new Rect(0, 0, pixelWidth, pixelHeight));
        }
    }

    /// <summary>
    /// Растягивает heightmap на весь контрол без сглаживания: каждый пиксель берёт
    /// цвет своей колонки. Так блоки остаются чёткими квадратами, а не размытым пятном.
    /// </summary>
    private static WriteableBitmap BuildBitmap(Heightmap map, int pixelWidth, int pixelHeight)
    {
        var bitmap = new WriteableBitmap(new PixelSize(pixelWidth, pixelHeight),
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (ILockedFramebuffer frame = bitmap.Lock())
        {
            int stride = frame.RowBytes;
            var row = new byte[stride];
            for (int py = 0; py < pixelHeight; py++)
            {
                Array.Clear(row);
                int z = (int)((long)py * map.Depth / pixelHeight);
                for (int px = 0; px < pixelWidth; px++)
                {
                    int x = (int)((long)px * map.Width / pixelWidth);
                    int index = map.Index(x, z);
                    Color color = SampleColor(map, map.SurfaceY[index], map.TopBlockId[index]);
                    int offset = px * 4;
                    row[offset + 0] = color.B;
                    row[offset + 1] = color.G;
                    row[offset + 2] = color.R;
                    row[offset + 3] = color.A;
                }

                Marshal.Copy(row, 0, IntPtr.Add(frame.Address, py * stride), stride);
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
            bitmap3D = Build3DBitmap(bounds, map, yaw, pitch, zoom);
            builtMap = map;
            builtSize = bounds.Size;
            built3D = true;
        }

        if (bitmap3D is null)
            return;
        context.DrawImage(bitmap3D,
            new Rect(0, 0, bitmap3D.PixelSize.Width, bitmap3D.PixelSize.Height),
            new Rect(0, 0, bitmap3D.PixelSize.Width, bitmap3D.PixelSize.Height));
    }

    private sealed record Cell(
        double Depth,
        Point[] Top,
        double Extrude,
        Color TopColor,
        int Order);

    private static WriteableBitmap? Build3DBitmap(Rect bounds, Heightmap map,
        double yaw, double pitch, double zoom)
    {
        int pixelWidth = (int)Math.Ceiling(bounds.Width);
        int pixelHeight = (int)Math.Ceiling(bounds.Height);
        if (pixelWidth <= 0 || pixelHeight <= 0 || map.Width <= 0 || map.Depth <= 0)
            return null;

        int width = map.Width;
        int depth = map.Depth;
        int stride = Math.Max(1, (int)Math.Ceiling(Math.Max(width, depth) / 96.0));
        int xs = (width + stride - 1) / stride;
        int zs = (depth + stride - 1) / stride;

        double cosYaw = Math.Cos(yaw);
        double sinYaw = Math.Sin(yaw);
        double cosPitch = Math.Cos(pitch);
        double sinPitch = Math.Sin(pitch);
        double half = stride / 2.0;

        // Камера: поворот вокруг Y, затем наклон. Координаты условные (блоки мира).
        (double X, double Y, double Depth) Project(double x, double z, double y)
        {
            double rx = x * cosYaw - z * sinYaw;
            double rz = x * sinYaw + z * cosYaw;
            return (rx, rz * sinPitch - y * cosPitch, rz * cosPitch + y * sinPitch);
        }

        var cells = new List<Cell>(xs * zs);
        int order = 0;
        for (int xi = 0; xi < xs; xi++)
        {
            for (int zi = 0; zi < zs; zi++)
            {
                int mapX = Math.Min(width - 1, xi * stride);
                int mapZ = Math.Min(depth - 1, zi * stride);
                int index = map.Index(mapX, mapZ);
                int surface = map.SurfaceY[index];
                double extrudeWorld = Math.Clamp((surface - map.MinY) * 0.6 + 3, 3, 24);

                (double X, double Y, double Depth) center = Project(mapX, mapZ, surface);
                var corners = new[]
                {
                    Project(mapX - half, mapZ - half, surface),
                    Project(mapX + half, mapZ - half, surface),
                    Project(mapX + half, mapZ + half, surface),
                    Project(mapX - half, mapZ + half, surface)
                };
                double bottomY = Project(mapX, mapZ, surface - extrudeWorld).Y;
                cells.Add(new Cell(center.Depth,
                    corners.Select(p => new Point(p.X, p.Y)).ToArray(),
                    bottomY - center.Y,
                    SampleColor(map, surface, map.TopBlockId[index]),
                    order++));
            }
        }

        if (cells.Count == 0)
            return null;

        // Масштаб зависит только от габаритов сцены, не от текущего поворота:
        // при вращении картинка не растягивается и не «дышит».
        double scene = Math.Max(Math.Max(width, depth), Math.Max(1, map.MaxY - map.MinY) + 24);
        double scale = Math.Min(pixelWidth, pixelHeight) / (scene * 1.6) * Math.Clamp(zoom, MinZoom, MaxZoom);
        (double X, double Y, double _) viewCenter = Project((width - 1) / 2.0, (depth - 1) / 2.0,
            (map.MinY + map.MaxY) / 2.0);
        double offsetX = pixelWidth / 2.0 - viewCenter.X * scale;
        double offsetY = pixelHeight / 2.0 - viewCenter.Y * scale;

        var pixels = new byte[pixelWidth * pixelHeight * 4];
        // Дальние колонки рисуются первыми, ближние перекрывают их; порядок стабилен.
        cells.Sort((a, b) =>
        {
            int byDepth = a.Depth.CompareTo(b.Depth);
            return byDepth != 0 ? byDepth : a.Order.CompareTo(b.Order);
        });

        foreach (Cell cell in cells)
        {
            Color topColor = cell.TopColor;
            Color sideColor = Shade(topColor, 0.66);
            Point[] top = cell.Top
                .Select(p => new Point(p.X * scale + offsetX, p.Y * scale + offsetY))
                .ToArray();
            double extrude = Math.Max(1, cell.Extrude * scale);
            double centerY = top.Average(p => p.Y);

            // Дальние боковые грани уходят под верхнюю грань, ближние рисуются поверх неё.
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                    FillPolygon(pixels, pixelWidth, pixelHeight, topColor, top);

                for (int i = 0; i < top.Length; i++)
                {
                    Point a = top[i];
                    Point b = top[(i + 1) % top.Length];
                    bool near = (a.Y + b.Y) / 2 >= centerY - 1e-6;
                    if ((pass == 0 && near) || (pass == 1 && !near))
                        continue;
                    FillPolygon(pixels, pixelWidth, pixelHeight, sideColor,
                        a, b, new Point(b.X, b.Y + extrude), new Point(a.X, a.Y + extrude));
                }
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

            int x0 = Math.Max(0, (int)Math.Floor(xMin));
            int x1 = Math.Min(width - 1, (int)Math.Ceiling(xMax));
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

        if (!map.WaterLevelTint || surface >= map.WaterLevel)
            return shaded;

        double depth = Math.Min(1.0, (map.WaterLevel - surface) / 6.0);
        return Blend(shaded, WaterColor, 0.35 + 0.55 * depth);
    }

    private static Color TopColor(ushort id) => BlockColor(id);

    /// <summary>
    /// Цвет блока для превью и легенды: известные блоки получают осмысленный цвет,
    /// остальные — стабильный оттенок по id (детерминированно между запусками).
    /// </summary>
    public static Color BlockColor(ushort id)
    {
        switch (id)
        {
            case WorldGenerator.Grass:
                return GrassColor;
            case WorldGenerator.Sand:
                return SandColor;
            case WorldGenerator.Snow:
                return SnowColor;
            case WorldGenerator.Water:
                return WaterColor;
            case 1: // воздух
                return UnknownColor;
        }

        lock (BlockColors)
        {
            if (BlockColors.TryGetValue(id, out Color cached))
                return cached;
            Color color = FromHsl((id * 137.508) % 360, 0.42 + id % 4 * 0.05, 0.38 + id % 6 * 0.04);
            BlockColors[id] = color;
            return color;
        }
    }

    static Color FromHsl(double hue, double saturation, double lightness)
    {
        double c = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        double h = hue / 60.0;
        double x = c * (1 - Math.Abs(h % 2 - 1));
        (double r, double g, double b) = h switch
        {
            < 1 => (c, x, 0.0),
            < 2 => (x, c, 0.0),
            < 3 => (0.0, c, x),
            < 4 => (0.0, x, c),
            < 5 => (x, 0.0, c),
            _ => (c, 0.0, x)
        };
        double m = lightness - c / 2;
        return Color.FromRgb(
            (byte)Math.Clamp((r + m) * 255, 0, 255),
            (byte)Math.Clamp((g + m) * 255, 0, 255),
            (byte)Math.Clamp((b + m) * 255, 0, 255));
    }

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

    #endregion
}
