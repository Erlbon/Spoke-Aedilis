using System.Security.Principal;
using Aedilis.Engine.Events;

namespace Aedilis.Tests;

/// <summary>The last day of this PC's System log (counted back from its newest event), saved once to a file in a temp folder
/// (reading that log needs no rights), so the tests read a fixed copy and not a log that grows while they run.</summary>
public sealed class SystemLogCopy : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));

    public string Evtx { get; }

    public SystemLogCopy()
    {
        Directory.CreateDirectory(_folder);
        Evtx = Path.Combine(_folder, "system.evtx");
        using var live = new EventReader(EventSource.Log("System"), new EventFilter());
        var newest = live.ReadPage(1).Single().Time;
        EventExport.SaveEvtx(EventSource.Log("System"), new EventFilter { From = newest.AddDays(-1) }, Evtx);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}

public class EventsTests(SystemLogCopy copy) : IClassFixture<SystemLogCopy>
{
    private static List<EventEntry> ReadAll(EventSource source, EventFilter filter)
    {
        var all = new List<EventEntry>();
        using var reader = new EventReader(source, filter);
        while (!reader.Finished) all.AddRange(reader.ReadPage(500));
        return all;
    }

    private List<EventEntry> ReadAll(EventFilter filter) => ReadAll(EventSource.File(copy.Evtx), filter);

    [Fact]
    public void Events_come_newest_first_a_page_at_a_time()
    {
        using var reader = new EventReader(EventSource.File(copy.Evtx), new EventFilter());

        var first = reader.ReadPage(40);
        var second = reader.ReadPage(40);

        Assert.NotEmpty(first);
        Assert.InRange(first.Count, 1, 40);
        Assert.Empty(first.Select(e => e.RecordId).Intersect(second.Select(e => e.RecordId)));
        var shown = first.Concat(second).ToList();
        for (int i = 1; i < shown.Count; i++) Assert.True(shown[i - 1].Time >= shown[i].Time);
    }

    [Fact]
    public void Windows_narrows_the_log_by_level_time_and_source()
    {
        var everything = ReadAll(new EventFilter());
        Assert.NotEmpty(everything);

        var information = ReadAll(new EventFilter { Severities = [EventSeverity.Information] });
        Assert.NotEmpty(information);
        Assert.All(information, e => Assert.Equal(EventSeverity.Information, e.Severity));

        string source = everything[0].Source;
        Assert.All(ReadAll(new EventFilter { Sources = [source] }), e => Assert.Equal(source, e.Source));

        var from = everything[everything.Count / 2].Time;
        var recent = ReadAll(new EventFilter { From = from });
        Assert.NotEmpty(recent);
        Assert.All(recent, e => Assert.True(e.Time >= from.AddMilliseconds(-1)));
    }

    [Fact]
    public void The_text_filter_keeps_only_events_that_hold_the_text_and_reads_to_the_end_of_the_log()
    {
        string text = ReadAll(new EventFilter())[0].Source;

        var found = ReadAll(new EventFilter { Text = text });

        Assert.NotEmpty(found);
        Assert.All(found, e => Assert.Contains(text, e.Message + " " + e.Source + " " + e.Id, StringComparison.CurrentCultureIgnoreCase));
    }

    [Fact]
    public void Saving_as_evtx_keeps_what_the_filter_picked()
    {
        var filter = new EventFilter { Severities = [EventSeverity.Information] };
        string target = Path.Combine(Path.GetDirectoryName(copy.Evtx)!, "information.evtx");

        EventExport.SaveEvtx(EventSource.File(copy.Evtx), filter, target);

        Assert.Equal(ReadAll(filter).Count, ReadAll(EventSource.File(target), new EventFilter()).Count);
    }

    [Fact]
    public void The_filter_becomes_the_query_Windows_reads()
    {
        Assert.Equal("*", new EventFilter().ToXPath());
        Assert.Equal("*[System[(Level=4 or Level=0)]]", new EventFilter { Severities = [EventSeverity.Information] }.ToXPath());
        var filter = new EventFilter
        {
            Severities = [EventSeverity.Error, EventSeverity.Warning],
            From = new DateTimeOffset(2026, 12, 24, 20, 0, 0, TimeSpan.FromHours(1)),
            To = new DateTimeOffset(2026, 12, 24, 21, 0, 0, TimeSpan.FromHours(1)),
            Sources = ["Service Control Manager", "O'Brien"],
        };
        Assert.Equal(
            "*[System[(Level=2 or Level=3) and TimeCreated[@SystemTime>='2026-12-24T19:00:00.000Z' and @SystemTime<='2026-12-24T20:00:00.000Z']"
            + " and Provider[@Name='Service Control Manager' or @Name=\"O'Brien\"]]]",
            filter.ToXPath());
    }

    private static string Csv(EventEntry entry)
    {
        var text = new StringWriter();
        EventExport.WriteCsv(text, [entry]);
        return text.ToString();
    }

    [Fact]
    public void CSV_puts_fields_with_commas_quotes_and_line_breaks_in_quotes()
    {
        var entry = new EventEntry(1, EventSeverity.Error, new DateTimeOffset(2026, 12, 24, 20, 41, 7, TimeSpan.Zero),
            "Service Control Manager", 7000, "System", "PC", "It said \"no\", twice\r\nthen stopped", "<Event />");

        Assert.Equal(
            "Level,Time,Source,ID,Log,Computer,Message\r\n"
            + "Error,2026-12-24 20:41:07,Service Control Manager,7000,System,PC,\"It said \"\"no\"\", twice\r\nthen stopped\"\r\n",
            Csv(entry));
    }

    [Fact]
    public void CSV_guards_a_field_that_a_spreadsheet_would_read_as_a_formula()
    {
        var entry = new EventEntry(1, EventSeverity.Error, new DateTimeOffset(2026, 12, 24, 20, 41, 7, TimeSpan.Zero),
            "=cmd|'/c calc'!A1", 7000, "System", "PC", "+SUM(A1:A2)", "<Event />");

        Assert.Equal(
            "Level,Time,Source,ID,Log,Computer,Message\r\n"
            + "Error,2026-12-24 20:41:07,'=cmd|'/c calc'!A1,7000,System,PC,'+SUM(A1:A2)\r\n",
            Csv(entry));
    }

    [Fact]
    public void The_catalogue_lists_the_System_log_with_its_event_count_and_the_Security_log_with_or_without_one()
    {
        var logs = EventCatalogue.ListWithEvents();

        Assert.True(logs.Single(l => l.Name == "System").Count > 0);
        Assert.Contains(logs, l => l.Name == "Security");   // no count without rights, as Windows would not say
    }

    [Fact]
    public void The_Security_log_says_it_needs_rights_when_the_tests_do_not_run_as_administrator()
    {
        if (new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return;   // with rights, Windows opens the log

        Assert.Throws<NeedsRightsException>(() =>
        {
            using var reader = new EventReader(EventSource.Log("Security"), new EventFilter());
            reader.ReadPage(1);
        });
    }
}
