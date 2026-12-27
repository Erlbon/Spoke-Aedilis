using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;
using Aedilis.Engine;
using Aedilis.Engine.Events;
using Aedilis.Engine.Rights;
using Microsoft.Win32;

namespace Aedilis.Pages;

/// <summary>The Events page: a log of this PC, or a saved .evtx file, newest first, a page at a time, narrowed by level, time and
/// words. It can save what it shows. It never clears or changes a log. A log that Windows keeps from a plain user (Security) is read
/// from a copy of its last 7 days that Windows' own PowerShell makes after one question (<see cref="RightsScripts.CopyLog"/>).</summary>
public partial class EventsPage : UserControl, IToolPage, IDisposable
{
    private const int PageSize = 200;
    private const int CopyDays = 7;
    private static readonly string[] WindowsLogs = ["Application", "Security", "Setup", "System"];

    private readonly Func<EventSource, EventFilter, IEventPages> _open;
    private readonly Func<IReadOnlyList<LogInfo>> _listLogs;
    private readonly ObservableCollection<EventRow> _items = [];
    private readonly ObservableCollection<LogChoice> _logs = [];
    private readonly (ToggleButton Button, EventSeverity Severity)[] _levels;
    // one read or save at a time: a newer one cancels the one running and takes its turn at the gate
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource _cancel = new();
    private IEventPages? _pages;
    private string? _message;      // what the status line says in place of the count: a problem, or what was saved
    private bool _needsRights, _fillingLogs, _busy, _saving, _asking, _stopped;
    private int _readSoFar;
    private string? _copyFile, _copyOf;   // the copy of a log that needed rights, and the name of that log
    private DateTime _copyTime;

