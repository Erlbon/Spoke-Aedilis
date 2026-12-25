using System.Globalization;
using Aedilis.Engine.Rights;
using Aedilis.Engine.Tasks;

namespace Aedilis.Pages;

/// <summary>A task's state, result, triggers and actions in words, in the page's language.</summary>
internal static class TaskWords
{
    public static string State(TaskRunState state) => Texts.Say(state switch
    {
        TaskRunState.Disabled => Phrase.TaskDisabled,
        TaskRunState.Queued => Phrase.TaskQueued,
        TaskRunState.Ready => Phrase.TaskReady,
        TaskRunState.Running => Phrase.TaskRunning,
        _ => Phrase.TaskUnknown,
    });

    public static string Result(int code) => TaskResults.Of(code) switch
    {
        TaskResult.Success => Texts.Say(Phrase.ResultSuccess),
        TaskResult.RunningNow => Texts.Say(Phrase.ResultRunning),
        TaskResult.NeverRun => Texts.Say(Phrase.ResultNeverRun),
        TaskResult.EndedByUser => Texts.Say(Phrase.ResultEnded),
        TaskResult.Note => Texts.Say(Phrase.ResultNote, code),
        TaskResult.WindowsError => Texts.Say(Phrase.ResultWindowsError, RightsOutcomes.WindowsMessage(code), code),
        _ => Texts.Say(Phrase.ResultProgramCode, code),
    };

    public static string Date(DateTime? date) => date?.ToString("g", CultureInfo.CurrentCulture) ?? "";

    public static string Action(TaskAction action)
    {
        string text = $"{action.What} {action.Arguments}".Trim();
        return action.Folder.Length == 0 ? text : $"{text}, {Texts.Say(Phrase.StartsIn, action.Folder)}";
    }

    public static string Trigger(TaskTrigger t)
    {
        string time = t.Start?.ToString("t", CultureInfo.CurrentCulture) ?? "";
        var parts = new List<string>
        {
            t.Kind switch
            {
                TriggerKind.Once => Texts.Say(Phrase.AtOnce, Date(t.Start)),
                TriggerKind.Daily => t.Every == 1 ? Texts.Say(Phrase.AtDaily, time) : Texts.Say(Phrase.AtEveryDays, t.Every, time),
                TriggerKind.Weekly => t.Every == 1 ? Texts.Say(Phrase.AtWeekly, Days(t), time) : Texts.Say(Phrase.AtEveryWeeks, t.Every, Days(t), time),
                TriggerKind.MonthlyByDay => Texts.Say(Phrase.AtMonthDays, InMonth(t), Months(t), time),
                TriggerKind.MonthlyByWeek => Texts.Say(Phrase.AtMonthWeeks, Days(t), InMonth(t), Months(t), time),
                TriggerKind.Boot => Texts.Say(Phrase.AtBoot),
                TriggerKind.Logon => t.User.Length == 0 ? Texts.Say(Phrase.AtLogon) : Texts.Say(Phrase.AtLogonOf, t.User),
                TriggerKind.Idle => Texts.Say(Phrase.AtIdle),
                TriggerKind.Event => Texts.Say(Phrase.AtEvent, t.Detail),
                TriggerKind.Registration => Texts.Say(Phrase.AtRegistration),
                TriggerKind.Session => Session(t.Detail),
                TriggerKind.Maintenance => Texts.Say(Phrase.AtMaintenance, Span(t.Delay ?? TimeSpan.FromDays(1))),
                TriggerKind.WindowsSignal => Texts.Say(Phrase.AtSignal),
                _ => Texts.Say(Phrase.AtOther, t.Detail),
            },
        };
        if (t.Kind != TriggerKind.Maintenance && t.Delay is { } delay) parts.Add(Texts.Say(Phrase.AfterDelay, Span(delay)));
        if (t.RepeatEvery is { } every)
            parts.Add(t.RepeatFor is { } length ? Texts.Say(Phrase.ThenEveryFor, Span(every), Span(length)) : Texts.Say(Phrase.ThenEvery, Span(every)));
        if (t.Kind != TriggerKind.Once && t.Start > DateTime.Now) parts.Add(Texts.Say(Phrase.FromDate, Date(t.Start)));
        if (t.End != null) parts.Add(Texts.Say(Phrase.UntilDate, Date(t.End)));
        if (!t.Enabled) parts.Add(Texts.Say(Phrase.SwitchedOff));
        return string.Join(", ", parts);
    }

    /// <summary>1 d 2 h 30 min; the parts that are nought are left out.</summary>
    public static string Span(TimeSpan span)
    {
        var parts = new[] { (Phrase.UnitDay, span.Days), (Phrase.UnitHour, span.Hours), (Phrase.UnitMinute, span.Minutes), (Phrase.UnitSecond, span.Seconds) }
            .Where(p => p.Item2 != 0).Select(p => Texts.Say(p.Item1, p.Item2));
        return string.Join(" ", parts);
    }

    private static string Session(string change) => Texts.Say(change switch
    {
        "SessionLock" => Phrase.AtLock,
        "SessionUnlock" => Phrase.AtUnlock,
        "ConsoleConnect" or "RemoteConnect" => Phrase.AtConnect,
        _ => Phrase.AtDisconnect,
    });

    private static CultureInfo Words => CultureInfo.GetCultureInfo(Texts.Language == "nb" ? "nb-NO" : "en-GB");

    private static string Days(TaskTrigger t) => string.Join(", ", t.Days.Select(Words.DateTimeFormat.GetDayName));

    private static string Months(TaskTrigger t) =>
        t.Months.Count == 12 ? Texts.Say(Phrase.EveryMonth) : string.Join(", ", t.Months.Select(Words.DateTimeFormat.GetMonthName));

    private static string InMonth(TaskTrigger t) => string.Join(", ", t.InMonth.Select(d => d == "Last" ? Texts.Say(Phrase.LastDay) : d));
}
