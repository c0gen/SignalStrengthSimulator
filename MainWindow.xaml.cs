using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SignalStrength;

public partial class MainWindow : Window
{
    private readonly Func<double, double, CancellationToken, Task<TerrainGrid>> loadTerrain;
    private Station station;
    private bool choosingSite;
    private bool closing;

    public MainWindow() : this(new TerrainStore().LoadAsync) { }

    internal MainWindow(Func<double, double, CancellationToken, Task<TerrainGrid>> loadTerrain,
        Func<string, CancellationToken, Task<IReadOnlyList<AddressMatch>>> searchAddress = null)
    {
        this.loadTerrain = loadTerrain;
        InitializeComponent();
        InitializePresentation();
        InitializeStationForm();
        InitializeLocations(searchAddress ?? AddressGeocoder.SearchAsync);
        InitializeInspection();
        Map.PointPicked += PickPoint;
        Map.ViewChanged += ViewChanged;
        settle.Tick += (_, _) => { settle.Stop(); Refine(); };
        Loaded += (_, _) => ApplyDraft();
        PreviewKeyDown += WindowKeyDown;
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !choosingSite) return;
            SetMoveMode(false);
            MoveButton.Focus();
            e.Handled = true;
        };
        Closed += (_, _) =>
        {
            closing = true;
            CancelAddressApply();
            TxAddressEntry.CancelSearch();
            RxAddressEntry.CancelSearch();
            settle.Stop();
            run?.Cancel();
            refinement?.Cancel();
        };
    }

    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is TextBox box && stationFields.ContainsKey(box))
        {
            ApplyDraft();
            e.Handled = true;
        }
    }

    private void PickPoint(double lat, double lon)
    {
        CancelAddressApply();
        if (!choosingSite)
        {
            InspectMapReceiver(lat, lon);
            return;
        }

        SetMoveMode(false);
        WriteCoordinates(Lat, Lon, (lat, lon), clearAddress: TxAddressEntry, format: "F5");
        UpdateDraftStatus();
        Lat.Focus();
        Lat.SelectAll();
    }

    private void SetMoveMode(bool enabled)
    {
        choosingSite = enabled;
        MoveButton.Content = enabled ? "Cancel move" : "Move transmitter";
        MovePrompt.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MoveClick(object sender, RoutedEventArgs e)
    {
        CancelAddressApply();
        UpdateDraftStatus();
        SetMoveMode(!choosingSite);
        if (choosingSite) Map.Focus();
    }

    private void ZoomIn(object sender, RoutedEventArgs e) => Map.ZoomBy(1);
    private void ZoomOut(object sender, RoutedEventArgs e) => Map.ZoomBy(-1);
    private void Recenter(object sender, RoutedEventArgs e)
    {
        if (station != null) Map.SetView(station.Lat, station.Lon, Map.Zoom);
    }

    private void ApplyClick(object sender, RoutedEventArgs e) => ApplyDraft();
    private void ApplyDraft()
    {
        if (pendingAddressApply != null) return;
        if (TxAddressEntry.NeedsMatch || RxAddressEntry.NeedsMatch) ResolveAndApplyAddresses();
        else CommitDraft();
    }

    private void CommitDraft()
    {
        if (!TryReadDraft(showErrors: true, out Station next, out var receiver))
        {
            UpdateDraftStatus();
            return;
        }

        SetMoveMode(false);
        var previous = station;
        station = next;
        bool receiverChanged = receiver != receiverBaseline;
        if (receiverChanged)
        {
            receiverBaseline = receiver;
            SetInspectionPoint(receiver);
        }
        TxAddressEntry.MarkApplied();
        RxAddressEntry.MarkApplied();
        UpdateAppliedSummary();
        if (next != previous || !receiverChanged || coverageFailed) UpdateCoverage(previous);
        else RefreshInspection();
        if (receiverChanged && receiver is { } point) Map.RevealLocation(point.Lat, point.Lon);
    }
}
