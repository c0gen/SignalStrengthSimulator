namespace SignalStrength;

internal sealed record AddressMatch(string StreetOrPlace, double Latitude, double Longitude,
    bool HasStreetNumber, string Area = "", string PlaceName = null)
{
    public string Label => Area.Length == 0 ? StreetOrPlace : $"{StreetOrPlace}, {Area}";
    public string Title => PlaceName ?? StreetOrPlace;
    public string Detail => PlaceName != null ? Label : Area.Length > 0 ? Area : Coordinates;
    public string Description => PlaceName == null ? $"{Label}\n{Coordinates}" : $"{PlaceName}\n{Label}\n{Coordinates}";
    private string Coordinates => $"{Latitude:F5}°, {Longitude:F5}°";
}
