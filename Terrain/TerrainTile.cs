using System;
using System.Globalization;

namespace SignalStrength
{
    // All sites in a latitude band share a regular geographic grid. Tile edges
    // lie on half-degrees. The sampling points are at pixel centers.
    internal struct TerrainTile
    {
        internal const double Span = 0.5;
        internal const int Height = 720;
        internal const int WorldColumns = 720;
        internal readonly int Column, Row, Width;

        internal TerrainTile(int column, int row, int width)
        {
            Column = column;
            Row = row;
            Width = width;
        }

        internal int WrappedColumn { get { return (Column % WorldColumns + WorldColumns) % WorldColumns; } }
        internal int PayloadLength { get { return Width * Height * 4 + Width * Height / 8; } }
        internal double West { get { return WrappedColumn * Span - 180; } }
        internal double North { get { return 90 - Row * Span; } }

        internal string BoundsText
        {
            get
            {
                return string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}",
                    West, North - Span, West + Span, North);
            }
        }

        internal string CacheName
        {
            get { return string.Format(CultureInfo.InvariantCulture, "{0}-{1}-{2}.dem", Width, Row, WrappedColumn); }
        }

        internal static int WidthAt(double latitude)
        {
            // ~77 m north/south. Using multiples of 32 keeps comparable ground
            // spacing east/west and ensures full bytes in each validity-mask row.
            return Math.Max(32, 32 * (int)Math.Round(Height * Math.Cos(latitude * Geography.Rad) / 32));
        }
    }
}
