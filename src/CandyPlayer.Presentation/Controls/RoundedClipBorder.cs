using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CandyPlayer.Controls;

/// <summary>
/// Artwork frame. The picture is clipped to the corner, and the border is the same
/// 1px stroke as the window edge, drawn on top so the image cannot cover it.
/// </summary>
public class RoundedClipBorder : ContentControl
{
    static RoundedClipBorder()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(RoundedClipBorder), new FrameworkPropertyMetadata(typeof(RoundedClipBorder)));
    }

    public static readonly DependencyProperty CornerRadiusProperty =
        Border.CornerRadiusProperty.AddOwner(typeof(RoundedClipBorder));

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public RoundedClipBorder()
    {
        SizeChanged += (_, _) => ClipArt();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        ClipArt();
    }

    private void ClipArt()
    {
        if (GetTemplateChild("Art") is not FrameworkElement art)
            return;
        var inset = BorderThickness.Left;
        var width = Math.Max(0, art.ActualWidth - inset * 2);
        var height = Math.Max(0, art.ActualHeight - inset * 2);
        if (width < 1 || height < 1)
            return;
        var radius = Math.Max(0, CornerRadius.TopLeft - inset);
        art.Clip = new RectangleGeometry(new Rect(inset, inset, width, height), radius, radius);
    }
}
