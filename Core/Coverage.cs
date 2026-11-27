using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SignalStrength;

internal sealed record Station(double Lat, double Lon, double Watts, double TxFt, double TxGain,
    double TxLoss, double RxFt, double RxGain, double RxLoss, double FrequencyMHz = 146.52)
{
    internal bool SameSite(Station other) => other != null && Lat == other.Lat && Lon == other.Lon;
    internal bool SamePaths(Station other) => SameSite(other) && TxFt == other.TxFt && RxFt == other.RxFt
        && FrequencyMHz == other.FrequencyMHz;
}

internal sealed partial class Coverage
{
    internal const int RegionalSize = 192;
    internal const int DetailSize = 160;
    private readonly double[] loss;
    private readonly int width, height;
    internal Bounds Area { get; }
    internal int ValidCells { get; private set; }
    internal int MissingCells { get; private set; }
    private Coverage(Bounds area, int w, int h)
    {
        Area = area; width = w; height = h; loss = new double[w*h];
    }

    internal static Coverage Compute(Station site, Bounds area, int w, int h,
        Func<double,double,double> sample, CancellationToken token)
    {
        var grid = new Coverage(area,w,h);
        double top = Geography.Mercator(area.North), bottom = Geography.Mercator(area.South);
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount-1,1,8) };
        int valid = 0, missing = 0;
        Parallel.For(0,h,options,y => {
            double lat = Geography.Latitude(top+(bottom-top)*(y+.5)/h);
            int rowValid=0, rowMissing=0;
            for(int x=0;x<w;x++) {
                token.ThrowIfCancellationRequested();
                double lon = area.West+(area.East-area.West)*(x+.5)/w;
                double value = Path(site,lat,lon,sample);
                grid.loss[y*w+x]=value;
                if(double.IsFinite(value)) rowValid++;
                else if(double.IsNaN(value)) rowMissing++;
            }
            Interlocked.Add(ref valid,rowValid);
            Interlocked.Add(ref missing,rowMissing);
        });
        grid.ValidCells=valid; grid.MissingCells=missing;
        return grid;
    }

    // Evenly spaced samples along the great-circle arc in an earth-centered basis.
    internal static double Path(Station site,double lat,double lon,Func<double,double,double> sample)
    {
        const double rad=Geography.Rad;
        double a=site.Lat*rad, b=lat*rad, dl=Geography.Wrap(lon-site.Lon)*rad;
        double east=Math.Cos(b)*Math.Sin(dl);
        double north=Math.Cos(a)*Math.Sin(b)-Math.Sin(a)*Math.Cos(b)*Math.Cos(dl);
        double norm=Math.Sqrt(east*east+north*north);
        double angle=Math.Atan2(norm,Math.Sin(a)*Math.Sin(b)+Math.Cos(a)*Math.Cos(b)*Math.Cos(dl));
        double distance=angle*Geography.Earth;
        if(distance < Geography.Mile-1e-5 || distance > 50*Geography.Mile+1e-5) return double.PositiveInfinity;
        int steps=(int)Math.Ceiling(distance/90);
        double[] profile=new double[steps+3];
        profile[0]=steps; profile[1]=distance/steps;
        double sinA=Math.Sin(a), cosA=Math.Cos(a);
        double e=east/norm, n=north/norm;
        for(int i=0;i<=steps;i++) {
            (double sin,double cos)=Math.SinCos(angle*i/steps);
            double z=sinA*cos+cosA*n*sin, x=cosA*cos-sinA*n*sin, y=e*sin;
            double elevation=sample(Math.Atan2(z,Math.Sqrt(x*x+y*y))/rad,Geography.Wrap(site.Lon+Math.Atan2(y,x)/rad));
            if(!double.IsFinite(elevation)) return double.NaN;
            profile[i+2]=elevation;
        }
        return Radio.PathLoss(profile,site.FrequencyMHz,site.TxFt*.3048,site.RxFt*.3048);
    }

    internal BitmapSource Paint(Station s)
    {
        byte[] pixels=new byte[width*height*4];
        double offset=Radio.ReceivedPower(s.Watts,s.TxGain,s.TxLoss,s.RxGain,s.RxLoss,0);
        for(int i=0;i<loss.Length;i++) {
            if(double.IsPositiveInfinity(loss[i])) continue;
            int p=i*4;
            if(double.IsFinite(loss[i]))
                CoveragePalette.WriteSignal(pixels,p,offset-loss[i]);
            else
                CoveragePalette.WriteHatch(pixels,p,i%width,i/width);
        }
        var bmp=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
        bmp.Freeze(); return bmp;
    }
}
