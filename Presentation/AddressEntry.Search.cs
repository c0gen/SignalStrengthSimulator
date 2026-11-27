using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SignalStrength;

public partial class AddressEntry
{
    private Func<string, CancellationToken, Task<IReadOnlyList<AddressMatch>>> searchAddress;
    private CancellationTokenSource lookup;
    private Task pendingSearch;
    private IReadOnlyList<AddressMatch> matches;
    internal bool IsSearching => lookup != null;

    internal async Task<bool> ResolveForApplyAsync(CancellationToken batch)
    {
        if (!NeedsMatch) return true;
        // Find promises a preview, even when Apply is pressed before the one result arrives.
        bool needsChoice = matches != null || IsSearching;
        await LoadMatchesAsync();
        if (batch.IsCancellationRequested || matches == null) return false;
        if (!NeedsMatch) return true;
        if (needsChoice || matches.Count != 1 || !matches[0].HasStreetNumber) return false;
        Accept(matches[0]);
        return true;
    }

    private Task LoadMatchesAsync()
    {
        if (IsSearching) return pendingSearch;
        if (matches != null)
        {
            ShowMatches();
            UpdateAction();
            return Task.CompletedTask;
        }
        pendingSearch = SearchAsync(Query);
        return pendingSearch;
    }

    private async Task SearchAsync(string query)
    {
        using var request = new CancellationTokenSource();
        lookup = request;
        ResetFeedback();
        ShowMessage("Searching…");
        UpdateAction();
        try
        {
            var found = await searchAddress(query, request.Token);
            if (request.IsCancellationRequested) return;
            if (found.Count == 0) ShowError("No matches. Add a city or postal code, or enter coordinates.");
            else
            {
                matches = found;
                ShowMatches();
            }
        }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException
            or JsonException or InvalidDataException or IOException)
        {
            if (!request.IsCancellationRequested) ShowError(error switch
            {
                OperationCanceledException => "Search timed out. Choose Find to try again.",
                HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "Address search is busy. Try again shortly.",
                HttpRequestException => "Address search is unavailable. Retry with Find or enter coordinates.",
                _ => "The address service returned an unreadable result. Choose Find to retry."
            });
        }
        finally
        {
            if (lookup == request)
            {
                lookup = null;
                UpdateAction();
            }
        }
    }

    internal void CancelSearch()
    {
        var previous = lookup;
        lookup = null;
        previous?.Cancel();
    }
}
