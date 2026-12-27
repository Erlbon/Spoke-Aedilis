using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Aedilis.Engine.Devices;
using Aedilis.Engine.Rights;
using Aedilis.Pages;

namespace Aedilis.Tests;

[Collection("UI")]
public class DevicesTests
{
    public DevicesTests() => Texts.Language = "en";

    internal static DeviceEntry Made(string name, string cls = "Keyboard", bool present = true, int problem = 0, string maker = "Contoso",
        string hardwareId = "HID\\VID_1234&PID_5678", string inf = "") =>
        new($"ROOT\\{cls}\\{name}", name, cls, maker, present, problem, "10.0.26100.1", new DateTime(2006, 6, 21), "Microsoft", [hardwareId], inf);

    internal static IReadOnlyList<DeviceEntry> Several() =>
    [
        Made("Keyboard"),
        Made("Intel Wi-Fi 6 AX201", "Net", problem: 28, maker: "Intel", hardwareId: "PCI\\VEN_8086&DEV_06F0"),
        Made("Old dock", "USB", present: false),
        Made("Webcam", "Camera", problem: DeviceEntry.DisabledProblem),
        Made("Graphics", "Display", maker: "Intel"),
        Made("USB Root Hub", "USB"),
    ];

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(28, true, false)]
    [InlineData(DeviceEntry.DisabledProblem, false, true)]
    public void A_device_that_somebody_switched_off_does_not_count_as_faulty(int problem, bool faulty, bool disabled)
    {
        var device = Made("x", problem: problem);

        Assert.Equal(faulty, device.Faulty);
        Assert.Equal(disabled, device.Disabled);
    }

    [Fact]
    public void The_devices_of_this_PC_are_read_without_rights_with_the_ones_that_are_not_connected_and_each_can_be_told_in_words()
    {
        var devices = DeviceReader.Read();

        Assert.NotEmpty(devices);
        Assert.Contains(devices, d => d.Present);
        Assert.Contains(devices, d => !d.Present);
        Assert.Contains(devices, d => d.DriverVersion.Length > 0 && d.DriverDate != null && d.HardwareIds.Count > 0);
        Assert.All(devices, d => Assert.NotEmpty(d.InstanceId));
        Assert.All(devices.Where(d => !d.Present), d => Assert.Equal(0, d.Problem));
        Assert.All(devices, d => Assert.NotEmpty(DevicesPage.DetailsText(d)));
    }

    [Fact]
    public void Windows_problem_numbers_are_told_in_both_languages_and_an_unknown_number_says_so()
    {
        Assert.Equal("Problem 28: The drivers for the device are not installed.", DeviceWords.Problem(28));
        Assert.Equal("Problem 999: Windows gives no description of it.", DeviceWords.Problem(999));
        Texts.Language = "nb";
        Assert.Equal("Problem 28: Driverne for enheten er ikke installert.", DeviceWords.Problem(28));
        Texts.Language = "en";
    }

    [Fact]
    public Task The_list_hides_what_is_not_connected_and_is_narrowed_by_words_and_state_and_keeps_the_picked_device() => UiThread.Run(async () =>
    {
        var page = new DevicesPage(false, Several);
        await page.LoadAsync();
        Assert.Equal(new[] { "Webcam", "Graphics", "Keyboard", "Intel Wi-Fi 6 AX201", "USB Root Hub" }, page.Shown.Select(d => d.Name));   // by class, then name
        Assert.Equal("5 devices, 1 with a problem", page.Status.Text);
        page.List.SelectedIndex = 3;

        PageActions.Click(page.FaultyButton);
        Assert.Equal(new[] { "Intel Wi-Fi 6 AX201" }, page.Shown.Select(d => d.Name));
        Assert.Equal("Intel Wi-Fi 6 AX201", page.Picked?.Name);

        PageActions.Click(page.DisabledButton);
        Assert.Equal(new[] { "Webcam" }, page.Shown.Select(d => d.Name));

        PageActions.Click(page.AllButton);
        page.NotConnectedToggle.IsChecked = true;
        PageActions.Click(page.NotConnectedToggle);
        Assert.Equal(6, page.Shown.Count);
        Assert.Contains(page.Shown, d => d.Name == "Old dock" && !d.Present);

        page.SearchBox.Text = "ven_8086";   // a hardware id, in any case
        Assert.Equal(new[] { "Intel Wi-Fi 6 AX201" }, page.Shown.Select(d => d.Name));
        page.SearchBox.Text = "intel";       // the maker
        Assert.Equal(new[] { "Graphics", "Intel Wi-Fi 6 AX201" }, page.Shown.Select(d => d.Name));
        Assert.Equal("2 of 6 devices shown", page.Status.Text);
    });

    [Fact]
    public Task A_click_on_a_heading_sorts_and_a_second_click_turns_the_order_round() => UiThread.Run(async () =>
    {
        var page = new DevicesPage(false, Several);
        await page.LoadAsync();

        PageActions.Click(page.StatusHeading);
        Assert.Equal(new[] { "Webcam", "Intel Wi-Fi 6 AX201", "Graphics" }, page.Shown.Take(3).Select(d => d.Name));   // Disabled, Problem 28, then Working
        PageActions.Click(page.NameHeading);
        PageActions.Click(page.NameHeading);
        Assert.Equal(new[] { "Webcam", "USB Root Hub", "Keyboard" }, page.Shown.Take(3).Select(d => d.Name));
        Assert.Equal("Name ▼", page.NameHeading.Content);
        Assert.Equal("Status", page.StatusHeading.Content);
    });

    [Fact]
    public Task The_list_is_saved_as_shown_and_a_failed_save_is_said() => UiThread.Run(async () =>
    {
        string folder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var page = new DevicesPage(false, () => [Made("One", maker: "with, a comma"), Made("Two", "Net")]);
            await page.LoadAsync();
            page.SearchBox.Text = "comma";
            string list = Path.Combine(folder, "list.csv");

            await page.SaveListAsync(list);

            string[] lines = File.ReadAllLines(list, Encoding.UTF8);
            Assert.Equal(2, lines.Length);
            Assert.StartsWith("One,Keyboard,\"with, a comma\",yes,0,10.0.26100.1,2006-06-21,Microsoft,", lines[1]);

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
        var page = new DevicesPage(false, () => refuse ? throw new InvalidOperationException("setup is off") : Several());
        await page.LoadAsync();
        refuse = true;

        await page.LoadAsync();

        Assert.Equal("Could not read the devices: setup is off", page.Status.Text);
        Assert.Equal(5, page.Shown.Count);
    });

    // ---- changes ----

    [Theory]
    [InlineData("Keyboard", true, 0, true)]
    [InlineData("Mouse", true, 0, true)]
    [InlineData("DiskDrive", true, 0, true)]
    [InlineData("SCSIAdapter", true, 0, true)]
    [InlineData("Display", true, 0, true)]
    [InlineData("Net", true, 0, true)]
    [InlineData("Net", true, 28, false)]   // an adapter that does not work now locks nobody out
    [InlineData("Net", false, 0, false)]
    [InlineData("Keyboard", false, 0, false)]
    [InlineData("USB", true, 0, true)]
    [InlineData("HIDClass", true, 0, true)]
    [InlineData("Bluetooth", true, 0, true)]
    [InlineData("System", true, 0, true)]
    [InlineData("Camera", true, 0, false)]
    public void Only_a_device_that_is_in_use_and_that_a_user_needs_to_use_or_reach_the_PC_can_lock_you_out(string cls, bool present, int problem, bool expected) =>
        Assert.Equal(expected, Made("x", cls, present, problem).CanLockYouOut);

    [Theory]
    [InlineData("oem12.inf", true)]
    [InlineData("OEM3.INF", true)]
    [InlineData("display.inf", false)]
    [InlineData("", false)]
    [InlineData("oem12.inf ", false)]
    public void Only_a_package_that_was_added_to_the_driver_store_can_be_deleted(string inf, bool expected) =>
        Assert.Equal(expected, Made("x", inf: inf).HasOwnDriverPackage);

    [Fact]
    public void The_driver_package_of_a_device_is_read_for_the_devices_of_this_PC()
    {
        var devices = DeviceReader.Read();
        Assert.Contains(devices, d => d.DriverInf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase));
        Assert.All(devices.Where(d => d.HasOwnDriverPackage), d => Assert.StartsWith("oem", d.DriverInf, StringComparison.OrdinalIgnoreCase));
    }

    // A PC that does what pnputil would do: its script is read for the device and the action, and its devices change
    private sealed class Machine
    {
        public readonly List<DeviceEntry> Devices = Several().Append(Made("Camera 2", "Camera", inf: "oem12.inf")).Append(Made("Hub 2", "USB", inf: "display.inf")).ToList();
        public readonly List<string> Scripts = [];
        public int Answer;
        public bool Effect = true;
        public readonly DevicesPage Page;

        public Machine() => Page = new DevicesPage(false, () => Devices.ToList()) { Elevate = Run };

        public async Task Pick(string name)
        {
            await Page.LoadAsync();
            Page.List.SelectedItem = Page.List.Items.OfType<object>().First(r => r.ToString()!.StartsWith(name + ","));
        }

        public static IReadOnlyList<string> DataOf(string script) =>
            Regex.Matches(script, @"\(& \$d '([A-Za-z0-9+/=]*)'\)").Select(m => Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[1].Value))).ToList();

        private Task<int> Run(string script)
        {
            Scripts.Add(script);
            if (Answer == 0 && Effect && DataOf(script) is [var id, ..])
            {
                int at = Devices.FindIndex(d => d.InstanceId == id);
                if (script.Contains("'/disable-device'")) Devices[at] = Devices[at] with { Problem = DeviceEntry.DisabledProblem };
                if (script.Contains("'/enable-device'")) Devices[at] = Devices[at] with { Problem = 0 };
            }
            return Task.FromResult(Answer);
        }
    }

    private static bool[] Enabled(DevicesPage p) =>
        [p.DisableButton.IsEnabled, p.EnableButton.IsEnabled, p.UninstallButton.IsEnabled, p.RollBackButton.IsEnabled, p.ScanButton.IsEnabled];

    [Fact]
    public Task The_buttons_follow_the_state_of_the_picked_device() => UiThread.Run(async () =>
    {
        var m = new Machine();
        await m.Pick("USB Root Hub");
        Assert.Equal([true, false, true, true, true], Enabled(m.Page));
        await m.Pick("Webcam");   // switched off
        Assert.Equal([false, true, true, true, true], Enabled(m.Page));
        m.Page.NotConnectedToggle.IsChecked = true;
        PageActions.Click(m.Page.NotConnectedToggle);
        await m.Pick("Old dock");   // not connected: it can be removed from Windows' list and nothing else
        Assert.Equal([false, false, true, false, true], Enabled(m.Page));
    });

    [Fact]
    public Task A_device_is_disabled_and_enabled_again_and_the_list_shows_it() => UiThread.Run(async () =>
    {
        var m = new Machine();
        await m.Pick("USB Root Hub");

        PageActions.Click(m.Page.DisableButton);   // USB can lock you out: a question first
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.Equal([@"ROOT\USB\USB Root Hub"], Machine.DataOf(Assert.Single(m.Scripts)));
        Assert.Contains("'/disable-device'", m.Scripts[0]);
        Assert.Equal("USB Root Hub is disabled.", m.Page.Status.Text);
        Assert.Equal("USB Root Hub", m.Page.Picked?.Name);
        Assert.Equal([false, true, true, true, true], Enabled(m.Page));

        PageActions.Click(m.Page.EnableButton);
        await m.Page.Changed;
        Assert.Contains("'/enable-device'", m.Scripts[1]);
        Assert.Equal("USB Root Hub is enabled.", m.Page.Status.Text);
    });

    [Fact]
    public Task A_change_that_Windows_accepts_but_the_list_does_not_show_is_said_and_not_called_done() => UiThread.Run(async () =>
    {
        var m = new Machine { Effect = false };
        await m.Pick("USB Root Hub");
        PageActions.Click(m.Page.DisableButton);   // USB can lock you out: a question first
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.StartsWith("Windows accepted the change, but USB Root Hub still shows as it did.", m.Page.Status.Text);
    });

    [Fact]
    public Task A_device_that_can_lock_you_out_is_asked_about_with_a_warning_first_and_one_that_cannot_is_not() => UiThread.Run(async () =>
    {
        var m = new Machine();
        await m.Pick("Keyboard");

        PageActions.Click(m.Page.DisableButton);
        Assert.Empty(m.Scripts);
        Assert.Contains("Disable Keyboard?", m.Page.Strip.Text);
        Assert.Contains("keyboard, mouse, disk, display, network, USB, Bluetooth or system", m.Page.Strip.Text);
        PageActions.Click(m.Page.Strip.ShownButtons[1]);   // Cancel
        Assert.Empty(m.Scripts);

        PageActions.Click(m.Page.DisableButton);
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.Single(m.Scripts);

        await m.Pick("Intel Wi-Fi 6 AX201");   // does not work now: nobody is locked out
        PageActions.Click(m.Page.DisableButton);
        await m.Page.Changed;
        Assert.Equal(2, m.Scripts.Count);
    });

    [Fact]
    public Task Uninstall_deletes_the_driver_package_only_when_ticked_and_only_for_a_package_of_the_store() => UiThread.Run(async () =>
    {
        var m = new Machine();
        await m.Pick("Camera 2");

        PageActions.Click(m.Page.UninstallButton);
        Assert.Empty(m.Scripts);
        Assert.Contains("Uninstall Camera 2?", m.Page.Strip.Text);
        Assert.Equal(Visibility.Visible, m.Page.Strip.TickBox.Visibility);
        Assert.False(m.Page.Strip.Ticked);
        Assert.Contains("oem12.inf", (string)m.Page.Strip.TickBox.Content);
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.Equal([@"ROOT\Camera\Camera 2"], Machine.DataOf(Assert.Single(m.Scripts)));
        Assert.Equal("Camera 2 is uninstalled.", m.Page.Status.Text);

        PageActions.Click(m.Page.UninstallButton);
        m.Page.Strip.TickBox.IsChecked = true;
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.Equal([@"ROOT\Camera\Camera 2", "oem12.inf"], Machine.DataOf(m.Scripts[1]));

        await m.Pick("Hub 2");   // a driver of Windows' own: nothing to tick; a USB hub can still lock you out
        PageActions.Click(m.Page.UninstallButton);
        Assert.Equal(Visibility.Collapsed, m.Page.Strip.TickBox.Visibility);
        Assert.Contains("keyboard, mouse, disk, display, network, USB, Bluetooth or system", m.Page.Strip.Text);
    });

    [Theory]
    [InlineData(1223, "You answered No to Windows' question. Nothing was changed.")]
    [InlineData(259, "Graphics has no earlier driver to go back to. Nothing was changed.")]
    [InlineData(3010, "The earlier driver of Graphics is back. Windows needs a restart to finish it.")]
    [InlineData(0, "The earlier driver of Graphics is back.")]
    public Task Roll_back_asks_first_and_says_what_became_of_it(int answer, string said) => UiThread.Run(async () =>
    {
        var m = new Machine { Answer = answer };
        await m.Pick("Graphics");
        PageActions.Click(m.Page.RollBackButton);
        Assert.Empty(m.Scripts);
        Assert.Contains("Roll back the driver of Graphics?", m.Page.Strip.Text);
        Assert.Contains("10.0.26100.1", m.Page.Strip.Text);
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.Equal([@"ROOT\Display\Graphics"], Machine.DataOf(Assert.Single(m.Scripts)));
        Assert.Equal(said, m.Page.Status.Text);
    });

    [Fact]
    public Task A_package_that_Windows_keeps_and_a_refusal_are_said_in_words() => UiThread.Run(async () =>
    {
        var m = new Machine { Answer = RightsOutcomes.DriverPackageKept };
        await m.Pick("Camera 2");
        PageActions.Click(m.Page.UninstallButton);
        m.Page.Strip.TickBox.IsChecked = true;
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.Equal("Camera 2 is uninstalled, but Windows kept its driver package oem12.inf: another device uses it.", m.Page.Status.Text);

        m.Answer = RightsOutcomes.DriverPackageKeptRestart;
        PageActions.Click(m.Page.UninstallButton);
        m.Page.Strip.TickBox.IsChecked = true;
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.EndsWith("another device uses it. Windows needs a restart to finish it.", m.Page.Status.Text);

        m.Answer = 5;
        PageActions.Click(m.Page.RollBackButton);
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.StartsWith("Windows would not do it with Camera 2: ", m.Page.Status.Text);
        Assert.EndsWith("(Windows error 5)", m.Page.Status.Text);

        m.Answer = unchecked((int)0xE000020B);
        PageActions.Click(m.Page.RollBackButton);
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;
        Assert.EndsWith("(Windows setup error 0xE000020B)", m.Page.Status.Text);
    });

    [Fact]
    public Task A_device_whose_id_cannot_be_passed_on_is_said_and_no_question_goes_to_Windows_and_the_page_goes_on() => UiThread.Run(async () =>
    {
        var m = new Machine();
        m.Devices.Add(Made("Odd \"one\"", "Camera"));   // the quote is in its instance id too
        await m.Pick("Odd \"one\"");
        PageActions.Click(m.Page.UninstallButton);
        PageActions.Click(m.Page.Strip.ShownButtons[0]);
        await m.Page.Changed;

        Assert.Empty(m.Scripts);
        Assert.Contains("will not pass on to Windows' tool", m.Page.Strip.Text);
        Assert.True(m.Page.UninstallButton.IsEnabled);
        Assert.True(m.Page.ScanButton.IsEnabled);
    });

    [Fact]
    public Task A_question_that_is_left_open_is_closed_when_another_change_starts() => UiThread.Run(async () =>
    {
        var m = new Machine();
        await m.Pick("Intel Wi-Fi 6 AX201");   // does not work now: disabling it needs no question of its own
        PageActions.Click(m.Page.UninstallButton);
        Assert.True(m.Page.Strip.IsOpen);
        PageActions.Click(m.Page.DisableButton);
        await m.Page.Changed;
        Assert.False(m.Page.Strip.IsOpen);
        Assert.Single(m.Scripts);
    });

    [Fact]
    public Task Scan_for_changes_asks_Windows_once_and_reads_the_devices_again() => UiThread.Run(async () =>
    {
        var m = new Machine();
        await m.Page.LoadAsync();
        Assert.True(m.Page.ScanButton.IsEnabled);   // with no device picked, once the list is read
        m.Devices.Add(Made("New thing", "Camera"));

        PageActions.Click(m.Page.ScanButton);
        await m.Page.Changed;

        Assert.True(m.Page.ScanButton.IsEnabled);
        Assert.Equal(RightsScripts.ScanDevices(), Assert.Single(m.Scripts));
        Assert.Contains(m.Page.Shown, d => d.Name == "New thing");
        Assert.Equal("Windows has looked for hardware changes.", m.Page.Status.Text);
    });

    [Fact]
    public Task Every_control_has_a_name_in_both_languages() => UiThread.Run(async () =>
    {
        foreach (string language in new[] { "en", "nb" })
        {
            Texts.Language = language;
            var page = new DevicesPage(false, Several);
            await page.LoadAsync();
            Assert.Empty(PageActions.Unnamed(page));
        }
        Texts.Language = "en";
    });
}
