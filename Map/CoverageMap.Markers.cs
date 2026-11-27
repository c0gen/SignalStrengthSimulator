using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace SignalStrength;

public sealed partial class CoverageMap
{
    private (double Lat, double Lon)? selectedReading, pinnedReading;
    private static readonly Brush TowerFill = ColorBrush(249, 189, 80);
    private static readonly Brush ReferenceFill = ColorBrush(96, 58, 135);
    private static readonly Pen SelectionRing = Line(ColorBrush(9, 107, 101), 2.8);
    private static readonly Pen SymbolInk = Line(ColorBrush(25, 47, 43), 1.6);
    private static readonly Pen SymbolHalo = Line(Brushes.White, 2.5);
    private static readonly Pen RingHalo = Line(Brushes.White, 5.5);
    private static readonly Pen LabelOutline = Line(ColorBrush(53, 75, 66, 100), 1);
    private static readonly Geometry Tower = Shape("M -5,5 L 0,-6 5,5 M -3,1 L 3,1 M -4,4 L 4,4");
    private static readonly Geometry Diamond = Shape("M 0,-6.5 L 6.5,0 0,6.5 -6.5,0 Z");
    private static readonly Geometry Crosshair = Shape("M -17,0 L -8,0 M 8,0 L 17,0 M 0,-17 L 0,-8 M 0,8 L 0,17");

    private static Geometry Shape(string path)
    {
        var shape = Geometry.Parse(path);
        shape.Freeze();
        return shape;
    }

    public void SetReadingMarkers((double Lat, double Lon)? selected, (double Lat, double Lon)? pinned)
    {
        if (selectedReading == selected && pinnedReading == pinned) return;
        selectedReading = selected;
        pinnedReading = pinned;
        InvalidateVisual();
    }

    private Point? VisibleMarker((double Lat, double Lon)? location, Rect bounds)
    {
        if (location is not { } coord || !Finite(coord.Lat) || !Finite(coord.Lon)) return null;
        Point center = ToScreen(NearestX(coord.Lon), MapProjection.Y(coord.Lat));
        return bounds.Contains(center) ? center : null;
    }

    private void DrawMarkers(DrawingContext dc, Rect bounds)
    {
        var labels = new List<(Point Center, string Text)>(3);
        if (hasTx)
        {
            double txX = NearestX(txLon);
            DrawRange(dc, txX, Geography.Mile);
            DrawRange(dc, txX, 50 * Geography.Mile);
            if (VisibleMarker((txLat, txLon), bounds) is Point tx)
            {
                dc.PushTransform(new TranslateTransform(tx.X, tx.Y));
                dc.DrawEllipse(TowerFill, RingHalo, new Point(), 8.5, 8.5);
                dc.DrawEllipse(null, SymbolInk, new Point(), 8.5, 8.5);
                dc.DrawGeometry(null, SymbolInk, Tower);
                dc.Pop();
                labels.Add((tx, "TX"));
            }
        }
        Point? pin = VisibleMarker(pinnedReading, bounds);
        if (pin is Point saved)
        {
            dc.PushTransform(new TranslateTransform(saved.X, saved.Y));
            dc.DrawGeometry(ReferenceFill, SymbolHalo, Diamond);
            dc.DrawEllipse(Brushes.White, null, new Point(), 1.5, 1.5);
            dc.Pop();
        }
        if (VisibleMarker(selectedReading, bounds) is Point spot)
        {
            dc.DrawEllipse(null, RingHalo, spot, 9.5, 9.5);
            dc.DrawEllipse(null, SelectionRing, spot, 9.5, 9.5);
            AddLabel(labels, spot, "RX");
        }
        if (pin.HasValue) AddLabel(labels, pin.Value, "Pin");
        DrawMarkerLabels(dc, bounds, labels);
    }

    // One label identifies both readings when their symbols share a few screen pixels.
    private static void AddLabel(List<(Point Center, string Text)> labels, Point center, string text)
    {
        int near = labels.FindIndex(other => (other.Center - center).LengthSquared <= 36);
        if (near < 0) labels.Add((center, text));
        else labels[near] = (labels[near].Center, labels[near].Text + " + " + text);
    }

    private void DrawMarkerLabels(DrawingContext dc, Rect bounds, List<(Point Center, string Text)> labels)
    {
        var occupied = new List<Rect>(labels.Count * 2);
        foreach (var label in labels)
            occupied.Add(new Rect(label.Center.X - 11, label.Center.Y - 11, 22, 22));

        foreach (var label in labels)
        {
            var text = Caption(label.Text, 11);
            double w = text.Width + 12, h = text.Height + 4;
            double x = label.Center.X, y = label.Center.Y;
            if (bounds.Width < w + 4 || bounds.Height < h + 30) continue;
            var candidates = new[] { new Point(x + 14, y - h / 2), new Point(x - w - 14, y - h / 2),
                new Point(x - w / 2, y - h - 14), new Point(x - w / 2, y + 14) };
            Rect chosen = Rect.Empty;
            foreach (Point origin in candidates)
            {
                var rect = new Rect(Math.Clamp(origin.X, 2, bounds.Width - w - 2),
                    Math.Clamp(origin.Y, 2, bounds.Height - h - 28), w, h);
                if (chosen.IsEmpty) chosen = rect;
                if (!occupied.Any(other => other.IntersectsWith(rect))) { chosen = rect; break; }
            }
            occupied.Add(chosen);
            dc.DrawRoundedRectangle(CaptionBackground, LabelOutline, chosen, 3, 3);
            dc.DrawText(text, new Point(chosen.X + 6, chosen.Y + 2));
        }
    }

    private void DrawKeyboardTarget(DrawingContext dc, Rect bounds)
    {
        if (bounds.Width < 40 || bounds.Height < 40) return;
        bounds.Inflate(-2.5, -2.5);
        dc.DrawRectangle(null, RingHalo, bounds);
        dc.DrawRectangle(null, SelectionRing, bounds);
        dc.PushTransform(new TranslateTransform(ActualWidth / 2, ActualHeight / 2));
        dc.DrawGeometry(null, RingHalo, Crosshair);
        dc.DrawGeometry(null, SymbolInk, Crosshair);
        dc.Pop();
    }
}
