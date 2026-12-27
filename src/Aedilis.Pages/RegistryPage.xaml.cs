using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Aedilis.Engine;
using Aedilis.Engine.RegistryData;
using Aedilis.Engine.Rights;

namespace Aedilis.Pages;

/// <summary>The Registry page: the keys as a tree that reads a key only when it is opened, the picked key's values and the picked value's
/// data, a path to go to, and a search that runs in the background and can be stopped. It also changes the registry (a value, a new
/// key, a rename, a delete, a .reg file imported), each time after a .reg copy of what is written over or deleted, and keeps favourites.</summary>
public partial class RegistryPage : UserControl, IToolPage, IDisposable
{
    private readonly IRegistryExact _view;
    private Task _showing = Task.CompletedTask;
    private CancellationTokenSource? _find;
    private int _version;
    private string _idleText = "";

    /// <param name="dark">Roda's Dark look; Metal Light when false.</param>
    /// <param name="view">Where the keys come from: Windows' registry unless a test or a picture gives made-up ones.</param>
    public RegistryPage(bool dark = false, IRegistryExact? view = null)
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
        Tree.SelectedItemChanged += (_, _) =>
        {
            CloseForm();   // it was opened for another key
            _showing = ShowValuesAsync();
        };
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
        WireChanges();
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
    internal async Task RefreshAsync(string? goTo = null)
    {
        string? keep = goTo ?? Picked;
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
        ShowFavourites();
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
        UpdateChangeButtons();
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

    // ---- changes: every one goes to Windows as one fixed script, after a .reg copy of what it writes over or deletes ----

    private enum FormMode { NewKey, NewValue, EditValue, RenameKey, RenameValue }

    private FormMode _mode;
    private bool _busy, _checkingForm, _settingFavourites;
    private string? _formKey, _formValue;   // what the form was opened for: the picked key and value may change while it is open

    /// <summary>Runs a script with administrator rights and gives its exit code: Windows' own question and PowerShell, unless a test
    /// gives made-up answers.</summary>
    public Func<string, Task<int>> Elevate { get; set; } = Elevation.RunAsync;

    /// <summary>Runs a script with no rights and no question, for a change below HKEY_CURRENT_USER.</summary>
    public Func<string, Task<int>> RunPlain { get; set; } = Elevation.RunPlainAsync;

    /// <summary>Where the folder for the .reg copies and the favourites are kept.</summary>
    public SpokeSettings Settings { get; set; } = SpokeSettings.Default;

    /// <summary>Asks the user for a folder; none when the box is closed.</summary>
    public Func<string?> AskFolder { get; set; } = () => PageParts.AskFolder(Phrase.ChooseRegFolderTitle);

    /// <summary>Asks the user for a .reg file to import; none when the box is closed.</summary>
    public Func<string?> AskImportFile { get; set; } = () => PageParts.AskOpenFile(Phrase.ImportRegTitle, Phrase.RegFileFilter);

    /// <summary>Asks the user where to save a .reg file, given a name to start from; none when the box is closed.</summary>
    public Func<string, string?> AskSaveFile { get; set; } = name => PageParts.AskSaveFile(Phrase.SaveRegTitle, Phrase.RegFileFilter, name);

    /// <summary>The last change that was started, for a test to wait for.</summary>
    internal Task Changed { get; private set; } = Task.CompletedTask;

    internal ChangeStrip Asking => Strip;

    private static StripButton Cancel => new(Texts.Say(Phrase.Cancel), false, null);

    private static StripButton CloseButton => new(Texts.Say(Phrase.Close), false, null);

    private string? BackupFolder => Settings.RegistryBackupFolder is { } folder && Directory.Exists(folder) ? folder : null;

    private void WireChanges()
    {
        Strip.Started = work => Changed = work;
        NewKeyButton.Click += (_, _) => OpenForm(FormMode.NewKey, "", RegValue.String, "");
        NewValueButton.Click += (_, _) => OpenForm(FormMode.NewValue, "", RegValue.String, "");
        EditValueButton.Click += (_, _) => OpenEdit();
        RenameKeyButton.Click += (_, _) => OpenForm(FormMode.RenameKey, RegistryPath.NameOf(Picked!), RegValue.String, "");
        RenameValueButton.Click += (_, _) => OpenForm(FormMode.RenameValue, PickedValue!.Entry.Name, RegValue.String, "");
        DeleteKeyButton.Click += (_, _) => Changed = AskDeleteKeyAsync();
        DeleteValueButton.Click += (_, _) => Changed = AskDeleteValueAsync();
        ImportButton.Click += (_, _) => Changed = AskImportAsync();
        SaveKeyButton.Click += async (_, _) => await SaveKeyAsync();
        PermissionsButton.Click += (_, _) => ShowPermissions();
        AddFavouriteButton.Click += (_, _) => AddFavourite();
        RemoveFavouriteButton.Click += (_, _) => RemoveFavourite();
        FavouriteBox.SelectionChanged += async (_, _) =>
        {
            if (_settingFavourites || FavouriteBox.SelectedItem is not string path) return;
            if (!await GoToAsync(path))
            {
                _settingFavourites = true;   // the key is gone: the favourite stays picked, so that it can be removed
                FavouriteBox.SelectedItem = path;
                _settingFavourites = false;
                UpdateChangeButtons();
            }
        };
        FormSaveButton.Click += (_, _) => Changed = SaveFormAsync();
        FormCancelButton.Click += (_, _) => CloseForm();
        FormType.ItemsSource = RegistryDataText.Types.Select(RegistryDataText.TypeName).ToList();
        ShowFavourites();
    }

    private void UpdateChangeButtons()
    {
        if (_busy) Strip.Hide();   // a question that was left open must not start a second change while one runs
        bool key = Picked != null && !_busy, deep = key && !RegistryChange.Protected(Picked!);
        var value = PickedValue;
        bool real = value is { Entry.NotSet: false } && !_busy;
        NewKeyButton.IsEnabled = NewValueButton.IsEnabled = SaveKeyButton.IsEnabled = PermissionsButton.IsEnabled = AddFavouriteButton.IsEnabled = key;
        RenameKeyButton.IsEnabled = DeleteKeyButton.IsEnabled = deep;
        EditValueButton.IsEnabled = key && value != null;
        RenameValueButton.IsEnabled = real && value!.Entry.Name.Length > 0;
        DeleteValueButton.IsEnabled = real;
        ImportButton.IsEnabled = !_busy;
        FormSaveButton.IsEnabled = !_busy && !_checkingForm;
        RemoveFavouriteButton.IsEnabled = FavouriteBox.SelectedItem != null;
    }

    private void ShowFavourites()
    {
        _settingFavourites = true;
        FavouriteBox.ItemsSource = Settings.RegistryFavourites.ToList();
        FavouriteBox.SelectedItem = Picked != null ? Settings.RegistryFavourites.FirstOrDefault(f => f.Equals(Picked, StringComparison.OrdinalIgnoreCase)) : null;
        _settingFavourites = false;
    }

    private void AddFavourite()
    {
        if (Picked is not { } path) return;
        var all = Settings.RegistryFavourites;
        if (all.Any(f => f.Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            Status.End(Texts.Say(Phrase.FavouriteAlready, RegistryPath.Display(path)));
            return;
        }
        Settings.RegistryFavourites = all.Append(path).ToList();
        ShowFavourites();
        UpdateChangeButtons();
        Status.End(Texts.Say(Phrase.FavouriteAdded, RegistryPath.Display(path)));
    }

    private void RemoveFavourite()
    {
        if (FavouriteBox.SelectedItem is not string path) return;
        Settings.RegistryFavourites = Settings.RegistryFavourites.Where(f => !f.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList();
        ShowFavourites();
        UpdateChangeButtons();
        Status.End(Texts.Say(Phrase.FavouriteRemoved, RegistryPath.Display(path)));
    }

    private void ShowPermissions()
    {
        if (Picked is not { } path) return;
        var permissions = _view.PermissionsOf(path);
        if (permissions == null)
        {
            Strip.Show(Texts.Say(Phrase.PermClosed, RegistryPath.Display(path)), CloseButton);
            return;
        }
        var lines = new List<string> { Texts.Say(Phrase.PermOwner, permissions.Owner) };
        lines.AddRange(permissions.Rules.Select(r => Texts.Say(Phrase.PermRule, r.Who, Texts.Say(r.Allow ? Phrase.PermAllow : Phrase.PermDeny), r.Rights,
            r.Inherited ? Texts.Say(Phrase.PermInherited) : "")));
        lines.Add(Texts.Say(Phrase.PermNote));
        Strip.Show(string.Join(Environment.NewLine, lines), CloseButton);
    }

    private async Task SaveKeyAsync()
    {
        if (Picked is not { } path) return;
        var (text, problem) = await Task.Run(() =>
        {
            string? made = RegistryChange.Export(path, _view, out var why);
            return (made, why);
        });
        if (text == null)
        {
            string shown = RegistryPath.Display(path);
            Refuse(problem switch
            {
                PlanProblem.Unreadable => Texts.Say(Phrase.RegClosed, shown),
                PlanProblem.UnsupportedType => Texts.Say(Phrase.RegUnsupported, shown),
                _ => Texts.Say(Phrase.RegTooBig, shown, RegistryChange.MostItems),
            });
            return;
        }
        if (AskSaveFile(RegistryPath.NameOf(path)) is { } file) await PageParts.SaveAsync(file, text, Encoding.Unicode, Status);
    }

    // ---- the form: a new key or value, an edit, a rename ----

    private void OpenForm(FormMode mode, string name, uint type, string data)
    {
        _mode = mode;
        _formKey = Picked;
        _formValue = PickedValue?.Entry.Name;
        bool isValue = mode is FormMode.NewValue or FormMode.EditValue;
        FormNameLabel.Text = Texts.Say(mode is FormMode.NewKey or FormMode.RenameKey ? Phrase.RegFormKey : Phrase.ColName);
        AutomationProperties.SetName(FormName, FormNameLabel.Text);
        FormName.Text = name;
        FormName.IsEnabled = mode != FormMode.EditValue;
        FormTypeLabel.Visibility = FormType.Visibility = FormDataLabel.Visibility = FormData.Visibility = isValue ? Visibility.Visible : Visibility.Collapsed;
        FormType.SelectedIndex = RegistryDataText.Types.ToList().IndexOf(type);
        FormType.IsEnabled = mode == FormMode.NewValue;
        FormData.Text = data;
        AutomationProperties.SetName(FormPane, Texts.Say(mode switch
        {
            FormMode.NewKey => Phrase.NewKey,
            FormMode.NewValue => Phrase.NewValue,
            FormMode.EditValue => Phrase.EditValue,
            FormMode.RenameKey => Phrase.RenameKey,
            _ => Phrase.RenameValue,
        }));
        FormPane.Visibility = Visibility.Visible;
        (mode == FormMode.EditValue ? FormData : FormName).Focus();
    }

    private void CloseForm() => FormPane.Visibility = Visibility.Collapsed;

    private RegValue? ExactValue(string key, string name) => _view.ValuesOf(key).FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private void OpenEdit()
    {
        if (Picked is not { } key || PickedValue is not { } row) return;
        string name = row.Entry.Name;
        if (ExactValue(key, name) is not { } exact)
        {
            OpenForm(FormMode.EditValue, name, RegValue.String, "");   // the default value of a key that has none
            return;
        }
        if (!exact.Supported || RegistryDataText.Format(exact.Type, exact.Bytes) is not { } text || !RegistryDataText.Types.Contains(exact.Type))
        {
            Refuse(Texts.Say(Phrase.RegUnsupported, row.Name));
            return;
        }
        OpenForm(FormMode.EditValue, name, exact.Type, text);
    }

    private async Task SaveFormAsync()
    {
        if (_formKey == null || !FormSaveButton.IsEnabled) return;
        _checkingForm = true;   // a second click while the first is being checked must not make the change twice
        UpdateChangeButtons();
        try
        {
            await SaveFormCoreAsync(_formKey);
        }
        finally
        {
            _checkingForm = false;
            UpdateChangeButtons();
        }
    }

    private async Task SaveFormCoreAsync(string key)
    {
        string name = FormName.Text;
        string shown = RegistryPath.Display(key);
        void Problem(Phrase phrase, params object[] args) => Status.End(Texts.Say(phrase, args));
        switch (_mode)
        {
            case FormMode.NewKey or FormMode.RenameKey:
                if (name.Trim().Length == 0) { Problem(Phrase.RegNeedName); return; }
                if (name.Contains('\\')) { Problem(Phrase.RegNoBackslash); return; }
                string parent = _mode == FormMode.NewKey ? key : key[..key.LastIndexOf('\\')];
                string target = RegistryPath.Child(parent, name);
                if (_mode == FormMode.RenameKey && target.Equals(key, StringComparison.OrdinalIgnoreCase)) { CloseForm(); return; }
                if (_view.KeyExists(target)) { Problem(Phrase.RegNameExists, RegistryPath.Display(target)); return; }
                if (_mode == FormMode.NewKey)
                    await ApplyAsync([new CreateKey(target)], Texts.Say(Phrase.RegKeyMadeDone, RegistryPath.Display(target)), target);
                else
                    await ApplyAsync([new CopyKey(key, target), new DeleteKey(key)], Texts.Say(Phrase.RegKeyRenamedDone, shown, RegistryPath.Display(target)), target);
                return;
            case FormMode.RenameValue:
                string old = _formValue!;
                if (name.Length == 0) { Problem(Phrase.RegNeedName); return; }
                if (name.Equals(old, StringComparison.OrdinalIgnoreCase)) { CloseForm(); return; }   // registry names ignore case: a change of case alone is no rename
                if (ExactValue(key, name) != null) { Problem(Phrase.RegNameExists, name); return; }
                if (ExactValue(key, old) is not { } held) { Problem(Phrase.RegRefusedGone, old); return; }
                await ApplyAsync([new SetValue(key, held with { Name = name }), new DeleteValue(key, old)], Texts.Say(Phrase.RegRenamedDone, old, name), key);
                return;
            default:
                if (_mode == FormMode.NewValue)
                {
                    if (name.Length == 0) { Problem(Phrase.RegNeedName); return; }
                    if (ExactValue(key, name) != null) { Problem(Phrase.RegNameExists, name); return; }
                }
                uint type = RegistryDataText.Types[Math.Max(FormType.SelectedIndex, 0)];
                if (RegistryDataText.Parse(type, FormData.Text) is not { } bytes) { Problem(Phrase.RegBadData, RegistryDataText.TypeName(type)); return; }
                string shownName = name.Length == 0 ? Texts.Say(Phrase.DefaultValue) : name;
                await ApplyAsync([new SetValue(key, new RegValue(name, type, bytes))], Texts.Say(Phrase.RegValueSavedDone, shownName, shown), key);
                return;
        }
    }

    // ---- delete and import: the page counts what goes first and asks ----

    private async Task AskDeleteKeyAsync()
    {
        if (Picked is not { } key) return;
        string shown = RegistryPath.Display(key);
        string parent = key[..key.LastIndexOf('\\')];
        if (await CheckAsync([new DeleteKey(key)], shown) is not { } check) return;
        await Ask(Texts.Say(Phrase.RegDeleteKeyQuestion, shown, check.Plan.Deletes), Texts.Say(Phrase.DeleteKey), check, Texts.Say(Phrase.RegDeletedDone, shown), parent);
    }

    private async Task AskDeleteValueAsync()
    {
        if (Picked is not { } key || PickedValue is not { } row) return;
        string shown = RegistryPath.Display(key);
        if (await CheckAsync([new DeleteValue(key, row.Entry.Name)], shown) is not { } check) return;
        await Ask(Texts.Say(Phrase.RegDeleteValueQuestion, row.Name, shown), Texts.Say(Phrase.DeleteValue), check, Texts.Say(Phrase.RegDeletedDone, row.Name), key);
    }

    private async Task AskImportAsync()
    {
        if (AskImportFile() is not { } file) return;
        string shown = Path.GetFileName(file);
        IReadOnlyList<RegOp> ops;
        try
        {
            if (new FileInfo(file).Length > 1024 * 1024)
            {
                Refuse(Texts.Say(Phrase.RegFileTooBig, shown));
                return;
            }
            ops = RegFile.Parse(RegFile.Decode(await File.ReadAllBytesAsync(file)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status.End(Texts.Say(Phrase.RegCouldNotRead, shown, e.Message));
            return;
        }
        catch (RegFileException e)
        {
            Status.End(Texts.Say(Phrase.RegNotRegFile, shown, e.Message));
            return;
        }
        if (await CheckAsync(ops, shown) is not { } check) return;
        var keys = ops.Select(o => o.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string where = string.Join(", ", keys.Take(3).Select(RegistryPath.Display)) + (keys.Count > 3 ? ", …" : "");
        var plan = check.Plan;
        await Ask(Texts.Say(Phrase.RegImportQuestion, shown, plan.Adds, plan.Changes, plan.Deletes, where), Texts.Say(Phrase.ImportReg).TrimEnd('.'), check,
            Texts.Say(Phrase.RegImportedDone, shown, plan.Adds, plan.Changes, plan.Deletes), Picked);
    }

    // ---- the shared steps of a change ----

    /// <param name="CanPutBack">This page can import the copy of what the change writes over or deletes; when not, Registry Editor must.</param>
    private readonly record struct Checked(RegPlan Plan, string Script, bool CanPutBack);

    /// <summary>Counts what the changes would do and builds the script, or says why the page leaves them to Registry Editor.</summary>
    private async Task<Checked?> CheckAsync(IReadOnlyList<RegOp> ops, string name)
    {
        var plan = await Task.Run(() => RegistryChange.Plan(ops, _view));
        string? why = plan.Problem switch
        {
            PlanProblem.TooBig => Texts.Say(Phrase.RegTooBig, name, RegistryChange.MostItems),
            PlanProblem.UnsupportedType => Texts.Say(Phrase.RegUnsupported, name),
            PlanProblem.UnsupportedName => Texts.Say(Phrase.RegBadName, name),
            PlanProblem.ProtectedKey => Texts.Say(Phrase.RegProtected, name),
            PlanProblem.Unreadable => Texts.Say(Phrase.RegClosed, name),
            PlanProblem.Link => Texts.Say(Phrase.RegLink, name),
            PlanProblem.ClassesRoot => Texts.Say(Phrase.RegClassesRoot, name),
            PlanProblem.MixedHome => Texts.Say(Phrase.RegMixed, name),
            _ => null,
        };
        if (why == null)
        {
            string script = RightsScripts.ChangeRegistry(RegistryChange.ScriptText(ops));
            try
            {
                RightsScripts.CommandLine(script);   // too long for one question to Windows: refused before anything is asked
                bool canPutBack = await Task.Run(() => RegistryChange.Backup(ops, _view) is not { } copy || RegistryChange.CanImport(copy));
                return new Checked(plan, script, canPutBack);
            }
            catch (RightsTooBigException)
            {
                why = Texts.Say(Phrase.RegTooBig, name, RegistryChange.MostItems);
            }
        }
        Refuse(why);
        return null;
    }

    private void Refuse(string text) =>
        Strip.Show(text, new StripButton(Texts.Say(Phrase.OpenWindowsRegistry), false, () =>
        {
            OpenTool(WindowsTools.RegistryEditor);
            return Task.CompletedTask;
        }), CloseButton);

    /// <summary>The changes of a form, which the user has asked for by clicking Save: no question of the page's own.</summary>
    private async Task ApplyAsync(IReadOnlyList<RegOp> ops, string done, string goTo)
    {
        if (await CheckAsync(ops, RegistryPath.Display(ops[0].Key)) is not { } check || _busy) return;   // busy: another change started while this one was being checked
        CloseForm();
        await Ask(null, "", check, done, goTo);
    }

    /// <param name="question">What the page asks before it goes ahead; none for a change the user has just asked for in the form.</param>
    /// <returns>The change when it was started at once; otherwise done once the question is on screen.</returns>
    private Task Ask(string? question, string button, Checked check, string done, string? goTo)
    {
        var ops = check.Plan.Ops;
        bool backup = check.Plan.Changes + check.Plan.Deletes > 0;
        string? folder = BackupFolder;
        Task Choose()
        {
            if (AskFolder() is { } chosen) Settings.RegistryBackupFolder = chosen;
            return Ask(question, button, check, done, goTo);   // asks again, now with the folder, or still without one if the box was closed
        }
        if (backup && folder == null)
        {
            Strip.Show(Texts.Say(Phrase.RegNeedsFolder, question ?? "").TrimStart(), new StripButton(Texts.Say(Phrase.ChooseFolder), false, Choose), Cancel);
            return Task.CompletedTask;
        }
        Task Run() => RunAsync(check, done, backup ? folder : null, goTo);
        if (question == null) return Run();
        string tail = backup ? Texts.Say(Phrase.RegSavedIn, folder!) + HowToPutBack(check) : Texts.Say(Phrase.RegNothingToSave);
        var run = new StripButton(button, RegistryChange.NeedsRights(ops), Run);
        if (backup) Strip.Show(question + " " + tail, run, new StripButton(Texts.Say(Phrase.AnotherFolder), false, Choose), Cancel);
        else Strip.Show(question + " " + tail, run, Cancel);
        return Task.CompletedTask;
    }

    private static string HowToPutBack(Checked check) => check.CanPutBack ? "" : " " + Texts.Say(Phrase.RegCopyNotHere);

    private async Task RunAsync(Checked check, string done, string? folder, string? goTo)
    {
        if (_busy) return;   // the question of a change that was still being checked came up while another one runs
        var ops = check.Plan.Ops;
        _busy = true;
        UpdateButtons();
        Status.Begin(Texts.Say(Phrase.WaitingForWindows));
        string? file = null;
        if (folder != null)
        {
            try
            {
                if (await Task.Run(() => RegistryChange.Backup(ops, _view)) is { } text)
                {
                    file = Path.Combine(folder, $"registry-{DateTime.Now:yyyyMMdd-HHmmss-fff}.reg");
                    await File.WriteAllTextAsync(file, text, Encoding.Unicode);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                TryDelete(file);
                _busy = false;
                UpdateButtons();
                Status.End(Texts.Say(Phrase.RegCouldNotSaveBackup, e.Message));
                return;
            }
        }
        int code;
        try
        {
            code = await (RegistryChange.NeedsRights(ops) ? Elevate : RunPlain)(check.Script);
        }
        finally
        {
            _busy = false;
        }
        var outcome = RightsOutcomes.Of(code);
        if (outcome == RightsOutcome.Cancelled)
        {
            TryDelete(file);   // Windows' question was answered No: nothing was changed, so the copy is not wanted
            UpdateButtons();
            Status.End(Texts.Say(Phrase.AnsweredNo));
            return;
        }
        // after any other failure the copy is kept: the script may have got part of the way
        await RefreshAsync(goTo);
        UpdateButtons();
        string copy = file == null ? "" : " " + Texts.Say(Phrase.RegBackupIn, file) + HowToPutBack(check);
        Status.End(outcome switch
        {
            RightsOutcome.Done => done + copy,
            RightsOutcome.NotFound => Texts.Say(Phrase.RegRefusedGone, RegistryPath.Display(ops[0].Key)) + copy,
            RightsOutcome.AlreadyExists => Texts.Say(Phrase.RegRefusedExists, RegistryPath.Display(ops[0].Key)) + copy,
            _ => Texts.Say(Phrase.RegNotChanged, outcome == RightsOutcome.NoReason ? Texts.Say(Phrase.PowerShellNoReason)
                : $"{RightsOutcomes.WindowsMessage(code)} {Texts.Say(Phrase.WindowsError, code)}") + copy,
        });
    }

    private static void TryDelete(string? file)
    {
        try
        {
            if (file != null) File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // a copy that cannot be removed is left where it is
        }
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
