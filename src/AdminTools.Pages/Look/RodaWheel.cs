// Copied from Roda (src/Roda.Common/Loading/RodaWheel.cs, 24 Dec 2026; same owner, Apache-2.0): Roda's standard loading animation.
// The wheel rolls while something is waited for (Progress not set), or is drawn clockwise from 3 o'clock as Progress goes from 0 to 1.
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AdminTools.Pages.Look;

public sealed class RodaWheel : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double), typeof(RodaWheel),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((RodaWheel)d).Turn()));

    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(nameof(Brush), typeof(Brush), typeof(RodaWheel),
        new FrameworkPropertyMetadata(WheelArt.Amber, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly RotateTransform _turn = new();

    /// <summary>0 to 1, or NaN (the default) to roll.</summary>
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }

    public Brush Brush { get => (Brush)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    public RodaWheel()
    {
        Width = Height = 16;
        IsHitTestVisible = false;
        RenderTransform = _turn;
        RenderTransformOrigin = new Point(0.5, 0.5);
        SetResourceReference(BrushProperty, "RodaAccent");   // the theme's highlight colour
        IsVisibleChanged += (s, e) => Turn();
    }

    // rolls only while it can be seen
    private void Turn()
    {
        DoubleAnimation? roll = null;
        if (IsVisible && double.IsNaN(Progress))
        {
            roll = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(4)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(roll, 30);
        }
        _turn.BeginAnimation(RotateTransform.AngleProperty, roll);
    }

    protected override void OnRender(DrawingContext dc)
    {
        Brush wheel = Brush ?? WheelArt.Amber;
        WheelArt.Draw(dc, Math.Min(ActualWidth, ActualHeight), double.IsNaN(Progress) ? 1 : Progress, wheel, wheel, 0.2);
    }
}
