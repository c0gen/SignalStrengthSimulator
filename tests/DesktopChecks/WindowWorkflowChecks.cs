using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SignalStrength;
using static WindowInput;

internal static class WindowWorkflowChecks
{
    internal static async Task Run(bool compact)
    {
        var store = new TerrainStore();
        TerrainGrid ground = null;
        var window = new MainWindow(async (lat, lon, token) => ground = await store.LoadAsync(lat, lon, token));
        if (compact) { window.Width = 800; window.Height = 575; }
        try
        {
            ShowOffscreen(window);
            await RegionReady(window);
            var map = window.Map;
            var details = (Expander)window.FindName("ComparisonDetails");
            if (compact) Require(details.IsVisible && !details.IsExpanded, "Minimum window must start with Details collapsed.");

            (double Lat, double Lon) point = default;
            int picks = 0;
            map.PointPicked += (lat, lon) => { point = (lat, lon); picks++; };
            ClickMap(map, 40.095, -105.10);
            await WaitFor(() => window.PinReadingButton.IsEnabled, () => "Click did not select A. " + window.SelectedSignal.Text);
            var pin = point;
            Require(Math.Abs(pin.Lat - 40.095) < 0.01 && Math.Abs(pin.Lon + 105.10) < 0.01, "Pointer picked the wrong position.");
            Press(window.PinReadingButton, Key.Space);
            Require(window.PinnedDelta.Text == "0.0 dB", $"Saving pin A failed: {window.PinnedDelta.Text}.");
            string original = window.SavedSignal.Text;
            string pinnedAt = window.PinnedLocation.Text;
            string selectedAt = window.SelectedLocation.Text;
            ClickMap(map, 39.93, -105.33);
            await WaitFor(() => window.PinReadingButton.IsEnabled, () => window.SelectedSignal.Text);
            Require(window.SelectedLocation.Text != selectedAt && window.PinnedLocation.Text == pinnedAt, "Selecting B moved pin A.");
            Require(window.Lat.Text == "40.0150" && window.Lon.Text == "-105.2705", "Inspection modified station coordinates.");
            double previousCenter = map.CenterLongitude;
            var center = new Point(map.ActualWidth / 2, map.ActualHeight / 2);
            PointerGesture(map, center, center + new Vector(24, 12));
            Tap(window.SelectedSignal);
            Tap(window.SignalLegend);
            Require(picks == 2 && Math.Abs(map.CenterLongitude - previousCenter) > 0.001, "Dragging or pressing the controls picked a location.");

            window.Watts.Text = "50";
            Press(window.Watts, Key.Tab);
            Require(!window.Watts.IsKeyboardFocused && window.AppliedSummary.Text.Contains("25 W") &&
                window.DraftStatus.Text == "Unapplied changes" && window.PinnedDelta.Text == "0.0 dB",
                $"After Tab: {window.AppliedSummary.Text}, {window.DraftStatus.Text}, {window.PinnedDelta.Text}, focus {Keyboard.FocusedElement}.");
            Press(window.ApplyButton, Key.Space);
            Require(window.PinnedDelta.Text == "+3.0 dB" && window.SavedSignal.Text == original && map.HasRegionalOverlay,
                "50 W must show +3.0 dB against pin A.");
            Console.WriteLine($"{window.Width} × {window.Height}: pin {pinnedAt}, saved {original}, 50 W {window.CurrentSignal.Text} ({window.PinnedDelta.Text}).");
            await Task.Delay(450); // Allow cached topography to finish painting before taking the comparison image.
            window.UpdateLayout();
            Require(InsideWindow(window.SelectedSignal) && InsideWindow(window.PinnedDelta) &&
                InsideWindow(window.SignalLegend) && InsideWindow(window.ApplyButton), "Comparison, scale or Apply is outside the client area.");
            Capture(window, compact ? "compact.png" : "desktop.png");
            if (compact) CheckDisclosure(window, details);

            window.Watts.Text = "100";
            Press(window.Watts, Key.Enter);
            Require(window.PinnedDelta.Text == "+6.0 dB" && window.SavedSignal.Text == original, "Enter must apply 100 W against pin A.");
            map.ZoomBy(3);
            await WaitFor(() => window.Status.Text.Contains("detailed estimates"), () => window.Status.Text, 120);
            Require(window.PinnedDelta.Text == "+6.0 dB" && window.PinnedLocation.Text == pinnedAt, "Refinement changed the pin.");
            CheckForm(window);
            if (!compact) await CheckPathChanges(window, ground, pin, original);
            CheckWheelMessages(map);
            Console.WriteLine($"PASS native {window.Width} × {window.Height} comparison, field commit, validation, focus and refinement.");
        }
        finally { window.Close(); }
    }

