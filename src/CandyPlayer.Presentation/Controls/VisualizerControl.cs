using System.Windows;
using System.Windows.Media;

namespace CandyPlayer.Controls;

public sealed class VisualizerControl : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(
        nameof(Samples), typeof(float[]), typeof(VisualizerControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ModeProperty = DependencyProperty.Register(
        nameof(Mode), typeof(string), typeof(VisualizerControl),
        new FrameworkPropertyMetadata("Bars", FrameworkPropertyMetadataOptions.AffectsRender));

    public float[]? Samples
    {
        get => (float[]?)GetValue(SamplesProperty);
        set => SetValue(SamplesProperty, value);
    }

    public string Mode
    {
        get => (string)GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    protected override void OnRender(DrawingContext context)
    {
        var samples = Samples;
        if (samples is null || samples.Length == 0 || RenderSize.Width < 2 || RenderSize.Height < 2)
            return;

        try
        {
            var fill = TryFindResource("Brush.Spectrum") as Brush ?? Brushes.DeepPink;
            var accent = TryFindResource("Brush.Accent") as Brush ?? Brushes.DeepPink;
            var glow = new SolidColorBrush(Color.FromArgb(70, 255, 40, 127));
            if (Mode == "Waveform" || Mode == "Line")
            {
                DrawLine(context, samples, accent, Mode == "Line" ? 1.5 : 2.2);
                return;
            }

            if (Mode == "Curve")
            {
                DrawCurve(context, samples, accent, glow);
                return;
            }

            if (Mode == "Radial")
            {
                DrawRadial(context, samples, fill, glow);
                return;
            }

            if (Mode == "Pulse")
            {
                DrawPulse(context, samples, fill, glow);
                return;
            }

            DrawBars(context, samples, fill, glow);
        }
        catch (Exception)
        {
            // A bad sample must not take this control off the render pass.
        }
    }

    private void DrawBars(DrawingContext context, float[] samples, Brush fill, Brush glow)
    {
        var width = RenderSize.Width / samples.Length;
        for (var i = 0; i < samples.Length; i++)
        {
            var sample = Unit(samples[i]);
            var height = Math.Max(2, sample * RenderSize.Height);
            var rect = new Rect(i * width + 1, RenderSize.Height - height, Math.Max(1, width - 2), height);
            var halo = rect;
            halo.Inflate(1, 2);
            context.DrawRoundedRectangle(glow, null, halo, 3, 3);
            context.DrawRoundedRectangle(fill, null, rect, 2, 2);
        }
    }

    private void DrawCurve(DrawingContext context, float[] samples, Brush accent, Brush glow)
    {
        var figure = new StreamGeometry();
        using (var geometry = figure.Open())
        {
            var last = Math.Max(1, samples.Length - 1);
            var start = PointAt(0, samples[0], last);
            geometry.BeginFigure(start, isFilled: false, isClosed: false);
            for (var i = 1; i < samples.Length; i++)
                geometry.LineTo(PointAt(i, samples[i], last), true, true);
        }
        figure.Freeze();
        var wide = new Pen(glow, 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        var pen = new Pen(accent, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        wide.Freeze();
        pen.Freeze();
        context.DrawGeometry(null, wide, figure);
        context.DrawGeometry(null, pen, figure);
    }

    private void DrawRadial(DrawingContext context, float[] samples, Brush fill, Brush glow)
    {
        var center = new Point(RenderSize.Width / 2, RenderSize.Height / 2);
        var radius = Math.Min(RenderSize.Width, RenderSize.Height) * 0.28;
        var reach = Math.Min(RenderSize.Width, RenderSize.Height) * 0.46 - radius;
        context.DrawEllipse(glow, null, center, radius * 0.7, radius * 0.7);
        for (var i = 0; i < samples.Length; i++)
        {
            var sample = Unit(samples[i]);
            var angle = Math.PI * 2 * i / samples.Length - Math.PI / 2;
            var length = radius + Math.Max(2, sample * reach);
            var x = center.X + Math.Cos(angle) * length;
            var y = center.Y + Math.Sin(angle) * length;
            var pen = new Pen(fill, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            context.DrawLine(pen, new Point(center.X + Math.Cos(angle) * radius, center.Y + Math.Sin(angle) * radius), new Point(x, y));
        }
    }

    private void DrawPulse(DrawingContext context, float[] samples, Brush fill, Brush glow)
    {
        var energy = 0f;
        for (var i = 0; i < samples.Length; i++)
            energy += Unit(samples[i]);
        energy /= samples.Length;
        var center = new Point(RenderSize.Width / 2, RenderSize.Height / 2);
        var max = Math.Min(RenderSize.Width, RenderSize.Height) * 0.48;
        var radius = 4 + energy * max;
        context.DrawEllipse(glow, null, center, radius * 1.35, radius * 1.35);
        context.DrawEllipse(fill, null, center, radius, radius);
    }

    private void DrawLine(DrawingContext context, float[] samples, Brush accent, double thickness)
    {
        var figure = new StreamGeometry();
        using (var geometry = figure.Open())
        {
            var mid = RenderSize.Height / 2;
            var last = Math.Max(1, samples.Length - 1);
            geometry.BeginFigure(new Point(0, mid), isFilled: false, isClosed: false);
            for (var i = 0; i < samples.Length; i++)
            {
                var sample = float.IsFinite(samples[i]) ? Math.Clamp(samples[i], -1f, 1f) : 0f;
                var x = RenderSize.Width * i / last;
                var y = Math.Clamp(mid - sample * mid * 0.9, 0, RenderSize.Height);
                geometry.LineTo(new Point(x, y), true, false);
            }
        }
        figure.Freeze();
        var pen = new Pen(accent, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        context.DrawGeometry(null, pen, figure);
    }

    private Point PointAt(int index, float sample, int last)
    {
        var x = RenderSize.Width * index / last;
        var y = RenderSize.Height - Math.Max(2, Unit(sample) * RenderSize.Height);
        return new Point(x, y);
    }

    private static float Unit(float sample) => float.IsFinite(sample) ? Math.Clamp(sample, 0f, 1f) : 0f;
}
