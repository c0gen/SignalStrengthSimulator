using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace SignalStrength;

public partial class AddressEntry : UserControl
{
    private readonly string searchHelp;
    private string role;
    private AddressMatch accepted;
    private bool settingMatch;

    internal event Action Edited;
    internal event Action StateChanged;
    internal event Action ApplyRequested;
    internal event Action<AddressMatch> Matched;
    internal string Query => Input.Text.Trim();
    internal bool NeedsMatch => accepted == null && Query.Length > 0;
    internal bool HasError { get; private set; }
    internal bool HasCandidates => ResultPanel.Visibility == Visibility.Visible;

    public AddressEntry()
    {
        InitializeComponent();
        searchHelp = (string)Input.ToolTip;
        Input.TextChanged += (_, _) =>
        {
            if (settingMatch) return;
            CancelSearch();
            matches = null;
            accepted = null;
            ResetFeedback();
            UpdateAction();
            Edited?.Invoke();
        };
    }

    internal void Configure(string stationRole, string id,
        Func<string, CancellationToken, Task<IReadOnlyList<AddressMatch>>> search)
    {
        role = stationRole;
        searchAddress = search;
        AutomationProperties.SetName(Input, role + " address or place");
        AutomationProperties.SetAutomationId(Input, id + "Address");
        AutomationProperties.SetAutomationId(FindButton, id + "AddressFind");
        AutomationProperties.SetName(Candidates, role + " address matches");
        AutomationProperties.SetAutomationId(Candidates, id + "AddressMatches");
        AutomationProperties.SetHelpText(Input, searchHelp);
        UpdateAction();
    }

    private async void FindClick(object sender, RoutedEventArgs e)
    {
        if (IsSearching || HasCandidates) Dismiss();
        else await FindAsync();
    }

    private async Task FindAsync()
    {
        string query = Query;
        if (query.Length == 0) return;
        await LoadMatchesAsync();
        if (Query == query && HasCandidates && (Input.IsKeyboardFocused || FindButton.IsKeyboardFocused))
            FocusResult(0);
    }

    private async void EntryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (HasCandidates || IsSearching))
        {
            e.Handled = true;
            Dismiss();
        }
        else if (e.OriginalSource == Input && e.Key == Key.Enter)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (HasCandidates) FocusResult(0);
            else if (NeedsMatch) await FindAsync();
            else ApplyRequested?.Invoke();
        }
        else if (HasCandidates && (e.Key == Key.Down || e.Key == Key.Up))
        {
            int index = (Keyboard.FocusedElement as Button)?.DataContext is AddressMatch match
                ? Candidates.Items.IndexOf(match) : -1;
            e.Handled = true;
            if (e.Key == Key.Up && index <= 0) Input.Focus();
            else FocusResult(Math.Clamp(index + (e.Key == Key.Down ? 1 : -1), 0, Candidates.Items.Count - 1));
        }
    }

    internal void FocusForReview()
    {
        if (HasCandidates) FocusResult(0);
        else Input.Focus();
    }

    private void FocusResult(int index)
    {
        Candidates.UpdateLayout();
        if (Candidates.ItemContainerGenerator.ContainerFromIndex(index) is ContentPresenter item &&
            item.ContentTemplate.FindName("ResultButton", item) is Button button)
        {
            button.Focus();
            button.BringIntoView();
        }
    }

    private void ChooseResult(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not AddressMatch match) return;
        Accept(match);
        Edited?.Invoke();
        Input.Focus();
        Input.CaretIndex = 0;
    }

    private void Accept(AddressMatch match)
    {
        settingMatch = true;
        try { Input.Text = match.Label; }
        finally { settingMatch = false; }
        accepted = match;
        ResetFeedback();
        ShowMessage("Coordinates filled in.");
        Matched?.Invoke(match);
        UpdateAction();
    }

    internal void MarkApplied()
    {
        if (accepted == null) return;
        ResetFeedback();
        if (accepted.PlaceName != null) ShowMessage(accepted.PlaceName);
        UpdateAction();
    }

    private void Dismiss()
    {
        CancelSearch();
        ResetFeedback();
        UpdateAction();
        Edited?.Invoke(); // An outstanding Apply must also respect Escape.
        Input.Focus();
    }

    private void ShowMatches()
    {
        if (HasCandidates) return;
        Candidates.ItemsSource = matches;
        ResultPanel.Visibility = Visibility.Visible;
        ResultScroll.ScrollToTop();
        ShowMessage(matches.Count == 1
            ? (matches[0].HasStreetNumber ? "Choose this location to use it." : "No house number. Check this location.")
            : $"{matches.Count} matches · Choose a location");
    }

    private void ShowError(string text)
    {
        HasError = true;
        Input.Tag = "Invalid";
        ShowMessage(text);
    }

    private void ShowMessage(string text)
    {
        Feedback.Text = text;
        Feedback.SetResourceReference(ForegroundProperty, HasError ? "ErrorInk" : "Secondary");
        Feedback.Visibility = Visibility.Visible;
        AutomationProperties.SetHelpText(Input, text);
    }

    private void ResetFeedback()
    {
        HasError = false;
        Input.Tag = null;
        Candidates.ItemsSource = null;
        ResultPanel.Visibility = Feedback.Visibility = Visibility.Collapsed;
        string help = accepted?.Description ?? searchHelp;
        Input.ToolTip = help;
        AutomationProperties.SetHelpText(Input, help);
    }

    private void UpdateAction()
    {
        string action = IsSearching ? "Cancel" : HasCandidates ? "Hide" : accepted != null ? "Change" : "Find";
        FindButton.Content = action;
        FindButton.IsEnabled = Query.Length > 0;
        string help = action switch
        {
            "Cancel" => $"Cancel {role} address search",
            "Hide" => $"Hide {role} address matches",
            "Change" => $"Review {role} address matches",
            _ => $"Find {role} address or place"
        };
        FindButton.ToolTip = help;
        AutomationProperties.SetName(FindButton, help);
        StateChanged?.Invoke();
    }
}
