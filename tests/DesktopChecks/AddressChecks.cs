using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SignalStrength;
using static WindowInput;

internal static class AddressChecks
{
    internal static void CheckResponse()
    {
        const string json = """
            {"features":[
              {"geometry":{"type":"Point","coordinates":[-105.28,40.015]},"properties":{"name":"Main Library","housenumber":"1001","street":"Arapahoe Ave","city":"Boulder","state":"CO","postcode":"80302"}},
              {"geometry":{"type":"Point","coordinates":[-105.2801,40.0151]},"properties":{"housenumber":"1001","street":"Arapahoe Ave","city":"Boulder","state":"CO","postcode":"80302"}},
              {"geometry":{"type":"Point","coordinates":[-105.08,40.21]},"properties":{"name":"Arapahoe Ave","type":"street"}},
              {"geometry":{"type":"Point","coordinates":[0,120]},"properties":{"name":"Invalid"}},
              {"geometry":{"type":"Point","coordinates":[-105.28,40.015]},"properties":{"name":"Library Cafe","housenumber":"1001","street":"Arapahoe Ave","city":"Boulder","state":"CO","postcode":"80302"}},
              {"geometry":{"type":"Point","coordinates":[-105.27,40.01]},"properties":{"name":"Boulder","city":"Boulder","state":"CO"}}
            ]}
            """;
        var matches = AddressGeocoder.ReadMatches(json);
        Require(matches.Count == 4 && matches[0].HasStreetNumber && matches[0].Latitude == 40.015 &&
            matches[0].Longitude == -105.28 && matches[0].Label.Contains("1001 Arapahoe Ave") && !matches[1].HasStreetNumber,
            "Address parsing lost coordinate order, precision, or distinct matches.");
        Require(AddressGeocoder.ReadMatches("""{"features":[]}""").Count == 0, "Empty results must remain empty.");
        Require(matches[0].Title == "Main Library" && matches[0].Detail == "1001 Arapahoe Ave, Boulder, CO 80302" &&
            matches[1].Detail.Contains("°") && matches[2].Title == "Library Cafe" && matches[3].Label == "Boulder, CO",
            "A named place, locality or coordinate fallback was lost in the results.");
        Console.WriteLine("PASS address matches, coordinate order, duplicate entrances and approximate results.");
    }

