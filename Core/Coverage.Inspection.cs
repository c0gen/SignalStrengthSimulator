using System;

namespace SignalStrength;

internal sealed partial class Coverage
{
    // A grid cell occupies half a sample interval on either side of its center
    // in the same projected coordinates used to calculate and paint the grid.
    internal bool TryGetCellLoss(double latitude, double longitude, out double pathLoss)
    {
        pathLoss = double.NaN;
        double center = (Area.West + Area.East) / 2;
        double lon = center + Geography.Wrap(longitude - center);
        if (lon < Area.West || lon > Area.East || latitude < Area.South || latitude > Area.North)
            return false;

        double top = Geography.Mercator(Area.North);
        double y = (top - Geography.Mercator(latitude)) / (top - Geography.Mercator(Area.South));
        double x = (lon - Area.West) / (Area.East - Area.West);
        int col = Math.Clamp((int)(x * width), 0, width - 1);
        int row = Math.Clamp((int)(y * height), 0, height - 1);
        pathLoss = loss[row * width + col];
        return true;
    }

    internal static double DistanceMiles(Station station, double latitude, double longitude)
    {
        double a = station.Lat * Geography.Rad, b = latitude * Geography.Rad;
        double halfLat = Math.Sin((b - a) / 2);
        double halfLon = Math.Sin(Geography.Wrap(longitude - station.Lon) * Geography.Rad / 2);
        double h = Math.Clamp(halfLat * halfLat + Math.Cos(a) * Math.Cos(b) * halfLon * halfLon, 0, 1);
        return 2 * Math.Atan2(Math.Sqrt(h), Math.Sqrt(1 - h)) * Geography.Earth / Geography.Mile;
    }
}
