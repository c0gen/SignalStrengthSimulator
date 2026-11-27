using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SignalStrength;

internal static class MapChecks
{
    internal static void Run()
    {
        CheckPanning();
        CheckWheelZoom();
        CheckPointPicking();
        CheckPalette();
        Console.WriteLine("PASS map picks, pan/capture gestures, touchpad zoom pacing and coverage legend.");
    }

    private static void CheckWheelZoom()
    {
        var gesture = new WheelZoomGesture();
        for (int i = 0; i < 11; i++)
            Require(gesture.TakeStep(10, i * 5) == 0, "A fractional wheel event zoomed too early.");
        Require(gesture.TakeStep(10, 55) == 1, "One full detent should zoom once.");
        for (int t = 65; t < 235; t += 10)
            Require(gesture.TakeStep(120, t) == 0, "Touchpad momentum repeated a zoom too quickly.");
        Require(gesture.TakeStep(120, 240) == 1, "A sustained gesture should continue zooming.");
        Require(gesture.TakeStep(-120, 800) == -1, "A new wheel notch should respond immediately.");
        gesture.Reset();
        Require(gesture.TakeStep(90, 900) == 0 && gesture.TakeStep(-60, 910) == 0 &&
            gesture.TakeStep(-60, 920) == -1, "A reversed gesture inherited the previous direction's motion.");
        Require(gesture.TakeStep(80, 1500) == 0 && gesture.TakeStep(40, 2400) == 0,
            "Separate gestures should not share fractional scrolling.");
    }

    private static void CheckPanning()
    {
        var gesture = new MapPanGesture();
        var press = new Point(23, 67);
        var center = new Point(.25, .5);
        const double world = 1024;
        double threshold = SystemParameters.MinimumHorizontalDragDistance;
        gesture.Begin(press, center);
        Require(!gesture.TryPan(press + new Vector(threshold / 2, 0), world, out _) &&
            gesture.Finish() && !gesture.Finish(), "Small click movement should produce one pick.");

        gesture.Begin(press, center);
        Vector delta = new(threshold + 9, 13);
        Require(gesture.TryPan(press + delta, world, out Point panned) && panned == center - delta / world,
            "A fast release beyond the drag threshold must pan.");
        Require(gesture.TryPan(press, world, out Point returned) && returned == center && !gesture.Finish(),
            "Returning a drag to its origin must not select a location.");

        gesture.Begin(press, center);
        gesture.Cancel();
        Require(!gesture.Finish(), "A canceled capture must not emit a pick.");
    }

    private static void CheckPointPicking()
    {
        var map = new CoverageMap();
        var size = new Size(480, 300);
        map.Measure(size);
        map.Arrange(new Rect(size));
        map.SetView(0, 179.9, 2);
        int count = 0;
        (double Lat, double Lon) picked = default;
        map.PointPicked += (lat, lon) => { count++; picked = (lat, lon); };

        map.PickAt(new Point(240, 150));
        Require(count == 1 && Math.Abs(picked.Lat) < 1e-9 && Math.Abs(picked.Lon - 179.9) < 1e-9,
            "The keyboard target must pick the center coordinate.");
        map.PickAt(new Point(250, 150));
        double expected = Geography.Wrap(179.9 + 10 * 360.0 / 1024);
        Require(count == 2 && Math.Abs(picked.Lon - expected) < 1e-9, "Pointer pick across the antimeridian.");
        map.PickAt(new Point(-1, 12));
        map.ZoomBy(1);
        map.SetTransmitter(0, 179.9);
        map.SetReadingMarkers(null, picked);
        byte[] justPin = Render(map, size);
        map.SetReadingMarkers(picked, picked);
        byte[] combined = Render(map, size);
        var overlay = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { 255, 0, 0, 150 }, 4);
        map.SetOverlay(overlay, 140, 20, 210, -20);
        Require(map.HasRegionalOverlay && !Render(map, size).SequenceEqual(combined), "Coverage overlay should paint.");
        map.ClearOverlay();
        Require(!justPin.SequenceEqual(combined) && Render(map, size).SequenceEqual(combined),
            "The selected/pinned markers must stay visible together when recalculation clears the overlay.");
        Require(count == 2, "Outside clicks, marker updates, overlays and navigation must not publish another pick.");
    }

    private static byte[] Render(CoverageMap map, Size size)
    {
        map.Measure(size);
        map.Arrange(new Rect(size));
        map.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(map);
        int stride = bitmap.PixelWidth * 4;
        var pixels = new byte[bitmap.PixelHeight * stride];
        bitmap.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static void CheckPalette()
    {
        var site = new Station(0, 0, .001, 30, 0, 0, 5, 0, 0);
        var area = new Bounds(.1, .11, .11, .1);
        var cell = Coverage.Compute(site, area, 1, 1, (_, _) => 0, CancellationToken.None);
        Require(cell.TryGetCellLoss(.105, .105, out double loss) && double.IsFinite(loss), "Palette reference path.");
        var gradient = (LinearGradientBrush)CoveragePalette.GradientBrush;
        foreach (var stop in gradient.GradientStops)
        {
            // This station is 0 dBm before antenna gain and path loss.
            double dbm = -135 + 80 * stop.Offset;
            var pix = new byte[4];
            cell.Paint(site with { TxGain = loss + dbm }).CopyPixels(pix, 4, 0);
            Require(Math.Abs(pix[0] - stop.Color.B) <= 1 && Math.Abs(pix[1] - stop.Color.G) <= 1 &&
                Math.Abs(pix[2] - stop.Color.R) <= 1 && pix[3] == stop.Color.A,
                $"Raster and legend differ at {dbm} dBm.");
        }
        Require(CoveragePalette.MinimumLabel == "≤ −135" && CoveragePalette.MidpointLabel == "−95" &&
            CoveragePalette.MaximumLabel == "≥ −55", "Legend endpoints or midpoint.");

        var swatch = (BitmapSource)((ImageBrush)CoveragePalette.HatchBrush).ImageSource;
        var missing = Coverage.Compute(site, area, swatch.PixelWidth, swatch.PixelHeight,
            (_, _) => double.NaN, CancellationToken.None);
        int stride = swatch.PixelWidth * 4;
        var key = new byte[stride * swatch.PixelHeight];
        var map = new byte[key.Length];
        swatch.CopyPixels(key, stride, 0);
        missing.Paint(site).CopyPixels(map, stride, 0);
        Require(key.SequenceEqual(map), "Missing-data swatch must repeat the same raster hatch.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
