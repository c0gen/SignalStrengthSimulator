using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SignalStrength;

internal static class Program
{
    private static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException(message);
    }

    private static void Near(double value, double expected, string label)
    {
        Require(Math.Abs(value - expected) < 1e-6, label + " expected " + expected + ", observed " + value);
    }

    private static async Task Main(string[] args)
    {
        TestSeamsAndMask();
        TestDateLine();
        TestRecordedUsTerrain();
        await TestCacheAndRecovery();
        if (args.Contains("--live")) await TestLive();
        Console.WriteLine("All terrain checks passed.");
    }

    private static byte[] Constant(TerrainTile tile, float height)
    {
        int count = tile.Width * TerrainTile.Height;
        byte[] data = new byte[tile.PayloadLength];
        var heights = new float[count];
        Array.Fill(heights, height);
        Buffer.BlockCopy(heights, 0, data, 0, count * sizeof(float));
        Array.Fill(data, (byte)255, count * sizeof(float), count / 8);
        return data;
    }

    private static TerrainGrid LocalGrid(double latitude, double longitude, double span, int width)
    {
        return new TerrainGrid(new Bounds(longitude - span, latitude + span, longitude + span, latitude - span), longitude, width);
    }

    private static void TestSeamsAndMask()
    {
        var grid = LocalGrid(40.05, -105, 0.08, 32);
        foreach (var tile in grid.Tiles())
        {
            // A linear ramp in global column coordinates crosses the tile seam.
            float[] row = Enumerable.Range(0, 32).Select(x => (float)((tile.Column - 150) * 32 + x)).ToArray();
            byte[] bytes = Constant(tile, 0);
            for (int y = 0; y < TerrainTile.Height; y++) Buffer.BlockCopy(row, 0, bytes, y * 32 * 4, 32 * 4);
            if (tile.Column == 150)
            {
                // Cell zero is a valid 0 m. The next cell has a valid numeric
                // value in the payload but a cleared validity bit.
                int mask = tile.Width * TerrainTile.Height * sizeof(float);
                for (int y = 0; y < TerrainTile.Height; y++) bytes[mask + y * 4] &= 0xBF;
            }
            grid.Insert(tile, bytes);
        }
        Near(grid.Sample(40.05, -105), -0.5, "interpolated tile seam");
        Near(grid.Sample(40.05, -105 - 0.5 / 64), -1, "below-sea-level cell");
        Near(grid.Sample(40.05, -105 + 0.5 / 64), 0, "sea-level cell adjacent to a void");
        Require(double.IsNaN(grid.Sample(40.05, -105 + 1.5 / 64)), "NoData bit lost");
        Require(double.IsNaN(grid.Sample(40.05, -105 + 1.0 / 64)), "Interpolation filled a void");
        Require(double.IsNaN(grid.Sample(42, -105)), "Out-of-bounds coordinates should be unavailable");
        Console.WriteLine("PASS cell centers, tile seams, sea level, below sea level, and USGS NoData mask.");
    }

    private static void TestDateLine()
    {
        foreach (double center in new[] { 179.99, -179.99 })
        {
            var grid = LocalGrid(51.5, center, 0.05, 64);
            foreach (var tile in grid.Tiles())
            {
                Require(tile.West >= -180 && tile.West < 180, "Requested unwrapped longitude");
                grid.Insert(tile, Constant(tile, 250));
            }
            Near(grid.Sample(51.5, 179.995), 250, "west of date line");
            Near(grid.Sample(51.5, -179.995), 250, "east of date line");
        }
        Console.WriteLine("PASS date-line sampling from both directions.");
    }

    private static void TestRecordedUsTerrain()
    {
        const double lat = 40.025, tx = -105.390, rx = -105.180;
        var grid = new TerrainGrid(new Bounds(tx - .002, lat + .002, rx + .002, lat - .002), tx, 544);
        var tile = grid.Tiles().Single();
        byte[] data = new byte[tile.PayloadLength];
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "fixtures", "source-grid.csv"));
        for (int row = 0; row < lines.Length; row++)
        {
            float[] samples = lines[row].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            int first = (683 + row) * tile.Width + 119;
            Buffer.BlockCopy(samples, 0, data, first * sizeof(float), samples.Length * sizeof(float));
            for (int x = 0; x < samples.Length; x++)
            {
                int index = first + x;
                data[tile.Width * TerrainTile.Height * 4 + index / 8] |= (byte)(128 >> (index % 8));
            }
        }
        grid.Insert(tile, data);
        var profile = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "profile.csv"))
            .Trim().Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        // Independently reconstruct the great circle by spherical interpolation
        // between its two endpoint vectors.
        double rad = Geography.Rad;
        double c = Math.Cos(lat * rad), s = Math.Sin(lat * rad);
        double angle = Math.Acos(s * s + c * c * Math.Cos((rx - tx) * rad));
        int intervals = (int)profile[0];
        for (int i = 0; i <= intervals; i++)
        {
            double f = i / (double)intervals;
            double a = Math.Sin((1 - f) * angle), b = Math.Sin(f * angle);
            double x = c * (a * Math.Cos(tx * rad) + b * Math.Cos(rx * rad));
            double y = c * (a * Math.Sin(tx * rad) + b * Math.Sin(rx * rad));
            double z = (a + b) * s;
            double sampleLat = Math.Atan2(z, Math.Sqrt(x * x + y * y)) / rad;
            double sampleLon = Math.Atan2(y, x) / rad;
            Near(grid.Sample(sampleLat, sampleLon), profile[i + 2], "Colorado path cell " + i);
        }
        Console.WriteLine("PASS all {0} recorded USGS path samples; endpoints {1:F2} m and {2:F2} m.",
            intervals + 1, profile[2], profile[profile.Length - 1]);
    }

    private static async Task TestCacheAndRecovery()
    {
        var directory = Directory.CreateTempSubdirectory("fieldatlas-terrain-");
        try
        {
            const double lat = 40.0, lon = -105.5;
            int width = TerrainTile.WidthAt(lat);
            var tile = new TerrainTile(149, 99, width);
            byte[] valid = Constant(tile, 365);
            var cache = new TerrainCache(directory.FullName);
            cache.Write(tile, valid);
            Require(cache.Read(tile).SequenceEqual(valid), "Cache round-trip failed");
            string file = Path.Combine(directory.FullName, tile.CacheName);
            using (var corrupt = File.OpenWrite(file))
            {
                corrupt.Position = 60;
                corrupt.WriteByte((byte)(valid[8] ^ 0xAA));
            }
            Require(cache.Read(tile) == null, "Cache checksum accepted modified payload");
            File.WriteAllBytes(file, new byte[8]);
            Require(cache.Read(tile) == null, "Cache accepted interrupted write");
            cache.Write(tile, valid);
            Require(cache.Read(tile).SequenceEqual(valid), "Atomic cache repair failed");
            Parallel.Invoke(() => cache.Write(tile, valid), () => cache.Write(tile, valid));
            Require(cache.Read(tile).SequenceEqual(valid) && directory.GetFiles("*.tmp").Length == 0,
                "Concurrent writers corrupted a cache entry or left unfinished files");

            string failKey = new TerrainGrid(Geography.Region(lat, lon), lon, width).Tiles().First().CacheName;
            var first = new TerrainStore(directory.FullName, (requested, token) => requested.CacheName == failKey ?
                Task.FromException<byte[]>(new IOException("interrupted")) : Task.FromResult(valid));
            var partial = await first.LoadAsync(lat, lon, CancellationToken.None);
            Require(partial.FailedTileCount == 1 && partial.FirstFailedArea.Contains("interrupted"), "Unreported network failure");
            int fetched = 0;
            var retry = new TerrainStore(directory.FullName, (requested, token) =>
            {
                Interlocked.Increment(ref fetched);
                return Task.FromResult(valid);
            });
            var complete = await retry.LoadAsync(lat, lon, CancellationToken.None);
            Near(complete.Sample(lat, lon), 365, "Loaded transmitter cell");
            Require(fetched == 1 && complete.FailedTileCount == 0, "Retry should fetch just the interrupted tile");
            await retry.LoadAsync(lat, lon, CancellationToken.None);
            Require(fetched == 1, "Warm load contacted the network");
            var bounds = Geography.Region(lat, lon);
            Near(complete.Sample(bounds.North, lon), 365, "50 mile northern boundary");
            Near(complete.Sample(lat, bounds.East), 365, "50 mile eastern extent");
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel();
                try { await retry.LoadAsync(lat, lon, cancel.Token); throw new Exception("Cancellation was ignored"); }
                catch (OperationCanceledException) { }
            }
            Console.WriteLine("PASS cached bounds, digest, interrupted writes, repair, retry, offline reuse and cancellation.");
        }
        finally
        {
            foreach (var file in directory.GetFiles()) file.Delete();
            directory.Delete();
        }
    }

    private static async Task TestLive()
    {
        await LiveCell("Boulder, Colorado", 40.025, -105.390, 2150, 2370);
        await LiveCell("Anchorage, Alaska", 61.2181, -149.9003, -5, 175);
        await LiveCell("Honolulu, Hawaii", 21.3070, -157.8564, -5, 90);
        await LiveCell("San Juan, Puerto Rico", 18.4655, -66.1057, -5, 100);
        await LiveCell("Badwater Basin, California", 36.2300, -116.7700, -100, -50);
        await LiveCell("Pacific data gap", 32.05, -130.15, double.NaN, double.NaN);
    }

    private static async Task LiveCell(string site, double lat, double lon, double min, double max)
    {
        var grid = LocalGrid(lat, lon, .001, TerrainTile.WidthAt(lat));
        foreach (var tile in grid.Tiles())
            grid.Insert(tile, await UsgsElevation.DownloadAsync(tile, CancellationToken.None));
        double elevation = grid.Sample(lat, lon);
        Require(double.IsNaN(min) ? double.IsNaN(elevation) : elevation >= min && elevation <= max,
            site + ": unexpected elevation " + elevation);
        Console.WriteLine("LIVE {0}: {1:F2} m", site, elevation);
    }
}
