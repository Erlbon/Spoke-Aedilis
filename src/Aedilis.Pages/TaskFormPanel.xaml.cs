using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Aedilis.Engine.Tasks;

namespace Aedilis.Pages;

/// <summary>The fields of a task that is made or edited. The page asks Windows' question and runs the change; the form only holds what was typed.</summary>
public partial class TaskFormPanel : UserControl
{
    private static readonly FormTrigger[] Whens = [FormTrigger.Daily, FormTrigger.Weekly, FormTrigger.Logon, FormTrigger.Boot, FormTrigger.None];
    private readonly ToggleButton[] _days;

    public TaskFormPanel()
    {
        InitializeComponent();
        AccountBox.ItemsSource = new[] { Texts.Say(Phrase.AccountMe), Texts.Say(Phrase.AccountSystem) };
        WhenBox.ItemsSource = new[] { Texts.Say(Phrase.WhenDaily), Texts.Say(Phrase.WhenWeekly), Texts.Say(Phrase.AtLogon), Texts.Say(Phrase.WhenBoot), Texts.Say(Phrase.WhenNone) };
        var names = CultureInfo.GetCultureInfo(Texts.Language == "nb" ? "nb-NO" : "en-GB").DateTimeFormat;
        _days = Enumerable.Range(0, 7).Select(i =>
        {
            var day = new ToggleButton { Content = names.GetAbbreviatedDayName((DayOfWeek)i), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 4, 4) };
            day.SetResourceReference(StyleProperty, "RodaToggle");
            AutomationProperties.SetName(day, names.GetDayName((DayOfWeek)i));
            return day;
        }).ToArray();
        foreach (int i in new[] { 1, 2, 3, 4, 5, 6, 0 }) DaysRow.Children.Add(_days[i]);   // Monday first
        WhenBox.SelectionChanged += (_, _) => ShowWhen();
        SaveButton.Click += (_, _) => Saved?.Invoke();
        CancelButton.Click += (_, _) => Cancelled?.Invoke();
        AutomationProperties.SetName(SaveButton, Texts.Say(Phrase.CreateTask));
    }

    /// <summary>Called when Save is clicked: the page checks the fields and asks.</summary>
    public Action? Saved { get; set; }

    public Action? Cancelled { get; set; }

    public bool IsOpen => Visibility == Visibility.Visible;

    /// <param name="form">The fields to start from; none for a task that is made from nothing.</param>
    /// <param name="editing">A task that exists: its name, folder and account stay as they are.</param>
    public void Open(TaskForm? form, bool editing)
    {
        form ??= new TaskForm("\\", "", "", "", "", false, FormTrigger.Daily, new TimeOnly(9, 0), []);
        Heading.Text = editing ? form.Path : Texts.Say(Phrase.NewTask).TrimEnd('.');
        NameBox.Text = form.Name;
        FolderBox.Text = form.Folder;
        ProgramBox.Text = form.Program;
        ArgumentsBox.Text = form.Arguments;
        StartInBox.Text = form.StartIn;
        NameBox.IsEnabled = FolderBox.IsEnabled = AccountBox.IsEnabled = !editing;
        AccountBox.SelectedIndex = form.AsSystem ? 1 : 0;
        WhenBox.SelectedIndex = Array.IndexOf(Whens, form.When);
        TimeBox.Text = form.At.ToString(form.At.Second == 0 ? "HH:mm" : "HH:mm:ss", CultureInfo.InvariantCulture);   // Windows' own wizard writes seconds: saving must not drop them
        for (int i = 0; i < 7; i++) _days[i].IsChecked = form.Days.Contains((DayOfWeek)i);
        SaveText.Text = Texts.Say(editing ? Phrase.SaveChanges : Phrase.CreateTask);
        AutomationProperties.SetName(SaveButton, SaveText.Text);
        Visibility = Visibility.Visible;
        ShowWhen();
        (editing ? ProgramBox : NameBox).Focus();
    }

    public void Close() => Visibility = Visibility.Collapsed;

    /// <summary>The fields as a task form, or what is wrong with them in words.</summary>
    public string? TryRead(out TaskForm? form)
    {
        form = null;
        var when = Whens[Math.Max(WhenBox.SelectedIndex, 0)];
        var at = new TimeOnly(0, 0);
        bool timed = when is FormTrigger.Daily or FormTrigger.Weekly;
        if (timed && !TimeOnly.TryParseExact(TimeBox.Text.Trim(), ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out at))
            return Texts.Say(Phrase.ProblemTime);
        string folder = FolderBox.Text.Trim();
        var days = Enumerable.Range(0, 7).Where(i => _days[i].IsChecked == true).Select(i => (DayOfWeek)i).ToList();
        var made = new TaskForm(folder.Length == 0 ? "\\" : folder, NameBox.Text, ProgramBox.Text, ArgumentsBox.Text, StartInBox.Text.Trim(),
            AccountBox.SelectedIndex == 1, when, at, when == FormTrigger.Weekly ? days : []);
        var problem = made.Problem() switch
        {
            FormProblem.Name => Phrase.ProblemName,
            FormProblem.Folder => Phrase.ProblemFolder,
            FormProblem.Program => Phrase.ProblemProgram,
            FormProblem.Characters => Phrase.ProblemCharacters,
            FormProblem.Days => Phrase.ProblemDays,
            _ => (Phrase?)null,
        };
        if (problem is { } phrase) return Texts.Say(phrase);
        form = made;
        return null;
    }

    private void ShowWhen()
    {
        var when = Whens[Math.Max(WhenBox.SelectedIndex, 0)];
        TimeRow.Visibility = when is FormTrigger.Daily or FormTrigger.Weekly ? Visibility.Visible : Visibility.Collapsed;
        var days = when == FormTrigger.Weekly ? Visibility.Visible : Visibility.Collapsed;
        DaysLabel.Visibility = DaysRow.Visibility = days;
    }

    // for the tests
    internal ToggleButton Day(DayOfWeek day) => _days[(int)day];
}
