using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Aedilis.Engine;
using Aedilis.Engine.Rights;
using Aedilis.Engine.Tasks;
using Aedilis.Pages;

namespace Aedilis.Tests;

[Collection("UI")]
public class TasksTests
{
    private const string Definition = """
        <Task version="1.6" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Triggers>
            <TimeTrigger><Repetition><Interval>PT15M</Interval><Duration>P1D</Duration></Repetition><StartBoundary>2026-03-02T04:30:00</StartBoundary></TimeTrigger>
            <CalendarTrigger><Enabled>false</Enabled><StartBoundary>2026-03-02T04:30:00</StartBoundary><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger>
            <CalendarTrigger><StartBoundary>2026-03-02T04:30:00</StartBoundary><ScheduleByWeek><WeeksInterval>2</WeeksInterval><DaysOfWeek><Monday /><Friday /></DaysOfWeek></ScheduleByWeek></CalendarTrigger>
            <CalendarTrigger><StartBoundary>2026-03-02T04:30:00</StartBoundary><ScheduleByMonth><DaysOfMonth><Day>1</Day><Day>Last</Day></DaysOfMonth><Months><January /><July /></Months></ScheduleByMonth></CalendarTrigger>
            <CalendarTrigger><StartBoundary>2026-03-02T04:30:00</StartBoundary><ScheduleByMonthDayOfWeek><Weeks><Week>2</Week></Weeks><DaysOfWeek><Tuesday /></DaysOfWeek></ScheduleByMonthDayOfWeek></CalendarTrigger>
            <LogonTrigger><Delay>PT1M30S</Delay><UserId>PC\Someone</UserId></LogonTrigger>
            <EventTrigger><Subscription>&lt;QueryList&gt;&lt;Query Id="0"&gt;&lt;Select Path="System"&gt;*[System[EventID=1]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription></EventTrigger>
            <SessionStateChangeTrigger><StateChange>SessionUnlock</StateChange></SessionStateChangeTrigger>
            <WnfStateChangeTrigger><StateName>7508BCA3380C960C</StateName></WnfStateChangeTrigger>
            <SomethingNew />
          </Triggers>
          <Settings><MaintenanceSettings><Period>P7D</Period></MaintenanceSettings></Settings>
          <Actions>
            <Exec><Command>copy.exe</Command><Arguments>/all</Arguments><WorkingDirectory>D:\Work</WorkingDirectory></Exec>
            <ComHandler><ClassId>{1}</ClassId></ComHandler>
          </Actions>
        </Task>
        """;

    public TasksTests() => Texts.Language = "en";

    internal static TaskEntry Made(string name, string folder = "", TaskRunState state = TaskRunState.Ready, int result = 0, DateTime? lastRun = null,
        DateTime? nextRun = null, string description = "", string program = "program.exe") =>
        new($@"{folder}\{name}", state, lastRun, result, nextRun, description, "Someone", "SYSTEM", true,
            [new TaskTrigger(TriggerKind.Daily) { Start = new DateTime(2026, 3, 2, 4, 30, 0) }], [new TaskAction(true, program)], "<Task />");

    internal static IReadOnlyList<TaskEntry> Several()
    {
        var night = new DateTime(2026, 12, 24, 3, 0, 0);
        return
        [
            Made("Backup", "", TaskRunState.Ready, 2, night, night.AddDays(1), "Copies the documents to the other disk.", @"C:\Program Files\Backup\backup.exe") with
            {
                Triggers = TaskDefinition.Triggers(XDocument.Parse(Definition)), Actions = TaskDefinition.Actions(XDocument.Parse(Definition), id => "Class " + id),
            },
            Made("Update", @"\Vendor", TaskRunState.Running, 0x41301, night.AddHours(5), night.AddDays(3)),
            Made("Old job", @"\Vendor", TaskRunState.Disabled, unchecked((int)0x80070002), night.AddYears(-1)),
            Made("ScheduledDefrag", @"\Microsoft\Windows\Defrag", TaskRunState.Ready, 0, night.AddDays(-6)),
            Made("Never", @"\Microsoft\Windows\Defrag", TaskRunState.Ready, 0x41303),
            Made("Office", @"\Microsoft\Office", TaskRunState.Ready, 0, night.AddDays(-1)),
        ];
    }

    [Fact]
    public void Every_kind_of_trigger_in_a_task_s_XML_is_told_in_words()
    {
        string time = new DateTime(2026, 3, 2, 4, 30, 0).ToString("t");
        var words = TaskDefinition.Triggers(XDocument.Parse(Definition)).Select(TaskWords.Trigger).ToList();

        Assert.Equal(new[]
        {
            $"Once, {new DateTime(2026, 3, 2, 4, 30, 0):g}, then every 15 min for 1 d",
            $"Every day at {time}, switched off",
            $"Every 2 weeks on Monday, Friday at {time}",
            $"On day 1, last of January, July at {time}",
            $"On Tuesday in week 2 of every month at {time}",
            @"When PC\Someone signs in, after a wait of 1 min 30 s",
            "When this event is logged: System: *[System[EventID=1]]",
            "When the PC is unlocked",
            "On a signal inside Windows",
            "Another kind of trigger: SomethingNew",
            "In Windows' automatic maintenance, every 7 d",
        }, words);
    }