    internal static async Task CheckWindow()
    {
        var queries = new Dictionary<string, TaskCompletionSource<IReadOnlyList<AddressMatch>>>();
        int calls = 0;
        Task<IReadOnlyList<AddressMatch>> Search(string query, CancellationToken token)
        {
            calls++;
            var result = new TaskCompletionSource<IReadOnlyList<AddressMatch>>(TaskCreationOptions.RunContinuationsAsynchronously);
            queries[query] = result;
            return result.Task; // Deliberately finish superseded requests to check publication guards.
        }
        var window = new MainWindow(new TerrainStore().LoadAsync, Search);
        try
        {
            ShowOffscreen(window);
            await WaitFor(() => window.Map.HasRegionalOverlay, () => window.Status.Text, 120);
            var tx = window.TxAddressEntry;
            var rx = window.RxAddressEntry;
            tx.Input.Text = "TX address";
            rx.Input.Text = "RX address";
            window.Watts.Text = "50";
            Require(calls == 0, "Typing must not send an address.");
            Click(tx.FindButton);
            Require(calls == 1 && queries.ContainsKey("TX address") && !rx.IsSearching, "Find searched the other endpoint.");
            Press(rx.Input, Key.Enter);
            Require(calls == 2 && tx.IsSearching && rx.IsSearching, "The two searches should run independently.");
            Click(window.ApplyButton);
            Require(calls == 2, "Apply sent a duplicate search.");
            queries["TX address"].SetResult([new("Resolved TX", 40.016, -105.27, true)]);
            queries["RX address"].SetResult([new("Possible A", 40.09, -105.17, true), new("Possible B", 39.99, -105.11, true)]);
            await WaitFor(() => tx.HasCandidates && rx.HasCandidates && window.ApplyButton.IsEnabled, () => window.DraftStatus.Text);
            Require(window.AppliedSummary.Text.Contains("25 W") && window.Lat.Text == "40.0150" &&
                window.SelectedSignal.Text == "Select a point", "Find or the overlapping Apply committed a preview.");
            Press(rx.Input, Key.Escape);
            Require(!rx.HasCandidates && tx.HasCandidates && rx.Input.Text == "RX address", "Escape should dismiss only its own results.");
            Click(rx.FindButton);
            Require(rx.HasCandidates && calls == 2, "Reopening the same results sent another request.");
            Click(window.ApplyButton);
            Require(rx.HasCandidates && window.AppliedSummary.Text.Contains("25 W"), "A second Apply guessed an ambiguous result.");
            Click(Result(tx, 0));
            Press(rx.Input, Key.Down);
            Require(Result(rx, 0).IsKeyboardFocused, "Down from the query did not focus the first match.");
            Press(Result(rx, 0), Key.Down);
            Require(Result(rx, 1).IsKeyboardFocused, "Down did not move to the second match.");
            Press(Result(rx, 1), Key.Enter);
            Require(!rx.HasCandidates && window.RxLat.Text == "39.99" && window.Lat.Text == "40.016" &&
                window.AppliedSummary.Text.Contains("25 W"), "Picking matches should only fill the draft coordinates.");
            Press(rx.Input, Key.Enter);
            await WaitFor(() => window.PinReadingButton.IsEnabled, () => window.SelectedSignal.Text, 120);
            Require(!rx.Feedback.IsVisible && (string)rx.FindButton.Content == "Change", "Applied addresses retained the draft prompt.");
            Click(rx.FindButton);
            Require(rx.HasCandidates && rx.Candidates.Items.Count == 2 && calls == 2,
                "Change did not reopen the original matches.");
            Press(rx.Input, Key.Escape);
            Require(window.AppliedSummary.Text.Contains("50 W") && window.Lat.Text == "40.016" && window.RxLat.Text == "39.99" &&
                window.SelectedLocation.Text.Contains("39.9900"), "The transmitter and selected receiver did not use the confirmed addresses.");
            Click(window.PinReadingButton);
            string pinned = window.PinnedLocation.Text;

            tx.Input.Text = "Batch TX";
            rx.Input.Text = "Batch RX";
            Click(window.ApplyButton);
            queries["Batch TX"].SetResult([new("Exact site", 40.016, -105.27, true)]);
            queries["Batch RX"].SetResult([new("Street center", 39.99, -105.11, false)]);
            await WaitFor(() => rx.HasCandidates && window.ApplyButton.IsEnabled, () => window.DraftStatus.Text);
            Require(!tx.NeedsMatch && rx.Feedback.Text.Contains("No house number"), "Bulk Apply lost its street-level review.");
            Click(window.ApplyButton);
            Require(rx.HasCandidates, "Bulk Apply silently chose a street center.");
            Click(Result(rx, 0));
            Press(window.Watts, Key.Enter);

            rx.Input.Text = "Receiver draft";
            ClickMap(window.Map, 40.075, -105.20);
            Require(rx.Input.Text == "Receiver draft" && window.RxLat.Text != "39.99", "Map inspection lost a receiver address draft.");
            rx.Input.Clear();
            Require(window.DraftStatus.Text == "All changes applied" && window.PinnedLocation.Text == pinned,
                "Clearing the draft address did not return to the inspected receiver.");

            rx.Input.Text = "Stale";
            Click(rx.FindButton);
            window.RxLat.Text = "40.08";
            Require(rx.Input.Text == "" && window.ApplyButton.IsEnabled, "Manual receiver coordinates must supersede address lookup.");
            Click(window.ApplyButton);
            queries["Stale"].SetResult([new("Late response", 0, 0, true)]);
            await WaitFor(() => window.SelectedSignal.Text.EndsWith("dBm"), () => window.SelectedSignal.Text);
            Require(window.RxLat.Text == "40.08" && window.PinnedLocation.Text == pinned && window.Map.HasRegionalOverlay,
                "A stale lookup or receiver-only change damaged the comparison.");

            rx.Input.Text = "Canceled";
            Click(rx.FindButton);
            Press(rx.Input, Key.Escape);
            queries["Canceled"].SetResult([new("Obsolete location", 0, 0, true)]);
            await Task.Yield();
            Require(!rx.HasCandidates && !rx.IsSearching && rx.Input.Text == "Canceled", "Cancel published a late result.");
            rx.Input.Clear();

            tx.Input.Text = "Missing";
            window.Watts.Text = "75";
            Click(window.ApplyButton);
            queries["Missing"].SetResult([]);
            await WaitFor(() => tx.HasError && window.ApplyButton.IsEnabled, () => window.DraftStatus.Text);
            Require(window.AppliedSummary.Text.Contains("50 W"), "No-match lookup committed other draft settings.");
            Click(tx.FindButton);
            queries["Missing"].SetException(new HttpRequestException("offline"));
            await WaitFor(() => tx.Feedback.Text.Contains("unavailable") && window.ApplyButton.IsEnabled, () => tx.Feedback.Text);
            window.Lat.Text = "40.017";
            Require(!tx.HasError && tx.Input.Text == "", "Manual transmitter coordinates should clear the failed address.");
            window.RxLon.Text = "";
            Click(window.ApplyButton);
            Require(window.RxLonError.IsVisible && window.AppliedSummary.Text.Contains("50 W"), "Incomplete receiver coordinates must block Apply.");
            window.RxLat.Text = "";
            Click(window.ApplyButton);
            Require(window.SelectedSignal.Text == "Select a point" && window.PinnedLocation.Text == pinned, "Clearing the receiver discarded the pin.");
            Console.WriteLine("PASS independent Find, offline typing, inline choices, keyboard navigation, atomic Apply, retry, cancellation and pin stability.");
        }
        finally { window.Close(); }
    }

