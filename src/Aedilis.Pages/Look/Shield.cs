using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Aedilis.Pages.Look;

/// <summary>The small outlined shield beside a button that asks Windows for administrator rights, in the theme's accent colour. It is
/// a picture only: the button's own name says what it does, and a screen reader skips the shield.</summary>
public sealed class Shield : Shape
{
    private static readonly Geometry Outline = Make();

    public Shield()
    {
        Width = 10;
        Height = 12;
        Margin = new Thickness(6, 0, 0, 0);
        VerticalAlignment = VerticalAlignment.Center;
        StrokeThickness = 1.3;
        StrokeLineJoin = PenLineJoin.Round;
        Stretch = Stretch.Uniform;
        IsHitTestVisible = false;
        SetResourceReference(StrokeProperty, "RodaAccent");
    }

    protected override Geometry DefiningGeometry => Outline;

    private static Geometry Make()
    {
        var shield = Geometry.Parse("M6,1 L11,3 L11,7.4 C11,10.2 9,12.1 6,13 C3,12.1 1,10.2 1,7.4 L1,3 Z");
        shield.Freeze();
        return shield;
    }
}
