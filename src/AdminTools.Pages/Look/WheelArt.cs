// Copied from Roda (src/Roda.Common/Loading/WheelArt.cs, 24 Dec 2026; same owner, Apache-2.0): Roda's wheel as its loading
// animation, the icon's wheel with eight spokes.
using System.Windows;
using System.Windows.Media;

namespace AdminTools.Pages.Look;

public static class WheelArt
{
    // on a grid centred on 0,0: rim's middle at 31, 7 wide; eight spokes 5-29, 4.2 wide, turned 22.5 degrees; hub 8
    private const double Rim = 31, RimWidth = 7, SpokeFrom = 5, SpokeTo = 29, SpokeWidth = 4.2, Hub = 8;
    private const int Spokes = 8;
    private const double Round = 0.01;   // the curves' precision on that grid: the default shows flat edges on a big wheel
    private const double Outer = Rim + RimWidth / 2;

    public static readonly Brush Amber = Frozen(0xE8, 0xA3, 0x3D);

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>The wheel filling a square of <paramref name="size"/> at 0,0. <paramref name="sweep"/> (0-1) is how
    /// much of it is drawn, clockwise from 3 o'clock; the rest shows as a faint ghost.</summary>
    public static void Draw(DrawingContext dc, double size, double sweep, Brush wheel, Brush hub, double ghost = 0.12)
    {
        if (size <= 0) return;
        double scale = size / 2 / Outer;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, size / 2, size / 2));
        if (!(sweep < 1))
        {
            Whole(dc, wheel, hub);
        }
        else
        {
            dc.PushOpacity(ghost);
            Whole(dc, wheel, hub);
            dc.Pop();
            if (sweep > 0)
            {
                dc.PushClip(Slice(sweep));
                Whole(dc, wheel, hub);
                dc.Pop();
            }
        }
        dc.Pop();
    }

    // the shapes, made once
    private static readonly Geometry HubShape = FrozenShape(new EllipseGeometry(new Point(), Hub, Hub));
    private static readonly Geometry WheelShape = FrozenShape(MakeWheel());

    private static Geometry FrozenShape(Geometry shape) { shape.Freeze(); return shape; }

    private static void Whole(DrawingContext dc, Brush wheel, Brush hub)
    {
        dc.DrawGeometry(wheel, null, WheelShape);
        dc.DrawGeometry(hub, null, HubShape);
    }

    private static Geometry MakeWheel()
    {
        Brush wheel = Brushes.Black;
        // one shape, so a see-through ghost has no darker patches where spokes and rim meet
        var spokes = new StreamGeometry();
        using (var g = spokes.Open())
        {
            for (int i = 0; i < Spokes; i++)
            {
                double a = (i + 0.5) * 2 * Math.PI / Spokes;
                g.BeginFigure(new Point(SpokeFrom * Math.Cos(a), SpokeFrom * Math.Sin(a)), false, false);
                g.LineTo(new Point(SpokeTo * Math.Cos(a), SpokeTo * Math.Sin(a)), true, false);
            }
        }
        Geometry shape = Geometry.Combine(
            new EllipseGeometry(new Point(), Rim, Rim).GetWidenedPathGeometry(new Pen(wheel, RimWidth), Round, ToleranceType.Absolute),
            spokes.GetWidenedPathGeometry(new Pen(wheel, SpokeWidth), Round, ToleranceType.Absolute), GeometryCombineMode.Union, null, Round, ToleranceType.Absolute);
        return Geometry.Combine(shape, HubShape, GeometryCombineMode.Exclude, null, Round, ToleranceType.Absolute);
    }

    private static Geometry Slice(double sweep)
    {
        double a = sweep * 2 * Math.PI, r = Outer * 2;
        var slice = new StreamGeometry();
        using (var g = slice.Open())
        {
            g.BeginFigure(new Point(), true, true);
            g.LineTo(new Point(r, 0), false, false);
            g.ArcTo(new Point(r * Math.Cos(a), r * Math.Sin(a)), new Size(r, r), 0, sweep > 0.5, SweepDirection.Clockwise, false, false);
        }
        return slice;
    }
}
