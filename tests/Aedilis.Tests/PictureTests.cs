using System.Windows.Media.Imaging;
using Aedilis.Engine;
using Aedilis.Engine.Events;
using Aedilis.Engine.Services;
using Aedilis.Pages;

namespace Aedilis.Tests;

/// <summary>Draws both pages, in both looks and both languages, with made-up data: in memory, never in a window. Set the environment
/// variable AEDILIS_PICTURES to a folder to keep the pictures as PNG files; without it they are drawn and checked, not kept.</summary>
[Collection("UI")]
public class PictureTests
{
    private const int Width = 1100, Height = 700;

    [Fact]
    public Task Both_pages_draw_in_both_looks_and_both_languages_and_in_each_state_that_looks_different() => UiThread.Run(async () =>
    {
        string? folder = Environment.GetEnvironmentVariable("AEDILIS_PICTURES");
        if (folder != null) Directory.CreateDirectory(folder);
        foreach (string language in new[] { "en", "nb" })
        foreach (bool dark in new[] { false, true })
        {
            Texts.Language = language;
            string look = $"{(dark ? "dark" : "light")}-{language}";
            Keep(folder, $"services-{look}", await ServicesPicture(dark, "list"));
            Keep(folder, $"services-reading-{look}", await ServicesPicture(dark, "reading"));
            Keep(folder, $"services-question-{look}", await ServicesPicture(dark, "question"));
            Keep(folder, $"services-refused-{look}", await ServicesPicture(dark, "refused"));
            Keep(folder, $"events-{look}", await EventsPicture(dark, "list"));
            Keep(folder, $"events-reading-{look}", await EventsPicture(dark, "reading"));
            Keep(folder, $"events-needs-rights-{look}", await EventsPicture(dark, "rights"));
            Keep(folder, $"events-copy-{look}", await EventsPicture(dark, "copy"));
            Keep(folder, $"tasks-{look}", await TasksPicture(dark));
            Keep(folder, $"tasks-delete-{look}", await TasksPicture(dark, question: true));
            Keep(folder, $"devices-{look}", await DevicesPicture(dark));
            Keep(folder, $"registry-{look}", await RegistryPicture(dark, "values"));
            Keep(folder, $"registry-found-{look}", await RegistryPicture(dark, "found"));
            Keep(folder, $"registry-closed-{look}", await RegistryPicture(dark, "closed"));
            Keep(folder, $"window-{look}", await WindowPicture(dark));
        }
        Texts.Language = "en";
    });

    private static void Keep(string? folder, string name, BitmapSource picture)
    {
        var pixels = new int[picture.PixelWidth * picture.PixelHeight];
        picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
        Assert.True(pixels.Distinct().Count() > 50, $"{name} is blank");
        if (folder != null) PageActions.SavePng(picture, Path.Combine(folder, name + ".png"));
    }

    private static async Task<BitmapSource> ServicesPicture(bool dark, string state)
    {
        bool waiting = state == "reading";
        using var release = new ManualResetEventSlim(!waiting);
        var page = new ServicesPage(dark, () =>
        {
            release.Wait();
            return Services();
        });
        var loading = page.LoadAsync();
        if (waiting) await Task.Delay(1300);   // long enough for the clock to show 0:01
        else
        {
            await loading;
            string pick = state switch { "question" => "RpcSs", "refused" => "TermService", _ => "AudioEndpointBuilder" };
            page.List.SelectedIndex = page.Shown.ToList().FindIndex(s => s.Name == pick);
            if (state == "question") PageActions.Click(page.StopButton);
            if (state == "refused")
            {
                page.Elevate = _ => Task.FromResult(1058);
                PageActions.Click(page.StartButton);
                await page.Changed;
            }
        }
        var picture = await PageActions.Render(page, Width, Height);
        release.Set();
        await loading;
        return picture;
    }

    private static async Task<BitmapSource> EventsPicture(bool dark, string state)
    {
        var log = new FakeLog(Events());
        log.NeedsRightsFor = state is "rights" or "copy" ? "Security" : null;
        log.Stuck = state == "reading";
        string copyFolder = Path.Combine(Path.GetTempPath(), "aedilis-tests-" + Guid.NewGuid().ToString("N"));
        using var page = new EventsPage(dark, log.Open, () =>
            [new LogInfo("System", 41210), new LogInfo("Application", 9034), new LogInfo("Security", null), new LogInfo("Setup", 112)])
        {
            CopyFolder = copyFolder,
            Elevate = _ => Task.FromResult(0),
        };
        var loading = page.LoadAsync();
        if (state == "reading")
        {
            Assert.True(await Task.Run(() => log.Reading.Wait(TimeSpan.FromSeconds(10))));
            await Task.Delay(1300);
        }
        else
        {
            await loading;
            if (state is "rights" or "copy")
            {
                page.LogBox.SelectedIndex = page.LogBox.Items.Cast<object>().ToList().FindIndex(item => item.ToString()!.StartsWith("Security"));
                await page.SettledAsync();
                if (state == "copy")
                {
                    PageActions.Click(page.AskRightsButton);
                    await page.SettledAsync();
                    page.List.SelectedIndex = 1;
                }
            }
            else page.List.SelectedIndex = 1;
        }
        var picture = await PageActions.Render(page, Width, Height);
        if (state == "reading") PageActions.Click(page.StopButton);
        await loading;
        if (Directory.Exists(copyFolder)) Directory.Delete(copyFolder, true);
        return picture;
    }

