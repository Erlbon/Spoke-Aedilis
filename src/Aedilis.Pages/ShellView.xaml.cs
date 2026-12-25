using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Aedilis.Pages;

/// <summary>The pages that are built.</summary>
public enum AedilisPage { Services, Events, Tasks, Devices }

/// <summary>What the program was started with: <c>aedilis [services|events|tasks|devices] [--settings file]</c>. Without a page's name, or with one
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
            else if (Named(args[i]) is { } named) page = named;
        }
        return new StartOptions(page, settings);
    }

    public static AedilisPage PageNamed(string? name) => Named(name) ?? AedilisPage.Services;

    /// <summary>The name that <see cref="PageNamed"/> turns back into the page.</summary>
    public static string NameOf(AedilisPage page) => page.ToString().ToLowerInvariant();

    private static AedilisPage? Named(string? name) =>
        Enum.GetValues<AedilisPage>().Cast<AedilisPage?>().FirstOrDefault(p => string.Equals(name?.Trim(), p.ToString(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>What the window holds: a strip with the pages that are built and the tools whose pages are not (they open Windows' own
/// tool), and the page that is shown. A page is made the first time it is shown and kept, so what it holds stays when another page
/// is shown and this one is shown again.</summary>
public partial class ShellView : UserControl, IDisposable
{
    private readonly Func<AedilisPage, IToolPage> _make;
    private readonly Dictionary<AedilisPage, IToolPage> _pages = [];
    private readonly Dictionary<AedilisPage, Button> _tabs;

    /// <param name="dark">Roda's Dark look; Metal Light when false.</param>
    /// <param name="make">How a page is made: with Windows' own data unless a test or a picture gives made-up data.</param>
    public ShellView(bool dark = false, Func<AedilisPage, IToolPage>? make = null)
    {
        _make = make ?? (page => page switch
        {
            AedilisPage.Services => new ServicesPage(dark),
            AedilisPage.Events => new EventsPage(dark),
            AedilisPage.Tasks => new TasksPage(dark),
            _ => new DevicesPage(dark),
        });
        Look.Palette.Apply(Resources, dark);
        InitializeComponent();
        Tool(RegistryButton, Phrase.Registry, WindowsTools.RegistryEditor);
        _tabs = new()
        {
            [AedilisPage.Services] = ServicesTab, [AedilisPage.Events] = EventsTab, [AedilisPage.Tasks] = TasksTab, [AedilisPage.Devices] = DevicesTab,
        };
        foreach (var (page, tab) in _tabs) tab.Click += async (_, _) => await ShowPageAsync(page);
    }

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    public AedilisPage Current { get; private set; }

    internal object? Shown => Host.Content;

    /// <summary>Shows a page, making and reading it the first time. Showing the page that is shown again changes nothing.</summary>
    public async Task ShowPageAsync(AedilisPage page)
    {
        Current = page;
        foreach (var (mine, tab) in _tabs) PageParts.Select(tab, mine == page);
        bool first = !_pages.TryGetValue(page, out var shown);
        if (first) _pages[page] = shown = _make(page);
        Host.Content = shown;
        if (first) await shown!.LoadAsync();
        shown!.FocusSearch();
    }

    public void Dispose()
    {
        foreach (var page in _pages.Values.OfType<IDisposable>()) page.Dispose();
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
