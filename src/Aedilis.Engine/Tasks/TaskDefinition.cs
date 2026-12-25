using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Aedilis.Engine.Tasks;

/// <summary>Reads the triggers and actions out of a task's own XML, the text that Task Scheduler keeps and exports.</summary>
public static class TaskDefinition
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public static IReadOnlyList<TaskTrigger> Triggers(XDocument task)
    {
        var triggers = task.Root!.Element(Ns + "Triggers")?.Elements().Select(Trigger).ToList() ?? [];
        var maintenance = task.Root.Element(Ns + "Settings")?.Element(Ns + "MaintenanceSettings");
        if (maintenance != null) triggers.Add(new TaskTrigger(TriggerKind.Maintenance) { Delay = Span(maintenance, "Period") });
        return triggers;
    }

    /// <param name="className">Gives the name of a COM class from its id.</param>
    public static IReadOnlyList<TaskAction> Actions(XDocument task, Func<string, string> className) =>
        task.Root!.Element(Ns + "Actions")?.Elements().Select(a => a.Name.LocalName switch
        {
            "Exec" => new TaskAction(true, Text(a, "Command"), Text(a, "Arguments"), Text(a, "WorkingDirectory")),
            "ComHandler" => new TaskAction(false, className(Text(a, "ClassId"))),
            _ => new TaskAction(false, a.Name.LocalName),
        }).ToList() ?? [];

    private static TaskTrigger Trigger(XElement e)
    {
        var trigger = e.Name.LocalName switch
        {
            "TimeTrigger" => new TaskTrigger(TriggerKind.Once),
            "CalendarTrigger" => Calendar(e),
            "BootTrigger" => new TaskTrigger(TriggerKind.Boot),
            "LogonTrigger" => new TaskTrigger(TriggerKind.Logon),
            "IdleTrigger" => new TaskTrigger(TriggerKind.Idle),
            "RegistrationTrigger" => new TaskTrigger(TriggerKind.Registration),
            "SessionStateChangeTrigger" => new TaskTrigger(TriggerKind.Session) { Detail = Text(e, "StateChange") },
            "EventTrigger" => new TaskTrigger(TriggerKind.Event) { Detail = Query(Text(e, "Subscription")) },
            "WnfStateChangeTrigger" => new TaskTrigger(TriggerKind.WindowsSignal),
            var other => new TaskTrigger(TriggerKind.Other) { Detail = other },
        };
        var repetition = e.Element(Ns + "Repetition");
        return trigger with
        {
            Enabled = Text(e, "Enabled") is not ("false" or "0"),
            Start = Date(e, "StartBoundary"),
            End = Date(e, "EndBoundary"),
            User = Text(e, "UserId"),
            RepeatEvery = repetition == null ? null : Span(repetition, "Interval"),
            RepeatFor = repetition == null ? null : Span(repetition, "Duration"),
            Delay = Span(e, "Delay"),
        };
    }

    private static TaskTrigger Calendar(XElement e)
    {
        if (e.Element(Ns + "ScheduleByDay") is { } day) return new TaskTrigger(TriggerKind.Daily) { Every = Number(day, "DaysInterval") };
        if (e.Element(Ns + "ScheduleByWeek") is { } week) return new TaskTrigger(TriggerKind.Weekly) { Every = Number(week, "WeeksInterval"), Days = DaysIn(week) };
        if (e.Element(Ns + "ScheduleByMonth") is { } month)
            return new TaskTrigger(TriggerKind.MonthlyByDay) { InMonth = Values(month, "DaysOfMonth"), Months = MonthsIn(month) };
        var byWeek = e.Element(Ns + "ScheduleByMonthDayOfWeek") ?? throw new XmlException("A CalendarTrigger holds no schedule.");
        return new TaskTrigger(TriggerKind.MonthlyByWeek) { InMonth = Values(byWeek, "Weeks"), Days = DaysIn(byWeek), Months = MonthsIn(byWeek) };
    }

    // <DaysOfWeek><Monday /><Friday /></DaysOfWeek>
    private static List<DayOfWeek> DaysIn(XElement schedule) =>
        schedule.Element(Ns + "DaysOfWeek")?.Elements().Select(d => Enum.Parse<DayOfWeek>(d.Name.LocalName)).ToList() ?? [];

    // <Months><January /></Months>; no Months at all means every month
    private static List<int> MonthsIn(XElement schedule) =>
        schedule.Element(Ns + "Months")?.Elements()
            .Select(m => Array.IndexOf(CultureInfo.InvariantCulture.DateTimeFormat.MonthNames, m.Name.LocalName) + 1).ToList()
        ?? Enumerable.Range(1, 12).ToList();

    // <DaysOfMonth><Day>1</Day></DaysOfMonth>, <Weeks><Week>1</Week></Weeks>
    private static List<string> Values(XElement schedule, string list) =>
        schedule.Element(Ns + list)?.Elements().Select(v => v.Value).ToList() ?? [];

    // The log and the query of an event trigger, out of the query list that is kept as text inside the task
    private static string Query(string subscription)
    {
        try
        {
            var select = XDocument.Parse(subscription).Descendants("Select").FirstOrDefault();
            return select == null ? subscription : $"{(string?)select.Attribute("Path")}: {select.Value.Trim()}";
        }
        catch (XmlException)   // a query that was never checked by the program that made the task: shown as it is
        {
            return subscription;
        }
    }

    private static string Text(XElement parent, string name) => parent.Element(Ns + name)?.Value.Trim() ?? "";

    private static int Number(XElement parent, string name) => (int?)parent.Element(Ns + name) ?? 1;

    private static TimeSpan? Span(XElement parent, string name) => Text(parent, name) is { Length: > 0 } text ? XmlConvert.ToTimeSpan(text) : null;

    private static DateTime? Date(XElement parent, string name) =>
        Text(parent, name) is { Length: > 0 } text ? XmlConvert.ToDateTime(text, XmlDateTimeSerializationMode.Local) : null;
}
