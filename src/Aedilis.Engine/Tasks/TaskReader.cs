using System.IO;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Aedilis.Engine.Tasks;

public static class TaskReader
{
    private const int IncludeHidden = 1;   // TASK_ENUM_HIDDEN
    private const int HighestRights = 1;   // TASK_RUNLEVEL_HIGHEST

    /// <summary>Every scheduled task that Windows shows this user, hidden ones too, from Task Scheduler's own COM interface. Reading needs
    /// no administrator rights, but Windows leaves out the tasks that only an administrator may see.</summary>
    public static IReadOnlyList<TaskEntry> Read()
    {
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        scheduler.Connect();
        var tasks = new List<TaskEntry>();
        ReadFolder(scheduler.GetFolder(@"\"), tasks);
        return tasks;
    }

    /// <summary>The tasks out of the file that <see cref="Rights.RightsScripts.ListAllTasks"/> writes: all of them, the ones that only an
    /// administrator may see too.</summary>
    public static IReadOnlyList<TaskEntry> ReadCopy(string file)
    {
        var tasks = new List<TaskEntry>();
        foreach (var task in XDocument.Load(file).Root!.Elements("T"))
        {
            string[] v = task.Elements("v").Select(e => e.Value).ToArray();
            var (triggers, actions) = Read(v[9]);
            tasks.Add(new TaskEntry(
                v[0], (TaskRunState)int.Parse(v[1]), Date(v[2]), int.Parse(v[3]), Date(v[4]), v[5], v[6], v[7],
                v[8] == HighestRights.ToString(), triggers, actions, v[9]));
        }
        return tasks;
    }

    private static DateTime? Date(string text) => RealDate(DateTime.Parse(text, null, System.Globalization.DateTimeStyles.RoundtripKind));

    private static void ReadFolder(dynamic folder, List<TaskEntry> tasks)
    {
        foreach (dynamic task in folder.GetTasks(IncludeHidden))
        {
            try
            {
                tasks.Add(ReadTask(task));
            }
            catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException)
            {
                // the task was deleted or closed off after Windows listed it
            }
        }
        foreach (dynamic child in folder.GetFolders(0)) ReadFolder(child, tasks);
    }

    private static TaskEntry ReadTask(dynamic task)
    {
        string xml = task.Xml;
        var (triggers, actions) = Read(xml);
        dynamic definition = task.Definition;
        dynamic about = definition.RegistrationInfo;   // unlike the XML, it gives the texts that a task keeps in a .dll
        dynamic principal = definition.Principal;
        string account = (string?)principal.UserId ?? "";
        return new TaskEntry(
            (string)task.Path,
            (TaskRunState)(int)task.State,
            RealDate((DateTime)task.LastRunTime),
            (int)task.LastTaskResult,
            RealDate((DateTime)task.NextRunTime),
            (string?)about.Description ?? "",
            (string?)about.Author ?? "",
            account.Length > 0 ? account : (string?)principal.GroupId ?? "",
            (int)principal.RunLevel == HighestRights,
            triggers,
            actions,
            xml);
    }

    // one task with odd XML stays in the list, with what was wrong in place of its triggers and actions, and does not cost the user all the others
    private static (IReadOnlyList<TaskTrigger>, IReadOnlyList<TaskAction>) Read(string xml)
    {
        try
        {
            var document = XDocument.Parse(xml);
            return (TaskDefinition.Triggers(document), TaskDefinition.Actions(document, ClassName));
        }
        catch (Exception e) when (e is XmlException or FormatException or ArgumentException or OverflowException)
        {
            return ([new TaskTrigger(TriggerKind.Other) { Detail = e.Message }], [new TaskAction(false, "? " + e.Message)]);
        }
    }

    /// <summary>Task Scheduler gives a day in 1899 or 1999 for "never".</summary>
    internal static DateTime? RealDate(DateTime date) => date.Year < 2000 ? null : date;

    private static string ClassName(string id)
    {
        using var key = Registry.ClassesRoot.OpenSubKey(@"CLSID\" + id);
        return key?.GetValue(null) is string { Length: > 0 } name ? $"{name} {id}" : id;
    }
}
