using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;

namespace Aedilis.Engine.Events;

/// <summary>What the Events page needs of a reader: events newest first, a page at a time. <see cref="EventReader"/> reads Windows'
/// logs; the tests and the page's pictures use made-up ones.</summary>
public interface IEventPages : IDisposable
{
    /// <summary>True once the last event has been read.</summary>
    bool Finished { get; }

    /// <summary>The next events, at most <paramref name="count"/> of them. Fewer means the log ended, or that <paramref name="cancel"/>
    /// or an error in the log (which the next page then meets again) ended the page early: it then holds what was read so far, and the next page goes on after those.</summary>
    IReadOnlyList<EventEntry> ReadPage(int count, CancellationToken cancel = default);
}

/// <summary>Reads a log newest first, a page at a time. Windows narrows the log down by level, time and source; the words in
/// the text are matched here, so a page may take a while to fill when few events hold them.</summary>
public sealed class EventReader : IEventPages
{
    private readonly EventLogReader _reader;
    private readonly EventFilter _filter;
    private readonly string _log;

    /// <exception cref="NeedsRightsException">Windows would not open the log without administrator rights.</exception>
    public EventReader(EventSource source, EventFilter filter)
    {
        _filter = filter;
        _log = source.Path;
        var query = new EventLogQuery(source.Path, source.IsFile ? PathType.FilePath : PathType.LogName, filter.ToXPath())
        {
            ReverseDirection = true,
        };
        try { _reader = new EventLogReader(query); }
        catch (UnauthorizedAccessException e) { throw new NeedsRightsException(source.Path, e); }
    }

    /// <summary>True once the last event of the log has been read.</summary>
    public bool Finished { get; private set; }

    /// <summary>The next events that match the filter, at most <paramref name="count"/> of them. Fewer means the log ended, or that
    /// <paramref name="cancel"/> ended the page early: the page then holds what was read so far, and the next one goes on after it.</summary>
    /// <exception cref="NeedsRightsException">Windows would not read the log without administrator rights.</exception>
    public IReadOnlyList<EventEntry> ReadPage(int count, CancellationToken cancel = default)
    {
        var page = new List<EventEntry>(count);
        while (page.Count < count && !cancel.IsCancellationRequested)
        {
            EventRecord? next;
            try { next = Next(); }
            catch (EventLogException) when (page.Count > 0) { break; }   // what was read is not lost; the next page meets the error again and tells it
            using var record = next;
            if (record == null) { Finished = true; break; }
            var entry = ToEntry(record);
            if (_filter.MatchesText(entry)) page.Add(entry);
        }
        return page;
    }

    public void Dispose() => _reader.Dispose();

    private EventRecord? Next()
    {
        try { return _reader.ReadEvent(); }
        catch (UnauthorizedAccessException e) { throw new NeedsRightsException(_log, e); }
    }

    // one event that Windows cannot read stays in its place, with Windows' own words, and does not cost the user all the others
    private EventEntry ToEntry(EventRecord record)
    {
        try { return Read(record); }
        catch (EventLogException e)
        {
            return new(0, EventSeverity.Information, default, "", 0, _log, "", e.Message, new XElement("Event", e.Message).ToString());
        }
    }

    private static EventEntry Read(EventRecord record) => new(
        record.RecordId ?? 0,
        record.Level switch { 1 => EventSeverity.Critical, 2 => EventSeverity.Error, 3 => EventSeverity.Warning, 5 => EventSeverity.Verbose, _ => EventSeverity.Information },
        record.TimeCreated is { } time ? new DateTimeOffset(time) : default,
        record.ProviderName ?? "",
        record.Id,
        record.LogName ?? "",
        record.MachineName ?? "",
        Describe(record),
        record.ToXml());

    private static string Describe(EventRecord record)
    {
        try
        {
            if (record.FormatDescription() is { Length: > 0 } text) return text;
        }
        catch (EventLogException)
        {
            // the program that wrote the event has been removed, and its message file with it: show the event's own data instead
        }
        return string.Join(" | ", record.Properties.Select(p => p.Value));
    }
}
