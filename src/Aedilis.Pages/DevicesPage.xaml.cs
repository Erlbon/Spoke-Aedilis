using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Aedilis.Engine.Devices;

namespace Aedilis.Pages;

/// <summary>The Devices page: the devices Windows knows, by class, with their driver and whether they work; searched, filtered,
/// sorted, copied and saved. It only reads.</summary>
public partial class DevicesPage : UserControl, IToolPage
{
    private readonly Func<IReadOnlyList<DeviceEntry>> _read;
    private readonly ColumnSort _sort;
    private IReadOnlyList<DeviceEntry> _all = [];
    private DeviceGroup _group;
    private bool _loading;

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
        CommandBindings.Add(new CommandBinding(NavigationCommands.Refresh, async (_, _) => await LoadAsync(), (_, e) => e.CanExecute = !_loading));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => PageParts.Copy(DetailsText(Picked!), Status), (_, e) => e.CanExecute = Picked != null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.SaveAs, async (_, _) => await SaveListWithDialogAsync(), (_, e) => e.CanExecute = List.Items.Count > 0));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => FocusSearch()));
        Pick(DeviceGroup.All);
    }

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Reads the devices (on another thread, with the wait line) and shows them. A device that was picked stays picked.</summary>
    public async Task LoadAsync()
    {
        _loading = true;
        Status.Begin(Texts.Say(Phrase.ReadingDevices));
        try
        {
            _all = await Task.Run(_read);
        }
        catch (Exception e)   // Windows can refuse in more ways than are worth telling apart: say what it said, keep the old list
        {
            _loading = false;
            Status.End(Texts.Say(Phrase.CouldNotReadDevices, e.Message));
            return;
        }
        _loading = false;
        Show();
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
        PickHint.Visibility = picked ? Visibility.Collapsed : Visibility.Visible;
        Details.Visibility = picked ? Visibility.Visible : Visibility.Collapsed;
        if (Picked is not { } device) return;
        DetailTitle.Text = device.Name;
        DetailClass.Text = string.Join(", ", new[] { device.Class, device.Manufacturer }.Where(t => t.Length > 0));
        DetailStatus.Text = StatusText(device);
        FactDriver.Text = DeviceWords.Driver(device);
        FactInstance.Text = device.InstanceId;
        HardwareIdsText.Text = string.Join(Environment.NewLine, device.HardwareIds);
    }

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
