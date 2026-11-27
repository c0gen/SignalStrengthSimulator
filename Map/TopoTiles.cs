using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace SignalStrength
{
    internal struct TileKey : IEquatable<TileKey>
    {
        public readonly int Level, Column, Row;
        public TileKey(int level, int column, int row)
        {
            Level = level; Column = column; Row = row;
        }
        public bool Equals(TileKey other) { return Level == other.Level && Column == other.Column && Row == other.Row; }
        public override bool Equals(object other) { return other is TileKey && Equals((TileKey)other); }
        public override int GetHashCode() { return (Level * 397 ^ Column) * 397 ^ Row; }
    }

    // Memory entries are owned by the map's dispatcher. All I/O and decoding
    // run off that dispatcher and return frozen WPF images.
    internal sealed class TopoTiles
    {
        const string Endpoint = "https://basemap.nationalmap.gov/arcgis/rest/services/USGSTopo/MapServer/tile/";
        static readonly HttpClient Client = CreateClient();
        readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SignalStrengthSimulator", "TopoTiles");
        readonly Dictionary<TileKey, BitmapSource> memory = new Dictionary<TileKey, BitmapSource>();
        readonly Queue<TileKey> order = new Queue<TileKey>();
        readonly Dictionary<TileKey, DateTime> failed = new Dictionary<TileKey, DateTime>();

        static HttpClient CreateClient()
        {
            var client = new HttpClient(new HttpClientHandler { MaxConnectionsPerServer = 6 })
                { Timeout = TimeSpan.FromSeconds(14) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SignalStrengthSimulator/1.0");
            return client;
        }
        public BitmapSource Get(TileKey key)
        {
            BitmapSource image;
            return memory.TryGetValue(key, out image) ? image : null;
        }
        public void Store(TileKey key, BitmapSource image)
        {
            if (memory.ContainsKey(key)) return;
            memory.Add(key, image);
            order.Enqueue(key);
            while (memory.Count > 240) memory.Remove(order.Dequeue());
            failed.Remove(key);
        }
        public bool CoolingDown(TileKey key)
        {
            DateTime retry;
            return failed.TryGetValue(key, out retry) && retry > DateTime.UtcNow;
        }
        public void Failed(TileKey key)
        {
            if (failed.Count > 512) failed.Clear();
            failed[key] = DateTime.UtcNow.AddSeconds(30);
        }

        static BitmapSource Decode(byte[] bytes)
        {
            if (bytes.Length == 0 || bytes.Length > 1048576) throw new InvalidDataException("Invalid tile size.");
            using (var stream = new MemoryStream(bytes, false))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                if (image.PixelWidth != 256 || image.PixelHeight != 256) throw new InvalidDataException("Unexpected tile dimensions.");
                image.Freeze();
                return image;
            }
        }

        public async Task<BitmapSource> LoadAsync(TileKey key, CancellationToken token)
        {
            string dir = Path.Combine(root, key.Level.ToString(), key.Row.ToString());
            string file = Path.Combine(dir, key.Column + ".tile");
            BitmapSource existing = null;
            try
            {
                var info = new FileInfo(file);
                if (info.Exists && info.Length <= 1048576)
                {
                    existing = Decode(File.ReadAllBytes(file));
                    if (info.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-30)) return existing;
                }
            }
            catch (Exception) { /* Damaged or inaccessible cache entries can be fetched again. */ }
            try
            {
                string uri = Endpoint + key.Level + "/" + key.Row + "/" + key.Column;
                using (var response = await Client.GetAsync(uri, token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    byte[] bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    var image = Decode(bytes);
                    string temp = null;
                    try
                    {
                        Directory.CreateDirectory(dir);
                        temp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp");
                        File.WriteAllBytes(temp, bytes);
                        if (File.Exists(file)) File.Replace(temp, file, null);
                        else File.Move(temp, file);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    finally
                    {
                        if (temp != null)
                        {
                            try { File.Delete(temp); }
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                        }
                    }
                    return image;
                }
            }
            catch (Exception)
            {
                if (existing != null && !token.IsCancellationRequested) return existing;
                throw;
            }
        }
    }
}
