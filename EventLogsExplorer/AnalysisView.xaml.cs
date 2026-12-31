using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using EventLogParser;
using EventLogParser.Models;
using Microsoft.Win32;

namespace EventLogsExplorer;

public partial class AnalysisView : UserControl
{
    private const int PageSize = 250;
    private readonly EventLogParser.EventLogParser parser = new EventLogParser.EventLogParser();
    private readonly ObservableCollection<EventItem> events = new ObservableCollection<EventItem>();
    private EventContinuation continuation;
    private string selectedPath;
    private string selectedLog;
    private string activePath;
    private string activeLog;
    private string activeQuery;
    private bool busy;
    private bool initialized;
    private bool filtersPending;
    private bool dateValidationInProgress;
    private bool fromDateInvalid;
    private bool throughDateInvalid;

    public AnalysisView()
    {
        InitializeComponent();
        EventsGrid.ItemsSource = events;
        FromDate.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(DateFiltersChanged));
        ThroughDate.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler(DateFiltersChanged));
        SourceModeCombo.SelectedIndex = 0;
        LiveLogCombo.SelectedIndex = 0;
        SourceModeCombo.SelectionChanged += SourceMode_SelectionChanged;
        LiveLogCombo.SelectionChanged += LiveLog_SelectionChanged;
        selectedLog = GetSelectedLogName();
        initialized = true;
        UpdateSourceDisplay();
    }

    private bool IsLiveLogSource
    {
        get { return SourceModeCombo.SelectedIndex == 1; }
    }

    private string GetSelectedLogName()
    {
        var item = LiveLogCombo.SelectedItem as ComboBoxItem;
        return item == null ? null : item.Content as string;
    }

    private async void SourceMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        UpdateSourceDisplay();
        if (IsLiveLogSource || !string.IsNullOrWhiteSpace(selectedPath))
            await LoadSelectedSourceAsync();
        else
            ResetResults("Select an .evtx file to load its events.");
    }

    private async void LiveLog_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!initialized) return;
        selectedLog = GetSelectedLogName();
        UpdateSourceDisplay();
        if (IsLiveLogSource) await LoadSelectedSourceAsync();
    }

    private void UpdateSourceDisplay()
    {
        bool liveLog = IsLiveLogSource;
        EvtxSourcePanel.Visibility = liveLog ? Visibility.Collapsed : Visibility.Visible;
        LiveLogPanel.Visibility = liveLog ? Visibility.Visible : Visibility.Collapsed;
        SelectedSourceText.Text = liveLog
            ? (selectedLog == null ? "No computer log selected" : "Current computer: " + selectedLog)
            : (string.IsNullOrWhiteSpace(selectedPath) ? "No event log file selected" : selectedPath);
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Windows event logs (*.evtx)|*.evtx|All files (*.*)|*.*", Title = "Open event log" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        selectedPath = dialog.FileName;
        UpdateSourceDisplay();
        await LoadSelectedSourceAsync();
    }

    private async void Apply_Click(object sender, RoutedEventArgs e)
    {
        await LoadSelectedSourceAsync();
    }

    private async Task LoadSelectedSourceAsync()
    {
        if (busy) return;
        try
        {
            if (IsLiveLogSource && string.IsNullOrWhiteSpace(selectedLog))
                throw new ArgumentException("Select a computer log first.");
            if (!IsLiveLogSource && string.IsNullOrWhiteSpace(selectedPath))
                throw new ArgumentException("Select an event log file first.");
            string query = EventLogXPathBuilder.BuildXPath(CreateFilter());
            ResetResults("Loading events...");
            activePath = IsLiveLogSource ? null : selectedPath;
            activeLog = IsLiveLogSource ? selectedLog : null;
            activeQuery = query;
            filtersPending = false;
            await LoadPageAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not load events. Check the selected source and filters, then try again.";
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Event Logs Explorer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void LoadOlder_Click(object sender, RoutedEventArgs e)
    {
        if (busy || filtersPending || continuation == null) return;
        try { await LoadPageAsync(); }
        catch (Exception ex)
        {
            StatusText.Text = "Could not load older events. Retry or apply the filters again.";
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Event Logs Explorer", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task LoadPageAsync()
    {
        busy = true;
        BrowseButton.IsEnabled = false;
        FiltersPanel.IsEnabled = false;
        LoadOlderButton.IsEnabled = false;
        StatusText.Text = events.Count == 0
            ? string.Format("Loading up to {0:N0} events...", PageSize)
            : string.Format("Loading the next {0:N0} events...", PageSize);
        bool appending = false;
        try
        {
            var page = activeLog == null
                ? await parser.ReadPageAsync(activePath, activeQuery, PageSize, continuation)
                : await parser.ReadLogPageAsync(activeLog, activeQuery, PageSize, continuation);
            appending = true;
            foreach (var item in page.Events) events.Add(item);
            appending = false;
            continuation = page.Continuation;
            StatusText.Text = continuation == null
                ? string.Format("{0:N0} events loaded. No more matching events.", events.Count)
                : string.Format("{0:N0} events loaded. More matching events are available.", events.Count);
        }
        catch
        {
            if (appending) ResetResults("Could not display the page. Apply filters again.");
            throw;
        }
        finally
        {
            busy = false;
            BrowseButton.IsEnabled = true;
            FiltersPanel.IsEnabled = true;
            LoadOlderButton.IsEnabled = continuation != null && !filtersPending;
        }
    }

    private EventLogFilter CreateFilter()
    {
        if (fromDateInvalid || throughDateInvalid)
            throw new ArgumentException("A date was invalid. Edit the date or select it from the calendar before applying filters.");
        var filter = new EventLogFilter();
        string source = SourceText.Text.Trim();
        if (source.IndexOf('\'') >= 0 || source.IndexOf('"') >= 0)
            throw new ArgumentException("Source names containing quotation marks are not supported by this parser version.");
        if (source.Length > 0) filter.AddProvider(source);
        string idText = EventIdText.Text.Trim();
        if (idText.Length > 0)
        {
            int id;
            if (!int.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out id) || id < 0 || id > 65535)
                throw new ArgumentException("Event ID must be a whole number between 0 and 65535.");
            filter.AddEventId(id);
        }
        if (InformationCheck.IsChecked == true) filter.Severities.Add(new EventLevel(EventSeverity.Information));
        if (WarningCheck.IsChecked == true) filter.Severities.Add(new EventLevel(EventSeverity.Warning));
        if (ErrorCheck.IsChecked == true) filter.Severities.Add(new EventLevel(EventSeverity.Error));
        if (CriticalCheck.IsChecked == true) filter.Severities.Add(new EventLevel(EventSeverity.Critical));
        filter.StartTime = GetTimeBoundary(FromDate, FromTime.Text, false);
        filter.EndTime = GetTimeBoundary(ThroughDate, ThroughTime.Text, true);
        if (filter.StartTime.HasValue && filter.EndTime.HasValue && filter.StartTime.Value > filter.EndTime.Value)
            throw new ArgumentException("The from timestamp must be on or before the through timestamp.");
        return filter;
    }

    private static DateTime? GetTimeBoundary(DatePicker picker, string timeText, bool end)
    {
        string label = end ? "Through" : "From";
        var dateText = (picker.Template.FindName("PART_TextBox", picker) as DatePickerTextBox)?.Text ?? picker.Text;
        string time = (timeText ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(dateText))
        {
            if (time.Length != 0) throw new ArgumentException(label + " time requires a date.");
            return null;
        }
        DateTime date;
        if (!DateTime.TryParse(dateText, picker.Language.GetSpecificCulture(), DateTimeStyles.None, out date))
            throw new ArgumentException(label + " date is invalid.");
        TimeSpan parsed = TimeSpan.Zero;
        if (time.Length != 0 && (!TimeSpan.TryParseExact(time, new[] { @"hh\:mm", @"hh\:mm\:ss" }, CultureInfo.InvariantCulture, out parsed) || parsed < TimeSpan.Zero || parsed >= TimeSpan.FromDays(1)))
            throw new ArgumentException(label + " time must be a valid 24-hour time in HH:mm or HH:mm:ss format.");
        long inclusiveTicks = end ? (time.Length == 0 ? TimeSpan.TicksPerDay : time.Length == 5 ? TimeSpan.TicksPerMinute : TimeSpan.TicksPerSecond) - 1 : 0;
        DateTime local = DateTime.SpecifyKind(date.Date.Add(parsed).AddTicks(inclusiveTicks), DateTimeKind.Unspecified);
        TimeZoneInfo zone = TimeZoneInfo.Local;
        if (zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local))
            throw new ArgumentException(label + " timestamp is invalid or ambiguous in the local time zone due to a clock change. Choose another time.");
        DateTime utc = TimeZoneInfo.ConvertTimeToUtc(local, zone);
        if (TimeZoneInfo.ConvertTimeFromUtc(utc, zone) != local)
            throw new ArgumentException(label + " timestamp is outside the supported UTC range.");
        return utc;
    }

    private void DateValidationError(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        if (sender == FromDate) fromDateInvalid = true;
        else if (sender == ThroughDate) throughDateInvalid = true;
        dateValidationInProgress = true;
        Dispatcher.BeginInvoke(new Action(() => dateValidationInProgress = false));
        StatusText.Text = "Invalid date. Edit the date or select it from the calendar before applying filters.";
    }

    private void DateFiltersChanged(object sender, RoutedEventArgs e)
    {
        if (!dateValidationInProgress)
        {
            if (sender == FromDate) fromDateInvalid = false;
            else if (sender == ThroughDate) throughDateInvalid = false;
        }
        FiltersChanged(sender, e);
    }

    private void FiltersChanged(object sender, RoutedEventArgs e)
    {
        if (!initialized || (activePath == null && activeLog == null)) return;
        filtersPending = true;
        LoadOlderButton.IsEnabled = false;
        StatusText.Text = "Filters changed. Apply filters to update the displayed events.";
    }

    private void ResetResults(string message)
    {
        filtersPending = false;
        continuation = null;
        activePath = null;
        activeLog = null;
        activeQuery = null;
        events.Clear();
        DetailsText.Clear();
        LoadOlderButton.IsEnabled = false;
        StatusText.Text = message;
    }

    private void EventsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var selected = EventsGrid.SelectedItem as EventItem;
        CopyDetailsButton.IsEnabled = selected != null;
        if (selected == null) { DetailsText.Clear(); return; }
        var text = new StringBuilder();
        text.AppendLine(selected.TimeCreated.ToString(CultureInfo.CurrentCulture));
        if (selected.EventData != null)
            foreach (var entry in selected.EventData) text.AppendLine(entry.Key + ": " + entry.Value);
        DetailsText.Text = text.ToString();
    }

    private void CopyDetails_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(DetailsText.Text)) return;
        try
        {
            Clipboard.SetText(DetailsText.Text);
        }
        catch (ExternalException ex)
        {
            MessageBox.Show(Window.GetWindow(this), "Could not copy the event details to the clipboard.\n\n" + ex.Message, "Copy failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