    [Fact]
    public void A_task_s_actions_are_told_with_their_arguments_and_folder() =>
        Assert.Equal(new[] { @"copy.exe /all, in the folder D:\Work", "Class {1}" },
            TaskDefinition.Actions(XDocument.Parse(Definition), id => "Class " + id).Select(TaskWords.Action));

    [Theory]
    [InlineData(0, false)]
    [InlineData(0x41301, false)]                    // running now
    [InlineData(0x41303, false)]                    // never run
    [InlineData(unchecked((int)0x80070002), true)]  // Windows' error 2
    [InlineData(1067, true)]                        // the program's own number
    public void Only_a_real_error_counts_as_failed(int result, bool failed) => Assert.Equal(failed, Made("x", result: result).Failed);

    [Fact]
    public void The_tasks_of_this_PC_are_read_without_rights_and_each_can_be_told_in_words()
    {
        var tasks = TaskReader.Read();

        Assert.NotEmpty(tasks);
        Assert.Contains(tasks, t => TaskFilter.IsWindowsOwn(t) && t.Description.Length > 0 && !t.Description.StartsWith("$("));   // the text out of the .dll
        Assert.All(tasks, t => Assert.NotEmpty(TasksPage.DetailsText(t)));
    }

    [Fact]
    public Task The_list_is_narrowed_by_words_state_and_Windows_own_and_keeps_the_picked_task() => UiThread.Run(async () =>
    {
        var page = new TasksPage(false, Several);
        await page.LoadAsync();
        Assert.Equal(new[] { "Backup", "Never", "Office", "Old job", "ScheduledDefrag", "Update" }, page.Shown.Select(t => t.Name));
        page.List.SelectedIndex = 0;

        PageActions.Click(page.FailedButton);
        Assert.Equal(new[] { "Backup", "Old job" }, page.Shown.Select(t => t.Name));
        Assert.Equal("Backup", page.Picked?.Name);

        PageActions.Click(page.AllButton);
        page.HideWindowsToggle.IsChecked = true;
        PageActions.Click(page.HideWindowsToggle);
        Assert.Equal(new[] { "Backup", "Office", "Old job", "Update" }, page.Shown.Select(t => t.Name));   // Microsoft's Office is not Windows

        page.SearchBox.Text = "vendor";
        Assert.Equal(new[] { "Old job", "Update" }, page.Shown.Select(t => t.Name));
        Assert.Equal("2 of 6 tasks shown", page.Status.Text);
    });

    [Fact]
    public Task A_click_on_a_heading_sorts_and_a_second_click_turns_the_order_round() => UiThread.Run(async () =>
    {
        var page = new TasksPage(false, Several);
        await page.LoadAsync();

        PageActions.Click(page.NextRunHeading);
        Assert.Equal(new[] { "Backup", "Update" }, page.Shown.Take(2).Select(t => t.Name));   // the ones with a next run come first

        PageActions.Click(page.LastRunHeading);
        PageActions.Click(page.LastRunHeading);
        Assert.Equal(new[] { "Update", "Backup", "Office" }, page.Shown.Take(3).Select(t => t.Name));
        Assert.Equal("Last run ▼", page.LastRunHeading.Content);
        Assert.Equal("Next run", page.NextRunHeading.Content);
    });

    [Fact]
    public Task The_list_is_saved_as_shown_and_a_task_as_XML_that_can_be_read_back() => UiThread.Run(async () =>
    {
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            const string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task>ø</Task>";
            var page = new TasksPage(false, () => [Made("One", description: "with, a comma") with { Xml = xml }, Made("Two")]);
            await page.LoadAsync();
            page.List.SelectedIndex = 0;
            page.SearchBox.Text = "comma";
            string list = Path.Combine(folder, "list.csv"), task = Path.Combine(folder, "task.xml");

            await page.SaveListAsync(list);
            await page.ExportAsync(task);

            string[] lines = File.ReadAllLines(list, Encoding.UTF8);
            Assert.Equal(2, lines.Length);
            Assert.EndsWith(",\"with, a comma\"", lines[1]);
            Assert.Equal("ø", XDocument.Load(task).Root!.Value);

            await page.SaveListAsync(Path.Combine(folder, "missing", "list.csv"));
            Assert.StartsWith("Could not save", page.Status.Text);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    });

    [Fact]
    public Task A_refused_read_is_said_and_the_old_list_stays() => UiThread.Run(async () =>
    {
        bool refuse = false;
        var page = new TasksPage(false, () => refuse ? throw new InvalidOperationException("the service is off") : Several());
        await page.LoadAsync();
        refuse = true;

        await page.LoadAsync();

        Assert.Equal("Could not read the tasks: the service is off", page.Status.Text);
        Assert.Equal(6, page.Shown.Count);
    });

