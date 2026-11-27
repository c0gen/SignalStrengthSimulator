using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace SignalStrength;

public partial class MainWindow
{
    private readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private TerrainGrid terrain;
    private Coverage regional, detail;
    private CancellationTokenSource run, refinement;
    private string regionalStatus;
    private bool coverageFailed, detailFailed;

    private void UpdateCoverage(Station previous)
    {
        bool samePaths = station.SamePaths(previous);
        if (samePaths && run != null)
        {
            // The worker computes path loss. Its result will use the latest applied link budget.
            RefreshInspection();
            return;
        }

        bool retryTerrain = station == previous && terrain?.FailedTileCount > 0;
        if (samePaths && regional != null && !retryTerrain)
        {
            if (station != previous) PaintCoverage();
            if (detailFailed && station == previous) ViewChanged();
            RefreshInspection();
            return;
        }

        bool newSite = !station.SameSite(previous);
        StartRegion(reloadTerrain: newSite || retryTerrain, centerSite: newSite);
    }

    private void RetryClick(object sender, RoutedEventArgs e)
    {
        if (station == null || run != null) return;
        if (coverageFailed || terrain?.FailedTileCount > 0)
            StartRegion(reloadTerrain: terrain == null || terrain.FailedTileCount > 0, centerSite: false);
        else if (detailFailed) ViewChanged();
    }

    private async void StartRegion(bool reloadTerrain, bool centerSite)
    {
        run?.Cancel();
        refinement?.Cancel();
        settle.Stop();
        var job = new CancellationTokenSource();
        run = job;
        var site = station;
        regional = detail = null;
        regionalStatus = null;
        coverageFailed = detailFailed = false;
        if (reloadTerrain) terrain = null;
        Map.ClearOverlay();
        Map.SetTransmitter(site.Lat, site.Lon);
        if (centerSite) FitRegion(site);
        RefreshInspection();

        var timer = Stopwatch.StartNew();
        try
        {
            if (terrain == null)
            {
                ShowStatus("Loading USGS ground elevations…");
                var loaded = await loadTerrain(site.Lat, site.Lon, job.Token);
                job.Token.ThrowIfCancellationRequested();
                terrain = loaded;
            }
            var ground = terrain;
            ShowStatus("Calculating regional coverage…");
            var result = await Task.Run(() => Coverage.Compute(site, Geography.Region(site.Lat, site.Lon),
                Coverage.RegionalSize, Coverage.RegionalSize, ground.Sample, job.Token), job.Token);
            job.Token.ThrowIfCancellationRequested();
            regional = result;
            PaintCoverage();
            regionalStatus = $"{result.ValidCells:N0} regional estimates  ·  {timer.Elapsed.TotalSeconds:N1} s";
            if (result.MissingCells > 0) regionalStatus += $"  ·  {result.MissingCells:N0} unavailable";
            if (ground.FailedTileCount > 0) regionalStatus += $"  ·  {ground.FailedTileCount} terrain tiles failed";
            RefreshInspection();
            ViewChanged();
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (job.IsCancellationRequested) return;
            regional = detail = null;
            Map.ClearOverlay();
            coverageFailed = true;
            string reason = terrain == null ? "USGS elevations could not be loaded." : "Path calculation failed.";
            ShowStatus("Coverage unavailable. " + reason, retry: true, info: error.GetBaseException().Message);
            RefreshInspection();
        }
        finally
        {
            if (run == job) run = null;
            job.Dispose();
        }
    }

    private void FitRegion(Station site)
    {
        var extent = Geography.Region(site.Lat, site.Lon);
        double xScale = Map.ActualWidth * 360 / (256 * (extent.East - extent.West));
        double yScale = Map.ActualHeight * 360 /
            (256 * (Geography.Mercator(extent.North) - Geography.Mercator(extent.South)));
        int zoom = (int)Math.Floor(Math.Log2(Math.Max(4, 1.03 * Math.Min(xScale, yScale))));
        Map.SetView(site.Lat, site.Lon, zoom);
    }

    private void PaintCoverage()
    {
        var area = regional.Area;
        Map.SetOverlay(regional.Paint(station), area.West, area.North, area.East, area.South);
        if (detail != null) PaintDetail();
    }

    private void PaintDetail()
    {
        var area = detail.Area;
        Map.SetDetailOverlay(detail.Paint(station), area.West, area.North, area.East, area.South);
    }

    private void ShowStatus(string text, bool retry = false, string info = null)
    {
        Status.Text = text;
        Status.ToolTip = info ?? text;
        RetryButton.Visibility = retry ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowRegionalStatus(string text)
    {
        bool partial = terrain.FailedTileCount > 0;
        ShowStatus(text, retry: partial, info: partial ? text + "\n" + terrain.FirstFailedArea : null);
    }

    private void ViewChanged()
    {
        settle.Stop();
        refinement?.Cancel();
        detail = null;
        detailFailed = false;
        Map.ClearDetailOverlay();
        if (closing || regional == null) return;
        ShowRegionalStatus(regionalStatus);
        settle.Start();
    }

    private async void Refine()
    {
        if (closing || regional == null) return;
        var region = regional.Area;
        var area = region.Intersect(Map.VisibleBounds());
        if (area.Empty) return;
        double widthFraction = (area.East - area.West) / (region.East - region.West);
        double heightFraction = (Geography.Mercator(area.North) - Geography.Mercator(area.South)) /
            (Geography.Mercator(region.North) - Geography.Mercator(region.South));
        double fraction = Math.Max(widthFraction, heightFraction);
        if (fraction >= Coverage.DetailSize / (double)Coverage.RegionalSize) return;

        int width = Math.Max(1, (int)Math.Ceiling(Coverage.DetailSize * widthFraction / fraction));
        int height = Math.Max(1, (int)Math.Ceiling(Coverage.DetailSize * heightFraction / fraction));
        var job = new CancellationTokenSource();
        refinement = job;
        var ground = terrain;
        var site = station;
        try
        {
            ShowRegionalStatus("Refining visible coverage…");
            var result = await Task.Run(() => Coverage.Compute(site, area, width, height, ground.Sample, job.Token), job.Token);
            job.Token.ThrowIfCancellationRequested();
            detail = result;
            PaintDetail();
            ShowRegionalStatus($"{regionalStatus}  ·  {result.ValidCells:N0} detailed estimates");
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (job.IsCancellationRequested) return;
            detailFailed = true;
            ShowStatus("Detail unavailable. Regional coverage is visible.", retry: true, info: error.GetBaseException().Message);
        }
        finally
        {
            if (refinement == job) refinement = null;
            job.Dispose();
        }
    }
}
