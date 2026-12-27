using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Aedilis.Engine.Rights;
using Aedilis.Engine.Services;
using Aedilis.Pages;

namespace Aedilis.Tests;

[Collection("UI")]
public class ServicesPageTests
{
    public ServicesPageTests() => Texts.Language = "en";

    private static ServiceEntry Svc(string name, string display, ServiceState state, string description = "", params string[] needs) =>
        new(name, display, description, state, StartKind.Manual, "LocalSystem", @"%SystemRoot%\System32\svchost.exe", state == ServiceState.Running ? 4242 : 0, true, false, needs);

    // The print spooler needs RPC; Printer Extensions needs the spooler, and so does the fax service, which is stopped.
    private static IReadOnlyList<ServiceEntry> Made() =>
    [
        Svc("RpcSs", "Remote Procedure Call (RPC)", ServiceState.Running, "The endpoint mapper."),
        Svc("Spooler", "Print Spooler", ServiceState.Running, "Loads files to memory for later printing.", "RpcSs"),
        Svc("PrintNotify", "Printer Extensions and Notifications", ServiceState.Running, "", "Spooler"),
        Svc("Fax", "Fax", ServiceState.Stopped, "", "Spooler"),
        Svc("BITS", "Background Intelligent Transfer Service", ServiceState.Stopped),
    ];

    private static void Pick(ServicesPage page, string name) =>
        page.List.SelectedIndex = page.Shown.ToList().FindIndex(s => s.Name == name);

    [Fact]
    public Task The_list_holds_every_service_by_display_name_and_the_status_line_counts_them() => UiThread.Run(async () =>
    {
        var page = new ServicesPage(false, Made);

        await page.LoadAsync();

        Assert.Equal(new[] { "BITS", "Fax", "Spooler", "PrintNotify", "RpcSs" }, page.Shown.Select(s => s.Name));
        Assert.Equal(Texts.Say(Phrase.ServicesAll, 5, 3), page.Status.Text);
        Assert.False(page.Status.Waiting);
    });

    [Fact]
    public Task Made_without_made_up_data_the_page_lists_this_PCs_own_services() => UiThread.Run(async () =>
    {
        var page = new ServicesPage();

        await page.LoadAsync();

        Assert.Contains(page.Shown, s => s.Name.Equals("RpcSs", StringComparison.OrdinalIgnoreCase) && s.State == ServiceState.Running);
        Assert.False(page.Status.Waiting);
    });

    [Fact]
    public Task Searching_and_the_state_buttons_narrow_the_list_and_say_how_many_are_left() => UiThread.Run(async () =>
    {
        var page = new ServicesPage(false, Made);
        await page.LoadAsync();

        page.SearchBox.Text = "print";
        Assert.Equal(new[] { "Spooler", "PrintNotify" }, page.Shown.Select(s => s.Name));
        Assert.Equal(Texts.Say(Phrase.ServicesSome, 2, 5), page.Status.Text);

        page.SearchBox.Text = "nothing like this";
        Assert.Empty(page.Shown);
        Assert.Equal(System.Windows.Visibility.Visible, page.NoMatch.Visibility);

        page.SearchBox.Text = "";
        PageActions.Click(page.StoppedButton);
        Assert.Equal(new[] { "BITS", "Fax" }, page.Shown.Select(s => s.Name));
        PageActions.Click(page.RunningButton);
        Assert.Equal(new[] { "Spooler", "PrintNotify", "RpcSs" }, page.Shown.Select(s => s.Name));
    });

    [Fact]
    public Task The_details_name_what_a_service_needs_and_the_running_services_that_would_stop_with_it() => UiThread.Run(async () =>
    {
        var page = new ServicesPage(false, Made);
        await page.LoadAsync();

        Pick(page, "RpcSs");
        Assert.Equal(Texts.Say(Phrase.None), page.NeedsText.Text);
        // the print spooler and, through it, Printer Extensions; the fax service is stopped and would not be touched
        Assert.Equal(new[] { "Print Spooler", "Printer Extensions and Notifications" }, page.NeededByText.Text.Split(Environment.NewLine));

        Pick(page, "Spooler");
        Assert.Equal("Remote Procedure Call (RPC)", page.NeedsText.Text);
        Assert.Equal("Printer Extensions and Notifications", page.NeededByText.Text);

        Pick(page, "BITS");
        Assert.Equal(Texts.Say(Phrase.None), page.NeededByText.Text);
        Assert.Equal(System.Windows.Visibility.Collapsed, page.PickHint.Visibility);
    });

