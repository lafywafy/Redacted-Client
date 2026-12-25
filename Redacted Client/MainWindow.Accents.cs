using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Redacted_Client;

// Keep shared brushes alive so existing server rows and wardrobe tiles update in place.
internal static class Accent
{
    private static readonly Dictionary<Color, SolidColorBrush> BrushesByColor = new();
    private static double _rotation;

    internal static Color Tint(Color original)
    {
        if (_rotation == 0) return original;
        var hsv = original.ToHsv();
        return new HsvColor(hsv.A, (hsv.H + _rotation + 360) % 360, hsv.S, hsv.V).ToRgb();
    }

    internal static SolidColorBrush BrushFor(string hex)
    {
        var color = Color.Parse(hex);
        if (!BrushesByColor.TryGetValue(color, out var brush))
            BrushesByColor[color] = brush = new SolidColorBrush(Tint(color));
        return brush;
    }

    internal static void Apply(Color color)
    {
        _rotation = color.ToHsv().H - Color.Parse("#FF353D").ToHsv().H;
        foreach (var (original, brush) in BrushesByColor) brush.Color = Tint(original);
    }
}

public partial class MainWindow
{
    private static readonly (string Name, string Hex)[] Presets =
    [
        ("Red", "#FF353D"), ("Orange", "#FF8435"), ("Gold", "#FFCC35"), ("Green", "#35FF83"),
        ("Cyan", "#35E4FF"), ("Blue", "#357BFF"), ("Violet", "#9E35FF"), ("Pink", "#FF359E")
    ];
    private string _accentDraft = "";

    private void InitializeAccents()
    {
        foreach (var (name, hex) in Presets)
        {
            var swatch = new Button
            {
                Width = 28, Height = 28, Padding = new Thickness(3),
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch,
                Background = Brushes.Transparent, BorderThickness = new Thickness(2),
                Content = new Border { Background = Brush.Parse(hex) }
            };
            AutomationProperties.SetName(swatch, name);
            ToolTip.SetTip(swatch, name);
            swatch.Click += (_, _) => PreviewAccent(name);
            AccentChoices.Children.Add(swatch);
        }
        PreviewAccent(_settings.AccentName);
    }

    private void PreviewAccent(string name)
    {
        int index = Math.Max(0, Array.FindIndex(Presets, p => p.Name == name));
        if (_accentDraft == Presets[index].Name) return;
        _accentDraft = Presets[index].Name;
        for (int i = 0; i < Presets.Length; i++)
            ((Button)AccentChoices.Children[i]).BorderBrush = i == index ? Brushes.White : Brushes.Transparent;
        Accent.Apply(Color.Parse(Presets[index].Hex));
        Background = ForestBackdrop.ApplyPalette(_accentDraft);
        Resources["AccentMain"] = Accent.BrushFor("#FF353D");
        Resources["AccentButton"] = Accent.BrushFor("#B51B20");
        Resources["AccentSave"] = Accent.BrushFor("#CE1D28");
        Resources["AccentText"] = Accent.BrushFor("#FF777D");
        foreach (string hex in new[] { "9CFF5648", "62FF271C", "26FF1008", "00FF1008", "66B52323", "00B52323" })
            Resources["Glow" + hex] = Accent.Tint(Color.Parse("#" + hex));
    }
}