    // ---- the changes: nothing here asks Windows anything; Elevate gives made-up answers and records the scripts ----

    private sealed class Changes : IDisposable
    {
        public readonly string Folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        public readonly List<string> Scripts = [];
        public int Reads, Answer;
        public string? Chosen;
        public TasksPage Page = null!;

        public Changes(Func<IReadOnlyList<TaskEntry>>? tasks = null)
        {
            Directory.CreateDirectory(Folder);
            EventsPage.StagingParent = System.IO.Path.GetTempPath();
            Page = new TasksPage(false, () => { Reads++; return (tasks ?? Several)(); })
            {
                Elevate = script =>
                {
                    Scripts.Add(script);
                    // "show all tasks": Windows' PowerShell, made up, leaves the copy where the real script would, for the page to move out
                    if (Answer == 0 && script.Contains("WriteStartElement('Tasks')"))
                    {
                        string staging = EventsPage.StagingFolder(DataOf(script)[0]);
                        Directory.CreateDirectory(staging);
                        File.WriteAllText(Path.Combine(staging, "tasks.xml"), "");
                    }
                    return Task.FromResult(Answer);
                },
                Settings = new SpokeSettings(Path.Combine(Folder, "settings.json")),
                AskFolder = () => Chosen,
                CopyFolder = Path.Combine(Folder, "copy"),
            };
        }

        public async Task Pick(string name)
        {
            await Page.LoadAsync();
            Page.List.SelectedItem = Page.List.Items.OfType<object>().First(r => r.ToString()!.StartsWith(name + ","));
        }

