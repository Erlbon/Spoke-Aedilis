using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using AdminTools.Engine.Services;

namespace AdminTools.Pages;

/// <summary>The Services page: every Windows service with what it needs, searched and filtered by state. It only reads.</summary>
public partial class ServicesPage : UserControl
{
    private readonly Func<IReadOnlyList<ServiceEntry>> _read;
    private IReadOnlyList<ServiceEntry> _all = [];
    private Dictionary<string, ServiceEntry> _byName = new(StringComparer.OrdinalIgnoreCase);
    private ServiceGraph _graph = new([]);
    private StateGroup _group = StateGroup.All;
    private bool _loading;

    /// <param name="dark">Roda's Dark look; Metal Light when false.</param>
    /// <param name="read">Where the services come from: Windows' own list unless a test or a picture gives made-up ones.</param>
    public ServicesPage(bool dark = false, Func<IReadOnlyList<ServiceEntry>>? read = null)
    {
        _read = read ?? ServiceReader.Read;
        Look.Palette.Apply(Resources, dark);
        InitializeComponent();

        SearchBox.TextChanged += (_, _) => Show();
        SearchBox.PreviewKeyDown += OnSearchKey;
        AllButton.Click += (_, _) => Pick(StateGroup.All);
        RunningButton.Click += (_, _) => Pick(StateGroup.Running);
        StoppedButton.Click += (_, _) => Pick(StateGroup.Stopped);
        List.SelectionChanged += (_, _) => ShowDetails();
        CommandBindings.Add(new CommandBinding(NavigationCommands.Refresh, async (_, _) => await LoadAsync(), (_, e) => e.CanExecute = !_loading));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopyPicked(), (_, e) => e.CanExecute = List.SelectedItem != null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => FocusSearch()));
        Pick(StateGroup.All);
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Reads the services (on another thread, with the wait line) and shows them. A service that was picked stays picked.</summary>
    public async Task LoadAsync()
    {
        _loading = true;
        CommandManager.InvalidateRequerySuggested();
        Status.Begin(Texts.Say(Phrase.ReadingServices));
        try
        {
            _all = await Task.Run(_read);
        }
        catch (Exception e)   // Windows' service list can be refused in more ways than are worth telling apart: say what it said, keep the old list
        {
            _loading = false;
            CommandManager.InvalidateRequerySuggested();
            Status.End(Texts.Say(Phrase.CouldNotReadServices, e.Message));
            return;
        }
        _byName = _all.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        _graph = new ServiceGraph(_all);
        _loading = false;
        CommandManager.InvalidateRequerySuggested();
        Show();
    }

    /// <summary>The services the list shows now, in order.</summary>
    internal IReadOnlyList<ServiceEntry> Shown => List.Items.OfType<ServiceRow>().Select(r => r.Entry).ToList();

    internal ServiceEntry? Picked => (List.SelectedItem as ServiceRow)?.Entry;

    private void Pick(StateGroup group)
    {
        _group = group;
        foreach (var (button, mine) in new[] { (AllButton, StateGroup.All), (RunningButton, StateGroup.Running), (StoppedButton, StateGroup.Stopped) })
        {
            bool on = mine == group;
            button.Tag = on ? "sel" : null;
            AutomationProperties.SetItemStatus(button, on ? Texts.Say(Phrase.Selected) : "");
        }
        Show();
    }

    private void Show()
    {
        string keep = Picked?.Name ?? "";
        var found = ServiceFilter.Apply(_all, SearchBox.Text.Trim(), _group);
        var rows = found.Select(s => new ServiceRow(s, StateText(s.State), StartText(s.Start))).ToList();
        List.ItemsSource = rows;
        List.SelectedItem = rows.FirstOrDefault(r => string.Equals(r.Entry.Name, keep, StringComparison.OrdinalIgnoreCase));
        NoMatch.Visibility = rows.Count == 0 && _all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_loading) return;
        Status.End(found.Count == _all.Count
            ? Texts.Say(Phrase.ServicesAll, _all.Count, _all.Count(s => !s.IsStopped))
            : Texts.Say(Phrase.ServicesSome, found.Count, _all.Count));
    }

    private void ShowDetails()
    {
        if (List.SelectedItem is not ServiceRow row)
        {
            PickHint.Visibility = Visibility.Visible;
            Details.Visibility = Visibility.Collapsed;
            return;
        }
        var s = row.Entry;
        PickHint.Visibility = Visibility.Collapsed;
        Details.Visibility = Visibility.Visible;
        DetailTitle.Text = s.DisplayName;
        DetailName.Text = s.Name;
        DetailDescription.Text = s.Description;
        DetailDescription.Visibility = s.Description.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        FactState.Text = row.State;
        FactStart.Text = row.Start;
        FactAccount.Text = s.Account;
        FactProcess.Text = s.ProcessId > 0 ? s.ProcessId.ToString() : "";
        FactProgram.Text = s.Path;
        NeedsText.Text = NamesOf(s.DependsOn, Environment.NewLine);
        NeededByText.Text = NamesOf(_graph.ToStopFirst(s.Name).Select(d => d.Name), Environment.NewLine);
    }

    /// <summary>Display names (the service's own name where it is not in the list), alphabetical, or "None".</summary>
    private string NamesOf(IEnumerable<string> names, string separator)
    {
        var shown = names.Select(n => _byName.TryGetValue(n, out var s) ? s.DisplayName : n)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
        return shown.Count == 0 ? Texts.Say(Phrase.None) : string.Join(separator, shown);
    }

    /// <summary>What Copy puts on the clipboard for the picked service: the details as the pane shows them.</summary>
    internal string DetailsText(ServiceEntry s)
    {
        return string.Join(Environment.NewLine, new[]
        {
            $"{s.DisplayName} ({s.Name})",
            s.Description,
            $"{Texts.Say(Phrase.ColStatus)}: {StateText(s.State)}",
            $"{Texts.Say(Phrase.ColStartupType)}: {StartText(s.Start)}",
            $"{Texts.Say(Phrase.Account)}: {s.Account}",
            $"{Texts.Say(Phrase.Program)}: {s.Path}",
            $"{Texts.Say(Phrase.Needs)}: {NamesOf(s.DependsOn, ", ")}",
            $"{Texts.Say(Phrase.NeededBy)}: {NamesOf(_graph.ToStopFirst(s.Name).Select(d => d.Name), ", ")}",
        }.Where(line => line.Length > 0));
    }

    private void CopyPicked()
    {
        if (Picked is not { } service) return;
        try
        {
            Clipboard.SetDataObject(DetailsText(service), true);
            Status.End(Texts.Say(Phrase.Copied));
        }
        catch (COMException)   // another program holds the clipboard open
        {
            Status.End(Texts.Say(Phrase.CopyFailed));
        }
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

    private static string StateText(ServiceState state) => Texts.Say(state switch
    {
        ServiceState.Running => Phrase.StateRunning,
        ServiceState.StartPending => Phrase.StateStarting,
        ServiceState.StopPending => Phrase.StateStopping,
        ServiceState.Paused => Phrase.StatePaused,
        ServiceState.ContinuePending => Phrase.StateContinuing,
        ServiceState.PausePending => Phrase.StatePausing,
        _ => Phrase.StateStopped,
    });

    private static string StartText(StartKind start) => Texts.Say(start switch
    {
        StartKind.Automatic => Phrase.StartAutomatic,
        StartKind.AutomaticDelayed => Phrase.StartAutomaticDelayed,
        StartKind.Disabled => Phrase.StartDisabled,
        StartKind.Boot => Phrase.StartBoot,
        StartKind.System => Phrase.StartSystem,
        _ => Phrase.StartManual,
    });

    /// <summary>One line of the list. Its text is what a screen reader says for the line.</summary>
    private sealed class ServiceRow(ServiceEntry entry, string state, string start)
    {
        public ServiceEntry Entry { get; } = entry;
        public string Name => Entry.DisplayName;
        public string State { get; } = state;
        public string Start { get; } = start;
        public override string ToString() => $"{Name}, {State}, {Start}";
    }
}
