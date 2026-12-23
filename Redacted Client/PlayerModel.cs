using System;

namespace Redacted_Client;

// Texture coordinates are in Minecraft skin pixels. Positive Z faces the viewer.
internal sealed class PlayerModel
{
    public const int Width = 240, Height = 360;
    public readonly int[] Pixels = new int[Width * Height];
    private readonly double[] _depth = new double[Width * Height];
    private static readonly int[] DefaultSkin = SkinTexture.Fallback;
    public int[] Skin = DefaultSkin;
    public int[]? Cape;
    public bool Slim;
    public int[]? Belt, Boots, Pack, Hat;
    private double _sin, _cos;

    public void Draw(double angle)
    {
        Array.Clear(Pixels);
        Array.Fill(_depth, double.NegativeInfinity);
        (_sin, _cos) = Math.SinCos(angle);
        bool legacy = Skin.Length == 64 * 32;
        int arm = Slim && !legacy ? 3 : 4;
        Part(0, 0, 8, 8, 8, 0, 0, 32, 0);
        Part(0, 8, 8, 12, 4, 16, 16, 16, 32);
        Part(-4 - arm * .5, 8, arm, 12, 4, 40, 16, 40, 32);
        Part(4 + arm * .5, 8, arm, 12, 4, 32, 48, 48, 48);
        Part(-2, 20, 4, 12, 4, 0, 16, 0, 32);
        Part(2, 20, 4, 12, 4, 16, 48, 0, 48);
        if (Cape != null) Box(Cape, 0, 8, 10, 16, 1, 0, 0, 0, false, true);
        if (Belt != null) Box(Belt, 0, 18, 8, 2, 4, 0, 0, .35, false);
        if (Boots != null)
        {
            Box(Boots, -2, 28, 4, 4, 4, 0, 0, .35, false, offset: .1);
            Box(Boots, 2, 28, 4, 4, 4, 0, 0, .35, false, offset: .1);
        }
        if (Pack != null) Box(Pack, 0, 10, 7, 9, 3, 0, 0, .1, false, offset: -4);
        if (Hat != null) Box(Hat, 0, 0, 8, 2, 8, 0, 0, .65, false);

        void Part(double x, int y, int w, int h, int d, int u, int v, int outerU, int outerV)
        {
            bool mirror = legacy && v == 48;
            Box(Skin, x, y, w, h, d, mirror ? (y == 8 ? 40 : 0) : u, mirror ? 16 : v, 0, mirror);
            if (!legacy || y == 0)
                Box(Skin, x, y, w, h, d, outerU, outerV, y == 0 ? .5 : .22, false);
        }
    }

    private readonly record struct Vertex(double X, double Y, double Z);

    private void Box(int[] texture, double cx, int y, int w, int h, int d, int u, int v,
        double pad, bool mirror, bool cape = false, double offset = 0)
    {
        Vertex Project(double x, double dy, double z)
        {
            x = cx + (mirror ? -x : x);
            z += offset;
            if (cape) z -= 2.85 + dy * .16;
            double depth = z * _cos - x * _sin;
            return new Vertex(120 + 10 * (x * _cos + z * _sin), 20 + 10 * (y + dy + depth * .14), depth);
        }

        double a = w * .5 + pad, b = d * .5 + pad;
        var fl = Project(-a, -pad, b);
        var fr = Project(a, -pad, b);
        var bl = Project(-a, -pad, -b);
        var br = Project(a, -pad, -b);
        var frontBottom = Project(-a, h + pad, b);
        var backBottom = Project(a, h + pad, -b);
        Face(bl, br, fl, u + d, v, w, d, 1);
        if (_cos > 0) Face(fl, fr, frontBottom, u + d, v + d, w, h, .96);
        else Face(br, bl, backBottom, u + 2 * d + w, v + d, w, h, .94);
        if ((mirror ? -_sin : _sin) > 0)
            Face(bl, fl, Project(-a, h + pad, -b), u, v + d, d, h, .78);
        else Face(fr, br, Project(a, h + pad, b), u + d + w, v + d, d, h, .81);

        // Invert the projected face basis to sample each texel without smoothing.
        void Face(Vertex p, Vertex q, Vertex r, int tx, int ty, int tw, int th, double light)
        {
            double ax = q.X - p.X, ay = q.Y - p.Y, bx = r.X - p.X, by = r.Y - p.Y;
            double det = ax * by - ay * bx;
            if (Math.Abs(det) < .001) return;
            int left = Math.Max(0, (int)(p.X + Math.Min(0, ax) + Math.Min(0, bx)));
            int right = Math.Min(Width, (int)Math.Ceiling(p.X + Math.Max(0, ax) + Math.Max(0, bx)));
            int top = Math.Max(0, (int)(p.Y + Math.Min(0, ay) + Math.Min(0, by)));
            int bottom = Math.Min(Height, (int)Math.Ceiling(p.Y + Math.Max(0, ay) + Math.Max(0, by)));
            for (int j = top; j < bottom; j++)
            for (int i = left; i < right; i++)
            {
                double dx = i + .5 - p.X, dy = j + .5 - p.Y;
                double s = (dx * by - dy * bx) / det, t = (dy * ax - dx * ay) / det;
                if (s < 0 || s >= 1 || t < 0 || t >= 1) continue;
                int index = j * Width + i;
                double z = p.Z + s * (q.Z - p.Z) + t * (r.Z - p.Z);
                if (z <= _depth[index]) continue;
                int color = texture[(ty + (int)(t * th)) * 64 + tx + (int)(s * tw)];
                int alpha = (int)((uint)color >> 24);
                if (alpha == 0) continue;
                int previous = Pixels[index];
                int Channel(int shift) => (int)(((color >> shift & 255) * light * alpha +
                    (previous >> shift & 255) * (255 - alpha)) / 255);
                Pixels[index] = (255 << 24) | Channel(16) << 16 | Channel(8) << 8 | Channel(0);
                _depth[index] = z;
            }
        }
    }
}
