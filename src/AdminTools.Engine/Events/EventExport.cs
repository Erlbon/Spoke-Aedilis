using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text;

namespace AdminTools.Engine.Events;

public static class EventExport
{
    /// <summary>The events as CSV with a header line, in the order given. A field that holds a comma, a quote or a line break is
    /// put in quotes, with each quote doubled.</summary>
    public static string ToCsv(IEnumerable<EventEntry> entries)
    {
        var csv = new StringBuilder("Level,Time,Source,ID,Log,Computer,Message\r\n");
        foreach (var e in entries)
        {
            csv.Append(string.Join(",", new[]
            {
                e.Severity.ToString(),
                e.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                e.Source,
                e.Id.ToString(CultureInfo.InvariantCulture),
                e.Log,
                e.Computer,
                e.Message,
            }.Select(Field))).Append("\r\n");
        }
        return csv.ToString();
    }

    /// <summary>The events as one XML document: Windows' own XML of each event inside an Events element.</summary>
    public static string ToXml(IEnumerable<EventEntry> entries) =>
        "<Events>\r\n" + string.Concat(entries.Select(e => e.Xml + "\r\n")) + "</Events>\r\n";

    /// <summary>Saves the events that match the filter's levels, time and sources as an .evtx file, which Windows' own Event
    /// Viewer can open. The words in the text are not applied. Windows will not overwrite an existing file.</summary>
    public static void SaveEvtx(EventSource source, EventFilter filter, string targetFile) =>
        EventLogSession.GlobalSession.ExportLog(source.Path, source.IsFile ? PathType.FilePath : PathType.LogName, filter.ToXPath(), targetFile);

    private static string Field(string text) =>
        text.IndexOfAny([',', '"', '\r', '\n']) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
}
