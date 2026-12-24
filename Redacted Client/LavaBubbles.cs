using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Redacted_Client;

public sealed class LavaBubbles : Control
{
    private readonly record struct Bubble(double X, double Y, double Radius,
        double Phase, double Speed, double Amplitude);

    private readonly Bubble[] _bubbles = new Bubble[96];
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private static readonly RadialGradientBrush Halo = new()
    {
        GradientStops =
        {
            new GradientStop(Color.Parse("#68FF2600"), 0),
            new GradientStop(Color.Parse("#29FF1600"), .36),
            new GradientStop(Color.Parse("#00FF1000"), 1)
        }
    };
    private static readonly RadialGradientBrush Lava = new()
    {
        GradientStops =
        {
            new GradientStop(Color.Parse("#8B320400"), 0),
            new GradientStop(Color.Parse("#C0981003"), .62),
            new GradientStop(Color.Parse("#FFFA430E"), .88),
            new GradientStop(Color.Parse("#B7FF2B05"), 1)
        }
    };
    private static readonly IBrush Highlight = Accent.BrushFor("#FFFFA24B");

    internal static void UpdateAccent()
    {
        SetColors(Halo, ["#68FF2600", "#29FF1600", "#00FF1000"]);
        SetColors(Lava, ["#8B320400", "#C0981003", "#FFFA430E", "#B7FF2B05"]);

        static void SetColors(RadialGradientBrush brush, string[] colors)
        {
            for (int i = 0; i < colors.Length; i++)
                brush.GradientStops[i].Color = Accent.Tint(Color.Parse(colors[i]));
        }
    }

    public LavaBubbles()
    {
        var random = new Random(83);
        for (int i = 0; i < _bubbles.Length; i++)
        {
            double size = random.NextDouble();
            _bubbles[i] = new Bubble(random.NextDouble(), random.NextDouble(), 2 + size * size * 6,
                random.NextDouble() * Math.Tau, Math.Tau / (14 + random.NextDouble() * 16),
                .06 + random.NextDouble() * .14);
        }
        _timer.Tick += (_, _) =>
        {
            if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is not Window { WindowState: WindowState.Minimized })
                InvalidateVisual();
        };
        AttachedToVisualTree += (_, _) => { _clock.Start(); _timer.Start(); };
        DetachedFromVisualTree += (_, _) => { _timer.Stop(); _clock.Stop(); };
    }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width <= 0 || height <= 0) return;
        int count = Math.Clamp((int)(width * height / 17500), 10, _bubbles.Length);
        double time = _clock.Elapsed.TotalSeconds;
        for (int i = 0; i < count; i++)
        {
            var bubble = _bubbles[i];
            double phase = time * bubble.Speed + bubble.Phase;
            double travel = Math.Min(110, height * bubble.Amplitude);
            double x = bubble.X * width + 10 * Math.Sin(.7 * phase + bubble.Phase);
            double y = travel + bubble.Y * (height - 2 * travel) + travel * Math.Sin(phase);
            double r = bubble.Radius * (1 + .055 * Math.Cos(phase * 2));
            double stretch = 1 + .09 * Math.Abs(Math.Cos(phase));
            var center = new Point(x, y);
            using var opacity = context.PushOpacity(.25 + .055 * bubble.Radius);
            context.DrawEllipse(Halo, null, center, r * 3.6, r * 3.6);
            context.DrawEllipse(Lava, null, center, r / stretch, r * stretch);
            context.DrawEllipse(Highlight, null, new Point(x - r * .34, y - r * .62), r * .23, r * .12);
        }
    }
}
