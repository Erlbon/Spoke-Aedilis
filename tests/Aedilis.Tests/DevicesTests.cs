using System.Text;
using Aedilis.Engine.Devices;
using Aedilis.Pages;

namespace Aedilis.Tests;

[Collection("UI")]
public class DevicesTests
{
    public DevicesTests() => Texts.Language = "en";

    internal static DeviceEntry Made(string name, string cls = "Keyboard", bool present = true, int problem = 0, string maker = "Contoso",
        string hardwareId = "HID\\VID_1234&PID_5678") =>
        new($"ROOT\\{cls}\\{name}", name, cls, maker, present, problem, "10.0.26100.1", new DateTime(2006, 6, 21), "Microsoft", [hardwareId]);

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
