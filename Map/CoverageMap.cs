using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SignalStrength
{
    public sealed partial class CoverageMap : FrameworkElement
    {
        public event Action<double, double> PointPicked;
        public event Action ViewChanged;
        private static readonly DependencyPropertyKey BasemapStatusPropertyKey = DependencyProperty.RegisterReadOnly(
            nameof(BasemapStatus), typeof(string), typeof(CoverageMap), new PropertyMetadata(""));
        public static readonly DependencyProperty BasemapStatusProperty = BasemapStatusPropertyKey.DependencyProperty;
        public string BasemapStatus => (string)GetValue(BasemapStatusProperty);
        public double CenterLatitude { get { return MapProjection.Latitude(centerY); } }
        public double CenterLongitude { get { return MapProjection.Longitude(centerX); } }
        public int Zoom { get; private set; }
        double World { get { return 256.0 * (1 << Zoom); } }
        double centerX = MapProjection.X(-105.27), centerY = MapProjection.Y(40.01);
        double txLat, txLon;
        bool hasTx;
        Overlay regional, detail;
        internal bool HasRegionalOverlay => regional != null;

        sealed class Overlay
        {
            internal BitmapSource Image;
            internal double Left, Top, Right, Bottom;
            internal static Overlay Make(BitmapSource bitmap, double west, double north, double east, double south)
            {
                if (bitmap == null || !Finite(west) || !Finite(east) || !Finite(north) || !Finite(south) || north <= south) return null;
                if (east < west) east += 360;
                if (east <= west || east - west > 360.01) return null;
                return new Overlay { Image = bitmap, Left = MapProjection.X(west), Right = MapProjection.X(east),
                    Top = MapProjection.Y(north), Bottom = MapProjection.Y(south) };
            }
        }
        static bool Finite(double d) { return !double.IsNaN(d) && !double.IsInfinity(d); }
        readonly TopoTiles tiles = new TopoTiles();
        readonly HashSet<TileKey> loading = new HashSet<TileKey>();
        readonly DispatcherTimer retryTimer;
        List<TileKey> visible = new List<TileKey>();
        CancellationTokenSource lifetime;
        bool pumpQueued;

        public CoverageMap()
        {
            Zoom = 9;
            ClipToBounds = true;
            Focusable = true;
            Cursor = Cursors.Cross;
            SnapsToDevicePixels = true;
            retryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(31) };
            retryTimer.Tick += delegate { retryTimer.Stop(); InvalidateVisual(); };
            Loaded += delegate { lifetime = new CancellationTokenSource(); InvalidateVisual(); };
            Unloaded += delegate
            {
                retryTimer.Stop();
                if (lifetime != null) { lifetime.Cancel(); lifetime = null; }
            };
        }
        public void SetView(double lat, double lon, int zoom)
        {
            if (!Finite(lat) || !Finite(lon)) return;
            wheel.Reset();
            Zoom = Math.Max(2, Math.Min(16, zoom));
            MoveTo(MapProjection.X(lon), MapProjection.Y(lat));
        }
        void MoveTo(double x, double y)
        {
            centerX = MapProjection.Wrap(x);
            centerY = Math.Max(0, Math.Min(1, y));
            ChangedView();
        }
        void ChangedView()
        {
            InvalidateVisual();
            var handler = ViewChanged;
            if (handler != null) handler();
        }
        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            ChangedView();
        }
        public void SetTransmitter(double lat, double lon)
        {
            hasTx = Finite(lat) && Finite(lon) && Math.Abs(lat) <= 90;
            txLat = lat; txLon = lon;
            InvalidateVisual();
        }
        public double[] VisibleBounds()
        {
            double halfW = ActualWidth / (2 * World), halfH = ActualHeight / (2 * World);
            return new[] { MapProjection.Longitude(centerX - halfW), MapProjection.Latitude(Math.Max(0, centerY - halfH)),
                MapProjection.Longitude(centerX + halfW), MapProjection.Latitude(Math.Min(1, centerY + halfH)) };
        }
        internal bool TryGetLocation(Point pixel, out double latitude, out double longitude)
        {
            double x = centerX + (pixel.X - ActualWidth / 2) / World;
            double y = centerY + (pixel.Y - ActualHeight / 2) / World;
            latitude = MapProjection.Latitude(y);
            longitude = MapProjection.Longitude(MapProjection.Wrap(x));
            return pixel.X >= 0 && pixel.X < ActualWidth && pixel.Y >= 0 && pixel.Y < ActualHeight
                && y >= 0 && y <= 1;
        }
        public void SetOverlay(BitmapSource bitmap, double west, double north, double east, double south)
        {
            regional = Overlay.Make(bitmap, west, north, east, south);
            detail = null;
            InvalidateVisual();
        }
        public void SetDetailOverlay(BitmapSource bitmap, double west, double north, double east, double south)
        {
            detail = Overlay.Make(bitmap, west, north, east, south); InvalidateVisual();
        }
        public void ClearDetailOverlay() { detail = null; InvalidateVisual(); }
        public void ClearOverlay() { regional = null; detail = null; InvalidateVisual(); }
        public void ZoomBy(int delta)
        {
            wheel.Reset();
            ZoomAt(delta, new Point(ActualWidth / 2, ActualHeight / 2));
        }

        internal void RevealLocation(double lat, double lon)
        {
            Point point = ToScreen(NearestX(lon), MapProjection.Y(lat));
            if (!new Rect(RenderSize).Contains(point)) SetView(lat, lon, Zoom);
        }
        void ZoomAt(int delta, Point anchor)
        {
            int next = Math.Max(2, Math.Min(16, Zoom + delta));
            if (next == Zoom) return;
            double xOffset = anchor.X - ActualWidth / 2, yOffset = anchor.Y - ActualHeight / 2;
            double anchorX = centerX + xOffset / World, anchorY = centerY + yOffset / World;
            Zoom = next;
            MoveTo(anchorX - xOffset / World, anchorY - yOffset / World);
        }
        void QueueTiles(List<TileKey> keys)
        {
            visible = keys;
            if (pumpQueued || lifetime == null) return;
            pumpQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                pumpQueued = false;
                if (lifetime == null) return;
                foreach (var key in visible)
                {
                    if (loading.Count >= 6) break;
                    if (tiles.Get(key) == null && !tiles.CoolingDown(key) && loading.Add(key))
                        LoadTile(key, lifetime.Token);
                }
            }));
        }
        async void LoadTile(TileKey key, CancellationToken token)
        {
            try
            {
                var img = await Task.Run(() => tiles.LoadAsync(key, token), token);
                if (!token.IsCancellationRequested) tiles.Store(key, img);
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested) tiles.Failed(key);
            }
            finally { loading.Remove(key); if (lifetime != null) InvalidateVisual(); }
        }
    }
}
