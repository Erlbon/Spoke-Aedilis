// Copied from Roda (src/Roda.Common/Loading/WaitLine.cs, 24 Dec 2026; same owner, Apache-2.0), with one addition: the status text is
// a live region and tells a screen reader when it changes (the clock is not read out).
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AdminTools.Pages.Look;

/// <summary>One side's status. While something is waited for, the wheel rolls beside the elapsed time in large type,
/// with a percent when the work can say one; what is being done stands on a line of its own below (the owner, 23 Dec
/// 2026: a time in the middle of a sentence is hard to read).</summary>
public sealed class WaitLine : StackPanel
{
    private readonly StackPanel _clock = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed };
    private readonly TextBlock _time = new() { FontSize = 22, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _percent = new() { FontSize = 22, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Left };
    // a timer of one second can tick just before the second is full, and the clock would stand still for two
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DateTime _started;
    private Func<string>? _readPercent;

    public WaitLine()
    {
        Margin = new Thickness(0, 0, 0, 6);
        _clock.Children.Add(new RodaWheel { Width = 28, Height = 28, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        _clock.Children.Add(_time);
        _clock.Children.Add(_percent);
        Children.Add(_clock);
        Children.Add(_text);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        _tick.Tick += (s, e) => ShowClock();
    }

    public string Percent { set => _percent.Text = value; }

    /// <summary>The line of words under the clock, as the screen shows it.</summary>
    public string Text => _text.Text;

    /// <summary>True while the clock runs.</summary>
    public bool Waiting => _clock.Visibility == Visibility.Visible;

    /// <summary>An elapsed time as the wait shows it: 0:07, or 1:02:03 from an hour on.</summary>
    public static string Format(TimeSpan elapsed) => elapsed.ToString(elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");

    /// <summary>Starts the clock from 0:00, or from <paramref name="since"/> when the wait began before this line was shown;
    /// <paramref name="readPercent"/> is asked at each tick.</summary>
    public void Begin(string text, Func<string>? readPercent = null, DateTime? since = null)
    {
        _started = since ?? DateTime.UtcNow;
        _readPercent = readPercent;
        _percent.Text = "";
        SetText(text);
        ShowClock();
        _clock.Visibility = Visibility.Visible;
        _tick.Start();
    }

    /// <summary>The next step of the same wait: the clock goes on.</summary>
    public void Step(string text) => SetText(text);

    public void End(string text)
    {
        _tick.Stop();
        _clock.Visibility = Visibility.Collapsed;
        SetText(text);
    }

    private void SetText(string text)
    {
        _text.Text = text;
        UIElementAutomationPeer.FromElement(_text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ShowClock()
    {
        _time.Text = Format(DateTime.UtcNow - _started);
        if (_readPercent?.Invoke() is { } percent) _percent.Text = percent;
    }
}
