using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using SignalStrength;
using static WindowInput;

internal static class CoverageRecoveryChecks
{
    // Hold each load until the UI has exercised the desired ordering, including a late failure from a canceled load.
    private sealed record Load(double Lat, double Lon, CancellationToken Token)
    {
        internal TaskCompletionSource<TerrainGrid> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void ReturnEmptyGrid(int failedTiles)
        {
            var grid = new TerrainGrid(Geography.Region(Lat, Lon), Lon, 32) { FailedTileCount = failedTiles };
            Result.SetResult(grid);
        }
    }

    internal static async Task Run()
    {
        var loads = new List<Load>();
        var window = new MainWindow((lat, lon, token) =>
        {
            var load = new Load(lat, lon, token);
            loads.Add(load);
            return load.Result.Task;
        });
        try
        {
            ShowOffscreen(window);
            var map = window.Map;
            map.PickAt(new Point(map.ActualWidth / 2, map.ActualHeight / 2));
            Require(window.SelectedSignal.Text.Contains("Outside"), "Outside range must be available before terrain returns.");
            ClickMap(map, 40.10, -105.12);
            Require(window.SelectedSignal.Text == "Calculating…" && !map.HasRegionalOverlay, "Initial point must wait for coverage.");
            loads[0].ReturnEmptyGrid(failedTiles: 1);
            await WaitFor(() => window.SelectedSignal.Text == "No estimate", () => window.SelectedSignal.Text);
            Require(map.HasRegionalOverlay && window.RetryButton.IsVisible && window.Status.Text.Contains("terrain tiles failed"),
                "Partial terrain needs a retry alongside the available map.");
            Click(window.ApplyButton);
            Require(loads.Count == 2 && !map.HasRegionalOverlay && window.CurrentSignal.Text == "—",
                "Apply with no edits must retry partial terrain.");
            window.Lat.Text = "40.025";
            Click(window.ApplyButton);
            Require(loads.Count == 3 && loads[1].Token.IsCancellationRequested, "The new site must supersede the terrain retry.");
            loads[2].Result.SetException(new IOException("Fixture source offline"));
            await WaitFor(() => window.Status.Text.StartsWith("Coverage unavailable"), () => window.Status.Text);
            loads[1].Result.SetException(new IOException("Superseded fixture"));
            await Task.Yield();
            Require(window.SelectedSignal.Text == "Calculation failed" && !map.HasRegionalOverlay && window.RetryButton.IsVisible &&
                window.Status.ToolTip.ToString().Contains("Fixture source offline"), "A superseded failure changed the current result.");
            window.Watts.Text = "75";
            Click(window.RetryButton);
            Require(loads.Count == 4 && loads[3].Lat == 40.025 && window.AppliedSummary.Text.Contains("25 W") &&
                window.DraftStatus.Text == "Unapplied changes", "Retry must use the applied station and preserve the draft.");
            loads[3].ReturnEmptyGrid(failedTiles: 0);
            await WaitFor(() => window.SelectedSignal.Text == "No estimate", () => window.SelectedSignal.Text);
            Require(map.HasRegionalOverlay && !window.RetryButton.IsVisible, "Recovered terrain retained a stale retry or missing overlay.");
            Console.WriteLine("PASS partial terrain, no-edit Apply, canceled retry, whole-load failure, recovery and outside-range handling.");
        }
        finally { window.Close(); }
    }
}
