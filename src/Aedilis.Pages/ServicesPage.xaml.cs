using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Aedilis.Engine.Rights;
using Aedilis.Engine.Services;
using Aedilis.Pages.Look;

namespace Aedilis.Pages;

/// <summary>The Services page: every Windows service with what it needs, searched and filtered by state, and the changes for daily
/// use: start, stop, restart and the startup type. Reading needs no rights. Each change is one script that Windows' own PowerShell runs
/// after Windows' own question (<see cref="RightsScripts"/>); the page never runs anything with rights itself.</summary>
public partial class ServicesPage : UserControl, IToolPage
{
    private readonly Func<IReadOnlyList<ServiceEntry>> _read;
    private IReadOnlyList<ServiceEntry> _all = [];
    private Dictionary<string, ServiceEntry> _byName = new(StringComparer.OrdinalIgnoreCase);
    private ServiceGraph _graph = new([]);
    private StateGroup _group = StateGroup.All;
    private bool _loading, _busy;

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
        OpenToolButton.Click += (_, _) => OpenTool(WindowsTools.Services);
        StartButton.Click += (_, _) => AskStart();
        StopButton.Click += (_, _) => AskStop();
        RestartButton.Click += (_, _) => AskRestart();
        StartupButton.Click += (_, _) => AskStartupType();
        CommandBindings.Add(new CommandBinding(NavigationCommands.Refresh, async (_, _) => await LoadAsync(), (_, e) => e.CanExecute = !_loading && !_busy));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopyPicked(), (_, e) => e.CanExecute = List.SelectedItem != null));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, _) => FocusSearch()));
        Pick(StateGroup.All);
    }

    /// <summary>Runs a script with administrator rights and gives its exit code: Windows' own question and PowerShell, unless a test
    /// gives made-up answers.</summary>
    public Func<string, Task<int>> Elevate { get; set; } = Elevation.RunAsync;

    /// <summary>Opens one of Windows' own tools.</summary>
    public Action<string> OpenTool { get; set; } = WindowsTools.Open;

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Reads the services (on another thread, with the wait line) and shows them. A service that was picked stays picked.</summary>
    public async Task<bool> LoadAsync()
    {
        _loading = true;
        UpdateActions();
        Status.Begin(Texts.Say(Phrase.ReadingServices));
        try
        {
            _all = await Task.Run(_read);
        }
        catch (Exception e)   // Windows' service list can be refused in more ways than are worth telling apart: say what it said, keep the old list
        {
            _loading = false;
            UpdateActions();
            Status.End(Texts.Say(Phrase.CouldNotReadServices, e.Message));
            return false;
        }
        _byName = _all.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        _graph = new ServiceGraph(_all);
        _loading = false;
        UpdateActions();
        Show();
        return true;
    }

    Task IToolPage.LoadAsync() => LoadAsync();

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
        HideStrip();
        UpdateActions();
        if (List.SelectedItem is not ServiceRow row)
        {
            PickHint.Visibility = Visibility.Visible;
            Details.Visibility = Visibility.Collapsed;
            Actions.Visibility = Visibility.Collapsed;
            return;
        }
        var s = row.Entry;
        PickHint.Visibility = Visibility.Collapsed;
        Details.Visibility = Visibility.Visible;
        Actions.Visibility = Visibility.Visible;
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

    // ---- the changes: each asks Windows for rights once ----

    private readonly record struct StripButton(string Label, bool NeedsRights, Func<Task>? Run, bool Enabled = true);

    /// <summary>Turns on the buttons that fit the picked service's state. All are off while something is read or changed.</summary>
    private void UpdateActions()
    {
        var s = Picked;
        bool idle = s != null && !_loading && !_busy;
        StartButton.IsEnabled = idle && s!.State == ServiceState.Stopped;
        StopButton.IsEnabled = idle && s!.CanStop && s.State != ServiceState.Stopped;
        RestartButton.IsEnabled = idle && s!.CanStop && s.State == ServiceState.Running;
        StartupButton.IsEnabled = idle;
        CommandManager.InvalidateRequerySuggested();
    }

    private void AskStart()
    {
        if (Picked is { } s) Changed = ChangeAsync(s, () => RightsScripts.Start(s.Name), Texts.Say(Phrase.ServiceStarted, s.DisplayName));
    }

    /// <summary>The change that was asked for last, for the tests to wait for.</summary>
    internal Task Changed { get; private set; } = Task.CompletedTask;

    /// <summary>Stops the service. When running services need it, they are named first and the change waits for the answer: the
    /// script stops exactly the ones shown, each before what it needs.</summary>
    private void AskStop()
    {
        if (Picked is not { } s) return;
        var names = StopChain(s);
        string done = Texts.Say(Phrase.ServiceStopped, s.DisplayName);
        if (names.Count == 1)
            Changed = ChangeAsync(s, () => RightsScripts.Stop(names), done);
        else
            ShowStrip(Texts.Say(Phrase.StopOthersQuestion, s.DisplayName, NamesOf(names.Take(names.Count - 1), ", "), names.Count),
                new StripButton(Texts.Say(Phrase.StopAll, names.Count), true, () => ChangeAsync(s, () => RightsScripts.Stop(names), done, chain: true)),
                new StripButton(Texts.Say(Phrase.Cancel), false, null));
    }

    private void AskRestart()
    {
        if (Picked is not { } s) return;
        var names = StopChain(s);
        string done = Texts.Say(Phrase.ServiceRestarted, s.DisplayName);
        if (names.Count == 1)
            Changed = ChangeAsync(s, () => RightsScripts.Restart(names), done);
        else
            ShowStrip(Texts.Say(Phrase.RestartOthersQuestion, s.DisplayName, NamesOf(names.Take(names.Count - 1), ", "), names.Count),
                new StripButton(Texts.Say(Phrase.RestartAll, names.Count), true, () => ChangeAsync(s, () => RightsScripts.Restart(names), done, chain: true)),
                new StripButton(Texts.Say(Phrase.Cancel), false, null));
    }

    private void AskStartupType()
    {
        if (Picked is not { } s) return;
        var kinds = new[] { StartKind.Automatic, StartKind.AutomaticDelayed, StartKind.Manual, StartKind.Disabled };
        var buttons = kinds
            .Select(k => new StripButton(StartText(k), true,
                () => ChangeAsync(s, () => RightsScripts.SetStartup(s.Name, k), Texts.Say(Phrase.StartupSet, s.DisplayName, StartText(k))), k != s.Start))
            .Append(new StripButton(Texts.Say(Phrase.Cancel), false, null));
        ShowStrip(Texts.Say(Phrase.StartupQuestion, s.DisplayName, StartText(s.Start)), buttons.ToArray());
    }

    /// <summary>The running services that need this one, each before what it needs, then this one: what a stop has to stop.</summary>
    private List<string> StopChain(ServiceEntry s) => _graph.ToStopFirst(s.Name).Select(d => d.Name).Append(s.Name).ToList();

    /// <summary>Runs one change: Windows' question, then the script. Then it reads the services again and says how it went.</summary>
    private async Task ChangeAsync(ServiceEntry service, Func<string> script, string done, bool chain = false)
    {
        string name = service.DisplayName;
        string text;
        try
        {
            text = script();
            RightsScripts.CommandLine(text);   // too long for one question to Windows: refused before anything is asked
        }
        catch (ArgumentException)   // a name that sc.exe's command line cannot carry
        {
            ShowStrip(Texts.Say(Phrase.NameNotPassedOn, name), new StripButton(Texts.Say(Phrase.Close), false, null));
            return;
        }
        catch (RightsTooBigException)
        {
            ShowStrip(Texts.Say(Phrase.TooManyServices, name), new StripButton(Texts.Say(Phrase.Close), false, null));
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
        bool read = await LoadAsync();   // the services as Windows has them now; the picked one stays picked
        string tail = read ? "" : " " + Status.Text;
        if (outcome == RightsOutcome.Done) Status.End(done + tail);
        else if (outcome == RightsOutcome.AlreadyInState) Status.End(Texts.Say(Phrase.NothingToChange, name) + tail);
        else Refuse(service, outcome, code, chain);
    }

    /// <summary>Windows' refusal in plain words, with the way out where there is one.</summary>
    private void Refuse(ServiceEntry s, RightsOutcome outcome, int code, bool chain)
    {
        string name = s.DisplayName;
        // the script gives no name: any member of a chain may be the one Windows refused, so a chain gets Windows' words and no name
        string text = chain && outcome != RightsOutcome.NoReason ? RightsOutcomes.WindowsMessage(code) : outcome switch
        {
            RightsOutcome.AccessDenied => Texts.Say(Phrase.RefusedAccess, name),
            RightsOutcome.OthersNeedIt => Texts.Say(Phrase.RefusedOthersNeedIt, name),
            RightsOutcome.NoAnswer => Texts.Say(Phrase.RefusedNoAnswer, name),
            RightsOutcome.Disabled => Texts.Say(Phrase.RefusedDisabled, name),
            RightsOutcome.Gone => Texts.Say(Phrase.RefusedGone, name),
            RightsOutcome.Busy => Texts.Say(Phrase.RefusedBusy, name),
            RightsOutcome.DependencyFailed => Texts.Say(Phrase.RefusedDependency, name),
            RightsOutcome.LogonFailed => Texts.Say(Phrase.RefusedLogon, name),
            RightsOutcome.DependencyMissing => Texts.Say(Phrase.RefusedDependencyMissing, name),
            RightsOutcome.TimedOut => Texts.Say(Phrase.RefusedTimedOut, name),
            RightsOutcome.NoReason => Texts.Say(Phrase.RefusedNoReason),
            _ => Texts.Say(Phrase.RefusedOther, name, RightsOutcomes.WindowsMessage(code)),
        };
        if (outcome != RightsOutcome.NoReason) text += " " + Texts.Say(Phrase.WindowsError, code);
        if (chain) text += " " + Texts.Say(Phrase.ChainNote, name);
        var close = new StripButton(Texts.Say(Phrase.Close), false, null);
        if (outcome == RightsOutcome.Disabled && !chain)
            ShowStrip(text, new StripButton(Texts.Say(Phrase.SetManualAndStart), true,
                () => ChangeAsync(s, () => RightsScripts.SetManualAndStart(s.Name), Texts.Say(Phrase.ServiceStarted, name))), close);
        else
            ShowStrip(text, close);
    }

    /// <summary>A question, a refusal or a result in words, with its buttons, above the change buttons.</summary>
    private void ShowStrip(string text, params StripButton[] buttons)
    {
        ChangeText.Text = text;
        AutomationProperties.SetName(ChangeText, text);
        ChangeButtons.Children.Clear();
        foreach (var b in buttons)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = b.Label });
            if (b.NeedsRights) content.Children.Add(new Shield());
            var button = new Button
            {
                Style = (Style)FindResource("RodaButton"), Content = content, Padding = new Thickness(12, 3, 12, 3),
                Margin = new Thickness(0, 0, 8, 4), IsEnabled = b.Enabled,
            };
            AutomationProperties.SetName(button, b.Label);
            button.Click += async (_, _) =>
            {
                HideStrip();
                List.Focus();
                if (b.Run == null) return;
                Changed = b.Run();
                await Changed;
            };
            ChangeButtons.Children.Add(button);
        }
        ChangeBox.Visibility = Visibility.Visible;
        ChangeButtons.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled)?.Focus();
        UIElementAutomationPeer.FromElement(ChangeText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void HideStrip()
    {
        ChangeBox.Visibility = Visibility.Collapsed;
        ChangeButtons.Children.Clear();
    }

    /// <summary>The buttons of the strip, for the tests.</summary>
    internal IReadOnlyList<Button> StripButtons => ChangeButtons.Children.OfType<Button>().ToList();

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
