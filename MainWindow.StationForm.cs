using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace SignalStrength;

public partial class MainWindow
{
    private readonly Dictionary<TextBox, StationField> stationFields = new();

    private void InitializeStationForm()
    {
        AddField(Lat, LatError, -84, 84, "°");
        AddField(Lon, LonError, -180, 180, "°");
        AddField(Watts, WattsError, 0.000001, 1e9, "W");
        AddField(TxFt, TxFtError, 0.5 / 0.3048, 3000 / 0.3048, "ft");
        AddField(TxGain, TxGainError, -100, 100, "dBi");
        AddField(TxLoss, TxLossError, 0, 200, "dB");
        AddField(RxLat, RxLatError, -90, 90, "°");
        AddField(RxLon, RxLonError, -180, 180, "°");
        AddField(RxFt, RxFtError, 0.5 / 0.3048, 3000 / 0.3048, "ft");
        AddField(RxGain, RxGainError, -100, 100, "dBi");
        AddField(RxLoss, RxLossError, 0, 200, "dB");
    }

    private void AddField(TextBox input, TextBlock error, double min, double max, string unit)
    {
        stationFields.Add(input, new StationField(error, min, max, unit));
        input.TextChanged += DraftChanged;
    }

    private void DraftChanged(object sender, TextChangedEventArgs e)
    {
        var input = (TextBox)sender;
        var field = stationFields[input];
        if (field.Error.Visibility == Visibility.Visible)
            SetFieldError(input, field, field.Read(input.Text, out _));
        if ((input == RxLat || input == RxLon) && !ReceiverFieldsHaveText)
        {
            SetFieldError(RxLat, stationFields[RxLat], null);
            SetFieldError(RxLon, stationFields[RxLon], null);
        }
        if (writingLocation) return;
        AddressEntry address = input == Lat || input == Lon ? TxAddressEntry :
            input == RxLat || input == RxLon ? RxAddressEntry : null;
        if (address != null && address.Input.Text.Length > 0) address.Input.Clear();
        else FormEdited();
    }

    private bool TryReadDraft(bool showErrors, out Station draft, out (double Lat, double Lon)? receiver)
    {
        draft = null;
        receiver = null;
        bool hasReceiver = ReceiverFieldsHaveText;
        var values = new Dictionary<TextBox, double>(stationFields.Count);
        TextBox firstInvalid = null;
        foreach (var (input, field) in stationFields)
        {
            if (!hasReceiver && (input == RxLat || input == RxLon))
            {
                if (showErrors) SetFieldError(input, field, null);
                continue;
            }
            string error = field.Read(input.Text, out double value);
            if ((input == RxLat || input == RxLon) && string.IsNullOrWhiteSpace(input.Text))
                error = input == RxLat ? "Enter receiver latitude." : "Enter receiver longitude.";
            if (showErrors) SetFieldError(input, field, error);
            if (error == null) values.Add(input, value);
            else firstInvalid ??= input;
        }
        if (firstInvalid != null)
        {
            if (showErrors)
            {
                firstInvalid.BringIntoView();
                firstInvalid.Focus();
                firstInvalid.SelectAll();
                firstInvalid.UpdateLayout();
                stationFields[firstInvalid].Error.BringIntoView();
            }
            return false;
        }

        draft = new Station(values[Lat], values[Lon], values[Watts], values[TxFt],
            values[TxGain], values[TxLoss], values[RxFt], values[RxGain], values[RxLoss]);
        if (hasReceiver) receiver = (values[RxLat], values[RxLon]);
        return true;
    }

    private static void SetFieldError(TextBox input, StationField field, string error)
    {
        field.Error.Text = error ?? string.Empty;
        field.Error.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        input.Tag = error == null ? null : "Invalid";
        AutomationProperties.SetHelpText(input, field.Error.Text);
    }

    private void UpdateDraftStatus()
    {
        ApplyButton.IsEnabled = pendingAddressApply == null;
        (DraftStatus.Text, DraftStatus.Tag) = DraftFeedback();
    }

    private (string Message, string Tone) DraftFeedback()
    {
        if (pendingAddressApply != null)
            return ("Looking up addresses…", null);
        if (TxAddressEntry.HasError || RxAddressEntry.HasError || stationFields.Values.Any(f => f.Error.Visibility == Visibility.Visible))
            return ("Check highlighted fields", "Invalid");
        if (TxAddressEntry.HasCandidates || RxAddressEntry.HasCandidates)
            return ("Review address matches", "Pending");
        if (TxAddressEntry.IsSearching || RxAddressEntry.IsSearching)
            return ("Searching for a location…", null);
        if (TxAddressEntry.NeedsMatch || RxAddressEntry.NeedsMatch)
            return ("Find a location or apply all edits", "Pending");
        bool clean = TryReadDraft(false, out var draft, out var receiver) && draft == station && receiver == receiverBaseline;
        return clean ? ("All changes applied", null) : ("Unapplied changes", "Pending");
    }

    private void UpdateAppliedSummary()
    {
        AppliedSummary.Text = $"Applied · {station.Watts:G6} W";
        AppliedSummary.ToolTip = $"Applied station at {station.Lat:F5}°, {station.Lon:F5}°\n" +
            $"Transmitter at {station.Watts:G} W and {station.TxFt:G} ft, {station.TxGain:G} dBi gain, {station.TxLoss:G} dB cable loss\n" +
            $"Receiver at {station.RxFt:G} ft, {station.RxGain:G} dBi gain, {station.RxLoss:G} dB cable loss";
        UpdateDraftStatus();
    }

    private sealed record StationField(TextBlock Error, double Minimum, double Maximum, string Unit)
    {
        internal string Read(string text, out double value)
        {
            if (!(double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                  double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)) || !double.IsFinite(value))
                return "Enter a finite number.";
            if (value < Minimum)
                return Unit == "ft" ? "Minimum height is 0.5 m (about 1.64 ft)." : $"Minimum is {Minimum:0.######} {Unit}.";
            if (value > Maximum)
                return Unit == "ft" ? "Maximum height is 3,000 m (about 9,843 ft)." : $"Maximum is {Maximum:#,0.######} {Unit}.";
            return null;
        }
    }
}
