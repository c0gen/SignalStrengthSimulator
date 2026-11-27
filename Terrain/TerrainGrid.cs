using System;
using System.Collections.Generic;
using System.IO;

namespace SignalStrength
{
    internal sealed class TerrainGrid
    {
        private readonly int left, top, width, height, tileWidth;
        private readonly double centerLongitude, columnsPerDegree;
        private readonly float[] values;
        internal int FailedTileCount { get; set; }
        internal string FirstFailedArea { get; set; }

        internal TerrainGrid(Bounds bounds, double longitude, int tileWidth)
        {
            this.tileWidth = tileWidth;
            this.centerLongitude = longitude;
            columnsPerDegree = tileWidth / TerrainTile.Span;
            // One source cell beyond each edge supplies the complete bilinear
            // footprint, including at the 50 mile limit.
            left = (int)Math.Floor((bounds.West + 180) * columnsPerDegree) - 1;
            int right = (int)Math.Ceiling((bounds.East + 180) * columnsPerDegree) + 1;
            top = (int)Math.Floor((90 - bounds.North) * TerrainTile.Height / TerrainTile.Span) - 1;
            int bottom = (int)Math.Ceiling((90 - bounds.South) * TerrainTile.Height / TerrainTile.Span) + 1;
            width = right - left;
            height = bottom - top;
            values = new float[checked(width * height)];
            for (int i = 0; i < values.Length; i++) values[i] = float.NaN;
        }

        internal IEnumerable<TerrainTile> Tiles()
        {
            int firstColumn = (int)Math.Floor((double)left / tileWidth);
            int lastColumn = (int)Math.Floor((double)(left + width - 1) / tileWidth);
            for (int y = top / TerrainTile.Height; y <= (top + height - 1) / TerrainTile.Height; y++)
                for (int x = firstColumn; x <= lastColumn; x++)
                    yield return new TerrainTile(x, y, tileWidth);
        }

        internal void Insert(TerrainTile tile, byte[] bytes)
        {
            if (bytes == null || bytes.Length != tile.PayloadLength)
                throw new InvalidDataException("USGS returned an incomplete elevation grid.");
            int tileLeft = tile.Column * tile.Width;
            int tileTop = tile.Row * TerrainTile.Height;
            int xStart = Math.Max(left, tileLeft);
            int xEnd = Math.Min(left + width, tileLeft + tile.Width);
            int yStart = Math.Max(top, tileTop);
            int yEnd = Math.Min(top + height, tileTop + TerrainTile.Height);
            int mask = tile.Width * TerrainTile.Height * sizeof(float);
            for (int y = yStart; y < yEnd; y++)
            {
                int source = (y - tileTop) * tile.Width + xStart - tileLeft;
                int target = (y - top) * width + xStart - left;
                int count = xEnd - xStart;
                Buffer.BlockCopy(bytes, source * sizeof(float), values, target * sizeof(float), count * sizeof(float));
                for (int i = 0; i < count; i++)
                {
                    int cell = source + i;
                    // ArcGIS BIP places the first pixel in the high bit. A set
                    // bit means valid, including values at and below sea level.
                    if ((bytes[mask + (cell >> 3)] & (128 >> (cell & 7))) == 0 ||
                        float.IsInfinity(values[target + i]))
                        values[target + i] = float.NaN;
                }
            }
        }

        public double Sample(double latitude, double longitude)
        {
            double delta = longitude - centerLongitude;
            if (delta > 180 || delta < -180) longitude = centerLongitude + Geography.Wrap(delta);
            double x = (longitude + 180) * columnsPerDegree - left - 0.5;
            double y = (90 - latitude) * (TerrainTile.Height / TerrainTile.Span) - top - 0.5;
            if (!(x >= 0 && x < width - 1 && y >= 0 && y < height - 1)) return double.NaN;

            int col = (int)x, row = (int)y;
            double fx = x - col, fy = y - row;
            int p = row * width + col;
            double a = AlongRow(p, fx);
            // Pixel-center coordinates acquire a few ulps when converted from
            // degrees. A zero-weight missing neighbor must not erase the cell.
            if (fy < 1e-9) return a;
            double b = AlongRow(p + width, fx);
            if (fy > 1 - 1e-9) return b;
            return a + (b - a) * fy;
        }

        private double AlongRow(int index, double fraction)
        {
            double a = values[index];
            if (fraction < 1e-9) return a;
            double b = values[index + 1];
            return fraction > 1 - 1e-9 ? b : a + (b - a) * fraction;
        }
    }
}
