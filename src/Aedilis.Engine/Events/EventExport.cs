using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;

namespace Aedilis.Engine.Events;

public static class EventExport
{
    /// <summary>Writes the events as CSV with a header line, in the order given, one at a time.</summary>
    public static void WriteCsv(TextWriter to, IEnumerable<EventEntry> entries)
    {
        to.Write(Csv.Line("Level", "Time", "Source", "ID", "Log", "Computer", "Message"));
        foreach (var e in entries)
        {
            to.Write(Csv.Line(
                e.Severity.ToString(),
                e.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                e.Source,
                e.Id.ToString(CultureInfo.InvariantCulture),
                e.Log,
                e.Computer,
                e.Message));
        }
    }

    /// <summary>Writes the events as one XML document, one at a time: Windows' own XML of each event inside an Events element.</summary>
    public static void WriteXml(TextWriter to, IEnumerable<EventEntry> entries)
    {
        to.Write("<Events>\r\n");
        foreach (var e in entries) to.Write(e.Xml + "\r\n");
        to.Write("</Events>\r\n");
    }

    /// <summary>Saves the events that match the filter's levels, time and sources as an .evtx file, which Windows' own Event
    /// Viewer can open. The words in the text are not applied. Windows will not overwrite an existing file.</summary>
    public static void SaveEvtx(EventSource source, EventFilter filter, string targetFile) =>
        EventLogSession.GlobalSession.ExportLog(source.Path, source.IsFile ? PathType.FilePath : PathType.LogName, filter.ToXPath(), targetFile);
}
