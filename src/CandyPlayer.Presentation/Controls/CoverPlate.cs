using System.Windows;
using System.Windows.Media;

namespace CandyPlayer.Controls;

public sealed class CoverPlate : FrameworkElement
{
    public static readonly DependencyProperty SeedProperty = DependencyProperty.Register(
        nameof(Seed), typeof(string), typeof(CoverPlate),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public string Seed
    {
        get => (string)GetValue(SeedProperty);
        set => SetValue(SeedProperty, value);
    }

    protected override void OnRender(DrawingContext context)
    {
        if (RenderSize.Width < 2 || RenderSize.Height < 2)
            return;

        var hash = 17;
        foreach (var ch in Seed)
            hash = unchecked(hash * 31 + ch);

        var pink = Color.FromRgb((byte)(180 + (hash & 70)), (byte)(16 + (hash >> 5 & 48)), (byte)(70 + (hash >> 9 & 90)));
        var crimson = Color.FromRgb((byte)(90 + (hash >> 3 & 80)), (byte)(8 + (hash >> 7 & 30)), (byte)(40 + (hash >> 11 & 70)));
        var neon = Color.FromRgb((byte)(210 + (hash >> 2 & 40)), (byte)(40 + (hash >> 6 & 50)), (byte)(110 + (hash >> 10 & 80)));
        var shift = (byte)(hash & 40);
        var baseColor = Color.FromRgb((byte)(14 + shift / 5), (byte)(8 + (hash >> 8 & 18)), (byte)(16 + (hash >> 13 & 28)));
        context.DrawRectangle(new SolidColorBrush(baseColor), null, new Rect(RenderSize));

        var first = new RadialGradientBrush(Color.FromArgb(180, pink.R, pink.G, pink.B), Color.FromArgb(0, pink.R, pink.G, pink.B))
        {
            Center = new Point(0.2 + (hash & 7) / 20d, 0.25),
            RadiusX = 0.7,
            RadiusY = 0.7
        };
        var second = new RadialGradientBrush(Color.FromArgb(150, crimson.R, crimson.G, crimson.B), Color.FromArgb(0, crimson.R, crimson.G, crimson.B))
        {
            Center = new Point(0.75, 0.8),
            RadiusX = 0.6,
            RadiusY = 0.6
        };
        var third = new RadialGradientBrush(Color.FromArgb(90, neon.R, neon.G, neon.B), Color.FromArgb(0, neon.R, neon.G, neon.B))
        {
            Center = new Point(0.5, 0.15 + (hash >> 4 & 3) / 20d),
            RadiusX = 0.4,
            RadiusY = 0.35
        };
        context.DrawRectangle(first, null, new Rect(RenderSize));
        context.DrawRectangle(second, null, new Rect(RenderSize));
        context.DrawRectangle(third, null, new Rect(RenderSize));
    }
}
