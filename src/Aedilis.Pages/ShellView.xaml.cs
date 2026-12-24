using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Aedilis.Pages;

/// <summary>The pages that are built.</summary>
public enum AedilisPage { Services, Events }

/// <summary>What the program was started with: <c>aedilis [services|events] [--settings file]</c>. Without a page's name, or with one
/// that is not known, the Services page is shown; the settings file is Roda's, when Roda starts the program and knows where it keeps it.</summary>
public sealed record StartOptions(AedilisPage Page, string? SettingsFile)
{
    public static StartOptions Parse(IReadOnlyList<string> args)
    {
        var page = AedilisPage.Services;
        string? settings = null;
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] == "--settings" && i + 1 < args.Count) settings = args[++i];
            else if (IsPageName(args[i])) page = PageNamed(args[i]);
        }
        return new StartOptions(page, settings);
    }

    public static AedilisPage PageNamed(string? name) =>
        string.Equals(name?.Trim(), "events", StringComparison.OrdinalIgnoreCase) ? AedilisPage.Events : AedilisPage.Services;

    private static bool IsPageName(string name) =>
        name.Trim().Equals("services", StringComparison.OrdinalIgnoreCase) || name.Trim().Equals("events", StringComparison.OrdinalIgnoreCase);

    /// <summary>The name that <see cref="PageNamed"/> turns back into the page.</summary>
    public static string NameOf(AedilisPage page) => page == AedilisPage.Events ? "events" : "services";
}

/// <summary>What the window holds: a strip with the pages that are built and the tools whose pages are not (they open Windows' own
/// tool), and the page that is shown. A page is made the first time it is shown and kept, so what it holds stays when another page
/// is shown and this one is shown again.</summary>
public partial class ShellView : UserControl, IDisposable
{
    private readonly Func<ServicesPage> _makeServices;
    private readonly Func<EventsPage> _makeEvents;
    private ServicesPage? _services;
    private EventsPage? _events;

    /// <param name="dark">Roda's Dark look; Metal Light when false.</param>
    /// <param name="makeServices">How the Services page is made: with Windows' own data unless a test or a picture gives made-up data.</param>
    /// <param name="makeEvents">How the Events page is made.</param>
    public ShellView(bool dark = false, Func<ServicesPage>? makeServices = null, Func<EventsPage>? makeEvents = null)
    {
        _makeServices = makeServices ?? (() => new ServicesPage(dark));
        _makeEvents = makeEvents ?? (() => new EventsPage(dark));
        Look.Palette.Apply(Resources, dark);
        InitializeComponent();
        Tool(TasksButton, Phrase.Tasks, WindowsTools.TaskScheduler);
        Tool(DevicesButton, Phrase.Devices, WindowsTools.DeviceManager);
        Tool(RegistryButton, Phrase.Registry, WindowsTools.RegistryEditor);
        ServicesTab.Click += async (_, _) => await ShowPageAsync(AedilisPage.Services);
        EventsTab.Click += async (_, _) => await ShowPageAsync(AedilisPage.Events);
    }

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    public AedilisPage Current { get; private set; }

    internal ServicesPage? ServicesPage => _services;

    internal EventsPage? EventsPage => _events;

    internal object? Shown => Host.Content;

    /// <summary>Shows a page, making and reading it the first time. Showing the page that is shown again changes nothing.</summary>
    public async Task ShowPageAsync(AedilisPage page)
    {
        Current = page;
        Select(ServicesTab, page == AedilisPage.Services);
        Select(EventsTab, page == AedilisPage.Events);
        if (page == AedilisPage.Services)
        {
            bool first = _services == null;
            Host.Content = _services ??= _makeServices();
            if (first) await _services.LoadAsync();
            _services.FocusSearch();
        }
        else
        {
            bool first = _events == null;
            Host.Content = _events ??= _makeEvents();
            if (first) await _events.LoadAsync();
            _events.FocusSearch();
        }
    }

    public void Dispose() => _events?.Dispose();

    private static void Select(Button tab, bool on)
    {
        tab.Tag = on ? "sel" : null;
        AutomationProperties.SetItemStatus(tab, on ? Texts.Say(Phrase.Selected) : "");
    }

    // a button for a tool whose page is not built: its name says what it is, its help text says that it opens Windows' own tool
    private void Tool(Button button, Phrase name, string file)
    {
        button.Content = Texts.Say(name) + " ↗";
        AutomationProperties.SetName(button, Texts.Say(name));
        AutomationProperties.SetHelpText(button, Texts.Say(Phrase.OpensWindowsTool));
        button.Click += (_, _) => OpenTool(file);
    }
}
