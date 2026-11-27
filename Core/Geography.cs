using System;

namespace SignalStrength;

internal static class Geography
{
    internal const double Earth = 6371008.8;
    internal const double Mile = 1609.344;
    internal const double Rad = Math.PI / 180;
    internal static double Wrap(double longitude) => longitude - 360 * Math.Floor((longitude + 180) / 360);
    internal static double Mercator(double latitude) => Math.Asinh(Math.Tan(latitude * Rad)) / Rad;
    internal static double Latitude(double mercator) => Math.Atan(Math.Sinh(mercator * Rad)) / Rad;

    internal static Bounds Region(double lat, double lon)
    {
        double angle = 50 * Mile / Earth;
        double dx = Math.Asin(Math.Min(1, Math.Sin(angle) / Math.Cos(lat * Rad))) / Rad;
        return new Bounds(lon - dx, lat + angle / Rad, lon + dx, lat - angle / Rad);
    }
}

internal readonly record struct Bounds(double West, double North, double East, double South)
{
    internal Bounds Intersect(double[] view)
    {
        double offset = 360 * Math.Round(((West + East) - (view[0] + view[2])) / 720);
        return new Bounds(Math.Max(West, view[0]+offset), Math.Min(North, view[1]),
                          Math.Min(East, view[2]+offset), Math.Max(South, view[3]));
    }
    internal bool Empty => East <= West || North <= South;
}
