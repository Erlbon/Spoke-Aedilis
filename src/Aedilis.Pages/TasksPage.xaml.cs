using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Aedilis.Engine.Tasks;

namespace Aedilis.Pages;

/// <summary>The Tasks page: the scheduled tasks with when they run, what they do and how the last run went; searched, filtered,
/// sorted, copied and saved. It only reads.</summary>
public partial class TasksPage : UserControl, IToolPage
{
    private readonly Func<IReadOnlyList<TaskEntry>> _read;
    private readonly ColumnSort _sort;
    private IReadOnlyList<TaskEntry> _all = [];
    private TaskGroup _group;
    private bool _loading;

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
        CommandBindings.Add(new CommandBinding(NavigationCommands.Refresh, async (_, _) => await LoadAsync(), (_, e) => e.CanExecute = !_loading));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => PageParts.Copy(DetailsText(Picked!), Status), (_, e) => e.CanExecute = Picked != null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SaveAs, async (_, _) => await SaveListWithDialogAsync(), (_, e) => e.CanExecute = List.Items.Count > 0));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => FocusSearch()));
        Pick(TaskGroup.All);
    }

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Reads the tasks (on another thread, with the wait line) and shows them. A task that was picked stays picked.</summary>
    public async Task LoadAsync()
    {
        _loading = true;
        Status.Begin(Texts.Say(Phrase.ReadingTasks));
        try
        {
            _all = await Task.Run(_read);
        }
        catch (Exception e)   // Task Scheduler can be off or refuse in more ways than are worth telling apart: say what it said, keep the old list
        {
            _loading = false;
            Status.End(Texts.Say(Phrase.CouldNotReadTasks, e.Message));
            return;
        }
        _loading = false;
        Show();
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
            ? Texts.Say(Phrase.TasksAll, _all.Count, _all.Count(t => t.State == TaskRunState.Running))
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
        bool picked = Picked != null;
        PickHint.Visibility = picked ? Visibility.Collapsed : Visibility.Visible;
        Details.Visibility = picked ? Visibility.Visible : Visibility.Collapsed;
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
