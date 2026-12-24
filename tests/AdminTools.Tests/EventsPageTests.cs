using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Xml.Linq;
using AdminTools.Engine.Events;
using AdminTools.Pages;

namespace AdminTools.Tests;

[Collection("UI")]
public class EventsPageTests(SystemLogCopy copy) : IClassFixture<SystemLogCopy>
{
    private static readonly IReadOnlyList<LogInfo> TheLogs =
        [new("System", 450), new("Application", 12), new("Security", null), new("Microsoft-Windows-Kernel-Power/Thermal", 7)];

    private static EventsPage Page(FakeLog log) => new(false, log.Open, () => TheLogs);

    private static string Temp(string name)
    {
        string folder = Path.Combine(Path.GetTempPath(), "admintools-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, name);
    }

    private static async Task Click(EventsPage page, System.Windows.Controls.Primitives.ButtonBase button)
    {
        PageActions.Click(button);
        await page.SettledAsync();
    }

    [Fact]
    public Task Events_come_newest_first_a_page_at_a_time_and_Show_older_events_goes_on_where_the_page_ended() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(450);
        using var page = Page(log);

        await page.LoadAsync();
        Assert.Equal(log.Events.Take(200).Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));
        Assert.Equal(Texts.Say(Phrase.EventsNewest, 200), page.Status.Text);
        Assert.True(page.OlderButton.IsEnabled);

