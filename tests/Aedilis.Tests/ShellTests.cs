using System.Windows.Automation;
using Aedilis.Engine;
using Aedilis.Engine.Services;
using Aedilis.Pages;

namespace Aedilis.Tests;

[Collection("UI")]
public class ShellTests
{
    public ShellTests() => Texts.Language = "en";

    private static ServicesPage MadeServices() => new(false, () =>
        [new ServiceEntry("Spooler", "Print Spooler", "", ServiceState.Running, StartKind.Automatic, "LocalSystem", @"%SystemRoot%\System32\spoolsv.exe", 4242, true, false, [])]);

    private static EventsPage MadeEvents() => new(false, FakeLog.Of(3).Open, () => []);

    private static IToolPage Made(AedilisPage page) => page switch
    {
        AedilisPage.Services => MadeServices(),
        AedilisPage.Events => MadeEvents(),
        AedilisPage.Tasks => new TasksPage(false, () => [TasksTests.Made("Backup")]),
        _ => new DevicesPage(false, () => [DevicesTests.Made("Keyboard")]),
    };

    [Fact]
    public Task A_page_is_made_and_read_the_first_time_it_is_shown_and_kept_after_that() => UiThread.Run(async () =>
    {
        var made = new List<AedilisPage>();
        using var shell = new ShellView(false, page => { made.Add(page); return Made(page); });

        await shell.ShowPageAsync(AedilisPage.Events);
        Assert.IsType<EventsPage>(shell.Shown);
        Assert.Equal("sel", shell.EventsTab.Tag);
        Assert.Null(shell.ServicesTab.Tag);
        Assert.Equal(3, ((EventsPage)shell.Shown!).Shown.Count);

        await shell.ShowPageAsync(AedilisPage.Services);
        var services = shell.Shown;
        Assert.Equal("sel", shell.ServicesTab.Tag);
        Assert.Single(((ServicesPage)services!).Shown);

        await shell.ShowPageAsync(AedilisPage.Events);
        await shell.ShowPageAsync(AedilisPage.Services);
        Assert.Same(services, shell.Shown);
        Assert.Equal(new[] { AedilisPage.Events, AedilisPage.Services }, made);

        PageActions.Click(shell.TasksTab);
        Assert.IsType<TasksPage>(shell.Shown);
        Assert.Equal("sel", shell.TasksTab.Tag);

        PageActions.Click(shell.DevicesTab);
        Assert.IsType<DevicesPage>(shell.Shown);
        Assert.Equal("sel", shell.DevicesTab.Tag);
    });

    [Fact]
    public Task The_tools_without_a_page_open_Windows_own_tool_and_leave_the_page_as_it_is() => UiThread.Run(async () =>
    {
        var opened = new List<string>();
        using var shell = new ShellView(false, Made) { OpenTool = opened.Add };
        await shell.ShowPageAsync(AedilisPage.Events);

        PageActions.Click(shell.RegistryButton);

        Assert.Equal(new[] { "regedit.exe" }, opened);
        Assert.Equal(AedilisPage.Events, shell.Current);
        Assert.IsType<EventsPage>(shell.Shown);
    });

    [Fact]
    public Task Every_control_of_the_strip_has_a_name_in_both_languages_and_a_tool_says_that_it_opens_Windows_own() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            using var shell = new ShellView(false, Made);
            await shell.ShowPageAsync(AedilisPage.Services);

            Assert.Empty(PageActions.Unnamed(shell));
            Assert.Equal(Texts.Say(Phrase.Registry), AutomationProperties.GetName(shell.RegistryButton));
            Assert.Equal(Texts.Say(Phrase.OpensWindowsTool), AutomationProperties.GetHelpText(shell.RegistryButton));
            Assert.Equal(Texts.Say(Phrase.Selected), AutomationProperties.GetItemStatus(shell.ServicesTab));
        }
        Texts.Language = "en";
    });

    [Theory]
    [InlineData("", AedilisPage.Services, null)]
    [InlineData("services", AedilisPage.Services, null)]
    [InlineData("events", AedilisPage.Events, null)]
    [InlineData("EVENTS", AedilisPage.Events, null)]
    [InlineData("tasks", AedilisPage.Tasks, null)]
    [InlineData("devices", AedilisPage.Devices, null)]
    [InlineData("a-page-that-does-not-exist", AedilisPage.Services, null)]
    [InlineData("--settings settings.json events", AedilisPage.Events, "settings.json")]
    [InlineData("events --settings", AedilisPage.Events, null)]
    public void The_page_and_Roda_s_settings_file_come_from_the_command_line(string line, AedilisPage page, string? settings)
    {
        var options = StartOptions.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        Assert.Equal(page, options.Page);
        Assert.Equal(settings, options.SettingsFile);
    }

    [Fact]
    public void A_page_s_name_is_turned_back_into_the_page_by_the_program_that_gets_it()
    {
        foreach (var page in Enum.GetValues<AedilisPage>()) Assert.Equal(page, StartOptions.PageNamed(StartOptions.NameOf(page)));
    }
}

public class SingleInstanceTests
{
    private static string Name() => "Spoke-Aedilis-test-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task The_first_program_is_the_window_and_a_second_one_hands_it_the_page_it_was_asked_for()
    {
        string name = Name();
        using var first = new SingleInstance(name);
        using var second = new SingleInstance(name);
        var heard = new TaskCompletionSource<string>();
        first.Listen(message => heard.TrySetResult(message));

        Assert.True(first.IsFirst);
        Assert.False(second.IsFirst);
        Assert.True(second.Send("events"));

        Assert.Equal("events", await heard.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Several_messages_in_a_row_all_arrive_in_order()
    {
        string name = Name();
        using var first = new SingleInstance(name);
        var heard = new List<string>();
        var three = new TaskCompletionSource();
        first.Listen(message =>
        {
            lock (heard)
            {
                heard.Add(message);
                if (heard.Count == 3) three.TrySetResult();
            }
        });

        foreach (string message in new[] { "services", "events", "services" }) Assert.True(first.Send(message));

        await three.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(new[] { "services", "events", "services" }, heard);
    }

    [Fact]
    public void With_nobody_listening_a_message_is_not_delivered_and_that_is_said()
    {
        using var alone = new SingleInstance(Name());

        Assert.False(alone.Send("events", waitMilliseconds: 200));
    }
}
