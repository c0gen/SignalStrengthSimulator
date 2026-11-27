using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SignalStrength;

internal static class AddressGeocoder
{
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(12),
            MaxResponseContentBufferSize = 256 * 1024
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FieldAtlas/1.0");
        return client;
    }

    internal static async Task<IReadOnlyList<AddressMatch>> SearchAsync(string address, CancellationToken token)
    {
        string url = "https://photon.komoot.io/api/?limit=5&lang=en&q=" + Uri.EscapeDataString(address.Trim());
        string json = await Client.GetStringAsync(url, token).ConfigureAwait(false);
        return ReadMatches(json);
    }

    internal static IReadOnlyList<AddressMatch> ReadMatches(string json)
    {
        using var response = JsonDocument.Parse(json);
        if (response.RootElement.ValueKind != JsonValueKind.Object ||
            !response.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("Address search returned an unreadable result.");

        var matches = new List<AddressMatch>();
        foreach (var feature in features.EnumerateArray())
        {
            if (feature.ValueKind != JsonValueKind.Object || !feature.TryGetProperty("geometry", out var geometry) ||
                geometry.ValueKind != JsonValueKind.Object || Text(geometry, "type") != "Point" ||
                !geometry.TryGetProperty("coordinates", out var xy) || xy.ValueKind != JsonValueKind.Array ||
                xy.GetArrayLength() < 2 || !Coordinate(xy[0], 180, out double lon) || !Coordinate(xy[1], 90, out double lat) ||
                !feature.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object) continue;

            string number = Text(props, "housenumber"), street = Text(props, "street");
            bool numbered = number != null && street != null;
            string name = Text(props, "name");
            string first = numbered ? number + " " + street : name ?? street;
            if (first == null) continue;
            string region = Join(" ", [Text(props, "state"), Text(props, "postcode")]);
            string locality = Text(props, "city") ?? Text(props, "locality") ?? Text(props, "county");
            string[] area = [Text(props, "district"), locality, region, Text(props, "country")];
            string detail = Join(", ", area.Where(s => !string.Equals(s, first, StringComparison.OrdinalIgnoreCase)));
            var match = new AddressMatch(first, lat, lon, numbered, detail,
                numbered && !string.Equals(name, first, StringComparison.OrdinalIgnoreCase) ? name : null);
            // The same postal address can appear once per entrance and once for its building.
            // Keep the highest-ranked nearby result; distant namesakes remain available for review.
            int duplicate = matches.FindIndex(m => m.Label == match.Label &&
                (m.PlaceName == null || match.PlaceName == null || m.PlaceName == match.PlaceName) &&
                Math.Abs(m.Latitude - lat) < .001 && Math.Abs(m.Longitude - lon) < .001);
            if (duplicate < 0) matches.Add(match);
            else if (matches[duplicate].PlaceName == null && match.PlaceName != null)
                matches[duplicate] = matches[duplicate] with { PlaceName = match.PlaceName };
        }
        if (features.GetArrayLength() != 0 && matches.Count == 0)
            throw new InvalidDataException("Address search returned no usable coordinates.");
        return matches;
    }

    private static bool Coordinate(JsonElement item, double limit, out double value)
    {
        value = double.NaN;
        return item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out value) && Math.Abs(value) <= limit;
    }

    private static string Text(JsonElement obj, string key)
    {
        if (!obj.TryGetProperty(key, out var item) || item.ValueKind != JsonValueKind.String) return null;
        string value = item.GetString()?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static string Join(string separator, IEnumerable<string> parts) =>
        string.Join(separator, parts.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase));
}
