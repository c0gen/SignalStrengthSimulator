using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace SignalStrength;

public partial class MainWindow
{
    private CancellationTokenSource pendingAddressApply;
    // A map pick retains its exact inspection path; the fields show editable decimal degrees.
    private (double Lat, double Lon)? receiverBaseline;
    private bool writingLocation;

    private void InitializeLocations(Func<string, CancellationToken, Task<IReadOnlyList<AddressMatch>>> searchAddress)
    {
        TxAddressEntry.Configure("transmitter", "Tx", searchAddress);
        RxAddressEntry.Configure("receiver", "Rx", searchAddress);
        foreach (var entry in new[] { TxAddressEntry, RxAddressEntry })
        {
            entry.Edited += FormEdited;
            entry.StateChanged += UpdateDraftStatus;
            entry.ApplyRequested += ApplyDraft;
        }
        TxAddressEntry.Matched += m => WriteCoordinates(Lat, Lon, (m.Latitude, m.Longitude));
        RxAddressEntry.Matched += m => WriteCoordinates(RxLat, RxLon, (m.Latitude, m.Longitude));
    }

    private void FormEdited()
    {
        if (writingLocation) return;
        CancelAddressApply();
        UpdateDraftStatus();
    }

    private void CancelAddressApply()
    {
        var pending = pendingAddressApply;
        pendingAddressApply = null;
        pending?.Cancel();
    }

    private bool ReceiverFieldsHaveText =>
        !string.IsNullOrWhiteSpace(RxLat.Text) || !string.IsNullOrWhiteSpace(RxLon.Text);

    private bool ReceiverCoordinatesEdited()
    {
        if (!ReceiverFieldsHaveText) return receiverBaseline.HasValue;
        return stationFields[RxLat].Read(RxLat.Text, out double lat) != null ||
            stationFields[RxLon].Read(RxLon.Text, out double lon) != null || (lat, lon) != receiverBaseline;
    }

    private void InspectMapReceiver(double lat, double lon)
    {
        var displayed = (Lat: Math.Round(lat, 6), Lon: Math.Round(lon, 6));
        if (!ReceiverCoordinatesEdited() && displayed != receiverBaseline)
            WriteCoordinates(RxLat, RxLon, displayed, clearAddress: RxAddressEntry.NeedsMatch ? null : RxAddressEntry);
        receiverBaseline = displayed;
        SetInspectionPoint((lat, lon));
        RefreshInspection();
        UpdateDraftStatus();
    }

    private void WriteCoordinates(TextBox latitude, TextBox longitude, (double Lat, double Lon) point,
        AddressEntry clearAddress = null, string format = "0.######")
    {
        writingLocation = true;
        try
        {
            clearAddress?.Input.Clear();
            latitude.Text = point.Lat.ToString(format, CultureInfo.InvariantCulture);
            longitude.Text = point.Lon.ToString(format, CultureInfo.InvariantCulture);
        }
        finally { writingLocation = false; }
    }

    private async void ResolveAndApplyAddresses()
    {
        using var request = new CancellationTokenSource();
        pendingAddressApply = request;
        UpdateDraftStatus();
        try
        {
            bool[] ready = await Task.WhenAll(TxAddressEntry.ResolveForApplyAsync(request.Token),
                RxAddressEntry.ResolveForApplyAsync(request.Token));
            if (request.IsCancellationRequested || closing) return;
            if (!ready[0] || !ready[1])
            {
                var first = !ready[0] ? TxAddressEntry : RxAddressEntry;
                first.FocusForReview();
                return;
            }
            CommitDraft();
        }
        finally
        {
            if (pendingAddressApply == request)
            {
                pendingAddressApply = null;
                if (!closing) UpdateDraftStatus();
            }
        }
    }
}
