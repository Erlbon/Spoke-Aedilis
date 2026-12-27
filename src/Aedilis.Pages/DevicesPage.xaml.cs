using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Aedilis.Engine.Devices;
using Aedilis.Engine.Rights;

namespace Aedilis.Pages;

/// <summary>The Devices page: the devices Windows knows, by class, with their driver and whether they work; searched, filtered,
/// sorted, copied and saved. A device can be disabled, enabled, uninstalled or have its driver rolled back, and Windows can be asked to
/// scan for changes: each asks Windows for administrator rights, once.</summary>
public partial class DevicesPage : UserControl, IToolPage
{
    private readonly Func<IReadOnlyList<DeviceEntry>> _read;
    private readonly ColumnSort _sort;
    private IReadOnlyList<DeviceEntry> _all = [];
    private DeviceGroup _group;
    private bool _loading;
    private bool _busy;

    /// <param name="dark">Roda's Dark look; Metal Light when false.</param>
    /// <param name="read">Where the devices come from: Windows unless a test or a picture gives made-up ones.</param>
    public DevicesPage(bool dark = false, Func<IReadOnlyList<DeviceEntry>>? read = null)
    {
        _read = read ?? DeviceReader.Read;
        Look.Palette.Apply(Resources, dark);
        InitializeComponent();
        _sort = new ColumnSort(Show, ClassHeading, NameHeading, ManufacturerHeading, DriverHeading, StatusHeading);

        SearchBox.TextChanged += (_, _) => Show();
        SearchBox.PreviewKeyDown += (_, e) => PageParts.OnSearchKey(SearchBox, List, e);
        AllButton.Click += (_, _) => Pick(DeviceGroup.All);
        FaultyButton.Click += (_, _) => Pick(DeviceGroup.Faulty);
        DisabledButton.Click += (_, _) => Pick(DeviceGroup.Disabled);
        NotConnectedToggle.Click += (_, _) => Show();
        List.SelectionChanged += (_, _) => ShowDetails();
        OpenToolButton.Click += (_, _) => OpenTool(WindowsTools.DeviceManager);
        Strip.Closed = () => List.Focus();
        Strip.Started = work => Changed = work;
        DisableButton.Click += (_, _) => AskDisable();
        EnableButton.Click += (_, _) => AskEnable();
        UninstallButton.Click += (_, _) => AskUninstall();
        RollBackButton.Click += (_, _) => AskRollBack();
        ScanButton.Click += (_, _) => Changed = ChangeAsync(Texts.Say(Phrase.Devices), RightsScripts.ScanDevices, Texts.Say(Phrase.DevicesScannedDone));
        CommandBindings.Add(new CommandBinding(NavigationCommands.Refresh, async (_, _) => await LoadAsync(), (_, e) => e.CanExecute = !_loading && !_busy));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => PageParts.Copy(DetailsText(Picked!), Status), (_, e) => e.CanExecute = Picked != null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SaveAs, async (_, _) => await SaveListWithDialogAsync(), (_, e) => e.CanExecute = List.Items.Count > 0));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => FocusSearch()));
        Pick(DeviceGroup.All);
    }

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    /// <summary>Runs a rights script after Windows' question: its exit code. A test gives one that changes nothing.</summary>
    public Func<string, Task<int>> Elevate { get; set; } = Elevation.RunAsync;

    /// <summary>The change that was asked for last, for the tests to wait for.</summary>
    internal Task Changed { get; private set; } = Task.CompletedTask;

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Reads the devices (on another thread, with the wait line) and shows them. A device that was picked stays picked.</summary>
    public Task LoadAsync() => ReadAsync();

    /// <returns>Whether the devices could be read.</returns>
    private async Task<bool> ReadAsync()
    {
        _loading = true;
        UpdateActions();
        Status.Begin(Texts.Say(Phrase.ReadingDevices));
        try
        {
            _all = await Task.Run(_read);
        }
        catch (Exception e)   // Windows can refuse in more ways than are worth telling apart: say what it said, keep the old list
        {
            _loading = false;
            UpdateActions();
            Status.End(Texts.Say(Phrase.CouldNotReadDevices, e.Message));
            return false;
        }
        _loading = false;
        Show();
        UpdateActions();   // Show() only tells the buttons when the picked device changes
        return true;
    }

    /// <summary>The devices the list shows now, in order.</summary>
    internal IReadOnlyList<DeviceEntry> Shown => List.Items.OfType<DeviceRow>().Select(r => r.Entry).ToList();

    internal DeviceEntry? Picked => (List.SelectedItem as DeviceRow)?.Entry;

    /// <summary>Saves the list as it is shown.</summary>
    internal Task SaveListAsync(string file) => PageParts.SaveAsync(file, DeviceFilter.ToCsv(Shown), new UTF8Encoding(true), Status);

    private void Pick(DeviceGroup group)
    {
        _group = group;
        PageParts.Select(AllButton, group == DeviceGroup.All);
        PageParts.Select(FaultyButton, group == DeviceGroup.Faulty);
        PageParts.Select(DisabledButton, group == DeviceGroup.Disabled);
        Show();
    }

    private void Show()
    {
        string? keep = Picked?.InstanceId;
        var found = DeviceFilter.Apply(_all, SearchBox.Text.Trim(), _group, withHidden: NotConnectedToggle.IsChecked == true);
        var rows = Sorted(found.Select(MakeRow)).ToList();
        List.ItemsSource = rows;
        List.SelectedItem = rows.FirstOrDefault(r => r.Entry.InstanceId == keep);
        NoMatch.Visibility = rows.Count == 0 && _all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loading) return;
        int possible = NotConnectedToggle.IsChecked == true ? _all.Count : _all.Count(d => d.Present);
        Status.End(found.Count == possible
            ? Texts.Say(Phrase.DevicesAll, found.Count, found.Count(d => d.Faulty))
            : Texts.Say(Phrase.DevicesSome, found.Count, possible));
    }

    private IEnumerable<DeviceRow> Sorted(IEnumerable<DeviceRow> rows)
    {
        var words = StringComparer.CurrentCultureIgnoreCase;
        var byName = rows.OrderBy(r => r.Name, words);
        return _sort.Column switch
        {
            0 => _sort.Apply(byName, r => r.Class, words),
            1 => _sort.Apply(rows, r => r.Name, words),
            2 => _sort.Apply(byName, r => r.Manufacturer, words),
            3 => _sort.Apply(byName, r => r.Driver, words),
            _ => _sort.Apply(byName, r => r.Status, words),
        };
    }

    private DeviceRow MakeRow(DeviceEntry device) => new(device, (Brush)FindResource(device.Faulty ? "RodaBarBatteryLow" : "RodaBarMuted"));

    private void ShowDetails()
    {
        bool picked = Picked != null;
        Strip.Hide();
        PickHint.Visibility = picked ? Visibility.Collapsed : Visibility.Visible;
        Details.Visibility = Actions.Visibility = picked ? Visibility.Visible : Visibility.Collapsed;
        UpdateActions();
        if (Picked is not { } device) return;
        DetailTitle.Text = device.Name;
        DetailClass.Text = string.Join(", ", new[] { device.Class, device.Manufacturer }.Where(t => t.Length > 0));
        DetailStatus.Text = StatusText(device);
        FactDriver.Text = DeviceWords.Driver(device);
        FactInstance.Text = device.InstanceId;
        HardwareIdsText.Text = string.Join(Environment.NewLine, device.HardwareIds);
    }

    /// <summary>Turns on the buttons that fit the picked device. All are off while something is read or changed.</summary>
    private void UpdateActions()
    {
        var d = Picked;
        bool idle = d != null && !_loading && !_busy;
        if (!idle) Strip.Hide();   // a question that was left open must not start a second change while one runs
        DisableButton.IsEnabled = idle && d!.Present && !d.Disabled;
        EnableButton.IsEnabled = idle && d!.Disabled;
        UninstallButton.IsEnabled = idle;
        RollBackButton.IsEnabled = idle && d!.Present && d.DriverVersion.Length > 0;
        ScanButton.IsEnabled = !_loading && !_busy;
        CommandManager.InvalidateRequerySuggested();
    }

    private static StripButton Cancel => new(Texts.Say(Phrase.Cancel), false, null);

    private string LockOutWarning(DeviceEntry d) => d.CanLockYouOut ? " " + Texts.Say(Phrase.LockOutNote) : "";

    private void AskDisable()
    {
        if (Picked is not { } d) return;
        Task Disable() => ChangeAsync(d.Name, () => RightsScripts.SetDeviceEnabled(d.InstanceId, false), Texts.Say(Phrase.DeviceDisabledDone, d.Name),
            check: (d.InstanceId, now => now.Disabled));
        if (d.CanLockYouOut)
            Strip.Show(Texts.Say(Phrase.DisableDeviceQuestion, d.Name) + LockOutWarning(d), new StripButton(Texts.Say(Phrase.DisableDevice), true, Disable), Cancel);
        else
            Changed = Disable();
    }

    private void AskEnable()
    {
        if (Picked is { } d)
            Changed = ChangeAsync(d.Name, () => RightsScripts.SetDeviceEnabled(d.InstanceId, true), Texts.Say(Phrase.DeviceEnabledDone, d.Name),
                check: (d.InstanceId, now => !now.Disabled));
    }

    private void AskUninstall()
    {
        if (Picked is not { } d) return;
        string? tick = d.HasOwnDriverPackage ? Texts.Say(Phrase.AlsoDeletePackage, d.DriverInf) : null;
        Strip.Show(Texts.Say(Phrase.UninstallDeviceQuestion, d.Name) + LockOutWarning(d), tick,
            new StripButton(Texts.Say(Phrase.UninstallDevice), true,
                () => ChangeAsync(d.Name, () => RightsScripts.UninstallDevice(d.InstanceId, Strip.Ticked ? d.DriverInf : null),
                    Texts.Say(Phrase.DeviceUninstalledDone, d.Name), kept: Texts.Say(Phrase.PackageKept, d.Name, d.DriverInf))),
            Cancel);
    }

    private void AskRollBack()
    {
        if (Picked is not { } d) return;
        Strip.Show(Texts.Say(Phrase.RollBackQuestion, d.Name, DeviceWords.Driver(d)),
            new StripButton(Texts.Say(Phrase.RollBackDriver), true,
                () => ChangeAsync(d.Name, () => RightsScripts.RollBackDriver(d.InstanceId), Texts.Say(Phrase.DriverRolledBackDone, d.Name))),
            Cancel);
    }

    /// <summary>Runs one change: Windows' question, then the script. Then it reads the devices again and says how it went.</summary>
    /// <param name="kept">What to say when the device is uninstalled and Windows kept its driver package.</param>
    /// <param name="check">A device that Windows must now show in a state, as pnputil ends with 0 even for an id that no device has.</param>
    private async Task ChangeAsync(string name, Func<string> script, string done, string? kept = null, (string Id, Func<DeviceEntry, bool> Worked)? check = null)
    {
        string text;
        try
        {
            text = script();
            RightsScripts.CommandLine(text);   // too long for one question to Windows: refused before anything is asked
        }
        catch (Exception e) when (e is ArgumentException or RightsTooBigException)   // an instance id that pnputil's command line cannot carry
        {
            Strip.Show(Texts.Say(Phrase.DeviceNotPassedOn, name), new StripButton(Texts.Say(Phrase.Close), false, null));
            return;
        }
        _busy = true;
        UpdateActions();
        Status.Begin(Texts.Say(Phrase.WaitingForWindows));
        int code;
        try
        {
            code = await Elevate(text);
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
            return;
        }
        if (outcome is not (RightsOutcome.Done or RightsOutcome.RestartNeeded or RightsOutcome.DriverPackageKept))
        {
            UpdateActions();
            Status.End(Refusal(name, outcome, code));
            return;
        }
        bool read = await ReadAsync();
        string said = outcome == RightsOutcome.DriverPackageKept ? kept! : done;
        if (code is RightsOutcomes.RestartNeeded or RightsOutcomes.DriverPackageKeptRestart) said += " " + Texts.Say(Phrase.NeedsRestart);
        else if (read && check is { } c && _all.FirstOrDefault(d => d.InstanceId == c.Id) is { } now && !c.Worked(now)) said = Texts.Say(Phrase.DeviceNotChanged, name);
        Status.End(said + (read ? "" : " " + Status.Text));
    }

    /// <summary>Windows' refusal in plain words.</summary>
    private static string Refusal(string name, RightsOutcome outcome, int code) => outcome switch
    {
        RightsOutcome.NoEarlierDriver => Texts.Say(Phrase.NoEarlierDriver, name),
        RightsOutcome.NoReason => Texts.Say(Phrase.DeviceNoReason),
        _ => Texts.Say(Phrase.RefusedOther, name,
            code < 0 ? Texts.Say(Phrase.DeviceError, code) : $"{RightsOutcomes.WindowsMessage(code)} {Texts.Say(Phrase.WindowsError, code)}"),
    };

    private static string StatusText(DeviceEntry device) =>
        device.Present && device.Problem != 0 ? DeviceWords.Problem(device.Problem) : DeviceWords.Status(device);

    /// <summary>What Copy puts on the clipboard for the picked device.</summary>
    internal static string DetailsText(DeviceEntry device) => string.Join(Environment.NewLine, new[]
    {
        device.Name,
        $"{Texts.Say(Phrase.ColClass)}: {device.Class}",
        $"{Texts.Say(Phrase.ColManufacturer)}: {device.Manufacturer}",
        $"{Texts.Say(Phrase.ColStatus)}: {StatusText(device)}",
        $"{Texts.Say(Phrase.ColDriver)}: {DeviceWords.Driver(device)}",
        $"{Texts.Say(Phrase.InstanceId)}: {device.InstanceId}",
        $"{Texts.Say(Phrase.HardwareIds)}:",
        string.Join(Environment.NewLine, device.HardwareIds),
    }.Where(line => line.Length > 0 && !line.EndsWith(": ")));

    private async Task SaveListWithDialogAsync()
    {
        if (PageParts.AskSaveFile(Phrase.SaveListTitle, Phrase.SaveListFilter, Texts.Say(Phrase.Devices)) is { } file) await SaveListAsync(file);
    }

    /// <summary>One line of the list. Its text is what a screen reader says for the line.</summary>
    private sealed class DeviceRow(DeviceEntry entry, Brush statusBrush)
    {
        public DeviceEntry Entry { get; } = entry;
        public string Class { get; } = entry.Class;
        public string Name { get; } = entry.Name;
        public string Manufacturer { get; } = entry.Manufacturer;
        public string Driver { get; } = entry.DriverVersion;
        public string Status { get; } = DeviceWords.Status(entry);
        public Brush StatusBrush { get; } = statusBrush;

        public override string ToString() => $"{Name}, {Class}, {Status}";
    }
}