    [Fact]
    public Task A_picked_service_stays_picked_through_a_refresh_and_a_search_that_hides_it() => UiThread.Run(async () =>
    {
        var services = Made();
        var page = new ServicesPage(false, () => services);
        await page.LoadAsync();
        Pick(page, "Spooler");

        await page.LoadAsync();
        Assert.Equal("Spooler", page.Picked?.Name);

        page.SearchBox.Text = "fax";
        Assert.Null(page.Picked);
        Assert.Equal(System.Windows.Visibility.Visible, page.PickHint.Visibility);
    });

    [Fact]
    public Task A_list_that_cannot_be_read_says_what_Windows_said_and_keeps_the_old_list() => UiThread.Run(async () =>
    {
        bool refuse = false;
        var page = new ServicesPage(false, () => refuse ? throw new UnauthorizedAccessException("Access denied") : Made());
        await page.LoadAsync();

        refuse = true;
        await page.LoadAsync();

        Assert.Equal(Texts.Say(Phrase.CouldNotReadServices, "Access denied"), page.Status.Text);
        Assert.Equal(5, page.Shown.Count);
        Assert.True(NavigationCommands.Refresh.CanExecute(null, page));
    });

    [Fact]
    public Task Refresh_is_off_while_the_list_is_being_read() => UiThread.Run(async () =>
    {
        using var release = new ManualResetEventSlim();
        var page = new ServicesPage(false, () =>
        {
            release.Wait();
            return Made();
        });

        var loading = page.LoadAsync();
        Assert.False(NavigationCommands.Refresh.CanExecute(null, page));
        Assert.True(page.Status.Waiting);

        release.Set();
        await loading;
        Assert.True(NavigationCommands.Refresh.CanExecute(null, page));
    });

    [Fact]
    public Task Copy_hands_over_the_details_as_the_pane_shows_them_without_an_empty_description_line() => UiThread.Run(async () =>
    {
        var page = new ServicesPage(false, Made);
        await page.LoadAsync();

        string text = page.DetailsText(Made().Single(s => s.Name == "PrintNotify"));

        Assert.Equal(
            string.Join(Environment.NewLine,
                "Printer Extensions and Notifications (PrintNotify)",
                $"{Texts.Say(Phrase.ColStatus)}: {Texts.Say(Phrase.StateRunning)}",
                $"{Texts.Say(Phrase.ColStartupType)}: {Texts.Say(Phrase.StartManual)}",
                $"{Texts.Say(Phrase.Account)}: LocalSystem",
                $@"{Texts.Say(Phrase.Program)}: %SystemRoot%\System32\svchost.exe",
                $"{Texts.Say(Phrase.Needs)}: Print Spooler",
                $"{Texts.Say(Phrase.NeededBy)}: {Texts.Say(Phrase.None)}"),
            text);
    });

    /// <summary>Windows' question and PowerShell, made up: records every script it is given and answers with the exit codes given, the last one again and again.</summary>
    private sealed class MadeUpWindows(params int[] answers)
    {
        private int _next;

        public List<string> Scripts { get; } = [];

        public Task<int> Ask(string script)
        {
            Scripts.Add(script);
            return Task.FromResult(answers[Math.Min(_next++, answers.Length - 1)]);
        }
    }