        public static IReadOnlyList<string> DataOf(string script) =>
            Regex.Matches(script, @"\(& \$d '([A-Za-z0-9+/=]*)'\)").Select(m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))).ToList();

        public void Dispose() => Directory.Delete(Folder, true);
    }

    [Fact]
    public Task The_buttons_follow_the_state_of_the_picked_task() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        await c.Pick("Backup");   // Ready
        Assert.Equal([true, false, true, false, true], Enabled(c.Page));
        await c.Pick("Update");   // Running
        Assert.Equal([false, true, true, false, true], Enabled(c.Page));
        await c.Pick("Old job");   // Disabled
        Assert.Equal([false, false, false, true, true], Enabled(c.Page));
    });

    private static bool[] Enabled(TasksPage p) => [p.RunNowButton.IsEnabled, p.EndButton.IsEnabled, p.DisableButton.IsEnabled, p.EnableButton.IsEnabled, p.DeleteButton.IsEnabled];

    [Fact]
    public Task Run_now_asks_first_and_runs_the_one_task_when_told_to() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        await c.Pick("Backup");
        PageActions.Click(c.Page.RunNowButton);
        Assert.Empty(c.Scripts);
        Assert.Contains("copy.exe /all", c.Page.Strip.Text);   // the program is shown before anything is asked of Windows

        PageActions.Click(c.Page.Strip.ShownButtons[0]);
        await c.Page.Changed;

        Assert.Equal([@"\Backup"], Changes.DataOf(Assert.Single(c.Scripts)));
        Assert.Equal("Started Backup.", c.Page.Status.Text);
        Assert.Equal(2, c.Reads);   // read again after the change
    });

    [Fact]
    public Task Disable_asks_only_for_a_task_in_Microsofts_own_folder_and_enable_never() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        await c.Pick("Office");   // \Microsoft\Office
        PageActions.Click(c.Page.DisableButton);
        Assert.Empty(c.Scripts);
        Assert.Contains("Microsoft's own", c.Page.Strip.Text);
        PageActions.Click(c.Page.Strip.ShownButtons[1]);   // Cancel
        Assert.Empty(c.Scripts);

        await c.Pick("Update");
        PageActions.Click(c.Page.DisableButton);
        await c.Page.Changed;
        Assert.Equal([@"\Vendor\Update"], Changes.DataOf(Assert.Single(c.Scripts)));
        Assert.Contains("$false", c.Scripts[0]);
        Assert.Equal("Update is disabled: no trigger starts it.", c.Page.Status.Text);

        await c.Pick("Old job");
        PageActions.Click(c.Page.EnableButton);
        await c.Page.Changed;
        Assert.Contains("$true", c.Scripts[1]);
    });

    [Fact]
    public Task Answering_No_to_Windows_changes_and_reads_nothing_and_a_refusal_is_said_in_words() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        await c.Pick("Update");
        c.Answer = 1223;
        PageActions.Click(c.Page.DisableButton);
        await c.Page.Changed;
        Assert.Equal("You answered No to Windows' question. Nothing was changed.", c.Page.Status.Text);
        Assert.Equal(1, c.Reads);

        c.Answer = 2;
        PageActions.Click(c.Page.DisableButton);
        await c.Page.Changed;
        Assert.Equal("Update is not there any more. Refresh the list.", c.Page.Status.Text);

        c.Answer = unchecked((int)0x80041326);
        PageActions.Click(c.Page.DisableButton);
        await c.Page.Changed;
        Assert.Equal("Task Scheduler will not run Update while it is disabled. Enable it first.", c.Page.Status.Text);
        Assert.Equal(1, c.Reads);
    });

    [Fact]
    public Task Delete_saves_the_task_as_XML_first_and_deletes_only_when_that_worked() => UiThread.Run(async () =>
    {
        const string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task>ø</Task>";
        using var c = new Changes(() => [Made("Old job", @"\Vendor") with { Xml = xml }, Made("Other")]);
        await c.Pick("Old job");

        PageActions.Click(c.Page.DeleteButton);   // no folder chosen yet: it asks for one, and nothing is deleted
        Assert.Contains("Choose a folder", c.Page.Strip.Text);
        c.Chosen = null;
        PageActions.Click(c.Page.Strip.ShownButtons[0]);
        await c.Page.Changed;
        Assert.Contains("Choose a folder", c.Page.Strip.Text);   // the box was closed without a folder: still asking

        c.Chosen = Path.Combine(c.Folder, "copies");
        Directory.CreateDirectory(c.Chosen);
        PageActions.Click(c.Page.Strip.ShownButtons[0]);
        Assert.Equal(c.Chosen, c.Page.Settings.TaskBackupFolder);
        Assert.Equal(c.Chosen, new SpokeSettings(Path.Combine(c.Folder, "settings.json")).TaskBackupFolder);   // kept for the next run
        Assert.Contains(c.Chosen, c.Page.Strip.Text);
        Assert.Empty(c.Scripts);

        // the folder disappears between the question and the answer: the copy cannot be saved, so the task is not deleted
        Directory.Delete(c.Chosen);
        PageActions.Click(c.Page.Strip.ShownButtons[0]);
        await c.Page.Changed;
        Assert.Empty(c.Scripts);
        Assert.StartsWith("Could not save a copy of Old job", c.Page.Strip.Text);

        Directory.CreateDirectory(c.Chosen);
        PageActions.Click(c.Page.DeleteButton);
        PageActions.Click(c.Page.Strip.ShownButtons[0]);
        await c.Page.Changed;
        string copy = Assert.Single(Directory.GetFiles(c.Chosen));
        Assert.Equal("ø", XDocument.Load(copy).Root!.Value);
        Assert.StartsWith("Vendor-Old job-", Path.GetFileName(copy));
        Assert.Equal([@"\Vendor\Old job"], Changes.DataOf(Assert.Single(c.Scripts)));
        Assert.Equal($"Deleted Old job. A copy is in {copy}.", c.Page.Status.Text);

        // Windows answered No: the task stays, and so the copy that was made for the delete goes
        c.Answer = 1223;
        PageActions.Click(c.Page.DeleteButton);
        PageActions.Click(c.Page.Strip.ShownButtons[0]);
        await c.Page.Changed;
        Assert.Equal(copy, Assert.Single(Directory.GetFiles(c.Chosen)));

        // the task has changed since the list was read: it stays too, and the copy of the old one goes
        c.Answer = RightsOutcomes.TaskChanged;
        PageActions.Click(c.Page.DeleteButton);
        PageActions.Click(c.Page.Strip.ShownButtons[0]);
        await c.Page.Changed;
        Assert.Equal(copy, Assert.Single(Directory.GetFiles(c.Chosen)));
        Assert.StartsWith("Old job has changed since the list was read", c.Page.Status.Text);

        // Windows refused for another reason: whether the task is still there is not known, so the copy stays
        c.Answer = 5;
        PageActions.Click(c.Page.DeleteButton);
        PageActions.Click(c.Page.Strip.ShownButtons[0]);
        await c.Page.Changed;
        Assert.Equal(2, Directory.GetFiles(c.Chosen).Length);
    });

    [Fact]
    public Task Show_all_tasks_lists_them_from_a_copy_and_Refresh_asks_again() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        var hidden = Made("Hidden one", @"\Microsoft\Windows\Secret", TaskRunState.Ready);
        c.Page.ReadCopy = _ => [.. Several(), hidden];
        await c.Page.LoadAsync();

        c.Answer = 1223;
        PageActions.Click(c.Page.ShowAllButton);
        await Until(() => c.Scripts.Count == 1);
        Assert.Equal(6, c.Page.Shown.Count);   // answered No: the list stays

        c.Answer = 0;
        PageActions.Click(c.Page.ShowAllButton);
        await Until(() => c.Page.Shown.Count == 7);
        Assert.Equal(2, c.Scripts.Count);
        Assert.StartsWith("7 tasks", c.Page.Status.Text);
        Assert.Equal("Show only what Windows lists for me", c.Page.ShowAllText.Text);
        Assert.True(c.Page.ShowAllButton.IsEnabled);
        Assert.Empty(Directory.GetFiles(c.Page.CopyFolder));   // the copy is not kept

        c.Page.List.SelectedItem = c.Page.List.Items.OfType<object>().First(r => r.ToString()!.StartsWith("Update,"));
        await c.Page.LoadAsync();   // what Refresh does
        Assert.Equal(3, c.Scripts.Count);

        // a change while all are shown does not ask Windows for the list again
        PageActions.Click(c.Page.DisableButton);
        await c.Page.Changed;
        Assert.Equal(4, c.Scripts.Count);
        Assert.Equal(7, c.Page.Shown.Count);
        Assert.Equal(TaskRunState.Disabled, c.Page.Shown.Single(t => t.Name == "Update").State);

        PageActions.Click(c.Page.ShowAllButton);   // back to what Windows lists
        await Until(() => c.Page.Shown.Count == 6);
        Assert.Equal(4, c.Scripts.Count);
    });

    [Fact]
    public Task A_copy_that_cannot_be_read_leaves_the_list_and_the_buttons_as_they_were() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        c.Page.ReadCopy = _ => throw new IndexOutOfRangeException("cut off");
        await c.Page.LoadAsync();

        PageActions.Click(c.Page.ShowAllButton);
        await Until(() => c.Scripts.Count == 1 && c.Page.ShowAllButton.IsEnabled);

        Assert.Contains("cut off", c.Page.Status.Text);
        Assert.Equal(6, c.Page.Shown.Count);
        Assert.Empty(Directory.GetFiles(c.Page.CopyFolder));
    });

    [Fact]
    public void A_task_whose_XML_is_odd_stays_in_the_list_with_all_the_others()
    {
        string file = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N") + ".xml");
        string good = TaskXml.Make(FormOf(), Me, new DateTime(2026, 12, 25));
        XElement Copied(string path, string xml) => new("T", new[] { path, "3", "2026-12-25T04:30:00", "0", "2026-12-26T04:30:00", "", "", "SYSTEM", "0", xml }.Select(v => new XElement("v", v)));
        new XDocument(new XElement("Tasks", Copied(@"\Cut off", "<Task"), Copied(@"\Odd date", good.Replace("2026-12-25T04:30:00", "half past four")), Copied(@"\Good", good))).Save(file);
        try
        {
            var tasks = TaskReader.ReadCopy(file);

            Assert.Equal([@"\Cut off", @"\Odd date", @"\Good"], tasks.Select(t => t.Path));
            Assert.Equal(TriggerKind.Daily, tasks[2].Triggers.Single().Kind);
            Assert.StartsWith("? ", tasks[0].Actions.Single().What);   // what was wrong is said where the program would be
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public Task A_question_that_was_left_open_goes_when_another_change_starts() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        await c.Pick("Update");
        PageActions.Click(c.Page.RunNowButton.IsEnabled ? c.Page.RunNowButton : c.Page.EndButton);
        Assert.True(c.Page.Strip.IsOpen);
        var answer = new TaskCompletionSource<int>();
        c.Page.Elevate = _ => answer.Task;

        PageActions.Click(c.Page.DisableButton);

        Assert.False(c.Page.Strip.IsOpen);
        answer.SetResult(0);
        await c.Page.Changed;
    });

    [Fact]
    public Task A_copy_folder_that_cannot_be_made_is_said_and_Windows_is_not_asked() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        string blocker = Path.Combine(c.Folder, "a-file");
        File.WriteAllText(blocker, "a file where a folder is needed");
        c.Page.CopyFolder = Path.Combine(blocker, "copy");
        await c.Page.LoadAsync();

        await c.Page.ShowAllAsync();

        Assert.Empty(c.Scripts);
        Assert.StartsWith("Could not make a folder for the copy: ", c.Page.Status.Text);
        Assert.True(c.Page.ShowAllButton.IsEnabled);
        Assert.Equal(6, c.Page.Shown.Count);
    });

    [Fact]
    public void A_settings_file_that_cannot_be_written_still_keeps_the_folder_for_this_run()
    {
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string blocker = Path.Combine(folder, "a-file");
            File.WriteAllText(blocker, "a file where a folder is needed");
            var settings = new SpokeSettings(Path.Combine(blocker, "settings.json"));

            settings.TaskBackupFolder = folder;

            Assert.Equal(folder, settings.TaskBackupFolder);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Two_windows_that_are_open_together_do_not_undo_each_others_settings()
    {
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            string file = Path.Combine(folder, "settings.json");
            var plain = new SpokeSettings(file);
            var admin = new SpokeSettings(file);

            plain.TaskBackupFolder = "a";
            admin.RegistryBackupFolder = "b";
            plain.RegistryFavourites = ["c"];

            Assert.Equal(("a", "b", "c"), (admin.TaskBackupFolder, plain.RegistryBackupFolder, admin.RegistryFavourites.Single()));
            Assert.Single(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    // ---- make, edit and import ----

    private static readonly TaskUser Me = new(@"PC\me", "S-1-5-21-1-2-3-1001");

    private static TaskForm FormOf(FormTrigger when = FormTrigger.Daily, bool system = false, params DayOfWeek[] days) =>
        new(@"\Tools", "Nightly", @"C:\Tools\run.exe", "/quiet", @"C:\Tools", system, when, new TimeOnly(4, 30), days);

    private static TaskEntry EntryOf(string xml)
    {
        var document = XDocument.Parse(xml);
        return Made("Nightly", @"\Tools") with { Triggers = TaskDefinition.Triggers(document), Actions = TaskDefinition.Actions(document, id => id), Xml = xml };
    }

    private static string Inflated(string script)
    {
        var packed = Convert.FromBase64String(Regex.Match(script, @"\(& \$z '([A-Za-z0-9+/=]*)'\)").Groups[1].Value);
        using var inflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
        using var reader = new StreamReader(inflate, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    [Fact]
    public void A_task_the_form_made_reads_back_into_the_form()
    {
        foreach (var form in new[]
                 {
                     FormOf(), FormOf(FormTrigger.Weekly, false, DayOfWeek.Monday, DayOfWeek.Friday), FormOf(FormTrigger.Logon),
                     FormOf(FormTrigger.Boot, true), FormOf(FormTrigger.None),
                 })
        {
            var (fit, read) = TaskXml.Read(EntryOf(TaskXml.Make(form, Me, new DateTime(2026, 12, 25))), Me);

            Assert.Equal(TaskFit.Fits, fit);
            var timed = form.When is FormTrigger.Daily or FormTrigger.Weekly;   // the time means nothing for the others
            Assert.Equal(form.Days, read!.Days);
            Assert.Equal(form with { Days = [], At = timed ? form.At : default }, read with { Days = [] });
        }
    }

    [Fact]
    public void A_weekly_task_as_Windows_writes_it_fits_the_form_and_keeps_its_time_to_the_second()
    {
        // Windows writes a weekly task back with WeeksInterval before DaysOfWeek, and its own wizard puts seconds in the time
        const string windows = """
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><CalendarTrigger><StartBoundary>2026-11-17T09:10:18</StartBoundary>
                <ScheduleByWeek><WeeksInterval>1</WeeksInterval><DaysOfWeek><Monday /><Friday /></DaysOfWeek></ScheduleByWeek></CalendarTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>S-1-5-21-1-2-3-1001</UserId><LogonType>InteractiveToken</LogonType></Principal></Principals>
              <Actions Context="Author"><Exec><Command>C:\Tools\run.exe</Command></Exec></Actions>
            </Task>
            """;

        var (fit, form) = TaskXml.Read(EntryOf(windows), Me);

        Assert.Equal(TaskFit.Fits, fit);
        Assert.Equal(new TimeOnly(9, 10, 18), form!.At);
        Assert.Contains("<StartBoundary>2026-11-17T09:10:18</StartBoundary>", TaskXml.Edit(windows, form, new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void Editing_changes_the_program_and_the_trigger_and_nothing_else()
    {
        var document = XDocument.Parse(TaskXml.Make(FormOf(), Me, new DateTime(2026, 12, 25)));
        XNamespace ns = document.Root!.Name.Namespace;
        document.Root.AddFirst(new XElement(ns + "RegistrationInfo", new XElement(ns + "Description", "keep me")));

        string edited = TaskXml.Edit(document.ToString(), FormOf(FormTrigger.Weekly, false, DayOfWeek.Sunday) with { Program = "other.exe", Arguments = "" }, new DateTime(2027, 1, 1));

        Assert.Contains("keep me", edited);
        Assert.Contains("DisallowStartIfOnBatteries", edited);
        Assert.Contains("<Command>other.exe</Command>", edited);
        Assert.DoesNotContain("/quiet", edited);
        Assert.Contains("<Sunday />", edited);
        Assert.DoesNotContain("ScheduleByDay", edited);
        Assert.Contains("2026-12-25T04:30:00", edited);   // the day the task started stays
    }

    [Fact]
    public void A_task_with_more_than_the_form_holds_is_refused_not_cut()
    {
        string good = TaskXml.Make(FormOf(), Me, new DateTime(2026, 12, 25));
        TaskFit Fit(string xml, string path = @"\Tools\Nightly") => TaskXml.Read(EntryOf(xml) with { Path = path }, Me).Fit;

        Assert.Equal(TaskFit.Fits, Fit(good));
        Assert.Equal(TaskFit.MicrosoftFolder, Fit(good, @"\Microsoft\Windows\Nightly"));
        Assert.Equal(TaskFit.Trigger, Fit(good.Replace("</CalendarTrigger>", "<Repetition><Interval>PT1H</Interval></Repetition></CalendarTrigger>")));
        Assert.Equal(TaskFit.Trigger, Fit(good.Replace("</CalendarTrigger>", "<RandomDelay>PT1H</RandomDelay></CalendarTrigger>")));   // not in the page's own reading
        Assert.Equal(TaskFit.Trigger, Fit(good.Replace("</CalendarTrigger>", "</CalendarTrigger><BootTrigger />")));
        Assert.Equal(TaskFit.NotOneProgram, Fit(good.Replace("</Exec>", "</Exec><Exec><Command>b.exe</Command></Exec>")));
        Assert.Equal(TaskFit.Account, Fit(good.Replace(@"PC\me", @"PC\other")));
        Assert.Equal(TaskFit.Account, Fit(good.Replace("InteractiveToken", "Password")));
    }

    [Fact]
    public void The_register_script_carries_the_whole_task_in_one_question_and_a_bigger_one_is_refused()
    {
        string xml = TaskXml.Make(FormOf(FormTrigger.Weekly, false, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Friday), Me, new DateTime(2026, 12, 25));
        string script = RightsScripts.RegisterTask(@"\Tools\Nightly", xml, null, Me.Name, 3);
        Assert.True(RightsScripts.CommandLine(script).Length <= RightsScripts.MaxCommandLine, script.Length.ToString());
        Assert.Equal(xml, Inflated(script));

        // Windows' own PowerShell, with no rights and nothing changed, turns the data back into the same text
        string packed = Regex.Match(script, @"\(& \$z '([A-Za-z0-9+/=]*)'\)").Groups[1].Value;
        string probe = RightsScripts.Inflater + "$x=(& $z '" + packed + "');if($x -ceq [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" +
                       Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)) + "'))){exit 0}else{exit 3}";
        var info = new ProcessStartInfo(Elevation.PowerShell) { CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-Command", probe }) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);

        var huge = FormOf() with { Arguments = Convert.ToBase64String(RandomNumberGenerator.GetBytes(6000)) };
        Assert.Throws<RightsTooBigException>(() =>
            RightsScripts.CommandLine(RightsScripts.RegisterTask(@"\Tools\Nightly", TaskXml.Make(huge, Me, new DateTime(2026, 12, 25)), null, Me.Name, 3)));
    }

    [Fact]
    public Task A_new_task_is_made_from_the_form_after_the_page_says_what_it_runs() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        c.Page.User = Me;
        await c.Page.LoadAsync();
        var form = c.Page.Form;

        PageActions.Click(c.Page.NewButton);
        Assert.True(form.IsOpen);
        Assert.False(c.Page.Details.IsVisible);
        form.NameBox.Text = "Nightly";
        form.FolderBox.Text = @"\Tools";
        form.ProgramBox.Text = @"C:\Tools\run.exe";
        form.ArgumentsBox.Text = "/quiet";
        form.WhenBox.SelectedIndex = 1;   // every week
        form.TimeBox.Text = "04:30";

        PageActions.Click(form.SaveButton);   // no day picked
        Assert.Equal("Pick at least one day.", c.Page.Status.Text);
        Assert.False(c.Page.AskStrip.IsOpen);

        form.ArgumentsBox.Text = "/quiet\u0001";   // XML cannot hold it: said, not an exception that ends the program
        PageActions.Click(form.SaveButton);
        Assert.Contains("control characters", c.Page.Status.Text);
        form.ArgumentsBox.Text = "/quiet";

        form.Day(DayOfWeek.Monday).IsChecked = true;
        PageActions.Click(form.SaveButton);
        Assert.Empty(c.Scripts);
        Assert.Contains(@"C:\Tools\run.exe /quiet", c.Page.AskStrip.Text);
        Assert.Contains("as you", c.Page.AskStrip.Text);

        c.Answer = 183;   // a task of that name is there: nothing is written over, and what was typed stays
        PageActions.Click(c.Page.AskStrip.ShownButtons[0]);
        await c.Page.Changed;
        Assert.True(form.IsOpen);
        Assert.Contains("already", c.Page.Status.Text);

        c.Answer = 0;
        PageActions.Click(form.SaveButton);
        PageActions.Click(c.Page.AskStrip.ShownButtons[0]);
        await c.Page.Changed;

        Assert.False(form.IsOpen);
        Assert.Equal(@"Made \Tools\Nightly.", c.Page.Status.Text);
        Assert.Equal([@"\Tools\Nightly", @"PC\me"], Changes.DataOf(c.Scripts[1]));
        Assert.Contains(",2,", c.Scripts[1]);   // make: never write over a task
        string xml = Inflated(c.Scripts[1]);
        Assert.Contains(@"<Command>C:\Tools\run.exe</Command>", xml);
        Assert.Contains("<Monday />", xml);
        Assert.Equal(2, c.Reads);
    });

    [Fact]
    public Task A_task_is_edited_when_it_fits_the_form_and_otherwise_the_page_says_why() => UiThread.Run(async () =>
    {
        var document = XDocument.Parse(TaskXml.Make(FormOf(), Me, new DateTime(2026, 12, 25)));
        XNamespace ns = document.Root!.Name.Namespace;
        document.Root.AddFirst(new XElement(ns + "RegistrationInfo", new XElement(ns + "Description", "keep me")));
        string fits = document.ToString();
        string repeats = fits.Replace("</CalendarTrigger>", "<Repetition><Interval>PT1H</Interval></Repetition></CalendarTrigger>");
        using var c = new Changes(() => [EntryOf(fits), EntryOf(repeats) with { Path = @"\Tools\Hourly" }, Made("Office", @"\Microsoft\Office")]);
        c.Page.User = Me;
        string? opened = null;
        c.Page.OpenTool = tool => opened = tool;

        await c.Pick("Hourly");
        PageActions.Click(c.Page.EditButton);
        Assert.False(c.Page.Form.IsOpen);
        Assert.Contains("does not have", c.Page.AskStrip.Text);
        PageActions.Click(c.Page.AskStrip.ShownButtons[0]);   // Windows' own tool
        Assert.NotNull(opened);

        await c.Pick("Office");
        PageActions.Click(c.Page.EditButton);
        Assert.Contains("Microsoft's own", c.Page.AskStrip.Text);

        await c.Pick("Nightly");
        PageActions.Click(c.Page.EditButton);
        var form = c.Page.Form;
        Assert.True(form.IsOpen);
        Assert.False(form.NameBox.IsEnabled);
        Assert.Equal(@"C:\Tools\run.exe", form.ProgramBox.Text);
        form.ProgramBox.Text = @"C:\Tools\other.exe";
        PageActions.Click(form.SaveButton);
        PageActions.Click(c.Page.AskStrip.ShownButtons[0]);
        await c.Page.Changed;

        Assert.False(form.IsOpen);
        Assert.Equal([@"\Tools\Nightly", @"PC\me"], Changes.DataOf(Assert.Single(c.Scripts)));
        Assert.Contains(",4,", c.Scripts[0]);   // edit: replaces the task that is there
        string xml = Inflated(c.Scripts[0]);
        Assert.Contains("other.exe", xml);
        Assert.Contains("keep me", xml);
    });

    [Fact]
    public Task A_task_file_is_shown_before_it_is_imported_and_one_that_is_not_a_task_is_said_so() => UiThread.Run(async () =>
    {
        using var c = new Changes();
        c.Page.User = Me;
        await c.Page.LoadAsync();
        string file = Path.Combine(c.Folder, "Cleanup.xml");
        c.Page.AskImportFile = () => file;

        File.WriteAllText(file, TaskXml.Make(FormOf(FormTrigger.Boot, true), Me, new DateTime(2026, 12, 25)), Encoding.Unicode);
        PageActions.Click(c.Page.ImportButton);
        Assert.Empty(c.Scripts);
        Assert.Contains(@"C:\Tools\run.exe /quiet", c.Page.AskStrip.Text);
        Assert.Contains("the system (SYSTEM)", c.Page.AskStrip.Text);
        PageActions.Click(c.Page.AskStrip.ShownButtons[0]);
        await c.Page.Changed;
        Assert.Equal([@"\Cleanup", "SYSTEM"], Changes.DataOf(Assert.Single(c.Scripts)));
        Assert.Contains(",5,", c.Scripts[0]);

        File.WriteAllText(file, "<!DOCTYPE x [<!ENTITY a 'b'>]><Task xmlns='http://schemas.microsoft.com/windows/2004/02/mit/task'>&a;</Task>");
        PageActions.Click(c.Page.ImportButton);
        Assert.Contains("not a task file", c.Page.Status.Text);
        File.WriteAllText(file, "<html />");
        PageActions.Click(c.Page.ImportButton);
        Assert.Contains("not a task file", c.Page.Status.Text);

        File.WriteAllText(file, TaskXml.Make(FormOf(), Me, new DateTime(2026, 12, 25)).Replace(@"PC\me", @"PC\other"));
        PageActions.Click(c.Page.ImportButton);
        Assert.Contains("another account", c.Page.AskStrip.Text);
        Assert.Single(c.Scripts);

        string mine = TaskXml.Make(FormOf(), Me, new DateTime(2026, 12, 25));
        File.WriteAllText(file, mine.Replace("<StartBoundary>2026-12-25T04:30:00", "<StartBoundary>half past four"));   // XML, but not a task Windows would take
        PageActions.Click(c.Page.ImportButton);
        Assert.Contains("not a task file", c.Page.Status.Text);

        File.WriteAllText(file, mine.Replace("LeastPrivilege", "HighestAvailable"));   // "as you" alone would hide that it never asks again
        PageActions.Click(c.Page.ImportButton);
        Assert.Contains("as you, with highest rights", c.Page.AskStrip.Text);
        Assert.Single(c.Scripts);
    });

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 200 && !done(); i++) await Task.Delay(25);
        Assert.True(done());
    }

    [Fact]
    public Task Every_control_has_a_name_in_both_languages() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            var page = new TasksPage(false, Several);
            await page.LoadAsync();
            Assert.Empty(PageActions.Unnamed(page));
        }
        Texts.Language = "en";
    });
}
