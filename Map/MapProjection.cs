using System;
using System.Windows;

namespace SignalStrength
{
    internal static class MapProjection
    {
        public const double MaxLatitude = 85.0511287798066;
        public const double EarthRadius = 6371008.8;
        const double Rad = Math.PI / 180;

        // Coordinates are fractions of one Web Mercator world. X may wrap.
        public static double X(double longitude) { return (longitude + 180) / 360; }
        public static double Y(double latitude)
        {
            double phi = Math.Max(-MaxLatitude, Math.Min(MaxLatitude, latitude)) * Rad;
            return 0.5 - Math.Log(Math.Tan(Math.PI / 4 + phi / 2)) / (2 * Math.PI);
        }
        public static double Latitude(double y)
        {
            return Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))) / Rad;
        }
        public static double Longitude(double x) { return 360 * x - 180; }
        public static double Wrap(double x) { return x - Math.Floor(x); }

        // Great-circle destination, returned as (longitude, latitude).
        public static Point Destination(double lat, double lon, double meters, double bearing)
        {
            double phi = lat * Rad, angle = meters / EarthRadius, theta = bearing * Rad;
            double phi2 = Math.Asin(Math.Sin(phi) * Math.Cos(angle) +
                Math.Cos(phi) * Math.Sin(angle) * Math.Cos(theta));
            double lambda = lon * Rad + Math.Atan2(Math.Sin(theta) * Math.Sin(angle) * Math.Cos(phi),
                Math.Cos(angle) - Math.Sin(phi) * Math.Sin(phi2));
            return new Point(lambda / Rad, phi2 / Rad);
        }
    }
}
