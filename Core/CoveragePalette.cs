using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SignalStrength;

public static class CoveragePalette
{
    private const int Minimum = -135;
    private const int StopInterval = 16;
    private const byte SignalAlpha = 164;
    private const int HatchPeriod = 6;
    private static readonly (byte R, byte G, byte B)[] Stops =
    {
        (69, 80, 150), (57, 129, 169), (41, 166, 145),
        (176, 197, 94), (247, 182, 69), (225, 103, 62)
    };
    private static int Span => (Stops.Length - 1) * StopInterval;

    public static Brush GradientBrush { get; } = CreateGradient();
    public static Brush HatchBrush { get; } = CreateHatch();
    public static string MinimumLabel => "≤ " + Tick(0);
    public static string LowerLabel => Tick(.25);
    public static string MidpointLabel => Tick(.5);
    public static string UpperLabel => Tick(.75);
    public static string MaximumLabel => "≥ " + Tick(1);

    private static string Tick(double position) =>
        (Minimum + Span * position).ToString("0;−0;0", CultureInfo.InvariantCulture);

    internal static void WriteSignal(byte[] pixels, int offset, double dbm)
    {
        double level = Math.Clamp((dbm - Minimum) / StopInterval, 0, Stops.Length - 1);
        int index = (int)level;
        var a = Stops[index];
        var b = Stops[Math.Min(index + 1, Stops.Length - 1)];
        double t = level - index;
        pixels[offset] = (byte)(a.B + (b.B - a.B) * t);
        pixels[offset + 1] = (byte)(a.G + (b.G - a.G) * t);
        pixels[offset + 2] = (byte)(a.R + (b.R - a.R) * t);
        pixels[offset + 3] = SignalAlpha;
    }

    internal static void WriteHatch(byte[] pixels, int offset, int x, int y)
    {
        pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = 90;
        pixels[offset + 3] = (byte)((x + y) % HatchPeriod < 2 ? 145 : 40);
    }

    private static Brush CreateGradient()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
            ColorInterpolationMode = ColorInterpolationMode.SRgbLinearInterpolation
        };
        for (int i = 0; i < Stops.Length; i++)
        {
            var stop = Stops[i];
            var color = Color.FromArgb(SignalAlpha, stop.R, stop.G, stop.B);
            brush.GradientStops.Add(new GradientStop(color, i / (double)(Stops.Length - 1)));
        }
        brush.Freeze();
        return brush;
    }

    private static Brush CreateHatch()
    {
        var pixels = new byte[HatchPeriod * HatchPeriod * 4];
        for (int y = 0; y < HatchPeriod; y++)
            for (int x = 0; x < HatchPeriod; x++)
                WriteHatch(pixels, (y * HatchPeriod + x) * 4, x, y);

        var image = BitmapSource.Create(HatchPeriod, HatchPeriod, 96, 96,
            PixelFormats.Bgra32, null, pixels, HatchPeriod * 4);
        image.Freeze();
        var brush = new ImageBrush(image)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, HatchPeriod, HatchPeriod)
        };
        brush.Freeze();
        return brush;
    }
}
