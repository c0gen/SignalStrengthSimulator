using System;
using System.Collections.Generic;

namespace SignalStrength;

internal enum SignalState { NoPoint, Calculating, OutsideRange, NoEstimate, Failed, Ready }

internal readonly record struct SignalEstimate(SignalState State, double Miles = double.NaN, double Dbm = double.NaN);
internal sealed record PinnedReading((double Lat, double Lon) Point, Station Station, double Dbm);
internal readonly record struct InspectionReadings(SignalEstimate Selected, SignalEstimate AtPin, double? ChangeDb);

internal sealed class InspectionPath((double Lat, double Lon) point, Station station, TerrainGrid ground)
{
    internal (double Lat, double Lon) Point { get; } = point;
    internal double? Loss { get; set; }

    internal double Calculate() => Coverage.Path(station, Point.Lat, Point.Lon, ground.Sample);
}

// Selection, pinning, and publication run on the window's dispatcher. Only Calculate runs on a worker.
internal sealed class SignalInspection
{
    private readonly Dictionary<(double Lat, double Lon), InspectionPath> paths = new();
    private Station station;
    private TerrainGrid ground;
    private bool coverageReady, coverageFailed;

    internal (double Lat, double Lon)? Selected { get; private set; }
    internal PinnedReading Pin { get; private set; }

    internal void SetCoverage(Station applied, TerrainGrid terrain, bool ready, bool failed)
    {
        if (!ready || failed || applied == null || !applied.SamePaths(station) || !ReferenceEquals(ground, terrain))
            paths.Clear();
        station = applied;
        ground = terrain;
        coverageReady = ready && terrain != null;
        coverageFailed = failed;
    }

    internal void Select(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90) return;
        var point = (Lat: latitude, Lon: Geography.Wrap(longitude));
        if (Selected == point) return;
        ClearSelection();
        Selected = point;
    }

    internal void ClearSelection()
    {
        if (Selected is { } previous && (Pin == null || previous != Pin.Point)) paths.Remove(previous);
        Selected = null;
    }

    internal bool TryPinSelected()
    {
        if (Selected is not { } point || !paths.TryGetValue(point, out var path) ||
            path.Loss is not double loss || !double.IsFinite(loss)) return false;
        double dbm = ReceivedPower(loss);
        if (!double.IsFinite(dbm)) return false;
        if (Pin != null && Pin.Point != point) paths.Remove(Pin.Point);
        Pin = new PinnedReading(point, station, dbm);
        return true;
    }

    internal InspectionReadings Read(Action<InspectionPath> beginPath)
    {
        var selected = ReadAt(Selected, beginPath);
        var atPin = ReadAt(Pin?.Point, beginPath);
        double? change = atPin.State == SignalState.Ready ? atPin.Dbm - Pin.Dbm : null;
        return new InspectionReadings(selected, atPin, change);
    }

    internal bool Complete(InspectionPath request, double loss)
    {
        // A retired request may have the same coordinates as a replacement after a terrain retry.
        if (!paths.TryGetValue(request.Point, out var active) || active != request || active.Loss.HasValue) return false;
        active.Loss = loss;
        return true;
    }

    private SignalEstimate ReadAt((double Lat, double Lon)? location, Action<InspectionPath> beginPath)
    {
        if (location is not { } point) return new(SignalState.NoPoint);
        if (station == null) return new(SignalState.Calculating);
        double miles = Coverage.DistanceMiles(station, point.Lat, point.Lon);
        const double epsilon = 1e-5 / Geography.Mile; // Match the model at the exact range endpoints.
        if (miles < 1 - epsilon || miles > 50 + epsilon) return new(SignalState.OutsideRange, miles);
        if (coverageFailed) return new(SignalState.Failed, miles);
        if (!coverageReady) return new(SignalState.Calculating, miles);

        if (!paths.TryGetValue(point, out var path))
        {
            path = new InspectionPath(point, station, ground);
            paths.Add(point, path);
            beginPath(path);
        }
        if (path.Loss is not double loss) return new(SignalState.Calculating, miles);
        if (double.IsPositiveInfinity(loss)) return new(SignalState.OutsideRange, miles);
        double dbm = ReceivedPower(loss);
        return double.IsFinite(dbm) ? new(SignalState.Ready, miles, dbm) : new(SignalState.NoEstimate, miles);
    }

    private double ReceivedPower(double loss) =>
        Radio.ReceivedPower(station.Watts, station.TxGain, station.TxLoss, station.RxGain, station.RxLoss, loss);
}
