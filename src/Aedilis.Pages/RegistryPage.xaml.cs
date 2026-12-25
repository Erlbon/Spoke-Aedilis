using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Aedilis.Engine.RegistryData;

namespace Aedilis.Pages;

/// <summary>The Registry page: the keys as a tree that reads a key only when it is opened, the picked key's values and the picked value's
/// data, a path to go to, and a search that runs in the background and can be stopped. It only reads.</summary>
public partial class RegistryPage : UserControl, IToolPage, IDisposable
{
    private readonly IRegistryView _view;
    private Task _showing = Task.CompletedTask;
    private CancellationTokenSource? _find;
    private int _version;
    private string _idleText = "";

    /// <param name="dark">Roda's Dark look; Metal Light when false.</param>
    /// <param name="view">Where the keys come from: Windows' registry unless a test or a picture gives made-up ones.</param>
    public RegistryPage(bool dark = false, IRegistryView? view = null)
    {
        _view = view ?? new RegistryReader();
        Look.Palette.Apply(Resources, dark);
        InitializeComponent();
        Notice.Text = Texts.Say(Phrase.PickKey);
        _idleText = Notice.Text;

        Tree.AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is TreeViewItem { Tag: Node } item) _ = EnsureChildrenAsync(item);
        }));
        Tree.SelectedItemChanged += (_, _) => _showing = ShowValuesAsync();
        ValueList.SelectionChanged += (_, _) => ShowData();
        GoButton.Click += async (_, _) => await GoToTypedAsync();
        AddressBox.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await GoToTypedAsync();
        };
        FindButton.Click += async (_, _) => await FindAsync();
        FindBox.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await FindAsync();
        };
        StopButton.Click += (_, _) => _find?.Cancel();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || StopButton.Visibility != Visibility.Visible) return;
            _find?.Cancel();
            e.Handled = true;
        };
        CloseResultsButton.Click += (_, _) => CloseResults();
        ResultList.SelectionChanged += async (_, _) =>
        {
            if (ResultList.SelectedItem is HitRow hit) await GoToAsync(hit.Hit.Key, hit.Hit.Kind == HitKind.KeyName ? null : hit.Hit.ValueName);
        };
        CopyPathButton.Click += (_, _) => PageParts.Copy(RegistryPath.Display(Picked!), Status);
        CopyNameButton.Click += (_, _) => PageParts.Copy(PickedValue!.Name, Status);
        CopyValueButton.Click += (_, _) => PageParts.Copy(PickedValue!.Full, Status);
        OpenToolButton.Click += (_, _) => OpenTool(WindowsTools.RegistryEditor);
        CommandBindings.Add(new CommandBinding(NavigationCommands.Refresh, async (_, _) => await RefreshAsync()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => FocusSearch()));
        UpdateButtons();
    }

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    /// <summary>The path of the picked key, or null.</summary>
    internal string? Picked => (Tree.SelectedItem as TreeViewItem)?.Tag is Node node ? node.Path : null;

    internal ValueRow? PickedValue => ValueList.SelectedItem as ValueRow;

    internal IReadOnlyList<RegistryValueEntry> ShownValues => ValueList.Items.OfType<ValueRow>().Select(r => r.Entry).ToList();

    internal IReadOnlyList<RegistryHit> Found => ResultList.Items.OfType<HitRow>().Select(r => r.Hit).ToList();

    /// <summary>Completes when the picked key's values are shown.</summary>
    internal Task SettledAsync() => _showing;

    public void FocusSearch()
    {
        FindBox.Focus();
        FindBox.SelectAll();
    }

    /// <summary>Shows the hives, closed. Nothing is read until a key is opened.</summary>
    public Task LoadAsync()
    {
        Tree.Items.Clear();
        foreach (var hive in _view.Children("")) Tree.Items.Add(MakeItem(hive, ""));
        return Task.CompletedTask;
    }

    /// <summary>Goes to the key whose path is given, opening the keys on the way, and picks the value of that name when one is given.
    /// When a key on the way does not exist, the last one that does is picked and that is said.</summary>
    internal async Task<bool> GoToAsync(string path, string? valueName = null)
    {
        TreeViewItem? item = null;
        var level = Tree.Items;
        foreach (string part in path.Split('\\'))
        {
            var next = level.OfType<TreeViewItem>().FirstOrDefault(i => i.Tag is Node node && RegistryPath.NameOf(node.Path).Equals(part, StringComparison.OrdinalIgnoreCase));
            if (next == null)
            {
                if (item != null) item.IsSelected = true;
                await _showing;
                Status.End(Texts.Say(Phrase.NoSuchKey, RegistryPath.Display(path)));
                return false;
            }
            item = next;
            await EnsureChildrenAsync(item);
            level = item.Items;
            item.IsExpanded = true;
        }
        item!.IsSelected = true;
        item.BringIntoView();
        await _showing;
        if (valueName != null) ValueList.SelectedItem = ValueList.Items.OfType<ValueRow>().FirstOrDefault(r => r.Entry.Name == valueName);
        return true;
    }

    /// <summary>Reads the tree again from the hives and goes back to the key that was picked.</summary>
    internal async Task RefreshAsync()
    {
        string? keep = Picked;
        await LoadAsync();
        if (keep != null) await GoToAsync(keep);
    }

    private async Task GoToTypedAsync()
    {
        if (RegistryPath.Normalise(AddressBox.Text) is { } path) await GoToAsync(path);
        else Status.End(Texts.Say(Phrase.NotAKeyPath));
    }

    private TreeViewItem MakeItem(RegistryChild child, string parent)
    {
        var item = new TreeViewItem { Header = child.Name, Tag = new Node(RegistryPath.Child(parent, child.Name)) };
        if (child.HasChildren) item.Items.Add(new TreeViewItem { Header = "…" });   // so that the triangle shows; read when the key is opened
        return item;
    }

    private Task EnsureChildrenAsync(TreeViewItem item)
    {
        var node = (Node)item.Tag;
        return node.Load ??= item.Items.Count == 0 ? Task.CompletedTask : LoadChildrenAsync(item, node.Path);
    }

    private async Task LoadChildrenAsync(TreeViewItem item, string path)
    {
        Status.Begin(Texts.Say(Phrase.ReadingKey, RegistryPath.Display(path)));
        var children = await Task.Run(() => _view.Children(path));
        item.Items.Clear();
        foreach (var child in children) item.Items.Add(MakeItem(child, path));
        Status.End(_idleText);
    }

    private async Task ShowValuesAsync()
    {
        int mine = ++_version;
        if (Picked is not { } path)
        {
            ValueList.ItemsSource = null;
            UpdateButtons();
            return;
        }
        AddressBox.Text = RegistryPath.Display(path);
        Status.Begin(Texts.Say(Phrase.ReadingKey, RegistryPath.Display(path)));
        var read = await Task.Run(() => _view.Values(path));
        if (mine != _version) return;   // another key was picked while this one was being read
        ValueList.ItemsSource = read.Values.Select(v => new ValueRow(v)).ToList();
        Notice.Text = read.Refused ? Texts.Say(Phrase.KeyClosed) : "";
        Notice.Visibility = read.Refused ? Visibility.Visible : Visibility.Collapsed;
        _idleText = read.Refused ? Texts.Say(Phrase.KeyClosedShort, RegistryPath.Display(path)) : Texts.Say(Phrase.KeyValues, RegistryPath.Display(path), read.Values.Count);
        Status.End(_idleText);
        ShowData();
    }

    private void ShowData()
    {
        var value = PickedValue;
        PickValueHint.Visibility = value == null ? Visibility.Visible : Visibility.Collapsed;
        DataText.Visibility = value == null ? Visibility.Collapsed : Visibility.Visible;
        DataText.Text = value?.Full ?? "";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        CopyPathButton.IsEnabled = Picked != null;
        CopyNameButton.IsEnabled = CopyValueButton.IsEnabled = PickedValue != null;
    }

    /// <summary>Searches from the picked key and below, or from every hive that holds its own data when no key is picked. The matches
    /// appear in the pane under the page as they are found.</summary>
    internal async Task FindAsync()
    {
        string text = FindBox.Text.Trim();
        var where = new FindWhere(KeyNamesToggle.IsChecked == true, ValueNamesToggle.IsChecked == true, DataToggle.IsChecked == true);
        if (text.Length == 0 || !(where.KeyNames || where.ValueNames || where.ValueData))
        {
            Status.End(Texts.Say(Phrase.FindNothingToLookFor));
            return;
        }
        string? start = Picked;
        string[] starts = start != null ? [start] : ["HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE", "HKEY_USERS"];
        string from = start != null ? Texts.Say(Phrase.FindWherePicked, RegistryPath.Display(start)) : Texts.Say(Phrase.FindWhereAll);

        _find?.Cancel();
        var mine = _find = new CancellationTokenSource();
        var rows = new ObservableCollection<HitRow>();
        ResultList.ItemsSource = rows;
        ResultsPane.Visibility = Visibility.Visible;
        FindButton.IsEnabled = false;
        StopButton.Visibility = CloseResultsButton.Visibility = Visibility.Visible;
        Status.Begin(Texts.Say(Phrase.Searching, from));
        var clock = Stopwatch.StartNew();
        long last = 0;
        var end = await Task.Run(() => RegistryFinder.Find(_view, starts, text, where,
            hit => Dispatcher.InvokeAsync(() => rows.Add(new HitRow(hit))),
            path =>
            {
                if (clock.ElapsedMilliseconds - last < 120) return;
                last = clock.ElapsedMilliseconds;
                Dispatcher.InvokeAsync(() => Status.Step(Texts.Say(Phrase.Searching, RegistryPath.Display(path))));
            },
            mine.Token));
        if (_find != mine) return;   // a newer search took over
        FindButton.IsEnabled = true;
        StopButton.Visibility = Visibility.Collapsed;
        Status.End(end switch
        {
            FindEnd.Stopped => Texts.Say(Phrase.FindStopped, from, rows.Count),
            FindEnd.TooMany => Texts.Say(Phrase.FindTooMany, RegistryFinder.MostHits, from),
            _ => Texts.Say(Phrase.FindFinished, from, rows.Count),
        });
    }

    private void CloseResults()
    {
        _find?.Cancel();
        _find = null;
        ResultList.ItemsSource = null;
        ResultsPane.Visibility = Visibility.Collapsed;
        StopButton.Visibility = CloseResultsButton.Visibility = Visibility.Collapsed;
        FindButton.IsEnabled = true;
        Status.End(_idleText);
    }

    public void Dispose() => _find?.Cancel();

    private sealed class Node(string path)
    {
        public string Path { get; } = path;
        public Task? Load { get; set; }
    }

    /// <summary>One line of the value list. Its text is what a screen reader says for the line.</summary>
    internal sealed class ValueRow(RegistryValueEntry entry)
    {
        public RegistryValueEntry Entry { get; } = entry;
        public string Name { get; } = entry.Name.Length == 0 ? Texts.Say(Phrase.DefaultValue) : entry.Name;
        public string Type { get; } = entry.TypeName;
        public string Full { get; } = entry.NotSet ? Texts.Say(Phrase.ValueNotSet) : entry.Data;
        public string Data { get; } = (entry.NotSet ? Texts.Say(Phrase.ValueNotSet) : entry.Data).ReplaceLineEndings(" ");

        public override string ToString() => $"{Name}, {Type}, {Data}";
    }

    /// <summary>One line of the found places.</summary>
    internal sealed class HitRow(RegistryHit hit)
    {
        private const int MostShown = 80;

        public RegistryHit Hit { get; } = hit;

        public string Line { get; } = hit.Kind switch
        {
            HitKind.KeyName => Texts.Say(Phrase.HitLine, RegistryPath.Display(hit.Key), Texts.Say(Phrase.HitKeyName), RegistryPath.NameOf(hit.Key)),
            HitKind.ValueName => Texts.Say(Phrase.HitLine, RegistryPath.Display(hit.Key), Texts.Say(Phrase.HitValueName), Named(hit.ValueName)),
            _ => Texts.Say(Phrase.HitLine, RegistryPath.Display(hit.Key), Texts.Say(Phrase.HitValueData), $"{Named(hit.ValueName)} = {Short(hit.Data)}"),
        };

        public override string ToString() => Line;

        private static string Named(string name) => name.Length == 0 ? Texts.Say(Phrase.DefaultValue) : name;

        private static string Short(string data)
        {
            string line = data.ReplaceLineEndings(" ");
            return line.Length > MostShown ? line[..MostShown] + "…" : line;
        }
    }
}
