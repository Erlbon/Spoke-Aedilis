using System.Globalization;

namespace Aedilis.Engine.Tasks;

public enum TaskGroup { All, Running, Disabled, Failed }

public static class TaskFilter
{
    /// <summary>The folder where Windows keeps its own tasks.</summary>
    public const string WindowsFolder = @"\Microsoft\Windows";

    /// <summary>The tasks in the chosen group whose path, description, author or program holds the text, in any case.</summary>
    /// <param name="withWindows">False leaves out the tasks in Windows' own folder.</param>
    public static IReadOnlyList<TaskEntry> Apply(IEnumerable<TaskEntry> tasks, string text, TaskGroup group, bool withWindows = true) => tasks
        .Where(t => withWindows || !IsWindowsOwn(t))
        .Where(t => group switch
        {
            TaskGroup.Running => t.State == TaskRunState.Running,
            TaskGroup.Disabled => t.State == TaskRunState.Disabled,
            TaskGroup.Failed => t.Failed,
            _ => true,
        })
        .Where(t => Holds(t.Path, text) || Holds(t.Description, text) || Holds(t.Author, text)
                    || t.Actions.Any(a => Holds(a.What, text) || Holds(a.Arguments, text)))
        .ToList();

    /// <summary>In any folder of Microsoft's own: Windows, Office and the rest.</summary>
    public static bool IsMicrosoftOwn(TaskEntry task) => task.Path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

    public static bool IsWindowsOwn(TaskEntry task) =>
        (task.Folder + @"\").StartsWith(WindowsFolder + @"\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The tasks as CSV with a header line, in the order given.</summary>
    public static string ToCsv(IEnumerable<TaskEntry> tasks) =>
        Csv.Line("Name", "Folder", "Status", "Last run", "Last result", "Next run", "Runs as", "Author", "Actions", "Description")
        + string.Concat(tasks.Select(t => Csv.Line(t.Name, t.Folder, t.State.ToString(), Date(t.LastRun), $"0x{t.LastResult:X8}", Date(t.NextRun),
            t.Account, t.Author, string.Join("; ", t.Actions.Select(a => $"{a.What} {a.Arguments}".Trim())), t.Description)));

    private static string Date(DateTime? date) => date?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "";

    private static bool Holds(string field, string text) => field.Contains(text, StringComparison.CurrentCultureIgnoreCase);
}