    /// <summary>The service names a stop or restart script was given, in order, as the script holds them (base64 between quotes).</summary>
    private static string[] NamesIn(string script)
    {
        string list = Regex.Match(script, @"\$l=@\(@\((?<l>[^)]*)\)").Groups["l"].Value;
        return Regex.Matches(list, "'([^']*)'").Select(m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))).ToArray();
    }

    private static string[] Names(IEnumerable<Button> buttons) => buttons.Select(b => AutomationProperties.GetName(b)).ToArray();

    // a collection expression on the expected side is ambiguous for Assert.Equal on this compiler; this takes it
    private static void Same<T>(IEnumerable<T> expected, IEnumerable<T> actual) => Assert.Equal(expected, actual);

    [Fact]
    public Task The_change_buttons_fit_the_state_of_the_picked_service() => UiThread.Run(async () =>
    {
        // Printer Extensions is running but Windows would not let it be stopped
        var page = new ServicesPage(false, () => Made().Select(s => s.Name == "PrintNotify" ? s with { CanStop = false } : s).ToList());
        await page.LoadAsync();
        bool[] Buttons() => [page.StartButton.IsEnabled, page.StopButton.IsEnabled, page.RestartButton.IsEnabled, page.StartupButton.IsEnabled];

        Assert.Equal(Visibility.Collapsed, page.Actions.Visibility);
        Same([false, false, false, false], Buttons());

        Pick(page, "BITS");
        Assert.Equal(Visibility.Visible, page.Actions.Visibility);
        Same([true, false, false, true], Buttons());

        Pick(page, "Spooler");
        Same([false, true, true, true], Buttons());

        Pick(page, "PrintNotify");
        Same([false, false, false, true], Buttons());
    });

    [Fact]
    public Task Stopping_a_service_that_running_services_need_names_them_first_and_nothing_runs_until_it_is_confirmed() => UiThread.Run(async () =>
    {
        var windows = new MadeUpWindows(0);
        var page = new ServicesPage(false, Made) { Elevate = windows.Ask };
        await page.LoadAsync();
        Pick(page, "RpcSs");

        PageActions.Click(page.StopButton);

        Assert.Empty(windows.Scripts);
        Assert.Contains("Print Spooler", page.Strip.Text);
        Assert.Contains("Printer Extensions and Notifications", page.Strip.Text);
        Assert.DoesNotContain("Fax", page.Strip.Text);   // stopped already: not touched
        Same([Texts.Say(Phrase.StopAll, 3), Texts.Say(Phrase.Cancel)], Names(page.Strip.ShownButtons));

        PageActions.Click(page.Strip.ShownButtons[1]);
        await page.Changed;
        Assert.Empty(windows.Scripts);
        Assert.False(page.Strip.IsOpen);

        PageActions.Click(page.StopButton);
        PageActions.Click(page.Strip.ShownButtons[0]);
        await page.Changed;

        // each service before the one it needs, the picked one last
        Same(["PrintNotify", "Spooler", "RpcSs"], NamesIn(Assert.Single(windows.Scripts)));
        Assert.Equal(Texts.Say(Phrase.ServiceStopped, "Remote Procedure Call (RPC)"), page.Status.Text);
    });

    [Fact]
    public Task A_service_nothing_needs_is_stopped_at_once_and_the_page_waits_for_Windows_with_everything_else_off() => UiThread.Run(async () =>
    {
        var answer = new TaskCompletionSource<int>();
        var asked = new List<string>();
        var page = new ServicesPage(false, Made) { Elevate = script => { asked.Add(script); return answer.Task; } };
        await page.LoadAsync();
        Pick(page, "PrintNotify");
        PageActions.Click(page.StartupButton);   // a question that is left open goes: answered now, it would start a second change
        Assert.True(page.Strip.IsOpen);

        PageActions.Click(page.StopButton);

        Assert.False(page.Strip.IsOpen);
        Same(["PrintNotify"], NamesIn(Assert.Single(asked)));
        Assert.True(page.Status.Waiting);
        Assert.Equal(Texts.Say(Phrase.WaitingForWindows), page.Status.Text);
        Assert.False(page.StopButton.IsEnabled);
        Assert.False(page.StartupButton.IsEnabled);
        Assert.False(NavigationCommands.Refresh.CanExecute(null, page));

        answer.SetResult(0);
        await page.Changed;

        Assert.False(page.Status.Waiting);
        Assert.Equal(Texts.Say(Phrase.ServiceStopped, "Printer Extensions and Notifications"), page.Status.Text);
        Assert.True(NavigationCommands.Refresh.CanExecute(null, page));
    });

    [Fact]
    public Task Restart_stops_what_needs_the_service_and_starts_it_all_again_after_the_question() => UiThread.Run(async () =>
    {
        var windows = new MadeUpWindows(0);
        var page = new ServicesPage(false, Made) { Elevate = windows.Ask };
        await page.LoadAsync();
        Pick(page, "Spooler");

        PageActions.Click(page.RestartButton);
        Assert.Empty(windows.Scripts);
        Same([Texts.Say(Phrase.RestartAll, 2), Texts.Say(Phrase.Cancel)], Names(page.Strip.ShownButtons));
        PageActions.Click(page.Strip.ShownButtons[0]);
        await page.Changed;

        Assert.Equal(RightsScripts.Restart(["PrintNotify", "Spooler"]), Assert.Single(windows.Scripts));
        Assert.Equal(Texts.Say(Phrase.ServiceRestarted, "Print Spooler"), page.Status.Text);
    });

    [Fact]
    public Task A_restart_that_would_leave_a_disabled_service_stopped_is_refused_before_anything_is_stopped() => UiThread.Run(async () =>
    {
        var windows = new MadeUpWindows(0);
        var page = new ServicesPage(false, () => Made().Select(s => s.Name == "PrintNotify" ? s with { Start = StartKind.Disabled } : s).ToList()) { Elevate = windows.Ask };
        await page.LoadAsync();
        Pick(page, "Spooler");

        PageActions.Click(page.RestartButton);

        Assert.Equal(Texts.Say(Phrase.RestartDisabled, "Print Spooler", "Printer Extensions and Notifications"), page.Strip.Text);
        Same([Texts.Say(Phrase.Close)], Names(page.Strip.ShownButtons));
        Assert.Empty(windows.Scripts);
    });

    [Fact]
    public Task Start_runs_the_fixed_start_script_for_the_picked_service() => UiThread.Run(async () =>
    {
        var windows = new MadeUpWindows(0);
        var page = new ServicesPage(false, Made) { Elevate = windows.Ask };
        await page.LoadAsync();
        Pick(page, "BITS");

        PageActions.Click(page.StartButton);
        await page.Changed;

        Assert.Equal(RightsScripts.Start("BITS"), Assert.Single(windows.Scripts));
        Assert.Equal(Texts.Say(Phrase.ServiceStarted, "Background Intelligent Transfer Service"), page.Status.Text);
    });

    [Fact]
    public Task The_startup_type_is_one_question_with_the_other_three_kinds_as_buttons() => UiThread.Run(async () =>
    {
        var windows = new MadeUpWindows(0);
        var page = new ServicesPage(false, Made) { Elevate = windows.Ask };
        await page.LoadAsync();
        Pick(page, "Spooler");

        PageActions.Click(page.StartupButton);

        Assert.Empty(windows.Scripts);
        Same([Texts.Say(Phrase.StartAutomatic), Texts.Say(Phrase.StartAutomaticDelayed), Texts.Say(Phrase.StartManual),
            Texts.Say(Phrase.StartDisabled), Texts.Say(Phrase.Cancel)], Names(page.Strip.ShownButtons));
        Same([true, true, false, true, true], page.Strip.ShownButtons.Select(b => b.IsEnabled));   // it is Manual now

        PageActions.Click(page.Strip.ShownButtons[1]);
        await page.Changed;

        Assert.Equal(RightsScripts.SetStartup("Spooler", StartKind.AutomaticDelayed), Assert.Single(windows.Scripts));
        Assert.Equal(Texts.Say(Phrase.StartupSet, "Print Spooler", Texts.Say(Phrase.StartAutomaticDelayed)), page.Status.Text);
    });

    [Theory]
    [InlineData(5, Phrase.RefusedAccess)]
    [InlineData(1051, Phrase.RefusedOthersNeedIt)]
    [InlineData(1053, Phrase.RefusedNoAnswer)]
    [InlineData(1060, Phrase.RefusedGone)]
    [InlineData(1061, Phrase.RefusedBusy)]
    [InlineData(1068, Phrase.RefusedDependency)]
    [InlineData(1069, Phrase.RefusedLogon)]
    [InlineData(1075, Phrase.RefusedDependencyMissing)]
    [InlineData(1460, Phrase.RefusedTimedOut)]
    public Task A_refusal_from_Windows_is_said_in_plain_words_with_its_number_and_the_list_is_read_again(int code, Phrase words) => UiThread.Run(async () =>
    {
        int reads = 0;
        var page = new ServicesPage(false, () => { Interlocked.Increment(ref reads); return Made(); }) { Elevate = new MadeUpWindows(code).Ask };
        await page.LoadAsync();
        Pick(page, "BITS");

        PageActions.Click(page.StartButton);
        await page.Changed;

        Assert.Equal($"{Texts.Say(words, "Background Intelligent Transfer Service")} {Texts.Say(Phrase.WindowsError, code)}", page.Strip.Text);
        Same([Texts.Say(Phrase.Close)], Names(page.Strip.ShownButtons));
        Assert.Equal(2, reads);
        Assert.Equal("BITS", page.Picked?.Name);
    });

    [Fact]
    public Task A_refusal_Windows_gives_no_word_for_shows_Windows_own_message() => UiThread.Run(async () =>
    {
        var page = new ServicesPage(false, Made) { Elevate = new MadeUpWindows(1722).Ask };   // 1722: the RPC server is unavailable
        await page.LoadAsync();
        Pick(page, "BITS");

        PageActions.Click(page.StartButton);
        await page.Changed;

        Assert.Contains(RightsOutcomes.WindowsMessage(1722), page.Strip.Text);
        Assert.Contains(Texts.Say(Phrase.WindowsError, 1722), page.Strip.Text);
    });

    [Theory]
    [InlineData(1056)]
    [InlineData(1062)]
    public Task A_service_that_is_already_as_asked_is_said_so_and_is_not_an_error(int code) => UiThread.Run(async () =>
    {
        var page = new ServicesPage(false, Made) { Elevate = new MadeUpWindows(code).Ask };
        await page.LoadAsync();
        Pick(page, "BITS");

        PageActions.Click(page.StartButton);
        await page.Changed;

        Assert.Equal(Texts.Say(Phrase.NothingToChange, "Background Intelligent Transfer Service"), page.Status.Text);
        Assert.False(page.Strip.IsOpen);
    });

    [Fact]
    public Task Answering_No_to_Windows_question_changes_nothing_and_does_not_read_again() => UiThread.Run(async () =>
    {
        int reads = 0;
        var page = new ServicesPage(false, () => { Interlocked.Increment(ref reads); return Made(); }) { Elevate = new MadeUpWindows(Elevation.Cancelled).Ask };
        await page.LoadAsync();
        Pick(page, "BITS");

        PageActions.Click(page.StartButton);
        await page.Changed;

        Assert.Equal(Texts.Say(Phrase.AnsweredNo), page.Status.Text);
        Assert.False(page.Strip.IsOpen);
        Assert.Equal(1, reads);
        Assert.True(page.StartButton.IsEnabled);
    });

    [Fact]
    public Task A_disabled_service_gets_the_way_out_as_a_button_that_asks_Windows_again() => UiThread.Run(async () =>
    {
        var windows = new MadeUpWindows(1058, 0);
        var page = new ServicesPage(false, Made) { Elevate = windows.Ask };
        await page.LoadAsync();
        Pick(page, "BITS");

        PageActions.Click(page.StartButton);
        await page.Changed;

        Same([Texts.Say(Phrase.SetManualAndStart), Texts.Say(Phrase.Close)], Names(page.Strip.ShownButtons));
        Assert.Single(windows.Scripts);

        PageActions.Click(page.Strip.ShownButtons[0]);
        await page.Changed;

        Assert.Equal(RightsScripts.SetManualAndStart("BITS"), windows.Scripts[1]);
        Assert.Equal(Texts.Say(Phrase.ServiceStarted, "Background Intelligent Transfer Service"), page.Status.Text);
    });

    [Fact]
    public Task A_refusal_in_a_chain_is_said_in_Windows_words_with_no_service_blamed_and_offers_no_way_out_for_the_one_picked() => UiThread.Run(async () =>
    {
        var page = new ServicesPage(false, Made) { Elevate = new MadeUpWindows(1058).Ask };
        await page.LoadAsync();
        Pick(page, "Spooler");

        PageActions.Click(page.RestartButton);
        PageActions.Click(page.Strip.ShownButtons[0]);
        await page.Changed;

        Assert.Equal($"{RightsOutcomes.WindowsMessage(1058)} {Texts.Say(Phrase.WindowsError, 1058)} {Texts.Say(Phrase.ChainNote, "Print Spooler")}", page.Strip.Text);
        Same([Texts.Say(Phrase.Close)], Names(page.Strip.ShownButtons));
    });

    [Fact]
    public Task A_stop_that_needs_too_long_a_question_is_refused_before_Windows_is_asked() => UiThread.Run(async () =>
    {
        var all = new List<ServiceEntry> { Svc("Base", "Base service", ServiceState.Running) };
        all.AddRange(Enumerable.Range(0, 320).Select(i => Svc($"A-dependent-service-with-a-long-name-{i:000}", $"Dependent {i:000}", ServiceState.Running, "", "Base")));
        var windows = new MadeUpWindows(0);
        var page = new ServicesPage(false, () => all) { Elevate = windows.Ask };
        await page.LoadAsync();
        Pick(page, "Base");

        PageActions.Click(page.StopButton);
        Assert.Equal(Texts.Say(Phrase.StopAll, 321), Names(page.Strip.ShownButtons)[0]);
        PageActions.Click(page.Strip.ShownButtons[0]);
        await page.Changed;

        Assert.Empty(windows.Scripts);
        Assert.Equal(Texts.Say(Phrase.TooManyServices, "Base service"), page.Strip.Text);
        Assert.True(page.StopButton.IsEnabled);
    });

    [Fact]
    public Task A_name_the_startup_tool_cannot_carry_is_never_passed_on() => UiThread.Run(async () =>
    {
        var windows = new MadeUpWindows(0);
        var page = new ServicesPage(false, () => [Svc("odd\"name", "Odd one", ServiceState.Running)]) { Elevate = windows.Ask };
        await page.LoadAsync();
        Pick(page, "odd\"name");

        PageActions.Click(page.StartupButton);
        PageActions.Click(page.Strip.ShownButtons[0]);
        await page.Changed;

        Assert.Empty(windows.Scripts);
        Assert.Equal(Texts.Say(Phrase.NameNotPassedOn, "Odd one"), page.Strip.Text);
    });

    [Fact]
    public Task The_button_for_Windows_own_Services_opens_it() => UiThread.Run(async () =>
    {
        string? opened = null;
        var page = new ServicesPage(false, Made) { OpenTool = file => opened = file };
        await page.LoadAsync();

        PageActions.Click(page.OpenToolButton);

        Assert.Equal("services.msc", opened);
    });

    [Fact]
    public Task Every_button_box_and_list_has_a_name_for_a_screen_reader_in_both_languages() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            var page = new ServicesPage(false, Made);
            await page.LoadAsync();
            Assert.Empty(PageActions.Unnamed(page));

            Pick(page, "Spooler");
            Assert.Empty(PageActions.Unnamed(page));
            PageActions.Click(page.StartupButton);
            Assert.NotEmpty(page.Strip.ShownButtons);
            Assert.Empty(PageActions.Unnamed(page));
            Assert.Equal(page.Strip.Text, AutomationProperties.GetName(page.Strip.MessageBox));
        }
    });

    [Fact]
    public Task The_shield_is_a_picture_only_that_a_screen_reader_does_not_see() => UiThread.Run(() =>
    {
        Assert.Null(UIElementAutomationPeer.CreatePeerForElement(new Aedilis.Pages.Look.Shield()));
        return Task.CompletedTask;
    });
}
