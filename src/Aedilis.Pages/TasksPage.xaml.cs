using System.IO;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;
using Aedilis.Engine;
using Aedilis.Engine.Rights;
using Aedilis.Engine.Tasks;

namespace Aedilis.Pages;

/// <summary>The Tasks page: the scheduled tasks with when they run, what they do and how the last run went; searched, filtered,
/// sorted, copied and saved; and the changes to a task that exists: run now, end, disable, enable and delete. Each change is one script
/// that Windows' own PowerShell runs after Windows' own question (<see cref="RightsScripts"/>); the page never runs anything with
/// rights itself. "Show all tasks" has Windows' PowerShell copy the tasks that only an administrator may see.</summary>
public partial class TasksPage : UserControl, IToolPage
{
    private readonly Func<IReadOnlyList<TaskEntry>> _read;
    private readonly ColumnSort _sort;
    private IReadOnlyList<TaskEntry> _all = [];
    private TaskGroup _group;
    private bool _loading, _busy, _showingAll;

    /// <param name="dark">Roda's Dark look; Metal Light when false.</param>
    /// <param name="read">Where the tasks come from: Task Scheduler unless a test or a picture gives made-up ones.</param>
    public TasksPage(bool dark = false, Func<IReadOnlyList<TaskEntry>>? read = null)
    {
        _read = read ?? TaskReader.Read;
        Look.Palette.Apply(Resources, dark);
        InitializeComponent();
        _sort = new ColumnSort(Show, NameHeading, FolderHeading, StateHeading, LastRunHeading, ResultHeading, NextRunHeading);

        SearchBox.TextChanged += (_, _) => Show();
        SearchBox.PreviewKeyDown += (_, e) => PageParts.OnSearchKey(SearchBox, List, e);
        AllButton.Click += (_, _) => Pick(TaskGroup.All);
        RunningButton.Click += (_, _) => Pick(TaskGroup.Running);
        DisabledButton.Click += (_, _) => Pick(TaskGroup.Disabled);
        FailedButton.Click += (_, _) => Pick(TaskGroup.Failed);
        HideWindowsToggle.Click += (_, _) => Show();
        List.SelectionChanged += (_, _) => ShowDetails();
        OpenToolButton.Click += (_, _) => OpenTool(WindowsTools.TaskScheduler);
        ExportButton.Click += async (_, _) => await ExportWithDialogAsync();
        RunNowButton.Click += (_, _) => AskRun();
        EndButton.Click += (_, _) => AskEnd();
        DisableButton.Click += (_, _) => AskDisable();
        EnableButton.Click += (_, _) => AskEnable();
        DeleteButton.Click += (_, _) => AskDelete();
        ShowAllButton.Click += async (_, _) => await (_showingAll ? ShowMineAsync() : ShowAllAsync());
        NewButton.Click += (_, _) => OpenForm(null, null);
        EditButton.Click += (_, _) => AskEdit();
        ImportButton.Click += (_, _) => AskImport();
        Form.Saved = AskSaveForm;
        Form.Cancelled = CloseForm;
        Strip.Closed = AskStrip.Closed = () => List.Focus();
        Strip.Started = AskStrip.Started = work => Changed = work;
        CommandBindings.Add(new CommandBinding(NavigationCommands.Refresh, async (_, _) => await LoadAsync(), (_, e) => e.CanExecute = !_loading && !_busy));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => PageParts.Copy(DetailsText(Picked!), Status), (_, e) => e.CanExecute = Picked != null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SaveAs, async (_, _) => await SaveListWithDialogAsync(), (_, e) => e.CanExecute = List.Items.Count > 0));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => FocusSearch()));
        Pick(TaskGroup.All);
    }

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    /// <summary>Runs a script with administrator rights and gives its exit code: Windows' own question and PowerShell, unless a test
    /// gives made-up answers.</summary>
    public Func<string, Task<int>> Elevate { get; set; } = Elevation.RunAsync;

    /// <summary>The folder for the copy of all tasks that Windows' PowerShell writes: one of this Spoke's own.</summary>
    public string CopyFolder { get; set; } = EventsPage.DefaultCopyFolder;

    /// <summary>Reads the tasks out of that copy.</summary>
    public Func<string, IReadOnlyList<TaskEntry>> ReadCopy { get; set; } = TaskReader.ReadCopy;

    /// <summary>Where the folder for the copies of deleted tasks is kept.</summary>
    public SpokeSettings Settings { get; set; } = SpokeSettings.Default;

    /// <summary>Asks the user for a folder; none when the box is closed.</summary>
    public Func<string?> AskFolder { get; set; } = () => PageParts.AskFolder(Phrase.ChooseFolderTitle);

    /// <summary>Asks the user for a task file to import; none when the box is closed.</summary>
    public Func<string?> AskImportFile { get; set; } = () => PageParts.AskOpenFile(Phrase.ImportTaskTitle, Phrase.ExportTaskFilter);

    /// <summary>The user who is signed in: the account that a task made here runs as.</summary>
    public TaskUser User { get; set; } = TaskUser.Current();

    /// <summary>Deletes the copies of all tasks that an earlier run left behind because it was ended by force.</summary>
    public static void DeleteLeftoverCopies(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string file in Directory.EnumerateFiles(folder, "*.xml")) TryDelete(file);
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

    /// <summary>Reads the tasks (on another thread, with the wait line) and shows them. A task that was picked stays picked. While
    /// all tasks are shown this asks Windows for them again.</summary>
    public Task LoadAsync() => _showingAll ? ShowAllAsync() : ReadAsync();

    private async Task<bool> ReadAsync()
    {
        _loading = true;
        UpdateActions();
        Status.Begin(Texts.Say(Phrase.ReadingTasks));
        try
        {
            _all = await Task.Run(_read);
        }
        catch (Exception e)   // Task Scheduler can be off or refuse in more ways than are worth telling apart: say what it said, keep the old list
        {
            _loading = false;
            UpdateActions();
            Status.End(Texts.Say(Phrase.CouldNotReadTasks, e.Message));
            return false;
        }
        _loading = false;
        Show();
        UpdateActions();
        return true;
    }

    /// <summary>Asks Windows once for rights, has its PowerShell copy every task into a file of this Spoke's own, and shows them all.</summary>
    public async Task ShowAllAsync()
    {
        try
        {
            EventsPage.MakeCopyFolder(CopyFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status.End(Texts.Say(Phrase.CouldNotMakeCopyFolder, e.Message));
            return;
        }
        string stagingId = Guid.NewGuid().ToString("N");
        string file = Path.Combine(CopyFolder, stagingId + ".xml");
        _busy = true;
        UpdateActions();
        Status.Begin(Texts.Say(Phrase.WaitingForWindows));
        int code;
        try
        {
            code = await Elevate(RightsScripts.ListAllTasks(stagingId, WindowsIdentity.GetCurrent().User!.Value));
        }
        finally
        {
            _busy = false;
        }
        var outcome = RightsOutcomes.Of(code);
        if (outcome != RightsOutcome.Done)
        {
            UpdateActions();
            Status.End(outcome == RightsOutcome.Cancelled
                ? Texts.Say(Phrase.AnsweredNo)
                : Texts.Say(Phrase.CouldNotReadAllTasks, outcome == RightsOutcome.NoReason ? Texts.Say(Phrase.PowerShellNoReason) : Words(code)));
            return;
        }
        // the script left the copy in a folder of its own, straight under Windows' own folder: moved out here, with the
        // Spoke's own rights (now limited to this one folder), because the script must never write to a path the asking process
        // gave it (card 4274A, the redirect fix)
        string staging = EventsPage.StagingFolder(stagingId);
        try
        {
            File.Move(Path.Combine(staging, "tasks.xml"), file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            UpdateActions();
            Status.End(Texts.Say(Phrase.CouldNotReadAllTasks, e.Message));
            return;
        }
        finally
        {
            TryDeleteFolder(staging);
        }
        _loading = true;
        UpdateActions();
        try
        {
            _all = await Task.Run(() => ReadCopy(file));
        }
        catch (Exception e)   // the copy is a file that a program of the user's may have changed: whatever is wrong with it, say what it said and keep the old list
        {
            _loading = false;
            UpdateActions();
            Status.End(Texts.Say(Phrase.CouldNotReadAllTasks, e.Message));
            return;
        }
        finally
        {
            TryDelete(file);
        }
        _loading = false;
        _showingAll = true;
        ShowAllText.Text = Texts.Say(Phrase.ShowMyTasks);
        ShowAllShield.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(ShowAllButton, ShowAllText.Text);
        Show();
        UpdateActions();
    }

    /// <summary>Goes back to the tasks that Windows lists for this user without rights.</summary>
    public async Task ShowMineAsync()
    {
        _showingAll = false;
        ShowAllText.Text = Texts.Say(Phrase.ShowAllTasks);
        ShowAllShield.Visibility = Visibility.Visible;
        AutomationProperties.SetName(ShowAllButton, ShowAllText.Text);
        await ReadAsync();
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // left for DeleteLeftoverCopies at the next start
        }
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

    /// <summary>The tasks the list shows now, in order.</summary>
    internal IReadOnlyList<TaskEntry> Shown => List.Items.OfType<TaskRow>().Select(r => r.Entry).ToList();

    internal TaskEntry? Picked => (List.SelectedItem as TaskRow)?.Entry;

    /// <summary>Saves the list as it is shown.</summary>
    internal Task SaveListAsync(string file) => PageParts.SaveAsync(file, TaskFilter.ToCsv(Shown), new UTF8Encoding(true), Status);

    /// <summary>Saves the picked task as Task Scheduler's own XML, in the encoding that its first line names (UTF-16).</summary>
    internal Task ExportAsync(string file) => PageParts.SaveAsync(file, Picked!.Xml, Encoding.Unicode, Status);

    private void Pick(TaskGroup group)
    {
        _group = group;
        PageParts.Select(AllButton, group == TaskGroup.All);
        PageParts.Select(RunningButton, group == TaskGroup.Running);
        PageParts.Select(DisabledButton, group == TaskGroup.Disabled);
        PageParts.Select(FailedButton, group == TaskGroup.Failed);
        Show();
    }

    private void Show()
    {
        string? keep = Picked?.Path;
        var found = TaskFilter.Apply(_all, SearchBox.Text.Trim(), _group, withWindows: HideWindowsToggle.IsChecked != true);
        var rows = Sorted(found.Select(MakeRow)).ToList();
        List.ItemsSource = rows;
        List.SelectedItem = rows.FirstOrDefault(r => r.Entry.Path == keep);
        NoMatch.Visibility = rows.Count == 0 && _all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loading) return;
        Status.End(found.Count == _all.Count
            ? Texts.Say(_showingAll ? Phrase.TasksEverything : Phrase.TasksAll, _all.Count, _all.Count(t => t.State == TaskRunState.Running))
            : Texts.Say(Phrase.TasksSome, found.Count, _all.Count));
    }

    private IEnumerable<TaskRow> Sorted(IEnumerable<TaskRow> rows)
    {
        var words = StringComparer.CurrentCultureIgnoreCase;
        var byName = rows.OrderBy(r => r.Name, words);
        return _sort.Column switch
        {
            0 => _sort.Apply(rows, r => r.Name, words),
            1 => _sort.Apply(byName, r => r.Folder, words),
            2 => _sort.Apply(byName, r => r.State, words),
            3 => _sort.Apply(byName, r => r.Entry.LastRun ?? DateTime.MinValue),
            4 => _sort.Apply(byName, r => r.Result, words),
            _ => _sort.Apply(byName, r => r.Entry.NextRun ?? DateTime.MaxValue),   // the tasks with no next run come after those with one
        };
    }

    private TaskRow MakeRow(TaskEntry task) => new(task, (Brush)FindResource(task.Failed ? "RodaBarBatteryLow" : "RodaBarMuted"));

    private void ShowDetails()
    {
        bool picked = Picked != null, plain = !Form.IsOpen;
        Strip.Hide();
        AskStrip.Hide();
        PickHint.Visibility = !picked && plain ? Visibility.Visible : Visibility.Collapsed;
        Details.Visibility = picked && plain ? Visibility.Visible : Visibility.Collapsed;
        Actions.Visibility = picked && plain ? Visibility.Visible : Visibility.Collapsed;
        UpdateActions();
        if (Picked is not { } task) return;
        DetailTitle.Text = task.Name;
        DetailFolder.Text = task.Folder;
        DetailDescription.Text = task.Description;
        DetailDescription.Visibility = task.Description.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        FactAccount.Text = Account(task);
        FactResult.Text = TaskWords.Result(task.LastResult);
        FactAuthor.Text = task.Author;
        TriggersText.Text = TriggersOf(task);
        ActionsText.Text = ActionsOf(task);
    }

    // ---- the changes: each asks Windows for rights once ----

    /// <summary>The change that was asked for last, for the tests to wait for.</summary>
    internal Task Changed { get; private set; } = Task.CompletedTask;

    /// <summary>Turns on the buttons that fit the picked task's state. All are off while something is read or changed.</summary>
    private void UpdateActions()
    {
        if (_busy || _loading)   // a question that was left open must not start a second change while one runs
        {
            Strip.Hide();
            AskStrip.Hide();
        }
        var t = Picked;
        bool idle = t != null && !_loading && !_busy;
        RunNowButton.IsEnabled = idle && t!.State == TaskRunState.Ready;
        EndButton.IsEnabled = idle && t!.State is TaskRunState.Running or TaskRunState.Queued;
        DisableButton.IsEnabled = idle && t!.State != TaskRunState.Disabled;
        EnableButton.IsEnabled = idle && t!.State == TaskRunState.Disabled;
        DeleteButton.IsEnabled = idle;
        EditButton.IsEnabled = idle;
        bool free = !_loading && !_busy;
        NewButton.IsEnabled = ImportButton.IsEnabled = free && !Form.IsOpen;   // a form that is open is finished or cancelled first: another task closing it would lose what was typed
        Form.SaveButton.IsEnabled = ShowAllButton.IsEnabled = free;
        CommandManager.InvalidateRequerySuggested();
    }

    private static StripButton Cancel => new(Texts.Say(Phrase.Cancel), false, null);

    private static string WhatItRuns(TaskEntry task) =>
        task.Actions.Count == 0 ? Texts.Say(Phrase.None) : string.Join("; ", task.Actions.Select(TaskWords.Action));

    private void AskRun()
    {
        if (Picked is not { } t) return;
        Strip.Show(Texts.Say(Phrase.RunTaskQuestion, t.Name, WhatItRuns(t)),
            new StripButton(Texts.Say(Phrase.RunNow), true,
                () => ChangeAsync(t, () => RightsScripts.RunTask(t.Path), Texts.Say(Phrase.TaskRunNowDone, t.Name), x => x with { State = TaskRunState.Running })),
            Cancel);
    }

    private void AskEnd()
    {
        if (Picked is not { } t) return;
        Strip.Show(Texts.Say(Phrase.EndTaskQuestion, t.Name, WhatItRuns(t)),
            new StripButton(Texts.Say(Phrase.EndTask), true,
                () => ChangeAsync(t, () => RightsScripts.EndTask(t.Path), Texts.Say(Phrase.TaskEndedDone, t.Name), x => x with { State = TaskRunState.Ready })),
            Cancel);
    }

    private void AskDisable()
    {
        if (Picked is not { } t) return;
        Task Disable() => ChangeAsync(t, () => RightsScripts.SetTaskEnabled(t.Path, false), Texts.Say(Phrase.TaskDisabledDone, t.Name), x => x with { State = TaskRunState.Disabled });
        if (TaskFilter.IsMicrosoftOwn(t))
            Strip.Show(Texts.Say(Phrase.DisableMicrosoftQuestion, t.Name), new StripButton(Texts.Say(Phrase.DisableTask), true, Disable), Cancel);
        else
            Changed = Disable();
    }

    private void AskEnable()
    {
        if (Picked is { } t)
            Changed = ChangeAsync(t, () => RightsScripts.SetTaskEnabled(t.Path, true), Texts.Say(Phrase.TaskEnabledDone, t.Name), x => x with { State = TaskRunState.Ready });
    }

    /// <summary>Delete saves the task as XML first, in the folder the user chose once, and deletes it only when that worked.</summary>
    private void AskDelete()
    {
        if (Picked is not { } t) return;
        string? folder = Settings.TaskBackupFolder;
        Task Choose()
        {
            if (AskFolder() is { } chosen) Settings.TaskBackupFolder = chosen;
            AskDelete();   // asks again, now with the folder, or still without one if the box was closed
            return Task.CompletedTask;
        }
        if (folder == null || !Directory.Exists(folder))
            Strip.Show(Texts.Say(Phrase.DeleteNeedsFolder, t.Name, WhatItRuns(t)), new StripButton(Texts.Say(Phrase.ChooseFolder), false, Choose), Cancel);
        else
            Strip.Show(Texts.Say(Phrase.DeleteTaskQuestion, t.Name, WhatItRuns(t), folder),
                new StripButton(Texts.Say(Phrase.SaveCopyAndDelete), true, () => DeleteAsync(t, folder)),
                new StripButton(Texts.Say(Phrase.AnotherFolder), false, Choose), Cancel);
    }

    private async Task DeleteAsync(TaskEntry task, string folder)
    {
        string name = string.Concat(task.Path.Trim('\\').Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
        string file = Path.Combine(folder, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.xml");
        try
        {
            await File.WriteAllTextAsync(file, task.Xml, Encoding.Unicode);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(file);
            Strip.Show(Texts.Say(Phrase.CouldNotSaveCopy, task.Name, e.Message), new StripButton(Texts.Say(Phrase.Close), false, null));
            return;
        }
        // only these are certain to have left the task alone; after any other failure the copy may be all that is left of it
        if (await ChangeAsync(task, () => RightsScripts.DeleteTask(task.Path, task.Xml), Texts.Say(Phrase.TaskDeletedDone, task.Name, file), x => null)
            is RightsOutcome.Cancelled or RightsOutcome.TaskChanged)
            TryDelete(file);
    }

    // ---- make, edit and import: the task's XML goes to Windows in one script, after the page has said what it will run ----

    private TaskEntry? _editing;

    private void OpenForm(TaskForm? form, TaskEntry? editing)
    {
        _editing = editing;
        Form.Open(form, editing != null);
        ShowDetails();
    }

    private void CloseForm()
    {
        Form.Close();
        _editing = null;
        ShowDetails();
        List.Focus();
    }

    private void AskEdit()
    {
        if (Picked is not { } task) return;
        var (fit, form) = TaskXml.Read(task, User);
        if (fit == TaskFit.Fits)
        {
            OpenForm(form, task);
            return;
        }
        var why = fit switch
        {
            TaskFit.MicrosoftFolder => Phrase.CannotEditMicrosoft,
            TaskFit.NotOneProgram => Phrase.CannotEditShape,
            TaskFit.Account => Phrase.CannotEditAccount,
            _ => Phrase.CannotEditTrigger,
        };
        AskStrip.Show(Texts.Say(why, task.Name), OpenToolButtonFor(), new StripButton(Texts.Say(Phrase.Close), false, null));
    }

    private StripButton OpenToolButtonFor() => new(Texts.Say(Phrase.OpenWindowsTasks), false, () =>
    {
        OpenTool(WindowsTools.TaskScheduler);
        return Task.CompletedTask;
    });

    private void AskSaveForm()
    {
        if (Form.TryRead(out var form) is { } problem)
        {
            Status.End(problem);
            return;
        }
        var editing = _editing;
        string xml = editing == null ? TaskXml.Make(form!, User, DateTime.Today) : TaskXml.Edit(editing.Xml, form!, DateTime.Today);
        var document = XDocument.Parse(xml);
        AskRegister(form!.Path, form.Name, document, editing?.Xml, editing == null ? Phrase.CreateTaskQuestion : Phrase.SaveTaskQuestion,
            Texts.Say(editing == null ? Phrase.CreateTask : Phrase.SaveChanges), editing == null ? Phrase.TaskCreatedDone : Phrase.TaskSavedDone);
    }

    private void AskImport()
    {
        if (AskImportFile() is not { } file) return;
        string shown = Path.GetFileName(file);
        string name = string.Concat(Path.GetFileNameWithoutExtension(file).Select(c => @"\/:*?""<>|".Contains(c) || char.IsControl(c) ? '-' : c)).Trim();
        XDocument document;
        try
        {
            if (new FileInfo(file).Length > 64 * 1024)
            {
                Status.End(Texts.Say(Phrase.TaskTooBig, shown));
                return;
            }
            document = TaskXml.Load(File.ReadAllText(file));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status.End(Texts.Say(Phrase.ImportCouldNotRead, shown, e.Message));
            return;
        }
        catch (XmlException e)
        {
            Status.End(Texts.Say(Phrase.ImportNotTask, shown, e.Message));
            return;
        }
        if (name.Length == 0 || name is "." or "..")
            name = "Task";
        AskRegister(@"\" + name, name, document, null, Phrase.ImportTaskQuestion, Texts.Say(Phrase.ImportTask).TrimEnd('.'), Phrase.TaskImportedDone);
    }

    /// <summary>Says what the task will run, as whom and when (read out of the very XML that will be sent), and asks Windows once.</summary>
    /// <param name="replaces">The XML of the task that is edited, as the list held it; none for a new one.</param>
    private void AskRegister(string path, string name, XDocument document, string? replaces, Phrase question, string button, Phrase done)
    {
        if (TaskXml.Account(document, User) is not { } account)
        {
            AskStrip.Show(Texts.Say(Phrase.ImportAccount, name), OpenToolButtonFor(), new StripButton(Texts.Say(Phrase.Close), false, null));
            return;
        }
        string script = RightsScripts.RegisterTask(path, document.Root!.ToString(SaveOptions.DisableFormatting), replaces, account.UserId, account.Logon);
        try
        {
            RightsScripts.CommandLine(script);   // too long for one question to Windows: refused before anything is asked
        }
        catch (RightsTooBigException)
        {
            AskStrip.Show(Texts.Say(Phrase.TaskTooBig, name), OpenToolButtonFor(), new StripButton(Texts.Say(Phrase.Close), false, null));
            return;
        }
        string what, when;
        try
        {
            var actions = TaskDefinition.Actions(document, id => id);
            var triggers = TaskDefinition.Triggers(document);
            what = actions.Count == 0 ? Texts.Say(Phrase.None) : string.Join("; ", actions.Select(TaskWords.Action));
            when = triggers.Count == 0 ? Texts.Say(Phrase.WhenNone) : string.Join("; ", triggers.Select(TaskWords.Trigger));
        }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException or XmlException)   // a file that is XML but not a task Windows would take
        {
            Status.End(Texts.Say(Phrase.ImportNotTask, name, e.Message));
            return;
        }
        string who = Texts.Say(account.Logon == 5 ? Phrase.AsSystem : Phrase.AsYou);
        if (account.Logon != 5 && TaskXml.HighestRights(document)) who = Texts.Say(Phrase.WithHighestRights, who);
        AskStrip.Show(
            Texts.Say(question, path, what, who, when),
            new StripButton(button, true, () => RegisterAsync(name, script, Texts.Say(done, path))), Cancel);
    }

    private async Task RegisterAsync(string name, string script, string done)
    {
        if (await ChangeAsync(name, () => script, done, null) == RightsOutcome.Done) CloseForm();
    }

    /// <summary>Runs one change: Windows' question, then the script. Then it reads the tasks again and says how it went.</summary>
    /// <param name="after">What the task looks like after the change; none when it is gone. Used when all tasks are shown, because
    /// reading them again would ask Windows again.</param>
    /// <returns>How it went.</returns>
    private Task<RightsOutcome> ChangeAsync(TaskEntry task, Func<string> script, string done, Func<TaskEntry, TaskEntry?> after) =>
        ChangeAsync(task.Name, script, done, all => all.Select(t => t.Path == task.Path ? after(t) : t).OfType<TaskEntry>().ToList());

    /// <param name="whenShowingAll">The list with the change applied, for when all tasks are shown; none when the page cannot tell what
    /// the list looks like now (a task that was made).</param>
    private async Task<RightsOutcome> ChangeAsync(string name, Func<string> script, string done, Func<IReadOnlyList<TaskEntry>, IReadOnlyList<TaskEntry>>? whenShowingAll)
    {
        _busy = true;
        UpdateActions();
        Status.Begin(Texts.Say(Phrase.WaitingForWindows));
        int code;
        try
        {
            code = await Elevate(script());
        }
        finally
        {
            _busy = false;
        }
        var outcome = RightsOutcomes.Of(code);
        if (outcome == RightsOutcome.Cancelled)
        {
            UpdateActions();
            Status.End(Texts.Say(Phrase.AnsweredNo));
            return outcome;
        }
        if (outcome != RightsOutcome.Done)
        {
            UpdateActions();
            Status.End(Refusal(name, outcome, code));
            return outcome;
        }
        bool read = true;
        if (_showingAll && whenShowingAll == null)
        {
            Status.End(done + " " + Texts.Say(Phrase.RefreshToSee));
            return outcome;
        }
        if (_showingAll)
        {
            _all = whenShowingAll!(_all);
            Show();
        }
        else
        {
            read = await ReadAsync();   // the tasks as Windows has them now; the picked one stays picked
        }
        Status.End(done + (read ? "" : " " + Status.Text));
        return outcome;
    }

    /// <summary>Windows' refusal in plain words.</summary>
    private static string Refusal(string name, RightsOutcome outcome, int code) => outcome switch
    {
        RightsOutcome.AccessDenied => Texts.Say(Phrase.RefusedTaskAccess, name) + " " + Texts.Say(Phrase.WindowsError, code),
        RightsOutcome.NotFound => Texts.Say(Phrase.RefusedTaskGone, name),
        RightsOutcome.TaskDisabled => Texts.Say(Phrase.RefusedTaskDisabled, name),
        RightsOutcome.TaskChanged => Texts.Say(Phrase.RefusedTaskChanged, name),
        RightsOutcome.AlreadyExists => Texts.Say(Phrase.RefusedTaskExists, name),
        RightsOutcome.NoReason => Texts.Say(Phrase.RefusedTaskNoReason),
        _ => Texts.Say(Phrase.RefusedOther, name, Words(code)),
    };

    // Task Scheduler's own errors are whole HRESULTs (negative numbers); Windows has no words for them, so the number is shown
    private static string Words(int code) =>
        code < 0 ? Texts.Say(Phrase.TaskSchedulerError, code) : $"{RightsOutcomes.WindowsMessage(code)} {Texts.Say(Phrase.WindowsError, code)}";

    private static string Account(TaskEntry task) => task.HighestRights ? Texts.Say(Phrase.WithHighestRights, task.Account) : task.Account;

    private static string TriggersOf(TaskEntry task) =>
        task.Triggers.Count == 0 ? Texts.Say(Phrase.NoTrigger) : string.Join(Environment.NewLine, task.Triggers.Select(TaskWords.Trigger));

    private static string ActionsOf(TaskEntry task) => string.Join(Environment.NewLine, task.Actions.Select(TaskWords.Action));

    /// <summary>What Copy puts on the clipboard for the picked task: its line in the list and its details.</summary>
    internal static string DetailsText(TaskEntry task) => string.Join(Environment.NewLine, new[]
    {
        task.Path,
        task.Description,
        $"{Texts.Say(Phrase.ColStatus)}: {TaskWords.State(task.State)}",
        $"{Texts.Say(Phrase.ColLastRun)}: {(task.LastRun == null ? Texts.Say(Phrase.Never) : TaskWords.Date(task.LastRun))}",
        $"{Texts.Say(Phrase.ColLastResult)}: {TaskWords.Result(task.LastResult)}",
        $"{Texts.Say(Phrase.ColNextRun)}: {(task.NextRun == null ? Texts.Say(Phrase.None) : TaskWords.Date(task.NextRun))}",
        $"{Texts.Say(Phrase.RunsAs)}: {Account(task)}",
        $"{Texts.Say(Phrase.Author)}: {task.Author}",
        $"{Texts.Say(Phrase.WhenItRuns)}:",
        TriggersOf(task),
        $"{Texts.Say(Phrase.WhatItDoes)}:",
        ActionsOf(task),
    }.Where(line => line.Length > 0));

    private async Task SaveListWithDialogAsync()
    {
        if (PageParts.AskSaveFile(Phrase.SaveListTitle, Phrase.SaveListFilter, Texts.Say(Phrase.Tasks)) is { } file) await SaveListAsync(file);
    }

    private async Task ExportWithDialogAsync()
    {
        if (PageParts.AskSaveFile(Phrase.ExportTaskTitle, Phrase.ExportTaskFilter, Picked!.Name) is { } file) await ExportAsync(file);
    }

    /// <summary>One line of the list. Its text is what a screen reader says for the line.</summary>
    private sealed class TaskRow(TaskEntry entry, Brush resultBrush)
    {
        public TaskEntry Entry { get; } = entry;
        public string Name { get; } = entry.Name;
        public string Folder { get; } = entry.Folder;
        public string State { get; } = TaskWords.State(entry.State);
        public string LastRun { get; } = TaskWords.Date(entry.LastRun);
        public string Result { get; } = TaskWords.Result(entry.LastResult);
        public Brush ResultBrush { get; } = resultBrush;
        public string NextRun { get; } = TaskWords.Date(entry.NextRun);

        public override string ToString() =>
            $"{Name}, {State}, {Texts.Say(Phrase.ColLastResult)}: {Result}, {Texts.Say(Phrase.ColNextRun)}: {(NextRun.Length == 0 ? Texts.Say(Phrase.None) : NextRun)}";
    }
}