        await Click(page, page.OlderButton);
        Assert.Equal(log.Events.Take(400).Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));

        await Click(page, page.OlderButton);
        Assert.Equal(log.Events.Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));
        Assert.Equal(Texts.Say(Phrase.EventsAll, 450), page.Status.Text);
        Assert.False(page.OlderButton.IsEnabled);
    });

    [Fact]
    public Task The_level_buttons_and_the_time_choice_are_what_the_log_is_opened_with() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(450);
        using var page = Page(log);
        await page.LoadAsync();

        page.ErrorToggle.IsChecked = true;
        await page.SettledAsync();
        page.WarningToggle.IsChecked = true;
        await page.SettledAsync();
        page.TimeBox.SelectedIndex = 2;   // the last 24 hours
        await page.SettledAsync();

        var filter = log.Opened.Last().Filter;
        Assert.Equal(new[] { EventSeverity.Error, EventSeverity.Warning }, filter.Severities);
        Assert.InRange(filter.From!.Value, DateTimeOffset.Now.AddHours(-24).AddMinutes(-1), DateTimeOffset.Now.AddHours(-24).AddMinutes(1));
        Assert.NotEmpty(page.Shown);
        Assert.All(page.Shown, e => Assert.True(e.Severity is EventSeverity.Error or EventSeverity.Warning));
    });

    [Fact]
    public Task Words_typed_in_the_search_box_are_read_once_after_the_typing_pauses() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(450);
        using var page = Page(log);
        await page.LoadAsync();
        int before = log.Opened.Count;

        page.SearchBox.Text = "n";
        page.SearchBox.Text = "num";
        page.SearchBox.Text = "number 12";
        await page.SettledAsync();

        Assert.Equal(before + 1, log.Opened.Count);
        Assert.Equal("number 12", log.Opened.Last().Filter.Text);
        Assert.NotEmpty(page.Shown);
        Assert.All(page.Shown, e => Assert.Contains("number 12", e.Message));
    });

    [Fact]
    public Task A_log_that_needs_rights_says_so_and_offers_neither_older_events_nor_saving() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(10);
        log.NeedsRightsFor = "Security";
        using var page = Page(log);
        await page.LoadAsync();

        page.LogBox.SelectedIndex = page.LogBox.Items.Cast<object>().ToList().FindIndex(item => item.ToString()!.StartsWith("Security"));
        await page.SettledAsync();

        Assert.Equal(Visibility.Visible, page.Notice.Visibility);
        Assert.Equal(Texts.Say(Phrase.NeedsRightsText, "Security"), page.Notice.Text);
        Assert.Empty(page.Shown);
        Assert.False(page.OlderButton.IsEnabled);
        Assert.False(ApplicationCommands.SaveAs.CanExecute(null, page));
        Assert.False(page.Status.Waiting);
    });

    [Fact]
    public Task Stop_keeps_what_was_read_so_far_says_so_and_lets_Show_older_events_go_on_after_it() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(450);
        log.Stuck = true;
        using var page = Page(log);
        var loading = page.LoadAsync();
        Assert.True(await Task.Run(() => log.Reading.Wait(TimeSpan.FromSeconds(10))));
        Assert.True(page.Status.Waiting);
        Assert.Equal(Visibility.Visible, page.StopButton.Visibility);

        PageActions.Click(page.StopButton);
        await loading;

        Assert.Equal(log.Events.Take(3).Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));
        Assert.Equal(Texts.Say(Phrase.StoppedReading, 3), page.Status.Text);
        Assert.Equal(Visibility.Collapsed, page.StopButton.Visibility);
        Assert.False(page.Status.Waiting);
        Assert.True(page.OlderButton.IsEnabled);

        log.Stuck = false;
        await Click(page, page.OlderButton);
        Assert.Equal(log.Events.Take(203).Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));
    });

    [Fact]
    public Task A_read_replaced_while_the_logs_are_still_being_listed_does_not_lose_the_list_of_logs() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(50);
        using var release = new ManualResetEventSlim();
        using var page = new EventsPage(false, log.Open, () =>
        {
            release.Wait();
            return TheLogs;
        });

        var loading = page.LoadAsync();
        page.ErrorToggle.IsChecked = true;   // a new filter replaces the read before the logs have been listed
        release.Set();
        await loading;
        await page.SettledAsync();

        Assert.Contains(page.LogBox.Items.Cast<object>(), item => item.ToString() == "Microsoft-Windows-Kernel-Power/Thermal (7)");
        Assert.Equal(new[] { EventSeverity.Error }, log.Opened.Last().Filter.Severities);
        Assert.NotEmpty(page.Shown);
        Assert.All(page.Shown, e => Assert.Equal(EventSeverity.Error, e.Severity));
    });

    [Fact]
    public Task Saving_as_CSV_or_XML_writes_every_event_the_filter_picks_not_only_the_pages_shown() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(1200);
        using var page = Page(log);
        await page.LoadAsync();
        page.ErrorToggle.IsChecked = true;
        await page.SettledAsync();
        var errorsOnly = log.Events.Where(e => e.Severity == EventSeverity.Error).ToList();
        Assert.True(errorsOnly.Count > 200);   // more than the page shows, so the whole log has to be read

        string csv = Temp("errors.csv");
        await page.SaveAsync(csv);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(csv).Take(3));
        Assert.Equal(EventExport.ToCsv(errorsOnly), File.ReadAllText(csv));
        Assert.Equal(Texts.Say(Phrase.SavedTo, "errors.csv"), page.Status.Text);
        Assert.True(page.Filters.IsEnabled);

        string xml = Temp("errors.xml");
        await page.SaveAsync(xml);
        Assert.Equal(EventExport.ToXml(errorsOnly), File.ReadAllText(xml));
        Assert.Equal(Texts.Say(Phrase.SavedTo, "errors.xml"), page.Status.Text);
        Directory.Delete(Path.GetDirectoryName(csv)!, true);
        Directory.Delete(Path.GetDirectoryName(xml)!, true);
    });

    [Fact]
    public Task Saving_as_evtx_replaces_a_file_that_was_there_and_says_when_the_search_words_were_not_applied() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        using var page = Page(FakeLog.Of(5));
        await page.LoadAsync();
        await page.OpenFileAsync(copy.Evtx);
        string target = Temp("kept.evtx");
        File.WriteAllText(target, "an older file the Save box has already asked about");

        await page.SaveAsync(target);

        Assert.Equal(Texts.Say(Phrase.SavedTo, "kept.evtx"), page.Status.Text);
        using (var saved = new EventReader(EventSource.File(target), new EventFilter())) Assert.NotEmpty(saved.ReadPage(1));

        page.SearchBox.Text = "service";
        await page.SettledAsync();
        string second = Temp("second.evtx");
        await page.SaveAsync(second);
        Assert.Equal(Texts.Say(Phrase.SavedToEvtx, "second.evtx"), page.Status.Text);
        Directory.Delete(Path.GetDirectoryName(target)!, true);
        Directory.Delete(Path.GetDirectoryName(second)!, true);
    });

    [Fact]
    public Task Made_without_made_up_data_the_page_reads_this_PCs_own_System_log_and_lists_its_logs() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        using var page = new EventsPage();

        await page.LoadAsync();

        Assert.NotEmpty(page.Shown);
        Assert.Equal(Visibility.Collapsed, page.Notice.Visibility);
        var logs = page.LogBox.Items.Cast<object>().Select(item => item.ToString()!).ToList();
        Assert.Contains(logs, name => name.StartsWith("System ("));
        Assert.Contains(logs, name => name.StartsWith("Security"));
    });

    [Fact]
    public Task A_saved_file_opens_as_a_log_of_its_own_at_the_top_of_the_list() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(5);
        using var page = Page(log);
        await page.LoadAsync();

        await page.OpenFileAsync(copy.Evtx);

        Assert.Equal("system.evtx", page.LogBox.Items.Cast<object>().First().ToString());
        Assert.Equal("system.evtx", page.LogBox.SelectedItem.ToString());
        Assert.Equal(EventSource.File(copy.Evtx), log.Opened.Last().Source);
    });

    [Fact]
    public Task A_picked_event_shows_its_facts_message_and_XML_and_the_copy_text_has_the_same_facts() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(20);
        using var page = Page(log);
        await page.LoadAsync();

        page.List.SelectedIndex = 3;

        var e = log.Events[3];
        Assert.Equal(e.Source, page.FactSource.Text);
        Assert.Equal(e.Computer, page.FactComputer.Text);
        Assert.Equal(e.Message, page.MessageBox.Text);
        Assert.Contains("<EventRecordID>" + e.RecordId + "</EventRecordID>", page.XmlBox.Text);
        Assert.Equal(Visibility.Collapsed, page.PickHint.Visibility);
        string copied = EventsPage.DetailsText(e);
        Assert.Contains(e.Source, copied);
        Assert.Contains($"{Texts.Say(Phrase.ColEventId)}: {e.Id}", copied);
        Assert.EndsWith(e.Message, copied);
    });

    [Fact]
    public void An_event_whose_XML_will_not_parse_is_shown_as_it_came_and_good_XML_is_indented()
    {
        Assert.Equal("<Event><Broken>", EventsPage.Indented("<Event><Broken>"));
        Assert.Equal("<Event>" + Environment.NewLine + "  <System />" + Environment.NewLine + "</Event>", EventsPage.Indented("<Event><System/></Event>"));
    }

    [Fact]
    public Task Every_button_box_and_list_has_a_name_for_a_screen_reader_in_both_languages() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            using var page = Page(FakeLog.Of(5));
            await page.LoadAsync();
            Assert.Empty(PageActions.Unnamed(page));
        }
        Texts.Language = "en";
    });
}