    private static async Task<BitmapSource> TasksPicture(bool dark, bool question = false)
    {
        string settings = Path.Combine(Path.GetTempPath(), "aedilis-pictures-" + Guid.NewGuid().ToString("N") + ".json");
        var page = new TasksPage(dark, TasksTests.Several) { Settings = new SpokeSettings(settings) };
        await page.LoadAsync();
        page.List.SelectedIndex = page.Shown.ToList().FindIndex(t => t.Name == "Backup");
        if (question) PageActions.Click(page.DeleteButton);   // asks for the folder for the copies
        return await PageActions.Render(page, Width, Height);
    }

    private static async Task<BitmapSource> DevicesPicture(bool dark)
    {
        var page = new DevicesPage(dark, DevicesTests.Several);
        await page.LoadAsync();
        page.List.SelectedIndex = page.Shown.ToList().FindIndex(d => d.Problem == 28);
        return await PageActions.Render(page, Width, Height);
    }

    private static async Task<BitmapSource> RegistryPicture(bool dark, string state)
    {
        var page = new RegistryPage(dark, RegistryTests.MadeUp());
        await page.LoadAsync();
        await page.GoToAsync(state == "closed" ? @"HKEY_LOCAL_MACHINE\SAM" : @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso\Tool");
        if (state == "values") page.ValueList.SelectedIndex = 3;
        if (state == "found")
        {
            page.FindBox.Text = "contoso";
            await page.FindAsync();
            page.ResultList.SelectedIndex = -1;
        }
        return await PageActions.Render(page, Width, Height);
    }

    private static async Task<BitmapSource> WindowPicture(bool dark)
    {
        using var shell = new ShellView(dark, _ => new ServicesPage(dark, Services));
        await shell.ShowPageAsync(AedilisPage.Services);
        var services = (ServicesPage)shell.Shown!;
        services.List.SelectedIndex = services.Shown.ToList().FindIndex(s => s.Name == "Spooler");
        return await PageActions.Render(shell, Width, Height);
    }

    private static ServiceEntry Svc(string name, string display, ServiceState state, StartKind start, string description, string account, string path, params string[] needs) =>
        new(name, display, description, state, start, account, path, state == ServiceState.Running ? 1000 + name.Length * 37 : 0, true, false, needs);

    private static IReadOnlyList<ServiceEntry> Services() =>
    [
        Svc("RpcSs", "Remote Procedure Call (RPC)", ServiceState.Running, StartKind.Automatic, "The RPCSS service is the Service Control Manager for COM and DCOM servers.", @"NT AUTHORITY\NetworkService", @"%SystemRoot%\system32\svchost.exe -k rpcss -p"),
        Svc("AudioEndpointBuilder", "Windows Audio Endpoint Builder", ServiceState.Running, StartKind.Automatic, "Manages audio devices for the Windows Audio service.", "LocalSystem", @"%SystemRoot%\System32\svchost.exe -k LocalSystemNetworkRestricted -p", "RpcSs"),
        Svc("Audiosrv", "Windows Audio", ServiceState.Running, StartKind.Automatic, "Manages audio for Windows-based programs.", @"NT AUTHORITY\LocalService", @"%SystemRoot%\System32\svchost.exe -k LocalServiceNetworkRestricted -p", "AudioEndpointBuilder", "RpcSs"),
        Svc("Spooler", "Print Spooler", ServiceState.Running, StartKind.Automatic, "Loads files to memory for later printing.", "LocalSystem", @"%SystemRoot%\System32\spoolsv.exe", "RpcSs"),
        Svc("PrintNotify", "Printer Extensions and Notifications", ServiceState.Running, StartKind.Manual, "Opens custom printer dialog boxes and handles notifications from a remote print server.", "LocalSystem", @"%SystemRoot%\System32\svchost.exe -k print", "Spooler"),
        Svc("Fax", "Fax", ServiceState.Stopped, StartKind.Manual, "Lets you send and receive faxes.", @"NT AUTHORITY\NetworkService", @"%SystemRoot%\system32\fxssvc.exe", "Spooler"),
        Svc("BITS", "Background Intelligent Transfer Service", ServiceState.Stopped, StartKind.AutomaticDelayed, "Transfers files in the background using idle network bandwidth.", "LocalSystem", @"%SystemRoot%\System32\svchost.exe -k netsvcs -p", "RpcSs"),
        Svc("Dhcp", "DHCP Client", ServiceState.Running, StartKind.Automatic, "Registers and updates IP addresses and DNS records for this computer.", @"NT AUTHORITY\LocalService", @"%SystemRoot%\system32\svchost.exe -k LocalServiceNetworkRestricted -p", "RpcSs"),
        Svc("Dnscache", "DNS Client", ServiceState.Running, StartKind.Automatic, "Resolves and caches Domain Name System names.", @"NT AUTHORITY\NetworkService", @"%SystemRoot%\system32\svchost.exe -k NetworkService -p", "RpcSs"),
        Svc("wuauserv", "Windows Update", ServiceState.Stopped, StartKind.Manual, "Enables the detection, download, and installation of updates for Windows and other programs.", "LocalSystem", @"%SystemRoot%\system32\svchost.exe -k netsvcs -p", "RpcSs"),
        Svc("WSearch", "Windows Search", ServiceState.Running, StartKind.AutomaticDelayed, "Provides content indexing, property caching, and search results for files, e-mail, and other content.", "LocalSystem", @"%SystemRoot%\system32\SearchIndexer.exe /Embedding", "RpcSs"),
        Svc("Themes", "Themes", ServiceState.Running, StartKind.Automatic, "Provides user experience theme management.", "LocalSystem", @"%SystemRoot%\System32\svchost.exe -k netsvcs -p"),
        Svc("TermService", "Remote Desktop Services", ServiceState.Stopped, StartKind.Disabled, "Allows users to connect interactively to a remote computer.", @"NT AUTHORITY\NetworkService", @"%SystemRoot%\System32\svchost.exe -k NetworkService", "RpcSs"),
        Svc("W32Time", "Windows Time", ServiceState.Paused, StartKind.Manual, "Maintains date and time synchronization on all clients and servers in the network.", @"NT AUTHORITY\LocalService", @"%SystemRoot%\system32\svchost.exe -k LocalService -p"),
    ];

    private static IReadOnlyList<EventEntry> Events()
    {
        var now = DateTimeOffset.Now;
        (EventSeverity Level, string Source, int Id, string Log, string Message)[] pattern =
        [
            (EventSeverity.Information, "Service Control Manager", 7036, "System", "The Print Spooler service entered the running state."),
            (EventSeverity.Error, "Service Control Manager", 7023, "System", "The Windows Update service terminated with the following error:\r\nThe system cannot find the file specified."),
            (EventSeverity.Warning, "Disk", 153, "System", "The IO operation at logical block address 0x3a4f20 for Disk 1 was retried."),
            (EventSeverity.Information, "Microsoft-Windows-Kernel-General", 1, "System", "The system time has changed to 2026-12-24T19:12:41.500Z from 2026-12-24T19:12:41.512Z."),
            (EventSeverity.Critical, "Microsoft-Windows-Kernel-Power", 41, "System", "The system has rebooted without cleanly shutting down first. This error could be caused if the system stopped responding, crashed, or lost power unexpectedly."),
            (EventSeverity.Information, "Microsoft-Windows-Winlogon", 7001, "System", "User Logon Notification for Customer Experience Improvement Program"),
            (EventSeverity.Warning, "Microsoft-Windows-DistributedCOM", 10016, "System", "The application-specific permission settings do not grant Local Activation permission for the COM Server application with CLSID {D63B10C5-BB46-4990-A94F-E40B9D520160}."),
        ];
        return Enumerable.Range(0, 60).Select(i =>
        {
            var p = pattern[i % pattern.Length];
            return new EventEntry(60 - i, p.Level, now.AddMinutes(-3 - i * 7), p.Source, p.Id, p.Log, "WORKSTATION", p.Message,
                $"<Event xmlns=\"http://schemas.microsoft.com/win/2004/08/events/event\"><System><Provider Name=\"{p.Source}\" /><EventID>{p.Id}</EventID><Level>{(int)p.Level}</Level><EventRecordID>{60 - i}</EventRecordID><Channel>{p.Log}</Channel></System><EventData><Data Name=\"param1\">{p.Source}</Data></EventData></Event>");
        }).ToList();
    }
}