    private static void CheckDisclosure(MainWindow window, Expander details)
    {
        double closedHeight = window.Map.ActualHeight;
        var toggle = (ToggleButton)details.Template.FindName("HeaderSite", details);
        Require(toggle != null, "Details needs a keyboard-accessible disclosure.");
        Press(toggle, Key.Space);
        window.UpdateLayout();
        Require(details.IsExpanded && window.Map.ActualHeight < closedHeight, "Space must expand Details.");
        Require(InsideWindow(window.SavedSignal) && InsideWindow(window.CurrentSignal), "Compact readings are clipped.");
        Capture(window, "compact-details.png");
        Press(toggle, Key.Space);
        window.UpdateLayout();
        Require(!details.IsExpanded && window.Map.ActualHeight == closedHeight, "Closing Details must restore the map area.");
    }

    private static void CheckForm(MainWindow window)
    {
        var names = new[] { window.TxAddressEntry.Input, window.Lat, window.Lon, window.Watts, window.TxFt, window.TxGain,
            window.TxLoss, window.RxAddressEntry.Input, window.RxLat, window.RxLon, window.RxFt, window.RxGain, window.RxLoss }
            .Select(AutomationProperties.GetName).ToArray();
        Require(names.All(n => !string.IsNullOrEmpty(n)) && names.Distinct().Count() == names.Length, "Station fields need distinct accessible names.");
        window.RxLoss.Focus();
        window.RxLoss.BringIntoView();
        window.UpdateLayout();
        Require(InsideWindow(window.RxLoss) && InsideWindow(window.ApplyButton), "Receiver fields and fixed Apply must be reachable.");
        window.Watts.Text = "0";
        window.TxGain.Text = "bad";
        Click(window.ApplyButton);
        Require(window.Watts.IsKeyboardFocused && window.WattsError.IsVisible && window.TxGainError.IsVisible, "Inline field validation missing.");
        Require(AutomationProperties.GetHelpText(window.Watts) == window.WattsError.Text, "Accessible validation differs from visible feedback.");
        window.Map.ZoomBy(-1);
        Require(window.WattsError.IsVisible && window.PinnedDelta.Text == "+6.0 dB" && window.AppliedSummary.Text.Contains("100 W"),
            "Map navigation dismissed an error or applied an invalid draft.");
        window.Watts.Text = "100";
        window.TxGain.Text = "2";
        Require(!window.WattsError.IsVisible && window.DraftStatus.Text == "All changes applied", "Correcting the draft must clear validation.");
    }

    private static async Task CheckPathChanges(MainWindow window, TerrainGrid ground, (double Lat, double Lon) pin, string original)
    {
        window.TxFt.Text = "45";
        Click(window.ApplyButton);
        Require(!window.Map.HasRegionalOverlay && window.CurrentSignal.Text == "Calculating…" && window.PinnedDelta.Text == "Calculating…" &&
            window.SavedSignal.Text == original, "Old colors or current reading survived a height change.");
        window.TxFt.Text = "60";
        Click(window.ApplyButton);
        window.Watts.Text = "50";
        Click(window.ApplyButton);
        await RegionReady(window);
        await WaitFor(() => window.CurrentSignal.Text.EndsWith("dBm"), () => window.CurrentSignal.Text);
        var site = new Station(40.015, -105.2705, 50, 60, 2, 1, 5, 0, 0);
        double loss = Coverage.Path(site, pin.Lat, pin.Lon, ground.Sample);
        double expected = Radio.ReceivedPower(50, 2, 1, 0, 0, loss);
        double shown = double.Parse(window.CurrentSignal.Text.Replace(" dBm", "").Replace('−', '-'), CultureInfo.CurrentCulture);
        Require(Math.Abs(shown - expected) <= 0.051 && window.SavedSignal.Text == original, "Stale height, watts, or reference after overlapping work.");

        string beforeMove = window.SelectedLocation.Text;
        Click(window.MoveButton);
        Press(window.Map, Key.Escape);
        Require((string)window.MoveButton.Content == "Move transmitter", "Escape must cancel site placement.");
        Click(window.MoveButton);
        window.Map.SetView(40.05, -105.26, window.Map.Zoom);
        Press(window.Map, Key.Enter);
        Require(window.Lat.Text == "40.05000" && window.Lon.Text == "-105.26000" && window.SelectedLocation.Text == beforeMove &&
            window.Map.HasRegionalOverlay && window.DraftStatus.Text == "Unapplied changes", "Map placement must only stage site coordinates.");
        Click(window.ApplyButton);
        Require(!window.Map.HasRegionalOverlay, "Site commit must clear old colors.");
        window.Lat.Text = "40.0150";
        window.Lon.Text = "-105.2705";
        Click(window.ApplyButton);
        await RegionReady(window);
        Require(Math.Abs(window.Map.CenterLatitude - 40.015) < 1e-6 && window.SavedSignal.Text == original, "Superseded site reached the map.");
        Press(window.Map, Key.Enter);
        Require(window.SelectedSignal.Text.Contains("Outside") && window.SavedSignal.Text == original, "Center inspection must report model range.");
    }

    private static Task RegionReady(MainWindow w) => WaitFor(() =>
    {
        if (w.Status.Text.StartsWith("Coverage unavailable")) throw new InvalidOperationException((string)w.Status.ToolTip);
        return w.Map.HasRegionalOverlay && w.Status.Text.Contains("regional estimates");
    }, () => w.Status.Text, 120);
}
