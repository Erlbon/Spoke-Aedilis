using System.Globalization;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace Aedilis.Engine.Tasks;

/// <summary>Why a task cannot be put in the form.</summary>
public enum TaskFit { Fits, MicrosoftFolder, NotOneProgram, Trigger, Account }

/// <summary>Task Scheduler's XML for a task that the form describes, and the other way round: only a task that the form could have made
/// is put back in it, so that saving it loses nothing.</summary>
public static class TaskXml
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private const string SystemSid = "S-1-5-18";
    private const int InteractiveToken = 3, ServiceAccount = 5;   // TASK_LOGON_INTERACTIVE_TOKEN, TASK_LOGON_SERVICE_ACCOUNT

    /// <summary>The XML of a new task. <paramref name="today"/> is the day that a daily or weekly trigger starts.</summary>
    public static string Make(TaskForm form, TaskUser user, DateTime today)
    {
        var principal = form.AsSystem
            ? new XElement(Ns + "Principal", new XAttribute("id", "Author"), E("UserId", SystemSid), E("RunLevel", "HighestAvailable"))
            : new XElement(Ns + "Principal", new XAttribute("id", "Author"), E("UserId", user.Name), E("LogonType", "InteractiveToken"), E("RunLevel", "LeastPrivilege"));
        var task = new XElement(Ns + "Task", new XAttribute("version", "1.2"),
            Triggers(form, today),
            new XElement(Ns + "Principals", principal),
            new XElement(Ns + "Settings", E("DisallowStartIfOnBatteries", "false"), E("StopIfGoingOnBatteries", "false")),
            new XElement(Ns + "Actions", new XAttribute("Context", "Author"), Exec(form)));
        return task.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>The XML of a task that exists, with the program and the trigger of the form. Everything else in it stays as it was.</summary>
    public static string Edit(string xml, TaskForm form, DateTime today)
    {
        var task = XDocument.Parse(xml).Root!;
        var start = task.Element(Ns + "Triggers")?.Descendants(Ns + "StartBoundary").FirstOrDefault();
        var day = start != null ? XmlConvert.ToDateTime(start.Value, XmlDateTimeSerializationMode.Unspecified).Date : today.Date;
        task.Element(Ns + "Triggers")?.Remove();
        if (Triggers(form, day) is { } triggers)
        {
            if (task.Element(Ns + "RegistrationInfo") is { } info) info.AddAfterSelf(triggers);
            else task.AddFirst(triggers);
        }
        task.Element(Ns + "Actions")!.Element(Ns + "Exec")!.ReplaceWith(Exec(form));
        return task.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>The form's fields for a task, or why the task does not fit the form.</summary>
    public static (TaskFit Fit, TaskForm? Form) Read(TaskEntry task, TaskUser user)
    {
        if (TaskFilter.IsMicrosoftOwn(task)) return (TaskFit.MicrosoftFolder, null);
        if (task.Actions is not [{ IsProgram: true } action]) return (TaskFit.NotOneProgram, null);
        var document = XDocument.Parse(task.Xml);
        if (Account(document, user) is not { } account) return (TaskFit.Account, null);
        var when = FormTrigger.None;
        var at = new TimeOnly(0, 0);
        IReadOnlyList<DayOfWeek> days = [];
        if (task.Triggers.Count > 1) return (TaskFit.Trigger, null);
        if (task.Triggers.Count == 1)
        {
            var trigger = task.Triggers[0];
            FormTrigger? kind = trigger.Kind switch
            {
                TriggerKind.Daily => FormTrigger.Daily, TriggerKind.Weekly => FormTrigger.Weekly,
                TriggerKind.Logon => FormTrigger.Logon, TriggerKind.Boot => FormTrigger.Boot, _ => null,
            };
            if (kind == null) return (TaskFit.Trigger, null);
            when = kind.Value;
            at = TimeOnly.FromDateTime(trigger.Start ?? DateTime.Today);
            days = trigger.Days.Order().ToList();
        }
        var form = new TaskForm(task.Folder, task.Name, action.What, action.Arguments, action.Folder, account.Logon == ServiceAccount, when, at, days);
        return SameTrigger(document, form) ? (TaskFit.Fits, form) : (TaskFit.Trigger, null);
    }

    /// <summary>The XML of a task file, read as Task Scheduler reads it.</summary>
    /// <exception cref="XmlException">The text is not XML, or is not a task.</exception>
    public static XDocument Load(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });   // a file the user picked
        var document = XDocument.Load(reader);
        return document.Root?.Name == Ns + "Task" ? document : throw new XmlException("The root element is not a Task of Task Scheduler's own XML.");
    }

    /// <summary>The user and the way to log on that Windows needs to register the task: the signed-in user with the token of the session, or
    /// the system. Null for a task that runs as someone else, as a group, or with a password.</summary>
    public static (string UserId, int Logon)? Account(XDocument task, TaskUser user)
    {
        var principal = task.Root!.Element(Ns + "Principals")?.Element(Ns + "Principal");
        string id = principal?.Element(Ns + "UserId")?.Value.Trim() ?? "";
        string logon = principal?.Element(Ns + "LogonType")?.Value.Trim() ?? "";
        if (principal?.Element(Ns + "GroupId") != null) return null;
        var same = StringComparison.OrdinalIgnoreCase;
        if (logon is "" or "ServiceAccount" && (id.Equals(SystemSid, same) || id.Equals("SYSTEM", same) || id.Equals("LocalSystem", same))) return ("SYSTEM", ServiceAccount);
        if (logon is "" or "InteractiveToken" && (id.Length == 0 || id.Equals(user.Name, same) || id.Equals(user.Sid, same))) return (user.Name, InteractiveToken);
        return null;
    }

    /// <summary>The task asks for the highest rights of its account every time it starts, with no question to the user.</summary>
    public static bool HighestRights(XDocument task) =>
        task.Root!.Element(Ns + "Principals")?.Element(Ns + "Principal")?.Element(Ns + "RunLevel")?.Value.Trim() == "HighestAvailable";

    private static XElement E(string name, string value) => new(Ns + name, value);

    private static XElement Exec(TaskForm f) => new(Ns + "Exec",
        E("Command", f.Program.Trim()),
        f.Arguments.Length > 0 ? E("Arguments", f.Arguments) : null,
        f.StartIn.Length > 0 ? E("WorkingDirectory", f.StartIn) : null);

    private static XElement? Triggers(TaskForm f, DateTime day) => Trigger(f, day) is { } t ? new XElement(Ns + "Triggers", t) : null;

    private static XElement? Trigger(TaskForm f, DateTime day)
    {
        var start = E("StartBoundary", day.Date.Add(f.At.ToTimeSpan()).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture));
        return f.When switch
        {
            FormTrigger.Daily => new XElement(Ns + "CalendarTrigger", start, new XElement(Ns + "ScheduleByDay", E("DaysInterval", "1"))),
            // the order in which Windows writes a task back (the schema allows both): SameTrigger compares the text of a task Windows holds
            FormTrigger.Weekly => new XElement(Ns + "CalendarTrigger", start, new XElement(Ns + "ScheduleByWeek",
                E("WeeksInterval", "1"), new XElement(Ns + "DaysOfWeek", f.Days.Order().Select(d => new XElement(Ns + d.ToString()))))),
            FormTrigger.Logon => new XElement(Ns + "LogonTrigger"),
            FormTrigger.Boot => new XElement(Ns + "BootTrigger"),
            _ => null,
        };
    }

    // The task's own trigger is the one that the form would make from its fields: nothing it holds (a delay, a repeat, an end) is lost.
    private static bool SameTrigger(XDocument task, TaskForm form)
    {
        var old = task.Root!.Element(Ns + "Triggers")?.Elements().SingleOrDefault();
        var day = old?.Element(Ns + "StartBoundary") is { } start ? XmlConvert.ToDateTime(start.Value, XmlDateTimeSerializationMode.Unspecified) : DateTime.Today;
        var made = Trigger(form, day);
        if (old == null || made == null) return old == null && made == null;
        return XNode.DeepEquals(Plain(old), Plain(made));
    }

    // an enabled trigger says so or says nothing; the days of a week come in any order
    private static XElement Plain(XElement trigger)
    {
        var copy = new XElement(trigger);
        copy.Elements(Ns + "Enabled").Where(e => e.Value.Trim() is "true" or "1").Remove();
        foreach (var days in copy.Descendants(Ns + "DaysOfWeek").ToList()) days.ReplaceNodes(days.Elements().OrderBy(d => d.Name.LocalName));
        return copy;
    }
}