    /// <param name="dark">Roda's Dark look; Metal Light when false.</param>
    /// <param name="open">How a log is opened for reading: Windows' own unless a test or a picture gives made-up events.</param>
    /// <param name="listLogs">Where the list of logs comes from: Windows' own unless a test or a picture gives made-up ones.</param>
    public EventsPage(bool dark = false, Func<EventSource, EventFilter, IEventPages>? open = null, Func<IReadOnlyList<LogInfo>>? listLogs = null)
    {
        _open = open ?? ((source, filter) => new EventReader(source, filter));
        _listLogs = listLogs ?? EventCatalogue.ListWithEvents;
        Look.Palette.Apply(Resources, dark);
        InitializeComponent();
        _levels = [(CriticalToggle, EventSeverity.Critical), (ErrorToggle, EventSeverity.Error), (WarningToggle, EventSeverity.Warning),
                   (InformationToggle, EventSeverity.Information), (VerboseToggle, EventSeverity.Verbose)];

        List.ItemsSource = _items;
        LogBox.ItemsSource = _logs;
        foreach (string name in new[] { "System", "Application", "Security", "Setup" }) _logs.Add(new LogChoice(name, name, EventSource.Log(name)));
        LogBox.SelectedIndex = 0;
        TimeBox.ItemsSource = new[]
        {
            new TimeChoice(Phrase.AnyTime, null), new TimeChoice(Phrase.LastHour, TimeSpan.FromHours(1)), new TimeChoice(Phrase.Last24Hours, TimeSpan.FromHours(24)),
            new TimeChoice(Phrase.Last7Days, TimeSpan.FromDays(7)), new TimeChoice(Phrase.Last30Days, TimeSpan.FromDays(30)),
        };
        TimeBox.SelectedIndex = 0;
        PickGeneral(true);

        LogBox.SelectionChanged += async (_, _) => { if (!_fillingLogs) await RestartAsync(); };
        TimeBox.SelectionChanged += async (_, _) => await RestartAsync();
        foreach (var (button, _) in _levels)
        {
            button.Checked += async (_, _) => await RestartAsync();
            button.Unchecked += async (_, _) => await RestartAsync();
        }
        SearchBox.TextChanged += async (_, _) => await RestartAsync(TimeSpan.FromMilliseconds(350));
        SearchBox.PreviewKeyDown += OnSearchKey;
        PreviewKeyDown += OnPageKey;
        OlderButton.Click += async (_, _) => await ReadOlderAsync();
        OpenFileButton.Click += (_, _) => OpenFileWithDialog();
        OpenToolButton.Click += (_, _) => OpenTool(WindowsTools.EventViewer);
        AskRightsButton.Click += async (_, _) => await AskForRightsAsync();
        BackButton.Content = Texts.Say(Phrase.BackTo, SystemLog);
        BackButton.Click += (_, _) => LogBox.SelectedItem = _logs.First(l => l.Name == SystemLog && !l.Source.IsFile);
        StopButton.Click += (_, _) => Stop();
        GeneralButton.Click += (_, _) => PickGeneral(true);
        XmlButton.Click += (_, _) => PickGeneral(false);
        List.SelectionChanged += (_, _) => ShowDetails();
        CommandBindings.Add(new CommandBinding(NavigationCommands.Refresh, async (_, _) => await RefreshAsync(), (_, e) => e.CanExecute = !_saving && !_asking));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopyPicked(), (_, e) => e.CanExecute = List.SelectedItem != null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SaveAs, (_, _) => SaveWithDialog(), (_, e) => e.CanExecute = !_busy && _pages != null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => FocusSearch()));
    }

    /// <summary>Runs a script with administrator rights and gives its exit code: Windows' own question and PowerShell, unless a test
    /// gives made-up answers.</summary>
    public Func<string, Task<int>> Elevate { get; set; } = Elevation.RunAsync;

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    /// <summary>The folder for the copies of logs: one of this Spoke's own, so that nothing else is in it.</summary>
    public string CopyFolder { get; set; } = DefaultCopyFolder;

    /// <summary>In the temp folder. A program with administrator rights has it straight under Windows' own folder, where only an
    /// administrator can make one: in the temp folder any program could put a link to another folder in its place, and
    /// <see cref="DeleteLeftoverCopies"/> would delete that folder's files.</summary>
    public static string DefaultCopyFolder => Path.Combine(SingleInstance.IsElevated ? StagingParent : Path.GetTempPath(), "Spoke-Aedilis");

    /// <summary>Makes the folder for copies; one made with administrator rights is closed to everyone else.</summary>
    internal static void MakeCopyFolder(string folder)
    {
        if (!SingleInstance.IsElevated)
        {
            Directory.CreateDirectory(folder);
            return;
        }
        var rights = new DirectorySecurity();
        rights.SetSecurityDescriptorSddlForm("O:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)");
        new DirectoryInfo(folder).Create(rights);
    }

    /// <summary>Where the elevated copy of a log is exported to before the Spoke, with its own rights (limited, once the export is
    /// done, to looking inside this one folder and deleting it), moves the file into <see cref="CopyFolder"/> and deletes this
    /// folder: named the same way <see cref="RightsScripts.CopyLog"/> names it, straight under Windows' own folder.</summary>
    public static string StagingFolder(string stagingId) => Path.Combine(StagingParent, "Spoke-Aedilis-" + stagingId);

    /// <summary>Windows' own folder; a test names one of its own, because no program without rights can create anything in that one.</summary>
    public static string StagingParent { get; set; } = Path.GetDirectoryName(Environment.SystemDirectory)!;

    /// <summary>Deletes the copies of logs that an earlier run left behind because it was ended by force.</summary>
    public static void DeleteLeftoverCopies(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string file in Directory.EnumerateFiles(folder, "*.evtx")) TryDelete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a folder that cannot be listed must not keep the program from starting
        }
    }

    /// <summary>Deletes the staging folders (<see cref="StagingFolder"/>, shared by <see cref="RightsScripts.CopyLog"/> and
    /// <see cref="RightsScripts.ListAllTasks"/>) that an earlier run left behind under Windows' own folder because it was
    /// ended by force before it could move its file out and delete its own folder. Nothing else cleans these up the way Windows
    /// cleans its own Temp folder. The asking user's own rights on the folder (delete it and what is in it) are enough, whether
    /// the file was handed over or not.</summary>
    public static void DeleteLeftoverStagingFolders()
    {
        try
        {
            foreach (string folder in Directory.EnumerateDirectories(StagingParent, "Spoke-Aedilis-*")) TryDeleteFolder(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a folder that cannot be listed must not keep the program from starting
        }
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Reads the first events of the log and lists the logs of this PC. The list of logs is slow, so it is read while the
    /// events are; the wait line runs until both are done.</summary>
    public Task LoadAsync() => Run(async cts =>
    {
        var logs = Task.Run(_listLogs);
        try
        {
            await ReadFirstAsync(cts);
        }
        finally
        {
            // the list of logs does not depend on the filter: a read that was replaced or stopped still waits for it
            await FillLogsWhenListedAsync(logs);
        }
    });

    /// <summary>Reads the log again from its newest event, with the filter as it stands. <paramref name="delay"/> lets a word being typed finish.</summary>
    public Task RestartAsync(TimeSpan? delay = null) => Run(async cts =>
    {
        if (delay is { } wait) await Task.Delay(wait, cts.Token);
        await ReadFirstAsync(cts);
    });

    /// <summary>Reads again. A log that is shown from a copy is copied again, which asks Windows again; any other is read as it is.</summary>
    public Task RefreshAsync() => ShowingCopy ? AskForRightsAsync() : RestartAsync();

    /// <summary>Asks Windows once for rights, has its PowerShell copy the last 7 days of the log into a file of this Spoke's own, and
    /// shows that copy as the log. The copy is deleted when another log is shown, when the page is closed and when a newer copy is made.</summary>
    public Task AskForRightsAsync() => Run(async cts =>
    {
        var log = CurrentLog;
        string stagingId = Guid.NewGuid().ToString("N");
        string file = Path.Combine(CopyFolder, stagingId + ".evtx");
        try
        {
            MakeCopyFolder(CopyFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _message = Texts.Say(Phrase.CouldNotMakeCopyFolder, e.Message);
            return;
        }
        _message = null;
        _asking = true;
        UpdateEnabled();
        BeginWait(Texts.Say(Phrase.WaitingForWindows), stoppable: false);
        int code;
        try
        {
            code = await Elevate(RightsScripts.CopyLog(log.Name, new EventFilter { From = DateTimeOffset.Now.AddDays(-CopyDays) }.ToXPath(), stagingId,
                WindowsIdentity.GetCurrent().User!.Value));
        }
        finally
        {
            _asking = false;
        }
        var outcome = RightsOutcomes.Of(code);
        if (outcome != RightsOutcome.Done)
        {
            _message = outcome == RightsOutcome.Cancelled
                ? Texts.Say(Phrase.AnsweredNo)
                : Texts.Say(Phrase.CouldNotCopyLog, log.Name, outcome == RightsOutcome.NoReason
                    ? Texts.Say(Phrase.PowerShellNoReason)
                    : $"{RightsOutcomes.WindowsMessage(code)} {Texts.Say(Phrase.WindowsError, code)}");
            return;
        }
        // the script left the copy in a folder of its own, straight under Windows' own folder: moved out here, with the
        // Spoke's own rights (now limited to this one folder), because the script must never write to a path the asking process
        // gave it (card 4274A, the redirect fix)
        string staging = StagingFolder(stagingId);
        try
        {
            File.Move(Path.Combine(staging, "log.evtx"), file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _message = Texts.Say(Phrase.CouldNotCopyLog, log.Name, e.Message);
            return;
        }
        finally
        {
            TryDeleteFolder(staging);
        }
        ClearEvents();   // closes what was read from an older copy, so that it can be deleted
        DeleteCopy();
        (_copyFile, _copyOf, _copyTime) = (file, log.Name, DateTime.Now);
        await ReadFirstAsync(cts);
    });

    /// <summary>Opens a saved .evtx file as a log of its own, at the top of the list of logs.</summary>
    public Task OpenFileAsync(string file)
    {
        string name = Path.GetFileName(file);
        var choice = new LogChoice(name, name, EventSource.File(file));
        _fillingLogs = true;
        _logs.Insert(0, choice);
        LogBox.SelectedItem = choice;
        _fillingLogs = false;
        return RestartAsync();
    }

    /// <summary>Saves what matches the level, time and words: .evtx through Windows (the words are not applied there), .csv and .xml by
    /// reading every matching event.</summary>
    public Task SaveAsync(string file) => Run(async cts =>
    {
        var log = CurrentLog;
        var filter = CurrentFilter();
        _saving = true;
        UpdateEnabled();
        _readSoFar = 0;
        string extension = Path.GetExtension(file).ToLowerInvariant();
        bool evtx = extension == ".evtx";
        // Windows' own export of an .evtx file cannot be stopped or counted; reading events for .csv and .xml can
        BeginWait(Texts.Say(Phrase.Saving), evtx ? null : () => Texts.Say(Phrase.EventsRead, Volatile.Read(ref _readSoFar)), stoppable: !evtx);
        _message = null;
        try
        {
            if (evtx)
            {
                await Task.Run(() => WriteThenReplace(file, temp => EventExport.SaveEvtx(SourceOf(log), filter, temp)), cts.Token);
                _message = Texts.Say(filter.Text.Length > 0 ? Phrase.SavedToEvtx : Phrase.SavedTo, Path.GetFileName(file));
            }
            else
            {
                await Task.Run(() => WriteThenReplace(file, temp =>
                {
                    using var to = new StreamWriter(temp, false, new UTF8Encoding(true));
                    var all = ReadAll(SourceOf(log), filter, cts.Token);
                    if (extension == ".csv") EventExport.WriteCsv(to, all);
                    else EventExport.WriteXml(to, all);
                }), cts.Token);
                _message = Texts.Say(Phrase.SavedTo, Path.GetFileName(file));
            }
        }
        catch (OperationCanceledException)
        {
            _message = Texts.Say(Phrase.StoppedSaving);
        }
        catch (Exception e)   // a folder that cannot be written to, a full disk, a log that cannot be read
        {
            _message = Texts.Say(Phrase.CouldNotSave, e.Message);
        }
        finally
        {
            _saving = false;
        }
    });

    /// <summary>Waits until no read or save is running.</summary>
    internal async Task SettledAsync()
    {
        await _gate.WaitAsync();
        _gate.Release();
    }

    internal IReadOnlyList<EventEntry> Shown => _items.Select(r => r.Entry).ToList();

    internal EventEntry? Picked => (List.SelectedItem as EventRow)?.Entry;

    internal EventFilter CurrentFilter()
    {
        var back = (TimeBox.SelectedItem as TimeChoice)?.Span;
        return new EventFilter
        {
            Severities = _levels.Where(l => l.Button.IsChecked == true).Select(l => l.Severity).ToList(),
            From = back is { } span ? DateTimeOffset.Now - span : null,
            Text = SearchBox.Text.Trim(),
        };
    }

    public void Dispose()
    {
        _cancel.Cancel();
        _pages?.Dispose();
        DeleteCopy();
    }

    private const string SystemLog = "System";

    private LogChoice CurrentLog => (LogChoice)LogBox.SelectedItem;

    private bool ShowingCopy => _copyFile != null && CurrentLog.Name == _copyOf;

    // The copy stands in for the log it was made of; every other log is read as Windows has it.
    private EventSource SourceOf(LogChoice log) => _copyFile != null && log.Name == _copyOf ? EventSource.File(_copyFile) : log.Source;

    private void DeleteCopy()
    {
        if (_copyFile != null) TryDelete(_copyFile);
        _copyFile = _copyOf = null;
    }

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // a file that is still open or held by a scanner stays until the next start deletes it
    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // A new read or save cancels the one running and waits for it; one that was replaced while it waited does nothing.
    private async Task Run(Func<CancellationTokenSource, Task> work)
    {
        _cancel.Cancel();
        _stopped = false;
        var mine = _cancel = new CancellationTokenSource();
        await _gate.WaitAsync();
        _busy = true;
        UpdateEnabled();
        try
        {
            if (mine.IsCancellationRequested && !ReferenceEquals(mine, _cancel)) return;
            await work(mine);
        }
        catch (OperationCanceledException)
        {
            // replaced by a newer filter, or stopped before it began: nothing to show
        }
        finally
        {
            _busy = false;
            if (ReferenceEquals(mine, _cancel)) Finish();
            _gate.Release();
        }
    }

    private async Task ReadFirstAsync(CancellationTokenSource cts)
    {
        ClearEvents();
        var log = CurrentLog;
        if (log.Name != _copyOf) DeleteCopy();
        var filter = CurrentFilter();
        BeginWait(Texts.Say(Phrase.ReadingLog, log.Name));
        await Guarded(log, async () =>
        {
            _pages = await Task.Run(() => _open(SourceOf(log), filter), cts.Token);
            await ReadMoreAsync(cts);
        });
    }

    private Task ReadOlderAsync() => Run(async cts =>
    {
        if (_pages == null) return;
        _message = null;
        BeginWait(Texts.Say(Phrase.ReadingLog, CurrentLog.Name));
        await Guarded(CurrentLog, () => ReadMoreAsync(cts));
    });

    // A page the user stopped holds what was read so far; one that a newer filter replaced is dropped with the list it belonged to.
    private async Task ReadMoreAsync(CancellationTokenSource cts)
    {
        var pages = _pages!;
        var page = await Task.Run(() => pages.ReadPage(PageSize, cts.Token), cts.Token);
        if (cts.IsCancellationRequested && !ReferenceEquals(cts, _cancel)) return;
        foreach (var entry in page) _items.Add(MakeRow(entry));
    }

    private async Task Guarded(LogChoice log, Func<Task> read)
    {
        try
        {
            await read();
        }
        catch (NeedsRightsException) when (!log.Source.IsFile)   // the Windows question can copy a log, not make a file readable
        {
            _needsRights = true;
        }
        catch (NeedsRightsException)
        {
            _message = Texts.Say(Phrase.FileNeedsRights, log.Name);
        }
        catch (Exception e) when (e is not OperationCanceledException)   // Windows' own words: the log is gone, the file is damaged, the service is off
        {
            _message = Texts.Say(Phrase.CouldNotReadLog, log.Name, e.Message);
        }
    }

    // the events are read while they are written, so that a big log is never in memory as a whole
    private IEnumerable<EventEntry> ReadAll(EventSource source, EventFilter filter, CancellationToken cancel)
    {
        using var reader = _open(source, filter);
        int read = 0;
        while (!reader.Finished)
        {
            var page = reader.ReadPage(500, cancel);
            cancel.ThrowIfCancellationRequested();
            Volatile.Write(ref _readSoFar, read += page.Count);
            foreach (var entry in page) yield return entry;
        }
    }

    // Writes under a fresh name first (Windows' own export will not write over a file) and only replaces the old file, if any, once
    // that has succeeded: a stop or a full disk never costs the user the old one
    private static void WriteThenReplace(string file, Action<string> write)
    {
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            write(temp);
            // the Save box already asked to replace the old file; File.Replace does that as one step, so there is never a moment
            // where neither the old nor the new file is at that path
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private void ClearEvents()
    {
        _pages?.Dispose();
        _pages = null;
        _items.Clear();
        _message = null;
        _needsRights = false;
    }

    private void BeginWait(string text, Func<string>? percent = null, bool stoppable = true)
    {
        Status.Begin(text, percent);
        StopButton.Visibility = stoppable ? Visibility.Visible : Visibility.Collapsed;
    }

    // The newest operation ends the wait; the notice and the status line say how it went.
    private void Finish()
    {
        StopButton.Visibility = Visibility.Collapsed;
        NoticeButtons.Visibility = _needsRights ? Visibility.Visible : Visibility.Collapsed;
        CopyNote.Visibility = ShowingCopy ? Visibility.Visible : Visibility.Collapsed;
        if (ShowingCopy) CopyNote.Text = Texts.Say(Phrase.CopyOfLog, CurrentLog.Name, _copyTime.ToString("t", CultureInfo.CurrentCulture));
        string status = "";
        Notice.Visibility = Visibility.Visible;
        if (_needsRights)
        {
            Notice.Text = Texts.Say(Phrase.NeedsRightsText, CurrentLog.Name);
            status = _message ?? "";
        }
        else if (_message == null && _items.Count == 0 && !_stopped) Notice.Text = Texts.Say(Phrase.NoEvents);
        else
        {
            Notice.Visibility = Visibility.Collapsed;
            status = _message ?? Texts.Say(_stopped ? Phrase.StoppedReading : _pages is { Finished: true } ? Phrase.EventsAll : Phrase.EventsNewest, _items.Count);
        }
        Status.End(status);
        UpdateEnabled();
    }

    private void UpdateEnabled()
    {
        Filters.IsEnabled = !_saving && !_asking;
        SearchBox.IsEnabled = !_saving && !_asking;
        AskRightsButton.IsEnabled = !_asking;
        BackButton.IsEnabled = !_asking;
        OlderButton.IsEnabled = !_busy && _pages is { Finished: false };
        CommandManager.InvalidateRequerySuggested();
    }

    private void Stop()
    {
        _stopped = true;
        _cancel.Cancel();
    }

    private async Task FillLogsWhenListedAsync(Task<IReadOnlyList<LogInfo>> logs)
    {
        if (!logs.IsCompleted) Status.Step(Texts.Say(Phrase.ListingLogs));
        IReadOnlyList<LogInfo> found;
        try
        {
            found = await logs;
        }
        catch (Exception)   // Windows' list of logs can fail in many ways: the four standard logs stay, and reading one says why
        {
            return;
        }
        FillLogs(found);
    }

    private void FillLogs(IReadOnlyList<LogInfo> found)
    {
        var current = CurrentLog;
        _fillingLogs = true;
        var files = _logs.Where(l => l.Source.IsFile).ToList();
        _logs.Clear();
        foreach (var file in files) _logs.Add(file);
        // Windows' own logs first, then the rest, as Event Viewer lists them
        foreach (var info in found.OrderBy(l => WindowsLogRank(l.Name)).ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
            _logs.Add(new LogChoice(info.Name, info.Count is { } n ? $"{info.Name} ({n.ToString("N0", CultureInfo.CurrentCulture)})" : info.Name, EventSource.Log(info.Name)));
        if (!_logs.Any(l => l.Source == current.Source)) _logs.Insert(files.Count, current);
        LogBox.SelectedItem = _logs.First(l => l.Source == current.Source);
        _fillingLogs = false;
    }

    private static int WindowsLogRank(string name)
    {
        int rank = Array.IndexOf(WindowsLogs, name);
        return rank >= 0 ? rank : WindowsLogs.Length;
    }

    private EventRow MakeRow(EventEntry entry)
    {
        var (phrase, brush) = entry.Severity switch
        {
            EventSeverity.Critical => (Phrase.LevelCritical, "RodaBarBatteryLow"),
            EventSeverity.Error => (Phrase.LevelError, "RodaBarBatteryLow"),
            EventSeverity.Warning => (Phrase.LevelWarning, "LevelWarn"),
            EventSeverity.Verbose => (Phrase.LevelVerbose, "RodaBarMuted"),
            _ => (Phrase.LevelInformation, "RodaBarMuted"),
        };
        return new EventRow(entry, Texts.Say(phrase), (Brush)FindResource(brush));
    }

    private void ShowDetails()
    {
        if (List.SelectedItem is not EventRow row)
        {
            PickHint.Visibility = Visibility.Visible;
            Details.Visibility = Visibility.Collapsed;
            return;
        }
        var e = row.Entry;
        PickHint.Visibility = Visibility.Collapsed;
        Details.Visibility = Visibility.Visible;
        FactLevel.Text = row.Level;
        FactTime.Text = row.Time;
        FactSource.Text = e.Source;
        FactId.Text = row.Id;
        FactLog.Text = e.Log;
        FactComputer.Text = e.Computer;
        MessageBox.Text = e.Message;
        XmlBox.Text = Indented(e.Xml);
    }

    // Windows writes well-formed XML, but an event is text from any program: if it will not parse, show it as it came
    internal static string Indented(string xml)
    {
        try
        {
            return XDocument.Parse(xml).ToString();
        }
        catch (XmlException)
        {
            return xml;
        }
    }

    private void PickGeneral(bool general)
    {
        GeneralButton.Tag = general ? "sel" : null;
        XmlButton.Tag = general ? null : "sel";
        AutomationProperties.SetItemStatus(GeneralButton, general ? Texts.Say(Phrase.Selected) : "");
        AutomationProperties.SetItemStatus(XmlButton, general ? "" : Texts.Say(Phrase.Selected));
        MessageBox.Visibility = general ? Visibility.Visible : Visibility.Collapsed;
        XmlBox.Visibility = general ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>What Copy puts on the clipboard for the picked event: its facts and its message, as Event Viewer's "copy details as text".</summary>
    internal static string DetailsText(EventEntry e) => string.Join(Environment.NewLine,
        $"{Texts.Say(Phrase.LogLabel)}: {e.Log}",
        $"{Texts.Say(Phrase.ColSource)}: {e.Source}",
        $"{Texts.Say(Phrase.Time)}: {e.Time.LocalDateTime.ToString("G", CultureInfo.CurrentCulture)}",
        $"{Texts.Say(Phrase.ColEventId)}: {e.Id}",
        $"{Texts.Say(Phrase.Level)}: {e.Severity}",
        $"{Texts.Say(Phrase.Computer)}: {e.Computer}",
        "",
        e.Message);

    private void CopyPicked()
    {
        if (Picked is not { } entry) return;
        try
        {
            Clipboard.SetDataObject(DetailsText(entry), true);
            Status.End(Texts.Say(Phrase.Copied));
        }
        catch (COMException)   // another program holds the clipboard open
        {
            Status.End(Texts.Say(Phrase.CopyFailed));
        }
    }

    private void OpenFileWithDialog()
    {
        var dialog = new OpenFileDialog { Title = Texts.Say(Phrase.OpenTitle), Filter = Texts.Say(Phrase.OpenFilter) };
        if (dialog.ShowDialog() == true) _ = OpenFileAsync(dialog.FileName);
    }

    private void SaveWithDialog()
    {
        string name = string.Concat(CurrentLog.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        var dialog = new SaveFileDialog
        {
            Title = Texts.Say(Phrase.SaveTitle), Filter = Texts.Say(Phrase.SaveFilter), FileName = name, AddExtension = true, OverwritePrompt = true,
        };
        if (dialog.ShowDialog() == true) _ = SaveAsync(dialog.FileName);
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchBox.Text.Length > 0)
        {
            SearchBox.Clear();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && List.Items.Count > 0)
        {
            if (List.SelectedIndex < 0) List.SelectedIndex = 0;
            (List.ItemContainerGenerator.ContainerFromIndex(List.SelectedIndex) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    // Esc stops a read or save that is running
    private void OnPageKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || StopButton.Visibility != Visibility.Visible) return;
        Stop();
        e.Handled = true;
    }

    /// <summary>One line of the list. Its text is what a screen reader says for the line.</summary>
    private sealed class EventRow(EventEntry entry, string level, Brush levelBrush)
    {
        public EventEntry Entry { get; } = entry;
        public string Level { get; } = level;
        public Brush LevelBrush { get; } = levelBrush;
        public string Time => Entry.Time.LocalDateTime.ToString("G", CultureInfo.CurrentCulture);
        public string Source => Entry.Source;
        public string Id => Entry.Id.ToString(CultureInfo.CurrentCulture);
        public string FirstLine { get; } = FirstLineOf(entry.Message);

        public override string ToString() => $"{Level}, {Time}, {Source}, {Texts.Say(Phrase.ColEventId)} {Id}: {FirstLine}";

        private static string FirstLineOf(string message)
        {
            int cut = message.IndexOfAny(['\r', '\n']);
            string line = cut < 0 ? message : message[..cut];
            return line.Length > 300 ? line[..300] : line;
        }
    }

    private sealed class LogChoice(string name, string text, EventSource source)
    {
        public string Name { get; } = name;
        public string Text { get; } = text;
        public EventSource Source { get; } = source;

        /// <summary>The shield beside a log that Windows keeps from a plain user: it asks for rights when it is opened.</summary>
        public Visibility Shield { get; } = name == "Security" && !source.IsFile ? Visibility.Visible : Visibility.Collapsed;

        public override string ToString() => Text;
    }

    private sealed class TimeChoice(Phrase phrase, TimeSpan? span)
    {
        public string Text { get; } = Texts.Say(phrase);
        public TimeSpan? Span { get; } = span;
        public override string ToString() => Text;
    }
}
