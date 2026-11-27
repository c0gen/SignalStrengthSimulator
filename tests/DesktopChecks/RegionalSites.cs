using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SignalStrength;

internal static class RegionalSites
{
    internal static async Task Benchmark()
    {
        var dir=Directory.CreateTempSubdirectory("FieldAtlas-Benchmark-");
        try {
            var store=new TerrainStore(dir.FullName,UsgsElevation.DownloadAsync);
            var s=new Station(40.015,-105.2705,25,30,2,1,5,0,0);
            var region=Geography.Region(s.Lat,s.Lon);
            // The default window has a 944 x 686 DIP map. At zoom 12 the
            // visible area fits inside the regional grid and is sampled 160 cells wide.
            const double degreesPerPixel=360.0/(256*4096);
            double x=944*degreesPerPixel/2,y=686*degreesPerPixel/2,cy=Geography.Mercator(s.Lat);
            var view=new Bounds(s.Lon-x,Geography.Latitude(cy+y),s.Lon+x,Geography.Latitude(cy-y));
            foreach(string state in new[] {"empty","populated"}) {
                var clock=Stopwatch.StartNew();
                var terrain=await store.LoadAsync(s.Lat,s.Lon,CancellationToken.None);
                if(terrain.FailedTileCount!=0)throw new Exception(terrain.FirstFailedArea);
                var ready=clock.Elapsed;
                var grid=Coverage.Compute(s,region,192,192,terrain.Sample,CancellationToken.None);
                var first=clock.Elapsed;
                var detail=Coverage.Compute(s,view,160,117,terrain.Sample,CancellationToken.None);
                Console.WriteLine($"{state} cache: terrain {ready.TotalSeconds:F3}s; regional map "+
                    $"{first.TotalSeconds:F3}s ({grid.ValidCells} cells); refine "+
                    $"{(clock.Elapsed-first).TotalSeconds:F3}s ({detail.ValidCells} cells).");
            }
        } finally {
            foreach(var file in dir.EnumerateFiles())file.Delete();
            dir.Delete();
        }
    }

    internal static async Task Run()
    {
        var store=new TerrainStore();
        foreach(var (name,lat,lon) in new[] {
            ("Anchorage",61.2181,-149.9003), ("Honolulu",21.3069,-157.8583), ("San Juan",18.4655,-66.1057)
        }) {
            var clock=Stopwatch.StartNew();
            var s=new Station(lat,lon,25,30,2,1,5,0,0);
            var ground=await store.LoadAsync(lat,lon,CancellationToken.None);
            var loadTime=clock.Elapsed;
            var grid=Coverage.Compute(s,Geography.Region(lat,lon),Coverage.RegionalSize,Coverage.RegionalSize,
                ground.Sample,CancellationToken.None);
            if(ground.FailedTileCount!=0 || grid.ValidCells==0)
                throw new Exception($"{name} incomplete, {ground.FailedTileCount} failed tiles, {grid.ValidCells} estimates");
            Console.WriteLine($"{name}: terrain {loadTime.TotalSeconds:F2}s, total {clock.Elapsed.TotalSeconds:F2}s, " +
                $"{grid.ValidCells} estimates, {grid.MissingCells} unavailable");
        }
    }
}
