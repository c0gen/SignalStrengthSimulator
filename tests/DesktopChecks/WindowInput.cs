using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SignalStrength;

internal static class WindowInput
{
    internal static void ShowOffscreen(MainWindow window)
    {
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -20000;
        window.Show();
        window.UpdateLayout();
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static async Task WaitFor(Func<bool> condition, Func<string> diagnostic, int seconds = 15)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed.TotalSeconds > seconds) throw new TimeoutException(diagnostic());
            await Task.Delay(25);
        }
    }

    internal static void Click(Button button)
    {
        Require(button.IsEnabled && button.IsVisible, $"Button unavailable: {button.Name}");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    // Deliver input to this test window's HWND. The test runs offscreen and never moves the desktop pointer.
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    internal static void Press(FrameworkElement target, Key key)
    {
        var window = Window.GetWindow(target);
        var hwnd = new WindowInteropHelper(window).Handle;
        Require(target.Focus() && target.IsKeyboardFocusWithin, $"Keyboard focus unavailable: {target.Name}");
        var vk = (IntPtr)KeyInterop.VirtualKeyFromKey(key);
        SendMessage(hwnd, 0x0100, vk, (IntPtr)1);                         // WM_KEYDOWN
        SendMessage(hwnd, 0x0101, vk, (IntPtr)unchecked((int)0xC0000001)); // WM_KEYUP
    }

    internal static void ClickMap(CoverageMap map, double lat, double lon)
    {
        var world = 256.0 * (1 << map.Zoom);
        var point = new Point(map.ActualWidth / 2 + (MapProjection.X(lon) - MapProjection.X(map.CenterLongitude)) * world,
                              map.ActualHeight / 2 + (MapProjection.Y(lat) - MapProjection.Y(map.CenterLatitude)) * world);
        var window = Window.GetWindow(map);
        Require(ReferenceEquals(window.InputHitTest(map.TranslatePoint(point, window)), map), $"Map point is obstructed: {point}");
        PointerGesture(map, point, point);
    }

    internal static void Tap(FrameworkElement element)
    {
        var center = new Point(element.ActualWidth / 2, element.ActualHeight / 2);
        PointerGesture(element, center, center);
    }

    internal static void PointerGesture(FrameworkElement element, Point down, Point up)
    {
        var window = Window.GetWindow(element);
        var hwnd = new WindowInteropHelper(window).Handle;
        var transform = PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice;
        IntPtr ClientPixels(Point p)
        {
            var device = transform.Transform(element.TranslatePoint(p, window));
            return PackPoint(device);
        }
        // WPF accepts offscreen pointer input when the test HWND owns capture; subtree capture preserves normal hit testing.
        Require(Mouse.Capture(window, CaptureMode.SubTree), "The offscreen test window could not capture pointer input.");
        try
        {
            var start = ClientPixels(down);
            var end = ClientPixels(up);
            SendMessage(hwnd, 0x0200, IntPtr.Zero, start);              // WM_MOUSEMOVE
            SendMessage(hwnd, 0x0201, (IntPtr)1, start);                // WM_LBUTTONDOWN
            if (down != up) SendMessage(hwnd, 0x0200, (IntPtr)1, end);  // WM_MOUSEMOVE with MK_LBUTTON
            SendMessage(hwnd, 0x0202, IntPtr.Zero, end);                // WM_LBUTTONUP
        }
        finally
        {
            if (Mouse.Captured is DependencyObject owner && Window.GetWindow(owner) == window) Mouse.Capture(null);
        }
    }

    private static IntPtr PackPoint(Point p) => (IntPtr)(((int)Math.Round(p.Y) << 16) | ((int)Math.Round(p.X) & 0xffff));

    internal static void CheckWheelMessages(CoverageMap map)
    {
        var window = Window.GetWindow(map);
        var hwnd = new WindowInteropHelper(window).Handle;
        var screen = map.PointToScreen(new Point(map.ActualWidth * .63, map.ActualHeight * .4));
        screen = new Point(Math.Round(screen.X), Math.Round(screen.Y));
        var anchor = map.PointFromScreen(screen);
        var client = map.TranslatePoint(anchor, window);
        var pixels = PresentationSource.FromVisual(window).CompositionTarget.TransformToDevice.Transform(client);
        int initialZoom = map.Zoom;
        map.TryGetLocation(anchor, out double lat, out double lon);
        Require(Mouse.Capture(window, CaptureMode.SubTree), "The test window could not capture wheel input.");
        try
        {
            SendMessage(hwnd, 0x0200, IntPtr.Zero, PackPoint(pixels));
            for (int i = 0; i < 11; i++) SendMessage(hwnd, 0x020A, (IntPtr)(10 << 16), PackPoint(screen));
            Require(map.Zoom == initialZoom, "Eleven small touchpad deltas changed the map level.");
            SendMessage(hwnd, 0x020A, (IntPtr)(10 << 16), PackPoint(screen));
            Require(map.Zoom == initialZoom + 1, "A complete touchpad detent should zoom exactly once.");
            map.TryGetLocation(anchor, out double afterLat, out double afterLon);
            Require(Math.Abs(afterLat - lat) < 1e-6 && Math.Abs(afterLon - lon) < 1e-6, "Wheel zoom lost its pointer anchor.");
        }
        finally { Mouse.Capture(null); }
    }

    internal static bool InsideWindow(FrameworkElement element)
    {
        if (!element.IsVisible || element.ActualWidth < 1 || element.ActualHeight < 1) return false;
        var root = (FrameworkElement)Window.GetWindow(element).Content;
        var bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        return new Rect(root.RenderSize).Contains(bounds);
    }

    internal static void Capture(MainWindow window, string file)
    {
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory("artifacts/verification");
        using var stream = File.Create(Path.Combine("artifacts/verification", file));
        png.Save(stream);
    }
}
