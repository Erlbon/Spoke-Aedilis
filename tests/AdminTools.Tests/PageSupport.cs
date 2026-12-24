using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AdminTools.Engine.Events;

namespace AdminTools.Tests;

/// <summary>Runs a test body on one STA thread with its own dispatcher, as WPF controls need. Every page test goes through it, and
/// the tests that use it share one collection, so they run one after the other: the pages' words (Texts.Language) are one setting.</summary>
internal static class UiThread
{
    private static readonly Lazy<Dispatcher> Ui = new(Start);

    private static Dispatcher Start()
    {
        Dispatcher? dispatcher = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true, Name = "UI for the page tests" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return dispatcher!;
    }

    public static Task Run(Func<Task> body) => Ui.Value.InvokeAsync(body).Task.Unwrap();
}

[CollectionDefinition("UI")]
public sealed class UiCollection;

/// <summary>What a person or a screen reader does with a page, without a window: a click, a look at the names of the controls, a picture.</summary>
internal static class PageActions
{
    public static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>The buttons, boxes and lists of the page that have no name a screen reader could say.</summary>
    public static IReadOnlyList<string> Unnamed(DependencyObject root)
    {
        var unnamed = new List<string>();
        void Visit(DependencyObject node)
        {
            string name = AutomationProperties.GetName(node);
            if (name.Length == 0 && node is ContentControl { Content: string text }) name = text;
            if (name.Length == 0 && node is Button or ToggleButton or TextBox or ComboBox or ListBox)
                unnamed.Add($"{node.GetType().Name} {(node as FrameworkElement)?.Name}");
            foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) Visit(child);
        }
        Visit(root);
        return unnamed;
    }

    /// <summary>The page as a picture, on the background Roda's window would give it. Laid out and drawn in memory: no window is made.</summary>
    public static async Task<BitmapSource> Render(FrameworkElement page, int width, int height)
    {
        var frame = new Border { Background = (Brush)page.FindResource("SettingsWindowBackground"), Child = page, Width = width, Height = height };
        frame.Measure(new Size(width, height));
        frame.Arrange(new Rect(0, 0, width, height));
        frame.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.Background);
        frame.UpdateLayout();
        var picture = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(frame);
        return picture;
    }

    public static void SavePng(BitmapSource picture, string file)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}

/// <summary>A made-up log for the Events page. Its events come newest first, a page at a time, narrowed by the filter as Windows
/// narrows a real log (levels, time) and as the reader does (words).</summary>
internal sealed class FakeLog
{
    public IReadOnlyList<EventEntry> Events { get; }

    /// <summary>What the page opened, in order.</summary>
    public List<(EventSource Source, EventFilter Filter)> Opened { get; } = [];

    /// <summary>The log that Windows would not open without administrator rights.</summary>
    public string? NeedsRightsFor { get; set; }

    /// <summary>When true a page read waits until it is stopped, then returns the first events it had matched, as a word search
    /// through a big log that matches little would.</summary>
    public bool Stuck { get; set; }

    /// <summary>Set when a stuck read has begun.</summary>
    public ManualResetEventSlim Reading { get; } = new();

    public FakeLog(IReadOnlyList<EventEntry> events) => Events = events;

    /// <summary>A log of <paramref name="count"/> events, one a minute, the newest a minute ago. Every fifth is an error, every
    /// fifth after that a warning, the rest information.</summary>
    public static FakeLog Of(int count)
    {
        var now = DateTimeOffset.Now;
        return new FakeLog(Enumerable.Range(0, count).Select(i => new EventEntry(
            RecordId: count - i,
            Severity: (i % 5) switch { 0 => EventSeverity.Error, 1 => EventSeverity.Warning, _ => EventSeverity.Information },
            Time: now.AddMinutes(-1 - i),
            Source: i % 2 == 0 ? "Service Control Manager" : "Kernel-Power",
            Id: 7000 + i % 40,
            Log: "System",
            Computer: "TESTPC",
            Message: $"Event number {i}\r\nand a second line",
            Xml: $"<Event xmlns=\"http://schemas.microsoft.com/win/2004/08/events/event\"><System><EventRecordID>{count - i}</EventRecordID></System></Event>")).ToList());
    }

    public IEventPages Open(EventSource source, EventFilter filter)
    {
        lock (Opened) Opened.Add((source, filter));
        if (source.Path == NeedsRightsFor) throw new NeedsRightsException(source.Path, new UnauthorizedAccessException());
        return new Pages(this, filter);
    }

    private sealed class Pages(FakeLog log, EventFilter filter) : IEventPages
    {
        private readonly List<EventEntry> _matching = log.Events.Where(e =>
            (filter.Severities.Count == 0 || filter.Severities.Contains(e.Severity))
            && (filter.From is not { } since || e.Time >= since)
            && filter.MatchesText(e)).ToList();
        private int _next;

        public bool Finished => _next >= _matching.Count;

        public IReadOnlyList<EventEntry> ReadPage(int count, CancellationToken cancel = default)
        {
            if (log.Stuck)
            {
                log.Reading.Set();
                cancel.WaitHandle.WaitOne();
                count = 3;
            }
            var page = _matching.Skip(_next).Take(count).ToList();
            _next += page.Count;
            return page;
        }

        public void Dispose()
        {
        }
    }
}
