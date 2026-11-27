using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace SignalStrength;

public partial class MainWindow
{
    private readonly SignalInspection inspection = new();

    private void InitializeInspection() => RefreshInspection();

    private void SetInspectionPoint((double Lat, double Lon)? location)
    {
        if (location is { } point) inspection.Select(point.Lat, point.Lon);
        else inspection.ClearSelection();
        Map.SetReadingMarkers(inspection.Selected, inspection.Pin?.Point);
    }

    private void PinReadingClick(object sender, RoutedEventArgs e)
    {
        if (!inspection.TryPinSelected()) return;
        var pin = inspection.Pin;
        Map.SetReadingMarkers(inspection.Selected, pin.Point);

        var original = pin.Station;
        string help = $"Saved {FormatDbm(pin.Dbm)} at {Coordinates(pin.Point, "0.000000")}.\n" +
            $"Transmitter at {Coordinates((original.Lat, original.Lon), "0.000000")}, " +
            $"{original.Watts:G} W at {original.FrequencyMHz:G} MHz.\n" +
            $"Transmitter antenna {original.TxFt:G} ft above ground, {original.TxGain:G} dBi gain, {original.TxLoss:G} dB cable loss.\n" +
            $"Receiver antenna {original.RxFt:G} ft above ground, {original.RxGain:G} dBi gain, {original.RxLoss:G} dB cable loss.";
        SetReadingHelp(PinnedLocation, help);
        SetReadingHelp(PinnedDelta, help);
        SetReadingHelp(SavedSignal, help);
        RefreshInspection();
    }

    private void RefreshInspection()
    {
        if (closing) return;
        inspection.SetCoverage(station, terrain, regional != null, coverageFailed);
        var readings = inspection.Read(QueueInspectionPath);
        var pin = inspection.Pin;

        SelectedSignal.Text = DescribeEstimate(readings.Selected, "Select a point");
        if (inspection.Selected is { } selected)
        {
            string range = double.IsFinite(readings.Selected.Miles) ? $" · {readings.Selected.Miles:N2} mi" : string.Empty;
            SelectedLocation.Text = Coordinates(selected, "0.0000") + range;
            string help = Coordinates(selected, "0.000000");
            if (range.Length > 0) help += range + " from transmitter";
            SetReadingHelp(SelectedSignal, help);
            SetReadingHelp(SelectedLocation, help);
        }
        else
        {
            SelectedLocation.Text = "Click the map or enter a receiver.";
            SetReadingHelp(SelectedSignal, SelectedLocation.Text);
            SetReadingHelp(SelectedLocation, SelectedLocation.Text);
        }

        PinReadingButton.IsEnabled = readings.Selected.State == SignalState.Ready;
        PinnedDelta.Text = readings.ChangeDb is double change
            ? change.ToString("+0.0;−0.0;0.0") + " dB" : DescribeEstimate(readings.AtPin, "No pin");
        PinnedLocation.Text = pin == null ? "Pin a reading to compare." : $"{pin.Station.Watts:G} W · {Coordinates(pin.Point, "0.0000")}";
        SavedSignal.Text = pin == null ? "—" : FormatDbm(pin.Dbm);
        CurrentSignal.Text = DescribeEstimate(readings.AtPin, "—");
    }

    private void QueueInspectionPath(InspectionPath request)
    {
        var dispatcher = Dispatcher;
        _ = Task.Run(() =>
        {
            double loss;
            try { loss = request.Calculate(); }
            catch (Exception error)
            {
                Trace.TraceWarning("Point estimate unavailable. " + error.GetBaseException().Message);
                loss = double.NaN;
            }
            if (!dispatcher.HasShutdownStarted)
                dispatcher.InvokeAsync(() =>
                {
                    if (!closing && inspection.Complete(request, loss)) RefreshInspection();
                });
        });
    }

    private static string DescribeEstimate(SignalEstimate estimate, string empty) => estimate.State switch
    {
        SignalState.NoPoint => empty,
        SignalState.Calculating => "Calculating…",
        SignalState.OutsideRange => "Outside 1–50 mi",
        SignalState.NoEstimate => "No estimate",
        SignalState.Failed => "Calculation failed",
        SignalState.Ready => FormatDbm(estimate.Dbm),
        _ => throw new ArgumentOutOfRangeException(nameof(estimate))
    };

    private static string FormatDbm(double power) => power.ToString("0.0;−0.0;0.0") + " dBm";

    private static string Coordinates((double Lat, double Lon) point, string format) =>
        $"{Math.Abs(point.Lat).ToString(format)}°{(point.Lat < 0 ? "S" : "N")} " +
        $"{Math.Abs(point.Lon).ToString(format)}°{(point.Lon < 0 ? "W" : "E")}";

    private static void SetReadingHelp(FrameworkElement control, string text)
    {
        if (Equals(control.ToolTip, text)) return;
        control.ToolTip = text;
        AutomationProperties.SetHelpText(control, text);
    }
}
