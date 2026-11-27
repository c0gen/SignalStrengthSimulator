using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace SignalStrength
{
    internal static class UsgsElevation
    {
        internal const string Endpoint =
            "https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer/exportImage";
        private static readonly HttpClient Client = CreateClient();

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(35), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SignalStrengthSimulator/1.0");
            return client;
        }

        internal static string Url(TerrainTile tile)
        {
            // With explicit size, CRS, and adjustAspectRatio=false the bounding box
            // is exact. A numeric BIP export retains the server's NoData mask.
            return string.Format(CultureInfo.InvariantCulture,
                "{0}?bbox={1}&bboxSR=4326&imageSR=4326&size={2},{3}&adjustAspectRatio=false" +
                "&format=bip&pixelType=F32&renderingRule=%7B%22rasterFunction%22%3A%22None%22%7D" +
                "&interpolation=RSP_BilinearInterpolation&f=image",
                Endpoint, tile.BoundsText, tile.Width, TerrainTile.Height);
        }

        internal static async Task<byte[]> DownloadAsync(TerrainTile tile, CancellationToken token)
        {
            string url = Url(tile);
            Exception lastError = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                token.ThrowIfCancellationRequested();
                TimeSpan retryDelay = TimeSpan.FromMilliseconds(350 * (1 << attempt));
                try
                {
                    using (var response = await Client.GetAsync(url, token).ConfigureAwait(false))
                    {
                        int status = (int)response.StatusCode;
                        if (status >= 400 && status < 500 && status != 408 && status != 429)
                            throw new InvalidOperationException("USGS refused the elevation request (HTTP " + status + ").");
                        var retryAfter = response.Headers.RetryAfter;
                        if ((status == 429 || status == 503) && retryAfter != null)
                        {
                            TimeSpan wait = retryAfter.Delta ?? (retryAfter.Date.GetValueOrDefault() - DateTimeOffset.UtcNow);
                            if (wait > TimeSpan.FromMinutes(2))
                                throw new InvalidOperationException("USGS temporarily limited terrain requests. Retry after " +
                                    DateTimeOffset.Now.Add(wait).ToString("t", CultureInfo.CurrentCulture) + ".");
                            if (wait > retryDelay) retryDelay = wait;
                        }
                        response.EnsureSuccessStatusCode();
                        byte[] bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        if (bytes.Length != tile.PayloadLength)
                            throw new InvalidDataException("USGS returned an incomplete numeric elevation tile.");
                        return bytes;
                    }
                }
                catch (HttpRequestException ex) { lastError = ex; }
                catch (InvalidDataException ex) { lastError = ex; }
                catch (IOException ex) { lastError = ex; }
                catch (OperationCanceledException ex)
                {
                    token.ThrowIfCancellationRequested();
                    lastError = ex;
                }
                if (attempt < 2) await Task.Delay(retryDelay, token).ConfigureAwait(false);
            }
            throw new IOException("USGS terrain could not be downloaded for " + tile.BoundsText + ".", lastError);
        }
    }
}
