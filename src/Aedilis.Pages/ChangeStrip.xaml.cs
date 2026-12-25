using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Aedilis.Pages.Look;

namespace Aedilis.Pages;

/// <param name="NeedsRights">The button asks Windows for administrator rights: it shows the shield.</param>
/// <param name="Run">What a click does; none for a button that only closes the strip.</param>
public readonly record struct StripButton(string Label, bool NeedsRights, Func<Task>? Run, bool Enabled = true);

/// <summary>A question, a refusal or a result in words, with its buttons: shared by the pages that make changes.</summary>
public partial class ChangeStrip : UserControl
{
    public ChangeStrip() => InitializeComponent();

    /// <summary>Called after a click has closed the strip, so that the page can put the focus back where it was.</summary>
    public Action? Closed { get; set; }

    /// <summary>Called with the work that a click started, so that a test can wait for it.</summary>
    public Action<Task>? Started { get; set; }

    public void Show(string text, params StripButton[] buttons) => Show(text, null, buttons);

    /// <param name="tick">A choice that is off at first and that a click on a button then reads from <see cref="Ticked"/>; none for no choice.</param>
    public void Show(string text, string? tick, params StripButton[] buttons)
    {
        Message.Text = text;
        AutomationProperties.SetName(Message, text);
        Tick.IsChecked = false;
        Tick.Content = tick;
        if (tick != null) AutomationProperties.SetName(Tick, tick);
        Tick.Visibility = tick == null ? Visibility.Collapsed : Visibility.Visible;
        Buttons.Children.Clear();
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
                Hide();
                Closed?.Invoke();
                if (b.Run == null) return;
                var work = b.Run();
                Started?.Invoke(work);
                await work;
            };
            Buttons.Children.Add(button);
        }
        Box.Visibility = Visibility.Visible;
        Buttons.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled)?.Focus();
        UIElementAutomationPeer.FromElement(Message)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    public void Hide()
    {
        Box.Visibility = Visibility.Collapsed;
        Buttons.Children.Clear();
    }

    /// <summary>The buttons now shown, for the tests.</summary>
    internal IReadOnlyList<Button> ShownButtons => Buttons.Children.OfType<Button>().ToList();

    /// <summary>Whether the choice shown with the question is on. It stays as it was when a button closed the strip.</summary>
    internal bool Ticked => Tick.IsChecked == true;

    internal ToggleButton TickBox => Tick;

    internal string Text => Message.Text;

    internal TextBox MessageBox => Message;

    internal bool IsOpen => Box.Visibility == Visibility.Visible;
}
