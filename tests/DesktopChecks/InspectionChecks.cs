using System;
using System.Collections.Generic;
using SignalStrength;

internal static class InspectionChecks
{
    internal static void Run()
    {
        var station = new Station(0, 0, 25, 30, 2, 1, 5, 0, 0);
        var ground = FlatTerrain();
        CheckPowerTrials(station, ground);
        CheckSupersededPaths(station, ground);
        Console.WriteLine("PASS exact selected coordinates, held reference, power trials, delayed results and terrain retries.");
    }

    private static void CheckPowerTrials(Station station, TerrainGrid ground)
    {
        var inspector = new SignalInspection();
        var requests = new List<InspectionPath>();
        InspectionReadings Read() => inspector.Read(requests.Add);
        inspector.SetCoverage(station, ground, true, false);
        Require(Read().Selected.State == SignalState.NoPoint && !inspector.TryPinSelected(), "Empty inspection");

        inspector.Select(.0003, .10149);
        Require(Read().Selected.State == SignalState.Calculating && requests.Count == 1, "Queue selected path");
        double expected = Coverage.Path(station, .0003, .10149, (_, _) => 0);
        Near(requests[0].Calculate(), expected, "Use the exact selected coordinate");
        Require(inspector.Complete(requests[0], 130) && inspector.TryPinSelected(), "Pin the 130 dB reference path");
        var reference = inspector.Pin;
        Near(reference.Dbm, -85.0205999133, "Unrounded 25 W reference");
        Near(Read().ChangeDb, 0, "New pin starts at zero change");

        inspector.Select(0, .2);
        Require(Read().Selected.State == SignalState.Calculating && requests.Count == 2, "Inspect B while A is pinned");
        inspector.SetCoverage(station with { Watts = 50 }, ground, true, false);
        Near(Read().AtPin.Dbm, -82.0102999566, "50 W at the original pin");
        Near(Read().ChangeDb, 3.0102999566, "50 W difference from 25 W");
        Require(inspector.Complete(requests[1], 145), "B can finish after the power change");
        Near(Read().Selected.Dbm, -97.0102999566, "B uses latest applied watts");

        var last = station with { Watts = 100 };
        inspector.SetCoverage(last, ground, true, false);
        Near(Read().ChangeDb, 6.0205999133, "100 W difference from 25 W");
        inspector.SetCoverage(last, ground, true, false); // A map refinement only redraws the view.
        Near(Read().AtPin.Dbm, -79, "A still occupies the same path after a redraw");
        Require(requests.Count == 2 && inspector.Pin == reference, "Keep both point paths and the original station");
        Require(inspector.TryPinSelected() && inspector.Pin.Point == (0, .2) && inspector.Pin.Station == last,
            "Pin the newly selected spot only when requested");
        Near(Read().ChangeDb, 0, "Replaced pin starts a new comparison");
    }

    private static void CheckSupersededPaths(Station station, TerrainGrid ground)
    {
        var inspector = new SignalInspection();
        var requests = new Dictionary<(double Lat, double Lon), InspectionPath>();
        InspectionReadings Read() => inspector.Read(path => requests[path.Point] = path);
        var a = (Lat: 0.0, Lon: .1);
        var b = (Lat: 0.0, Lon: .2);
        var c = (Lat: 0.0, Lon: .3);
        inspector.SetCoverage(station, ground, true, false);
        inspector.Select(a.Lat, a.Lon);
        Read();
        inspector.Complete(requests[a], 130);
        inspector.TryPinSelected();
        var reference = inspector.Pin;
        inspector.Select(b.Lat, b.Lon);
        Read();
        var oldB = requests[b];

        var tall = station with { TxFt = 60 };
        inspector.SetCoverage(tall, ground, false, false);
        Require(Read().AtPin.State == SignalState.Calculating && Read().ChangeDb == null, "Waiting pin keeps no current value");
        Require(inspector.Pin == reference && !inspector.Complete(oldB, 99), "Old height cannot publish");
        inspector.SetCoverage(tall, ground, true, false);
        Read();
        var tallB = requests[b];
        var tallA = requests[a];
        inspector.Select(c.Lat, c.Lon);
        Require(!inspector.Complete(tallB, 99), "Abandoned selection cannot publish");
        inspector.SetCoverage(tall with { Watts = 50 }, ground, true, false);
        Require(inspector.Complete(tallA, 135), "The original point is still needed for the pin");
        Near(Read().AtPin.Dbm, -87.0102999566, "Use latest power on the newly computed height path");

        var oldC = requests[c];
        var nextHeight = station with { TxFt = 45 };
        inspector.SetCoverage(nextHeight, ground, true, false);
        Read();
        Require(!inspector.Complete(oldC, 99), "Rapid height changes retire the older selection path");
        var oldA = requests[a];
        var replacementTerrain = FlatTerrain();
        inspector.SetCoverage(nextHeight, null, false, true);
        Require(Read().AtPin.State == SignalState.Failed && !inspector.TryPinSelected(), "Failed coverage has no new reference");
        inspector.SetCoverage(nextHeight, replacementTerrain, true, false);
        Read();
        Require(!inspector.Complete(oldA, 99), "A retry rejects the old terrain even with the same applied settings");
        inspector.Complete(requests[a], double.NaN);
        Require(Read().AtPin.State == SignalState.NoEstimate && Read().ChangeDb == null && inspector.Pin == reference,
            "A missing path keeps the original pin and omits the difference");
        inspector.SetCoverage(nextHeight, null, false, false);
        inspector.Select(station.Lat, station.Lon);
        Require(Read().Selected.State == SignalState.OutsideRange && !inspector.TryPinSelected(), "Range is known while terrain loads");
    }

    private static TerrainGrid FlatTerrain()
    {
        var ground = new TerrainGrid(new Bounds(-.02, .02, .32, -.02), 0, 32);
        foreach (var tile in ground.Tiles())
        {
            var bytes = new byte[tile.PayloadLength];
            int mask = tile.Width * TerrainTile.Height * sizeof(float);
            Array.Fill(bytes, byte.MaxValue, mask, bytes.Length - mask);
            ground.Insert(tile, bytes);
        }
        return ground;
    }

    private static void Near(double? value, double expected, string message) =>
        Require(value.HasValue && Math.Abs(value.Value - expected) < 1e-8, message);

    private static void Require(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
