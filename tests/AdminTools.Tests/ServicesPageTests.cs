using System.Windows.Input;
using AdminTools.Engine.Services;
using AdminTools.Pages;

namespace AdminTools.Tests;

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

    [Fact]
    public Task Every_button_box_and_list_has_a_name_for_a_screen_reader_in_both_languages() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            var page = new ServicesPage(false, Made);
            await page.LoadAsync();
            Assert.Empty(PageActions.Unnamed(page));
        }
    });
}
