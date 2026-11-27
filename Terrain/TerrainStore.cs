using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SignalStrength
{
    internal sealed class TerrainStore
    {
        private static readonly SemaphoreSlim Downloads = new SemaphoreSlim(4);
        private readonly TerrainCache cache;
        private readonly Func<TerrainTile, CancellationToken, Task<byte[]>> download;

        public TerrainStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SignalStrengthSimulator", "Terrain", "3dep-bip-v1"), UsgsElevation.DownloadAsync) { }

        internal TerrainStore(string directory, Func<TerrainTile, CancellationToken, Task<byte[]>> download)
        {
            cache = new TerrainCache(directory);
            this.download = download;
        }

        public Task<TerrainGrid> LoadAsync(double latitude, double longitude, CancellationToken token)
        {
            if (!(latitude >= -85 && latitude <= 85)) throw new ArgumentOutOfRangeException("latitude");
            if (!(longitude >= -180 && longitude <= 180)) throw new ArgumentOutOfRangeException("longitude");
            // Cached reads, digest validation, and copying samples must also run
            // off the map's dispatcher when an entire area is already cached.
            return Task.Run(() => LoadRegionAsync(latitude, longitude, token), token);
        }

        private async Task<TerrainGrid> LoadRegionAsync(double latitude, double longitude, CancellationToken token)
        {
            Bounds bounds = Geography.Region(latitude, longitude);
            var grid = new TerrainGrid(bounds, longitude, TerrainTile.WidthAt(latitude));
            var jobs = grid.Tiles().Select(tile => FillTileAsync(grid, tile, token)).ToArray();
            string[] errors = await Task.WhenAll(jobs).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            grid.FailedTileCount = errors.Count(error => error != null);
            grid.FirstFailedArea = errors.FirstOrDefault(error => error != null);
            if (grid.FailedTileCount == jobs.Length)
                throw new IOException("Terrain could not be loaded for this area. Check the connection and retry. " + grid.FirstFailedArea);
            return grid;
        }

        private async Task<string> FillTileAsync(TerrainGrid grid, TerrainTile tile, CancellationToken token)
        {
            await Downloads.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                byte[] bytes = cache.Read(tile);
                if (bytes == null)
                {
                    bytes = await download(tile, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    grid.Insert(tile, bytes);
                    cache.Write(tile, bytes);
                }
                else grid.Insert(tile, bytes);
                return null;
            }
            catch (IOException ex) { return tile.BoundsText + " (" + ex.Message + ")"; }
            catch (InvalidDataException ex) { return tile.BoundsText + " (" + ex.Message + ")"; }
            catch (InvalidOperationException ex) { return tile.BoundsText + " (" + ex.Message + ")"; }
            finally { Downloads.Release(); }
        }
    }
}
