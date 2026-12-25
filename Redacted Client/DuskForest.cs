using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace Redacted_Client;

public sealed class DuskForest : Panel
{
    private readonly record struct Mote(double X, double Y, double Phase, double Speed, int Size);

    private static readonly Bitmap Pines = LoadPines();
    private readonly LinearGradientBrush _sky = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(default, 0), new GradientStop(default, .25),
            new GradientStop(default, .40), new GradientStop(default, .55),
            new GradientStop(default, .80), new GradientStop(default, 1)
        }
    };
    private readonly SolidColorBrush _moon = new();
    private readonly SolidColorBrush[] _light = [new(), new(), new()];

    // Each sky keeps a dark valley behind the avatar and a brighter eastern horizon.
    internal IBrush ApplyPalette(string accent)
    {
        var (west, trees, valley, dusk, east, edge, moon) = accent switch
        {
            "Orange" => ("#151B2F", "#243351", "#393044", "#60343C", "#CA6030", "#883822", "#FFE2BE"),
            "Gold"   => ("#0E232A", "#1D4044", "#353735", "#574232", "#B58933", "#805422", "#FFF4C7"),
            "Green"  => ("#111A32", "#213357", "#20343F", "#1B4945", "#239666", "#146346", "#D5FFE6"),
            "Cyan"   => ("#221435", "#3B2861", "#2B304F", "#194761", "#188DAD", "#155B79", "#CCF9FF"),
            "Blue"   => ("#19142E", "#412654", "#292C4C", "#243D72", "#356ECC", "#1D438A", "#DAEBFF"),
            "Violet" => ("#081E2D", "#14415A", "#292E4B", "#422D68", "#854CCA", "#552E8A", "#F0DFFF"),
            "Pink"   => ("#171630", "#322860", "#382948", "#602851", "#C43889", "#85215E", "#FFE0F3"),
            _        => ("#240A10", "#55121D", "#39131C", "#71151C", "#D32A2E", "#88111B", "#FFDFD5")
        };
        string[] colors = [west, trees, valley, dusk, east, edge];
        for (int i = 0; i < colors.Length; i++)
            _sky.GradientStops[i].Color = Color.Parse(colors[i]);
        _moon.Color = Color.Parse(moon);
        byte[] opacity = [13, 24, 60];
        for (int i = 0; i < opacity.Length; i++)
            _light[i].Color = Color.FromArgb(opacity[i], _moon.Color.R, _moon.Color.G, _moon.Color.B);
        _landscape.InvalidateVisual();

        return new LinearGradientBrush
        {
            StartPoint = _sky.StartPoint, EndPoint = _sky.EndPoint,
            GradientStops =
            {
                new GradientStop(accent == "Red" ? Color.Parse("#19090C") : Accent.Tint(Color.Parse("#091510")), 0),
                new GradientStop(Color.Parse("#101113"), .5),
                new GradientStop(accent == "Red" ? Color.Parse("#260C0E") : Accent.Tint(Color.Parse("#1C141A")), 1)
            }
        };
    }
    private static readonly IBrush[] Specks =
    [
        Accent.BrushFor("#48FFE5F2"), Accent.BrushFor("#72FFE5F2"), Accent.BrushFor("#9CFFE5F2")
    ];
    private readonly Mote[] _motes = new Mote[320];
    private readonly Stopwatch _clock = new();
    private readonly Layer _landscape, _particles;

    // Keep the large static image, sky and moon in their own retained drawing.
    private sealed class Layer(Action<DrawingContext> draw) : Control
    {
        public override void Render(DrawingContext context) => draw(context);
    }

    internal void SetAnimating(bool active)
    {
        if (active) _clock.Start();
        else _clock.Stop();
    }

    internal void AdvanceParticles() => _particles.InvalidateVisual();

    private static Bitmap LoadPines()
    {
        using var stream = typeof(DuskForest).Assembly.GetManifestResourceStream("dusk-pines.png")!;
        return new Bitmap(stream);
    }

    public DuskForest()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        var random = new Random(507);
        for (int i = 0; i < _motes.Length; i++)
            _motes[i] = new Mote(random.NextDouble(), random.NextDouble(), random.NextDouble() * Math.Tau,
                3 + random.NextDouble() * 6, random.Next(2, 5));

        Children.Add(_landscape = new Layer(DrawLandscape));
        Children.Add(_particles = new Layer(DrawParticles));
    }

    private void DrawLandscape(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width <= 0 || height <= 0) return;
        var area = new Rect(Bounds.Size);
        context.FillRectangle(_sky, area);

        // Draw behind the treetops. Size from both axes to keep the moon square on wide screens.
        double unit = Math.Min(width / 1000, height / 544);
        double x = Math.Round(width * .712), y = Math.Round(height * .167);
        Rect Square(double size)
        {
            double radius = Math.Round(size * unit / 2);
            return new Rect(x - radius, y - radius, 2 * radius, 2 * radius);
        }
        context.FillRectangle(_light[0], Square(78));
        context.FillRectangle(_light[1], Square(68));
        context.FillRectangle(_light[2], Square(58));
        context.FillRectangle(_moon, Square(46));
        context.DrawImage(Pines, area);
    }

    private void DrawParticles(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        double time = _clock.Elapsed.TotalSeconds;
        int count = Math.Clamp((int)(width * height / 3750), 16, _motes.Length);
        for (int i = 0; i < count; i++)
        {
            var mote = _motes[i];
            double px = mote.X * width + 7 * Math.Sin(time * .35 + mote.Phase);
            double py = (mote.Y * (height + 8) + time * mote.Speed) % (height + 8) - 4;
            context.FillRectangle(Specks[mote.Size - 2], new Rect(Math.Round(px), Math.Round(py), mote.Size, mote.Size));
        }
    }
}
