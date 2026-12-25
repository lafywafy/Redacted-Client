using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace Redacted_Client;

public sealed class PlayerNameTag : Control
{
    private static readonly IBrush Plate = Brush.Parse("#40000000");
    private string _text = "";
    private IBrush _foreground = Brushes.White;
    internal GameFont? GameFont
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            InvalidateVisual();
        }
    }

    public PlayerNameTag() => RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);

    internal string Text
    {
        get => _text;
        set
        {
            _text = value;
            AutomationProperties.SetName(this, value);
            InvalidateVisual();
        }
    }

    internal IBrush Foreground
    {
        get => _foreground;
        set { _foreground = value; InvalidateVisual(); }
    }

    public override void Render(DrawingContext context)
    {
        if (Text.Length == 0) return;
        int width = 1;
        foreach (char c in Text) width += Letter(c).Width + 1;
        double unit = Math.Min(Bounds.Height / 10, Bounds.Width / width);
        double x = (Bounds.Width - width * unit) / 2;
        double y = Bounds.Height - 10 * unit;
        context.FillRectangle(Plate, new Rect(x, y, width * unit, 10 * unit));
        x += unit;
        foreach (char c in Text)
        {
            var (columns, rows) = Letter(c);
            for (int row = 0; row < rows.Length; row++)
            for (int col = 0; col < columns; col++)
                if ((rows[row] & (1 << (columns - 1 - col))) != 0)
                    context.FillRectangle(Foreground, new Rect(x + col * unit, y + (row + 1) * unit, unit, unit));
            x += (columns + 1) * unit;
        }
    }

    // One bit per pixel. Short letters start below the cap line and tails use rows 8–9.
    private (int Width, byte[] Rows) Letter(char c) => GameFont?.Get(c) ?? Alphabet.GetValueOrDefault(c, Alphabet['?']);
    private static readonly Dictionary<char, (int, byte[])> Alphabet = new()
    {
        ['A'] = (5,[14,17,31,17,17,17,17]), ['B'] = (5,[30,17,30,17,17,17,30]),
        ['C'] = (5,[14,17,16,16,16,17,14]), ['D'] = (5,[30,17,17,17,17,17,30]),
        ['E'] = (5,[31,16,30,16,16,16,31]), ['F'] = (5,[31,16,30,16,16,16,16]),
        ['G'] = (5,[14,17,16,23,17,17,14]), ['H'] = (5,[17,17,31,17,17,17,17]),
        ['I'] = (3,[7,2,2,2,2,2,7]), ['J'] = (5,[1,1,1,1,1,17,14]),
        ['K'] = (5,[17,18,28,18,17,17,17]), ['L'] = (5,[16,16,16,16,16,16,31]),
        ['M'] = (5,[17,27,21,17,17,17,17]), ['N'] = (5,[17,25,21,19,17,17,17]),
        ['O'] = (5,[14,17,17,17,17,17,14]), ['P'] = (5,[30,17,30,16,16,16,16]),
        ['Q'] = (5,[14,17,17,17,17,18,13]), ['R'] = (5,[30,17,30,18,17,17,17]),
        ['S'] = (5,[15,16,16,14,1,1,30]), ['T'] = (5,[31,4,4,4,4,4,4]),
        ['U'] = (5,[17,17,17,17,17,17,14]), ['V'] = (5,[17,17,17,17,17,10,4]),
        ['W'] = (5,[17,17,17,17,21,27,17]), ['X'] = (5,[17,10,4,10,17,17,17]),
        ['Y'] = (5,[17,10,4,4,4,4,4]), ['Z'] = (5,[31,1,2,4,8,16,31]),
        ['a'] = (5,[0,0,14,1,15,17,15]), ['b'] = (5,[16,16,30,17,17,17,30]),
        ['c'] = (5,[0,0,15,16,16,16,15]), ['d'] = (5,[1,1,15,17,17,17,15]),
        ['e'] = (5,[0,0,14,17,31,16,15]), ['f'] = (4,[3,4,14,4,4,4,4]),
        ['g'] = (5,[0,0,15,17,17,17,15,1,30]), ['h'] = (5,[16,16,30,17,17,17,17]),
        ['i'] = (1,[1,0,1,1,1,1,1]), ['j'] = (5,[1,0,1,1,1,1,1,17,14]),
        ['k'] = (4,[8,8,9,10,12,10,9]), ['l'] = (2,[2,2,2,2,2,2,1]),
        ['m'] = (5,[0,0,26,21,21,17,17]), ['n'] = (5,[0,0,30,17,17,17,17]),
        ['o'] = (5,[0,0,14,17,17,17,14]), ['p'] = (5,[0,0,30,17,17,17,30,16,16]),
        ['q'] = (5,[0,0,15,17,17,17,15,1,1]), ['r'] = (5,[0,0,22,25,16,16,16]),
        ['s'] = (5,[0,0,15,16,14,1,30]), ['t'] = (3,[2,2,7,2,2,2,1]),
        ['u'] = (5,[0,0,17,17,17,17,15]), ['v'] = (5,[0,0,17,17,17,10,4]),
        ['w'] = (5,[0,0,17,17,21,21,10]), ['x'] = (5,[0,0,17,10,4,10,17]),
        ['y'] = (5,[0,0,17,17,17,17,15,1,30]), ['z'] = (5,[0,0,31,2,4,8,31]),
        ['0'] = (5,[14,17,19,21,25,17,14]), ['1'] = (5,[4,12,4,4,4,4,31]),
        ['2'] = (5,[14,17,1,6,8,16,31]), ['3'] = (5,[14,17,1,6,1,17,14]),
        ['4'] = (5,[3,5,9,17,31,1,1]), ['5'] = (5,[31,16,30,1,1,17,14]),
        ['6'] = (5,[6,8,16,30,17,17,14]), ['7'] = (5,[31,17,1,2,4,4,4]),
        ['8'] = (5,[14,17,17,14,17,17,14]), ['9'] = (5,[14,17,17,15,1,2,12]),
        ['_'] = (5,[0,0,0,0,0,0,31]), ['?'] = (5,[14,17,1,2,4,0,4])
    };
}
