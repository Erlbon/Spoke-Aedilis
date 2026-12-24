using System.Text;
using System.Xml.Linq;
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
