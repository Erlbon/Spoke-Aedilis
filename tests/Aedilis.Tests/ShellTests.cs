using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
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
        AedilisPage.Devices => new DevicesPage(false, () => [DevicesTests.Made("Keyboard")]),
        _ => new RegistryPage(false, RegistryTests.MadeUp()),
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

        PageActions.Click(shell.RegistryTab);
        Assert.IsType<RegistryPage>(shell.Shown);
        Assert.Equal("sel", shell.RegistryTab.Tag);
    });

    [Fact]
    public Task Every_control_of_the_strip_has_a_name_in_both_languages() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            using var shell = new ShellView(false, Made);
            await shell.ShowPageAsync(AedilisPage.Services);

            Assert.Empty(PageActions.Unnamed(shell));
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
    [InlineData("registry", AedilisPage.Registry, null)]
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

    [Theory]
    [InlineData(WindowsTools.Services)]
    [InlineData(WindowsTools.EventViewer)]
    [InlineData(WindowsTools.TaskScheduler)]
    [InlineData(WindowsTools.DeviceManager)]
    [InlineData(WindowsTools.RegistryEditor)]
    public void Windows_own_tools_are_started_from_where_Windows_keeps_them(string tool)
    {
        Assert.True(Path.IsPathFullyQualified(WindowsTools.PathOf(tool)));
        Assert.True(File.Exists(WindowsTools.PathOf(tool)));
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

    [Fact]
    public void A_message_to_a_window_that_is_stuck_is_not_delivered_and_that_is_said()
    {
        using var first = new SingleInstance(Name());
        using var stuck = new ManualResetEventSlim();
        first.Listen(_ => stuck.Wait());

        Assert.False(first.Send("events", waitMilliseconds: 500));
        stuck.Set();
    }

    [Fact]
    public void A_pipe_that_Windows_will_not_let_this_user_open_is_not_delivered_to_and_does_not_throw()
    {
        using var alone = new SingleInstance(Name());
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Deny));
        using var refusing = NamedPipeServerStreamAcl.Create(alone.PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.None, 0, 0, security);

        Assert.False(alone.Send("events", waitMilliseconds: 200));
    }

    [Fact]
    public async Task While_another_program_holds_the_pipe_the_first_one_keeps_trying_and_hears_once_it_is_free()
    {
        using var first = new SingleInstance(Name());
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Deny));
        var heard = new TaskCompletionSource<string>();
        using (NamedPipeServerStreamAcl.Create(first.PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, security))
        {
            first.Listen(message => heard.TrySetResult(message));
            await Task.Delay(300);
        }

        Assert.True(first.Send("events", waitMilliseconds: 5000));
        Assert.Equal("events", await heard.Task.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task A_program_with_administrator_rights_is_a_window_of_its_own_and_hears_only_its_own_messages()
    {
        string name = Name();
        using var plain = new SingleInstance(name, elevated: false);
        using var admin = new SingleInstance(name, elevated: true);
        using var plainSecond = new SingleInstance(name, elevated: false);
        using var adminSecond = new SingleInstance(name, elevated: true);
        var heardByPlain = new List<string>();
        var heardByAdmin = new TaskCompletionSource<string>();
        var heardByPlainFirst = new TaskCompletionSource<string>();
        plain.Listen(message => { lock (heardByPlain) heardByPlain.Add(message); heardByPlainFirst.TrySetResult(message); });
        admin.Listen(message => heardByAdmin.TrySetResult(message));

        Assert.True(plain.IsFirst);
        Assert.True(admin.IsFirst);
        Assert.False(plainSecond.IsFirst);
        Assert.False(adminSecond.IsFirst);
        Assert.True(adminSecond.Send("tasks"));

        Assert.Equal("tasks", await heardByAdmin.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(plainSecond.Send("events"));
        Assert.Equal("events", await heardByPlainFirst.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        lock (heardByPlain) Assert.Equal(new[] { "events" }, heardByPlain);
    }
}