    internal static async Task CheckLiveAddresses()
    {
        var window = new MainWindow();
        try
        {
            ShowOffscreen(window);
            window.TxAddressEntry.Input.Text = "1001 Arapahoe Ave, Boulder, CO 80302";
            window.RxAddressEntry.Input.Text = "951 Spruce St, Louisville, CO 80027";
            Click(window.TxAddressEntry.FindButton);
            Press(window.RxAddressEntry.Input, Key.Enter);
            await WaitFor(() => !window.TxAddressEntry.IsSearching && !window.RxAddressEntry.IsSearching, () => window.DraftStatus.Text, 35);
            Require(!window.TxAddressEntry.HasError && !window.RxAddressEntry.HasError,
                $"Public-library lookup failed. {window.TxAddressEntry.Feedback.Text} {window.RxAddressEntry.Feedback.Text}");
            ConfirmLibrary(window.TxAddressEntry, "1001");
            ConfirmLibrary(window.RxAddressEntry, "951");
            Click(window.ApplyButton);
            await WaitFor(() => window.PinReadingButton.IsEnabled, () => window.SelectedSignal.Text + " " + window.Status.Text, 120);
            double Read(string s) => double.Parse(s, CultureInfo.InvariantCulture);
            Require(Math.Abs(Read(window.Lat.Text) - 40.014) < .015 && Math.Abs(Read(window.Lon.Text) + 105.282) < .015 &&
                Math.Abs(Read(window.RxLat.Text) - 39.978) < .015 && Math.Abs(Read(window.RxLon.Text) + 105.132) < .015,
                "The live results did not match the two library locations.");
            window.StationScroll.ScrollToHome();
            Capture(window, "address-locations.png");
            Console.WriteLine($"PASS live address-to-signal trial. TX {window.Lat.Text}, {window.Lon.Text}; RX {window.RxLat.Text}, {window.RxLon.Text}; {window.SelectedSignal.Text}.");
            var tx = window.TxAddressEntry;
            tx.Input.Text = "Boulder Public Library, Boulder, CO";
            Press(tx.Input, Key.Enter);
            await WaitFor(() => !tx.IsSearching, () => tx.Feedback.Text, 35);
            Require(tx.HasCandidates, "Library name lookup did not return matches. " + tx.Feedback.Text);
            window.StationScroll.ScrollToHome();
            Capture(window, "address-search.png");
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.UpdateLayout();
            Require(InsideWindow(tx.FindButton) && InsideWindow(Result(tx, 0)) && InsideWindow(window.ApplyButton),
                "The compact layout clipped the address search or Apply.");
            Capture(window, "address-search-compact.png");
            Console.WriteLine($"PASS live library name search, {tx.Candidates.Items.Count} result(s), default and minimum window.");
        }
        finally { window.Close(); }
    }

    private static void ConfirmLibrary(AddressEntry entry, string number)
    {
        for (int i = 0; i < entry.Candidates.Items.Count; i++)
            if (entry.Candidates.Items[i] is AddressMatch match && match.HasStreetNumber && match.Label.StartsWith(number + " "))
            {
                Click(Result(entry, i));
                return;
            }
        throw new InvalidOperationException("The public library did not have a matching street address.");
    }

    private static Button Result(AddressEntry entry, int index)
    {
        entry.Candidates.UpdateLayout();
        var item = (ContentPresenter)entry.Candidates.ItemContainerGenerator.ContainerFromIndex(index);
        return (Button)item.ContentTemplate.FindName("ResultButton", item);
    }
}
