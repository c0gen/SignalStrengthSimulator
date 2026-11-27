using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SignalStrength
{
    public sealed partial class CoverageMap
    {
        static SolidColorBrush ColorBrush(byte r, byte g, byte b, byte a = 255)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b)); brush.Freeze(); return brush;
        }
        static Pen Line(Brush color, double width, bool dashed = false)
        {
            var pen = new Pen(color, width);
            if (dashed) pen.DashStyle = new DashStyle(new double[] { 5, 4 }, 0);
            pen.Freeze(); return pen;
        }
        static readonly Brush Ground = ColorBrush(224, 231, 225);
        static readonly Brush Ink = ColorBrush(20, 45, 45);
        static readonly Brush CaptionBackground = ColorBrush(254, 255, 251, 240);
        static readonly Pen ScaleLine = Line(Ink, 2);
        static readonly Pen TileDivision = Line(ColorBrush(197, 209, 201), 1);
        static readonly Pen RangeLine = Line(ColorBrush(24, 56, 59, 160), 1, true);
        static readonly Typeface MapFont = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
            FontWeights.SemiBold, FontStretches.Normal);

        Point ToScreen(double x, double y)
        {
            return new Point((x - centerX) * World + ActualWidth / 2, (y - centerY) * World + ActualHeight / 2);
        }
        double NearestX(double longitude)
        {
            double x = MapProjection.X(longitude);
            return x + Math.Round(centerX - x);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (ActualWidth < 1 || ActualHeight < 1) return;
            var bounds = new Rect(RenderSize);
            dc.DrawRectangle(Ground, null, bounds);
            dc.PushClip(new RectangleGeometry(bounds));
            var keys = new List<TileKey>();
            bool haveBasemap = DrawTiles(dc, keys);
            DrawOverlays(dc, bounds);
            DrawMarkers(dc, bounds);
            DrawFurniture(dc);
            if (keyboardTarget) DrawKeyboardTarget(dc, bounds);
            dc.Pop();
            UpdateBasemapStatus(haveBasemap, keys);
            QueueTiles(keys);
        }

        void UpdateBasemapStatus(bool haveBasemap, List<TileKey> pending)
        {
            string status = "";
            if (pending.Any(tiles.CoolingDown))
            {
                status = !haveBasemap && pending.All(tiles.CoolingDown)
                    ? "Topography unavailable · retrying" : "Some map tiles unavailable · retrying";
                if (lifetime != null && !retryTimer.IsEnabled) retryTimer.Start();
            }
            else if (!haveBasemap && pending.Count > 0)
                status = "Loading USGS topography…";
            if (status != BasemapStatus) SetValue(BasemapStatusPropertyKey, status);
        }

        bool DrawTiles(DrawingContext dc, List<TileKey> keys)
        {
            int n = 1 << Zoom;
            double cx = centerX * n, cy = centerY * n;
            int x0 = (int)Math.Floor(cx - ActualWidth / 512);
            int x1 = (int)Math.Floor(cx + ActualWidth / 512);
            int y0 = Math.Max(0, (int)Math.Floor(cy - ActualHeight / 512));
            int y1 = Math.Min(n - 1, (int)Math.Floor(cy + ActualHeight / 512));
            bool hasImage = false;
            var pending = new List<KeyValuePair<double, TileKey>>();
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    var key = new TileKey(Zoom, ((x % n) + n) % n, y);
                    var target = new Rect(Math.Round((x - cx) * 256 + ActualWidth / 2),
                        Math.Round((y - cy) * 256 + ActualHeight / 2), 256, 256);
                    var image = tiles.Get(key);
                    if (image != null) { dc.DrawImage(image, target); hasImage = true; continue; }
                    if (DrawAncestor(dc, key, target)) hasImage = true;
                    else dc.DrawRectangle(null, TileDivision, target);
                    double dx = x + .5 - cx, dy = y + .5 - cy;
                    pending.Add(new KeyValuePair<double, TileKey>(dx * dx + dy * dy, key));
                }
            }
            pending.Sort((a, b) => a.Key.CompareTo(b.Key));
            foreach (var pair in pending) keys.Add(pair.Value);
            return hasImage;
        }
        bool DrawAncestor(DrawingContext dc, TileKey key, Rect target)
        {
            for (int levels = 1; levels <= Math.Min(key.Level, 4); levels++)
            {
                int scale = 1 << levels;
                var image = tiles.Get(new TileKey(key.Level - levels, key.Column / scale, key.Row / scale));
                if (image == null) continue;
                dc.PushClip(new RectangleGeometry(target));
                dc.DrawImage(image, new Rect(target.X - (key.Column % scale) * 256,
                    target.Y - (key.Row % scale) * 256, scale * 256, scale * 256));
                dc.Pop(); return true;
            }
            return false;
        }

        List<Rect> OverlayRects(Overlay layer, Rect bounds)
        {
            var result = new List<Rect>();
            if (layer == null) return result;
            double left = centerX - ActualWidth / (2 * World), right = centerX + ActualWidth / (2 * World);
            int first = (int)Math.Ceiling(left - layer.Right), last = (int)Math.Floor(right - layer.Left);
            for (int copy = first; copy <= last; copy++)
            {
                var rect = new Rect(ToScreen(layer.Left + copy, layer.Top), ToScreen(layer.Right + copy, layer.Bottom));
                if (rect.IntersectsWith(bounds)) result.Add(rect);
            }
            return result;
        }
        void DrawOverlays(DrawingContext dc, Rect bounds)
        {
            var fine = OverlayRects(detail, bounds);
            if (regional != null)
            {
                Geometry clip = null;
                foreach (Rect rect in fine)
                {
                    clip = new CombinedGeometry(GeometryCombineMode.Exclude,
                        clip ?? new RectangleGeometry(bounds), new RectangleGeometry(rect));
                }
                if (clip != null) dc.PushClip(clip);
                foreach (var rect in OverlayRects(regional, bounds)) dc.DrawImage(regional.Image, rect);
                if (clip != null) dc.Pop();
            }
            foreach (var rect in fine) dc.DrawImage(detail.Image, rect);
        }

        void DrawRange(DrawingContext dc, double txX, double radius)
        {
            var curve = new StreamGeometry();
            using (var ctx = curve.Open())
            {
                for (int step = 0; step < 96; step++)
                {
                    Point geo = MapProjection.Destination(txLat, txLon, radius, step * 360.0 / 96);
                    double x = MapProjection.X(geo.X);
                    Point p = ToScreen(x + Math.Round(txX - x), MapProjection.Y(geo.Y));
                    if (step == 0) ctx.BeginFigure(p, false, true);
                    else ctx.LineTo(p, true, true);
                }
            }
            curve.Freeze(); dc.DrawGeometry(null, RangeLine, curve);
        }

        FormattedText Caption(string text, double size)
        {
            return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, MapFont, size, Ink,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
        void DrawFurniture(DrawingContext dc)
        {
            if (ActualWidth < 140 || ActualHeight < 75) return;
            double milesPerPixel = 2 * Math.PI * MapProjection.EarthRadius *
                Math.Cos(CenterLatitude * Math.PI / 180) / World / 1609.344;
            double desired = 85 * milesPerPixel;
            double power = Math.Pow(10, Math.Floor(Math.Log10(desired)));
            double best = (desired >= 5 * power ? 5 : desired >= 2 * power ? 2 : 1) * power;
            double length = best / milesPerPixel;
            double baseY = ActualHeight - 12;
            string scale = best >= 0.1 ? best.ToString("0.#", CultureInfo.InvariantCulture) + " mi" :
                Math.Round(best * 5280).ToString(CultureInfo.InvariantCulture) + " ft";
            var label = Caption(scale, 11);
            dc.DrawRoundedRectangle(CaptionBackground, null, new Rect(9, baseY - 19, length + 14, 25), 3, 3);
            dc.DrawText(label, new Point(16, baseY - 18));
            dc.DrawLine(ScaleLine, new Point(16, baseY), new Point(16 + length, baseY));
            dc.DrawLine(ScaleLine, new Point(16, baseY - 3), new Point(16, baseY + 1));
            dc.DrawLine(ScaleLine, new Point(16 + length, baseY - 3), new Point(16 + length, baseY + 1));
            string credit = ActualWidth >= 595 ? "Map services and data available from U.S. Geological Survey, National Geospatial Program." : "USGS · The National Map";
            var attr = Caption(credit, 10);
            if (attr.Width + length + 40 < ActualWidth)
            {
                dc.DrawRectangle(CaptionBackground, null, new Rect(ActualWidth - attr.Width - 9,
                    ActualHeight - attr.Height - 3, attr.Width + 9, attr.Height + 3));
                dc.DrawText(attr, new Point(ActualWidth - attr.Width - 5, ActualHeight - attr.Height - 2));
            }
        }
    }
}
