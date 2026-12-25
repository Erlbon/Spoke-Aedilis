namespace Aedilis.Engine.Tasks;

/// <summary>A task's state, with the numbers Task Scheduler gives.</summary>
public enum TaskRunState { Unknown, Disabled, Queued, Ready, Running }

public enum TriggerKind
{
    Once, Daily, Weekly, MonthlyByDay, MonthlyByWeek, Boot, Logon, Idle, Event, Registration, Session,
    /// <summary>Windows starts the task itself, in its automatic maintenance.</summary>
    Maintenance,
    /// <summary>A signal inside Windows (WNF); Task Scheduler itself calls it a custom trigger.</summary>
    WindowsSignal,
    Other,
}

/// <summary>When a task runs. Which of the fields say something depends on the kind.</summary>
public sealed record TaskTrigger(TriggerKind Kind)
{
    public bool Enabled { get; init; } = true;
    public DateTime? Start { get; init; }
    public DateTime? End { get; init; }

    /// <summary>Every so many days (Daily) or weeks (Weekly).</summary>
    public int Every { get; init; } = 1;

    public IReadOnlyList<DayOfWeek> Days { get; init; } = [];

    /// <summary>Months 1 to 12.</summary>
    public IReadOnlyList<int> Months { get; init; } = [];

    /// <summary>Days of the month (MonthlyByDay) or weeks of the month (MonthlyByWeek), as the task holds them: 1, 15 or Last.</summary>
    public IReadOnlyList<string> InMonth { get; init; } = [];

    /// <summary>The user (Logon, Session), the log and query (Event), the change (Session) or the trigger's own name (Other).</summary>
    public string Detail { get; init; } = "";

    public string User { get; init; } = "";
    public TimeSpan? RepeatEvery { get; init; }
    public TimeSpan? RepeatFor { get; init; }

    /// <summary>How long the task waits after the trigger; for Maintenance, the longest time between two runs.</summary>
    public TimeSpan? Delay { get; init; }
}

/// <summary>What a task does: a program with its arguments and start folder, or a part of a program (a COM class) by its name.</summary>
public sealed record TaskAction(bool IsProgram, string What, string Arguments = "", string Folder = "");

/// <summary>One scheduled task as the Tasks page shows it. <see cref="Path"/> is its folder and name, \Folder\Name.</summary>
public sealed record TaskEntry(
    string Path,
    TaskRunState State,
    DateTime? LastRun,
    int LastResult,
    DateTime? NextRun,
    string Description,
    string Author,
    string Account,
    bool HighestRights,
    IReadOnlyList<TaskTrigger> Triggers,
    IReadOnlyList<TaskAction> Actions,
    string Xml)
{
    public string Name => Path[(Path.LastIndexOf('\\') + 1)..];

    /// <summary>The folder, \ for the top one.</summary>
    public string Folder => Path.LastIndexOf('\\') is > 0 and var cut ? Path[..cut] : @"\";

    public bool Failed => TaskResults.Of(LastResult) is TaskResult.WindowsError or TaskResult.ProgramCode;
}

public enum TaskResult
{
    Success, RunningNow, NeverRun, EndedByUser,
    /// <summary>Another of Task Scheduler's own notes (0x000413xx) that is not an error.</summary>
    Note,
    /// <summary>Windows' own error number: it has words for it.</summary>
    WindowsError,
    /// <summary>The number the program ended with. Only the program knows what it means.</summary>
    ProgramCode,
}

public static class TaskResults
{
    public static TaskResult Of(int code) => code switch
    {
        0 => TaskResult.Success,
        0x41301 => TaskResult.RunningNow,
        0x41303 => TaskResult.NeverRun,
        0x41306 => TaskResult.EndedByUser,
        >= 0x41300 and <= 0x413FF => TaskResult.Note,
        < 0 => TaskResult.WindowsError,
        _ => TaskResult.ProgramCode,
    };
}
