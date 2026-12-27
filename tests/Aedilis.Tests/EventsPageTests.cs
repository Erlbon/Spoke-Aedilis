using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Xml.Linq;
using Aedilis.Engine.Events;
using Aedilis.Engine.Rights;
using Aedilis.Pages;

namespace Aedilis.Tests;

[Collection("UI")]
public class EventsPageTests(SystemLogCopy copy) : IClassFixture<SystemLogCopy>
{
    private static readonly IReadOnlyList<LogInfo> TheLogs =
        [new("System", 450), new("Application", 12), new("Security", null), new("Microsoft-Windows-Kernel-Power/Thermal", 7)];

    private static EventsPage Page(FakeLog log) => new(false, log.Open, () => TheLogs);

    private static string Temp(string name)
    {
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, name);
    }

    private static async Task Click(EventsPage page, System.Windows.Controls.Primitives.ButtonBase button)
    {
        PageActions.Click(button);
        await page.SettledAsync();
    }

    [Fact]
    public Task Events_come_newest_first_a_page_at_a_time_and_Show_older_events_goes_on_where_the_page_ended() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(450);
        using var page = Page(log);

        await page.LoadAsync();
        Assert.Equal(log.Events.Take(200).Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));
        Assert.Equal(Texts.Say(Phrase.EventsNewest, 200), page.Status.Text);
        Assert.True(page.OlderButton.IsEnabled);

        await Click(page, page.OlderButton);
        Assert.Equal(log.Events.Take(400).Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));

        await Click(page, page.OlderButton);
        Assert.Equal(log.Events.Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));
        Assert.Equal(Texts.Say(Phrase.EventsAll, 450), page.Status.Text);
        Assert.False(page.OlderButton.IsEnabled);
    });

    [Fact]
    public Task The_level_buttons_and_the_time_choice_are_what_the_log_is_opened_with() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(450);
        using var page = Page(log);
        await page.LoadAsync();

        page.ErrorToggle.IsChecked = true;
        await page.SettledAsync();
        page.WarningToggle.IsChecked = true;
        await page.SettledAsync();
        page.TimeBox.SelectedIndex = 2;   // the last 24 hours
        await page.SettledAsync();

        var filter = log.Opened.Last().Filter;
        Assert.Equal(new[] { EventSeverity.Error, EventSeverity.Warning }, filter.Severities);
        Assert.InRange(filter.From!.Value, DateTimeOffset.Now.AddHours(-24).AddMinutes(-1), DateTimeOffset.Now.AddHours(-24).AddMinutes(1));
        Assert.NotEmpty(page.Shown);
        Assert.All(page.Shown, e => Assert.True(e.Severity is EventSeverity.Error or EventSeverity.Warning));
    });

    [Fact]
    public Task Words_typed_in_the_search_box_are_read_once_after_the_typing_pauses() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(450);
        using var page = Page(log);
        await page.LoadAsync();
        int before = log.Opened.Count;

        page.SearchBox.Text = "n";
        page.SearchBox.Text = "num";
        page.SearchBox.Text = "number 12";
        await page.SettledAsync();

        Assert.Equal(before + 1, log.Opened.Count);
        Assert.Equal("number 12", log.Opened.Last().Filter.Text);
        Assert.NotEmpty(page.Shown);
        Assert.All(page.Shown, e => Assert.Contains("number 12", e.Message));
    });

    [Fact]
    public Task A_log_that_needs_rights_says_so_and_offers_neither_older_events_nor_saving() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(10);
        log.NeedsRightsFor = "Security";
        using var page = Page(log);
        await page.LoadAsync();

        page.LogBox.SelectedIndex = page.LogBox.Items.Cast<object>().ToList().FindIndex(item => item.ToString()!.StartsWith("Security"));
        await page.SettledAsync();

        Assert.Equal(Visibility.Visible, page.Notice.Visibility);
        Assert.Equal(Texts.Say(Phrase.NeedsRightsText, "Security"), page.Notice.Text);
        Assert.Empty(page.Shown);
        Assert.False(page.OlderButton.IsEnabled);
        Assert.False(ApplicationCommands.SaveAs.CanExecute(null, page));
        Assert.False(page.Status.Waiting);
    });

    [Theory]
    [InlineData("en")]
    [InlineData("nb")]
    public Task A_saved_file_that_needs_rights_is_said_in_the_programs_language_and_offers_no_question_for_rights(string language) => UiThread.Run(async () =>
    {
        Texts.Language = language;
        string file = Path.Combine(Path.GetTempPath(), "refused-" + Guid.NewGuid().ToString("N") + ".evtx");
        var log = FakeLog.Of(10);
        log.NeedsRightsFor = file;
        using var page = Page(log);
        await page.LoadAsync();

        await page.OpenFileAsync(file);

        Assert.Equal(Visibility.Collapsed, page.NoticeButtons.Visibility);
        Assert.Equal(Texts.Say(Phrase.FileNeedsRights, Path.GetFileName(file)), page.Status.Text);
        Assert.DoesNotContain("The log", page.Status.Text);
    });

    [Fact]
    public Task Stop_keeps_what_was_read_so_far_says_so_and_lets_Show_older_events_go_on_after_it() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(450);
        log.Stuck = true;
        using var page = Page(log);
        var loading = page.LoadAsync();
        Assert.True(await Task.Run(() => log.Reading.Wait(TimeSpan.FromSeconds(10))));
        Assert.True(page.Status.Waiting);
        Assert.Equal(Visibility.Visible, page.StopButton.Visibility);

        PageActions.Click(page.StopButton);
        await loading;

        Assert.Equal(log.Events.Take(3).Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));
        Assert.Equal(Texts.Say(Phrase.StoppedReading, 3), page.Status.Text);
        Assert.Equal(Visibility.Collapsed, page.StopButton.Visibility);
        Assert.False(page.Status.Waiting);
        Assert.True(page.OlderButton.IsEnabled);

        log.Stuck = false;
        await Click(page, page.OlderButton);
        Assert.Equal(log.Events.Take(203).Select(e => e.RecordId), page.Shown.Select(e => e.RecordId));
    });

    [Fact]
    public Task A_read_replaced_while_the_logs_are_still_being_listed_does_not_lose_the_list_of_logs() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(50);
        using var release = new ManualResetEventSlim();
        using var page = new EventsPage(false, log.Open, () =>
        {
            release.Wait();
            return TheLogs;
        });

        var loading = page.LoadAsync();
        page.ErrorToggle.IsChecked = true;   // a new filter replaces the read before the logs have been listed
        release.Set();
        await loading;
        await page.SettledAsync();

        Assert.Contains(page.LogBox.Items.Cast<object>(), item => item.ToString() == "Microsoft-Windows-Kernel-Power/Thermal (7)");
        Assert.Equal(new[] { EventSeverity.Error }, log.Opened.Last().Filter.Severities);
        Assert.NotEmpty(page.Shown);
        Assert.All(page.Shown, e => Assert.Equal(EventSeverity.Error, e.Severity));
    });

    private static string Written(Action<TextWriter, IEnumerable<EventEntry>> write, IEnumerable<EventEntry> entries)
    {
        var text = new StringWriter();
        write(text, entries);
        return text.ToString();
    }

    [Fact]
    public Task Stopping_a_save_as_CSV_leaves_the_old_file_as_it_was() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(20);
        using var page = Page(log);
        await page.LoadAsync();
        string csv = Temp("kept.csv");
        File.WriteAllText(csv, "an older file");
        log.Reading.Reset();
        log.Stuck = true;

        var saving = page.SaveAsync(csv);
        await Task.Run(() => log.Reading.Wait());
        PageActions.Click(page.StopButton);
        await saving;

        Assert.Equal("Stopped. Nothing was saved.", page.Status.Text);
        Assert.Equal("an older file", File.ReadAllText(csv));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(csv)!));
        Directory.Delete(Path.GetDirectoryName(csv)!, true);
    });

    [Fact]
    public Task Saving_as_CSV_or_XML_writes_every_event_the_filter_picks_not_only_the_pages_shown() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(1200);
        using var page = Page(log);
        await page.LoadAsync();
        page.ErrorToggle.IsChecked = true;
        await page.SettledAsync();
        var errorsOnly = log.Events.Where(e => e.Severity == EventSeverity.Error).ToList();
        Assert.True(errorsOnly.Count > 200);   // more than the page shows, so the whole log has to be read

        string csv = Temp("errors.csv");
        await page.SaveAsync(csv);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(csv).Take(3));
        Assert.Equal(Written(EventExport.WriteCsv, errorsOnly), File.ReadAllText(csv));
        Assert.Equal(Texts.Say(Phrase.SavedTo, "errors.csv"), page.Status.Text);
        Assert.True(page.Filters.IsEnabled);

        string xml = Temp("errors.xml");
        await page.SaveAsync(xml);
        Assert.Equal(Written(EventExport.WriteXml, errorsOnly), File.ReadAllText(xml));
        Assert.Equal(Texts.Say(Phrase.SavedTo, "errors.xml"), page.Status.Text);
        Directory.Delete(Path.GetDirectoryName(csv)!, true);
        Directory.Delete(Path.GetDirectoryName(xml)!, true);
    });

    [Fact]
    public Task Saving_as_evtx_replaces_a_file_that_was_there_and_says_when_the_search_words_were_not_applied() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        using var page = Page(FakeLog.Of(5));
        await page.LoadAsync();
        await page.OpenFileAsync(copy.Evtx);
        string target = Temp("kept.evtx");
        File.WriteAllText(target, "an older file the Save box has already asked about");

        await page.SaveAsync(target);

        Assert.Equal(Texts.Say(Phrase.SavedTo, "kept.evtx"), page.Status.Text);
        using (var saved = new EventReader(EventSource.File(target), new EventFilter())) Assert.NotEmpty(saved.ReadPage(1));

        page.SearchBox.Text = "service";
        await page.SettledAsync();
        string second = Temp("second.evtx");
        await page.SaveAsync(second);
        Assert.Equal(Texts.Say(Phrase.SavedToEvtx, "second.evtx"), page.Status.Text);
        Directory.Delete(Path.GetDirectoryName(target)!, true);
        Directory.Delete(Path.GetDirectoryName(second)!, true);
    });

    [Fact]
    public Task Saving_as_evtx_leaves_the_old_file_alone_when_the_export_itself_fails() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        using var page = Page(FakeLog.Of(5));
        await page.LoadAsync();
        await page.OpenFileAsync(copy.Evtx);
        var folder = Directory.CreateTempSubdirectory("aedilis-tests-");
        try
        {
            string target = Path.Combine(folder.FullName, "kept.evtx");
            File.WriteAllText(target, "an older file the Save box has already asked about");
            var sid = WindowsIdentity.GetCurrent().User!;
            var deny = new FileSystemAccessRule(sid, FileSystemRights.CreateFiles, AccessControlType.Deny);
            var security = new DirectoryInfo(folder.FullName).GetAccessControl();
            security.AddAccessRule(deny);
            new DirectoryInfo(folder.FullName).SetAccessControl(security);
            try
            {
                await page.SaveAsync(target);
            }
            finally
            {
                security.RemoveAccessRule(deny);
                new DirectoryInfo(folder.FullName).SetAccessControl(security);
            }

            Assert.StartsWith("Could not save: ", page.Status.Text);
            Assert.Equal("an older file the Save box has already asked about", File.ReadAllText(target));
            Assert.Empty(new DirectoryInfo(folder.FullName).GetFiles("*.tmp"));
        }
        finally
        {
            folder.Delete(true);
        }
    });

    [Fact]
    public Task Made_without_made_up_data_the_page_reads_this_PCs_own_System_log_and_lists_its_logs() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        using var page = new EventsPage();

        await page.LoadAsync();

        Assert.NotEmpty(page.Shown);
        Assert.Equal(Visibility.Collapsed, page.Notice.Visibility);
        var logs = page.LogBox.Items.Cast<object>().Select(item => item.ToString()!).ToList();
        Assert.Contains(logs, name => name.StartsWith("System ("));
        Assert.Contains(logs, name => name.StartsWith("Security"));
    });

    [Fact]
    public Task A_saved_file_opens_as_a_log_of_its_own_at_the_top_of_the_list() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(5);
        using var page = Page(log);
        await page.LoadAsync();

        await page.OpenFileAsync(copy.Evtx);

        Assert.Equal("system.evtx", page.LogBox.Items.Cast<object>().First().ToString());
        Assert.Equal("system.evtx", page.LogBox.SelectedItem.ToString());
        Assert.Equal(EventSource.File(copy.Evtx), log.Opened.Last().Source);
    });

    [Fact]
    public Task A_picked_event_shows_its_facts_message_and_XML_and_the_copy_text_has_the_same_facts() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        var log = FakeLog.Of(20);
        using var page = Page(log);
        await page.LoadAsync();

        page.List.SelectedIndex = 3;

        var e = log.Events[3];
        Assert.Equal(e.Source, page.FactSource.Text);
        Assert.Equal(e.Computer, page.FactComputer.Text);
        Assert.Equal(e.Message, page.MessageBox.Text);
        Assert.Contains("<EventRecordID>" + e.RecordId + "</EventRecordID>", page.XmlBox.Text);
        Assert.Equal(Visibility.Collapsed, page.PickHint.Visibility);
        string copied = EventsPage.DetailsText(e);
        Assert.Contains(e.Source, copied);
        Assert.Contains($"{Texts.Say(Phrase.ColEventId)}: {e.Id}", copied);
        Assert.EndsWith(e.Message, copied);
    });

    [Fact]
    public void An_event_whose_XML_will_not_parse_is_shown_as_it_came_and_good_XML_is_indented()
    {
        Assert.Equal("<Event><Broken>", EventsPage.Indented("<Event><Broken>"));
        Assert.Equal("<Event>" + Environment.NewLine + "  <System />" + Environment.NewLine + "</Event>", EventsPage.Indented("<Event><System/></Event>"));
    }

    // ---- a log that needs rights: one question to Windows, then a copy of its last 7 days ----

    private static void Choose(EventsPage page, string log) =>
        page.LogBox.SelectedIndex = page.LogBox.Items.Cast<object>().ToList().FindIndex(item => item.ToString()!.StartsWith(log));

    /// <summary>What a copy script was given: the log, the query, the staging id and the asking user's SID, in the order the script
    /// holds them (base64 between quotes).</summary>
    private static string[] DataIn(string script) =>
        Regex.Matches(script, @"\(& \$d '([^']*)'\)").Select(m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))).ToArray();

    /// <summary>Windows' PowerShell, made up: it writes the copy into the staging folder the script names, as Windows would (never into
    /// the Spoke's own copy folder, which only the Spoke itself, with its own ordinary rights, ever writes to), and answers with the
    /// exit codes given.</summary>
    private sealed class MadeUpCopier(params int[] answers)
    {
        public List<string[]> Asked { get; } = [];

        public Task<int> Ask(string script)
        {
            var data = DataIn(script);
            Asked.Add(data);
            int code = answers[Math.Min(Asked.Count - 1, answers.Length - 1)];
            if (code == 0)
            {
                string staging = EventsPage.StagingFolder(data[2]);
                Directory.CreateDirectory(staging);
                File.WriteAllText(Path.Combine(staging, "log.evtx"), "a copy");
            }
            return Task.FromResult(code);
        }
    }

    // where the Spoke itself, with its own ordinary rights, moves the copy to, once a script's data names the staging id it used
    private static string CopyFileFor(string folder, string[] data) => Path.Combine(folder, data[2] + ".evtx");

    private static async Task<(EventsPage Page, FakeLog Log, MadeUpCopier Windows, string Folder)> SecurityPage(params int[] answers)
    {
        Texts.Language = "en";
        var log = FakeLog.Of(10);
        log.NeedsRightsFor = "Security";
        var windows = new MadeUpCopier(answers);
        EventsPage.StagingParent = Path.GetTempPath();
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        var page = Page(log);
        page.CopyFolder = folder;
        page.Elevate = windows.Ask;
        await page.LoadAsync();
        Choose(page, "Security");
        await page.SettledAsync();
        return (page, log, windows, folder);
    }

    [Fact]
    public Task Nothing_is_asked_until_the_button_is_clicked_and_then_the_log_is_read_from_a_copy_of_its_last_7_days() => UiThread.Run(async () =>
    {
        var (page, log, windows, folder) = await SecurityPage(0);
        try
        {
            Assert.Equal(Visibility.Visible, page.NoticeButtons.Visibility);
            Assert.Equal(Texts.Say(Phrase.BackTo, "System"), page.BackButton.Content);
            Assert.Empty(windows.Asked);

            await Click(page, page.AskRightsButton);

            var data = Assert.Single(windows.Asked);
            Assert.Equal("Security", data[0]);
            Assert.Contains("@SystemTime>='", data[1]);
            string file = CopyFileFor(folder, data);
            Assert.Equal(EventSource.File(file), log.Opened.Last().Source);
            Assert.NotEmpty(page.Shown);
            Assert.Equal(Visibility.Collapsed, page.Notice.Visibility);
            Assert.Equal(Visibility.Collapsed, page.NoticeButtons.Visibility);
            Assert.Equal(Visibility.Visible, page.CopyNote.Visibility);
            Assert.StartsWith("The last 7 days of the Security log", page.CopyNote.Text);
        }
        finally
        {
            page.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    });

    [Fact]
    public Task Refresh_asks_again_and_a_newer_copy_replaces_the_old_one_but_a_new_filter_does_not_ask() => UiThread.Run(async () =>
    {
        var (page, _, windows, folder) = await SecurityPage(0);
        try
        {
            await Click(page, page.AskRightsButton);
            string first = CopyFileFor(folder, windows.Asked[0]);
            Assert.True(File.Exists(first));

            page.ErrorToggle.IsChecked = true;
            await page.SettledAsync();
            Assert.Single(windows.Asked);

            NavigationCommands.Refresh.Execute(null, page);
            await page.SettledAsync();

            Assert.Equal(2, windows.Asked.Count);
            string second = CopyFileFor(folder, windows.Asked[1]);
            Assert.NotEqual(first, second);
            Assert.False(File.Exists(first));
            Assert.True(File.Exists(second));
        }
        finally
        {
            page.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    });

    [Fact]
    public Task The_copy_is_deleted_when_another_log_is_shown_and_when_the_page_is_closed() => UiThread.Run(async () =>
    {
        var (page, _, windows, folder) = await SecurityPage(0, 0);
        try
        {
            await Click(page, page.AskRightsButton);
            string copyFile = CopyFileFor(folder, windows.Asked[0]);
            Assert.True(File.Exists(copyFile));

            Choose(page, "System");
            await page.SettledAsync();
            Assert.False(File.Exists(copyFile));
            Assert.Equal(Visibility.Collapsed, page.CopyNote.Visibility);

            Choose(page, "Security");
            await page.SettledAsync();
            await Click(page, page.AskRightsButton);
            string again = CopyFileFor(folder, windows.Asked[1]);
            Assert.True(File.Exists(again));

            page.Dispose();
            Assert.False(File.Exists(again));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    });

    [Fact]
    public Task Back_goes_to_the_System_log_without_asking_anything() => UiThread.Run(async () =>
    {
        var (page, _, windows, folder) = await SecurityPage(0);
        try
        {
            await Click(page, page.BackButton);

            Assert.StartsWith("System", page.LogBox.SelectedItem.ToString());
            Assert.NotEmpty(page.Shown);
            Assert.Equal(Visibility.Collapsed, page.NoticeButtons.Visibility);
            Assert.Empty(windows.Asked);
        }
        finally
        {
            page.Dispose();
        }
    });

    [Fact]
    public Task Answering_No_keeps_the_notice_with_its_buttons_and_says_nothing_was_changed() => UiThread.Run(async () =>
    {
        var (page, _, windows, folder) = await SecurityPage(Elevation.Cancelled);
        try
        {
            await Click(page, page.AskRightsButton);

            Assert.Single(windows.Asked);
            Assert.Equal(Texts.Say(Phrase.AnsweredNo), page.Status.Text);
            Assert.Equal(Visibility.Visible, page.Notice.Visibility);
            Assert.Equal(Visibility.Visible, page.NoticeButtons.Visibility);
            Assert.Empty(page.Shown);
            Assert.False(Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any());
        }
        finally
        {
            page.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    });

    [Theory]
    [InlineData(5)]
    [InlineData(1722)]
    public Task A_copy_Windows_would_not_make_says_Windows_own_words_with_the_number_and_the_notice_stays(int code) => UiThread.Run(async () =>
    {
        var (page, _, _, folder) = await SecurityPage(code);
        try
        {
            await Click(page, page.AskRightsButton);

            Assert.Equal(Texts.Say(Phrase.CouldNotCopyLog, "Security", $"{RightsOutcomes.WindowsMessage(code)} {Texts.Say(Phrase.WindowsError, code)}"), page.Status.Text);
            Assert.Equal(Visibility.Visible, page.NoticeButtons.Visibility);
            Assert.True(page.AskRightsButton.IsEnabled);
        }
        finally
        {
            page.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    });

    [Fact]
    public Task A_copy_folder_that_cannot_be_made_is_said_and_Windows_is_not_asked() => UiThread.Run(async () =>
    {
        var (page, _, windows, folder) = await SecurityPage(0);
        string blocker = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "a file where a folder is needed");
        try
        {
            page.CopyFolder = Path.Combine(blocker, "copy");

            await Click(page, page.AskRightsButton);

            Assert.Empty(windows.Asked);
            Assert.StartsWith("Could not make a folder for the copy: ", page.Status.Text);
            Assert.True(page.AskRightsButton.IsEnabled);
        }
        finally
        {
            page.Dispose();
            File.Delete(blocker);
        }
    });

    [Fact]
    public void Copies_an_earlier_run_left_behind_are_deleted_and_nothing_else_in_the_folder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "left-behind.evtx"), "x");
        File.WriteAllText(Path.Combine(folder, "other.txt"), "x");

        EventsPage.DeleteLeftoverCopies(folder);

        Assert.Equal(new[] { "other.txt" }, Directory.EnumerateFiles(folder).Select(Path.GetFileName));
        EventsPage.DeleteLeftoverCopies(Path.Combine(folder, "no-such-folder"));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Staging_folders_an_earlier_run_left_behind_are_deleted_and_no_other_folder()
    {
        string parent = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(parent, "Spoke-Aedilis-left-behind"));
        File.WriteAllText(Path.Combine(parent, "Spoke-Aedilis-left-behind", "log.evtx"), "x");
        Directory.CreateDirectory(Path.Combine(parent, "Somebody-else"));
        string before = EventsPage.StagingParent;
        EventsPage.StagingParent = parent;

        EventsPage.DeleteLeftoverStagingFolders();
        EventsPage.StagingParent = before;

        Assert.Equal(new[] { "Somebody-else" }, Directory.EnumerateDirectories(parent).Select(Path.GetFileName));
        Directory.Delete(parent, true);
    }

    [Fact]
    public void The_folder_of_a_script_that_was_ended_before_the_hand_over_can_still_be_deleted()
    {
        // the folder gets the rights the script gives the asking user, the file only what it has before the hand-over
        string right = Regex.Match(RightsScripts.ListAllTasks(Guid.NewGuid().ToString("N"), "S-1-5-18"), @"\(A;;(0x[0-9a-f]+);;;'\+\$u").Groups[1].Value;
        string parent = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        var folder = Directory.CreateDirectory(Path.Combine(parent, "Spoke-Aedilis-killed"));
        var file = new FileInfo(Path.Combine(folder.FullName, "log.evtx"));
        File.WriteAllText(file.FullName, "x");
        var onFile = new FileSecurity();
        onFile.SetSecurityDescriptorSddlForm("D:P(A;;FA;;;SY)", AccessControlSections.Access);
        file.SetAccessControl(onFile);
        var onFolder = new DirectorySecurity();
        onFolder.SetSecurityDescriptorSddlForm($"D:P(A;OICI;FA;;;SY)(A;;{right};;;{WindowsIdentity.GetCurrent().User!.Value})", AccessControlSections.Access);
        folder.SetAccessControl(onFolder);
        string before = EventsPage.StagingParent;
        EventsPage.StagingParent = parent;
        try
        {
            Assert.Throws<UnauthorizedAccessException>(() => File.ReadAllText(file.FullName));

            EventsPage.DeleteLeftoverStagingFolders();

            Assert.Empty(Directory.EnumerateDirectories(parent));
        }
        finally
        {
            EventsPage.StagingParent = before;
            if (Directory.Exists(folder.FullName))
            {
                onFolder = new DirectorySecurity();
                onFolder.SetSecurityDescriptorSddlForm($"D:P(A;OICI;FA;;;{WindowsIdentity.GetCurrent().User!.Value})", AccessControlSections.Access);
                folder.SetAccessControl(onFolder);
            }
            Directory.Delete(parent, true);
        }
    }

    [Fact]
    public Task The_button_for_Windows_own_Event_Viewer_opens_it() => UiThread.Run(async () =>
    {
        Texts.Language = "en";
        string? opened = null;
        using var page = Page(FakeLog.Of(3));
        page.OpenTool = file => opened = file;
        await page.LoadAsync();

        PageActions.Click(page.OpenToolButton);

        Assert.Equal("eventvwr.msc", opened);
    });

    [Fact]
    public Task Every_button_box_and_list_has_a_name_for_a_screen_reader_in_both_languages() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            var log = FakeLog.Of(5);
            log.NeedsRightsFor = "Security";
            using var page = Page(log);
            await page.LoadAsync();
            Assert.Empty(PageActions.Unnamed(page));
            Choose(page, "Security");
            await page.SettledAsync();
            Assert.Equal(Visibility.Visible, page.NoticeButtons.Visibility);
            Assert.Empty(PageActions.Unnamed(page));
        }
        Texts.Language = "en";
    });
}
