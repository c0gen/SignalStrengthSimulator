using System;
using System.Linq;
using System.Threading;
using System.Windows;
using SignalStrength;

internal static class Program
{
    static void Require(bool ok,string message) { if(!ok) throw new Exception(message); }
    [STAThread] static int Main(string[] args)
    {
        try {
            var s=new Station(0,179.9,10,30,2,1,5,0,0);
            foreach(double miles in new[]{.999,1.0,1.001,49.999,50.0,50.001}) {
                double lon=Geography.Wrap(s.Lon+miles*Geography.Mile/Geography.Earth/Geography.Rad);
                double loss=Coverage.Path(s,0,lon,(_,_)=>0);
                Require(double.IsFinite(loss)==(miles>=1&&miles<=50),"Range or date line error at "+miles);
            }
            Require(double.IsNaN(Coverage.Path(s,0,-179.95,(_,_)=>double.NaN)),"Void handling");
            var region=Geography.Region(s.Lat,s.Lon);
            Require(!region.Intersect(new[]{-180.2,0.3,-179.7,-0.3}).Empty,"Date line intersection");
            var g=Coverage.Compute(s,region,32,32,(_,_)=>-5,CancellationToken.None);
            Require(g.ValidCells>700 && g.MissingCells==0,"Sea-level region");
            double rowLat=Geography.Latitude(Geography.Mercator(region.North)+
                (Geography.Mercator(region.South)-Geography.Mercator(region.North))*16.5/32);
            double colLon=region.West+(region.East-region.West)*24.5/32;
            Require(g.TryGetCellLoss(rowLat,colLon,out double pixelLoss) &&
                Math.Abs(pixelLoss-Coverage.Path(s,rowLat,colLon,(_,_)=>-5))<1e-9,"Regional vs single path");
            var gap=Coverage.Compute(s,region,32,32,(_,lon)=>Geography.Wrap(lon-s.Lon)>0.25?double.NaN:-5,
                CancellationToken.None);
            Require(gap.MissingCells>0 && gap.ValidCells>0 && gap.ValidCells+gap.MissingCells==g.ValidCells,
                "A terrain gap should affect only paths crossing it");
            Require(s.SamePaths(s with { Watts=20, TxGain=1, RxGain=3, RxLoss=1 }) &&
                !s.SamePaths(s with { TxFt=45 }) && !s.SamePaths(s with { FrequencyMHz=144 }),
                "Path reuse must follow station configuration");
            var bmp=g.Paint(s);var px=new byte[32*32*4];bmp.CopyPixels(px,32*4,0);
            Require(px[3]==0 && px[(16*32+24)*4+3]>0,"Coverage raster mask");
            Console.WriteLine("PASS range inclusivity, antimeridian, missing/negative elevations and regional mask.");
            InspectionChecks.Run();
            MapChecks.Run();
            AddressChecks.CheckResponse();
            if(args.Contains("--sites")) RegionalSites.Run().GetAwaiter().GetResult();
            if(args.Contains("--benchmark")) RegionalSites.Benchmark().GetAwaiter().GetResult();
            return args.Contains("--live")?Live(args.Contains("--addresses")):0;
        } catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
    }

    static int Live(bool liveAddresses)
    {
        var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        app.Resources=new ResourceDictionary { Source=new Uri("/FieldAtlas;component/Theme.xaml",UriKind.Relative) };
        int code=0;
        app.Startup+=async (_,_)=>{
            try {
                await WindowWorkflowChecks.Run(compact: false);
                await WindowWorkflowChecks.Run(compact: true);
                await CoverageRecoveryChecks.Run();
                await AddressChecks.CheckWindow();
                if (liveAddresses) await AddressChecks.CheckLiveAddresses();
            } catch(Exception ex) { Console.Error.WriteLine(ex); code=1; }
            finally { app.Shutdown(); }
        };
        app.Run();return code;
    }
}
