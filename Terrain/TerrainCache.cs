using System;
using System.IO;
using System.Security.Cryptography;

namespace SignalStrength
{
    internal sealed class TerrainCache
    {
        private const int Magic = 0x314D4544; // DEM1
        private const int DigestLength = 32;
        private readonly string directory;

        internal TerrainCache(string directory) { this.directory = directory; }

        internal byte[] Read(TerrainTile tile)
        {
            string path = Path.Combine(directory, tile.CacheName);
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new BinaryReader(file))
                {
                    if (file.Length != 5 * sizeof(int) + DigestLength + tile.PayloadLength ||
                        reader.ReadInt32() != Magic || reader.ReadInt32() != tile.WrappedColumn ||
                        reader.ReadInt32() != tile.Row || reader.ReadInt32() != tile.Width ||
                        reader.ReadInt32() != TerrainTile.Height) return null;

                    byte[] expected = reader.ReadBytes(DigestLength);
                    byte[] payload = reader.ReadBytes(tile.PayloadLength);
                    if (payload.Length != tile.PayloadLength) return null;
                    using (var sha = SHA256.Create())
                    {
                        byte[] digest = sha.ComputeHash(payload);
                        for (int i = 0; i < digest.Length; i++)
                            if (expected[i] != digest[i]) return null;
                    }
                    return payload;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal void Write(TerrainTile tile, byte[] payload)
        {
            string path = Path.Combine(directory, tile.CacheName);
            string temp = Path.Combine(directory, tile.CacheName + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Directory.CreateDirectory(directory);
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(file))
                using (var sha = SHA256.Create())
                {
                    writer.Write(Magic);
                    writer.Write(tile.WrappedColumn);
                    writer.Write(tile.Row);
                    writer.Write(tile.Width);
                    writer.Write(TerrainTile.Height);
                    writer.Write(sha.ComputeHash(payload));
                    writer.Write(payload);
                    writer.Flush();
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (IOException) { /* Another app instance may already have published the complete tile. */ }
            catch (UnauthorizedAccessException) { /* The valid download is still usable in memory. */ }
            finally
            {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
