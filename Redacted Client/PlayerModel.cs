using System;

namespace Redacted_Client;

// Texture coordinates are in Minecraft skin pixels. Positive Z faces the viewer.
internal sealed class PlayerModel
{
    public const int Width = 240, Height = 360;
    public readonly int[] Pixels;
    private readonly double[] _depth;

    public PlayerModel()
    {
        Pixels = new int[Width * Height];
        _depth = new double[Width * Height];
    }

    // Both previews render serially on the UI thread and copy the finished frame to
    // separate bitmaps. Only the scratch buffers can be shared, never the outfit.
    internal PlayerModel(PlayerModel renderSource)
    {
        Pixels = renderSource.Pixels;
        _depth = renderSource._depth;
    }

    private static readonly int[] DefaultSkin = SkinTexture.Fallback;
    public int[] Skin = DefaultSkin;
    public int[]? Cape;
    public bool Slim;
    public int[]? Belt, Boots, Pack, Hat;
    private double _sin, _cos;

    private double _breath, _look, _swing, _tilt;

    public void Draw(double angle, double? seconds = null)
    {
        Array.Clear(Pixels);
        Array.Fill(_depth, double.NegativeInfinity);
        (_sin, _cos) = Math.SinCos(angle);
        double t = seconds ?? 0;
        _breath = .15 * Math.Sin(1.85 * t);
        _look = seconds.HasValue ? .17 + .105 * Math.Sin(.84 * t) + .04 * Math.Sin(1.53 * t) : 0;
        _swing = .052 * Math.Sin(1.85 * t + .5) * (seconds.HasValue ? 1 : 0);
        _tilt = seconds.HasValue ? .075 + .025 * Math.Sin(1.85 * t) : 0;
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
                Box(Skin, x, y, w, h, d, outerU, outerV, y == 0 ? .55 : .32, false);
        }
    }

    private readonly record struct Vertex(double X, double Y, double Z);

    private void Box(int[] texture, double cx, int y, int w, int h, int d, int u, int v,
        double pad, bool mirror, bool cape = false, double offset = 0)
    {
        bool arm = y == 8 && cx != 0;
        double side = Math.Sign(cx);
        var (sn, cs) = Math.SinCos(y == 0 ? _look : arm ? side * _swing : 0);
        var (roll, upright) = Math.SinCos(arm ? side * _tilt : 0);
        Vertex Project(double x, double dy, double z)
        {
            x = cx + (mirror ? -x : x);
            z += offset;
            if (cape) z -= 2.85 + dy * .16;
            double height = y + dy;
            if (arm)
            {
                double local = x - cx, down = dy - 2;
                x = cx + local * upright + down * roll;
                down = down * upright - local * roll;
                height = 10 + down * cs - z * sn;
                z = down * sn + z * cs;
            }
            if (y == 0) (x, z) = (x * cs + z * sn, z * cs - x * sn);
            // Anchor breathing at the hips so the feet stay planted.
            height -= _breath * Math.Clamp((20 - height) / 12, 0, 1);
            double depth = z * _cos - x * _sin;
            return new Vertex(120 + 10 * (x * _cos + z * _sin), 20 + 10 * (height + depth * .14), depth);
        }

        double a = w * .5 + pad, b = d * .5 + pad;
        var fl = Project(-a, -pad, b);
        var fr = Project(a, -pad, b);
        var bl = Project(-a, -pad, -b);
        var br = Project(a, -pad, -b);
        var frontBottom = Project(-a, h + pad, b);
        var backBottom = Project(a, h + pad, -b);
        Face(bl, br, fl, u + d, v, w, d, 1, Project(-a, 0, -b));
        if (_cos > 0) Face(fl, fr, frontBottom, u + d, v + d, w, h, .96, Project(-a, -pad, b - pad));
        else Face(br, bl, backBottom, u + 2 * d + w, v + d, w, h, .94, Project(a, -pad, -b + pad));
        if ((mirror ? -_sin : _sin) > 0)
            Face(bl, fl, Project(-a, h + pad, -b), u, v + d, d, h, .73, Project(-a + pad, -pad, -b));
        else Face(fr, br, Project(a, h + pad, b), u + d + w, v + d, d, h, .74, Project(a - pad, -pad, b));

        // Invert the projected face basis to sample each texel without smoothing.
        void Face(Vertex p, Vertex q, Vertex r, int tx, int ty, int tw, int th, double light, Vertex? inset = null)
        {
            double ax = q.X - p.X, ay = q.Y - p.Y, bx = r.X - p.X, by = r.Y - p.Y;
            // Bridge exposed outer-layer pixel edges back to the underlying skin.
            if (pad > 0 && texture == Skin && inset is Vertex inner)
            {
                Vertex At(int col, int row) => new(
                    p.X + ax * col / tw + bx * row / th,
                    p.Y + ay * col / tw + by * row / th,
                    p.Z + (q.Z - p.Z) * col / tw + (r.Z - p.Z) * row / th);
                bool Empty(int col, int row) => col < 0 || row < 0 || col >= tw || row >= th ||
                    (texture[(ty + row) * 64 + tx + col] >> 24) == 0;
                bool visible = false;
                for (int row = 0; row < th; row++)
                for (int col = 0; col < tw; col++)
                {
                    if (Empty(col, row)) continue;
                    visible = true;
                    void Edge(Vertex start, Vertex end)
                    {
                        var bottomEdge = new Vertex(start.X + inner.X - p.X, start.Y + inner.Y - p.Y,
                            start.Z + inner.Z - p.Z);
                        Face(start, end, bottomEdge, tx + col, ty + row, 1, 1, light * .69);
                    }
                    if (Empty(col - 1, row)) Edge(At(col, row), At(col, row + 1));
                    if (Empty(col + 1, row)) Edge(At(col + 1, row), At(col + 1, row + 1));
                    if (Empty(col, row - 1)) Edge(At(col, row), At(col + 1, row));
                    if (Empty(col, row + 1)) Edge(At(col, row + 1), At(col + 1, row + 1));
                }
                if (!visible) return;
            }
            double det = ax * by - ay * bx;
            if (Math.Abs(det) < .001) return;
            int left = Math.Max(0, (int)(p.X + Math.Min(0, ax) + Math.Min(0, bx)));
            int right = Math.Min(Width, (int)Math.Ceiling(p.X + Math.Max(0, ax) + Math.Max(0, bx)));
            int top = Math.Max(0, (int)(p.Y + Math.Min(0, ay) + Math.Min(0, by)));
            int bottom = Math.Min(Height, (int)Math.Ceiling(p.Y + Math.Max(0, ay) + Math.Max(0, by)));
            // Adjacent screen pixels usually sample the same opaque texel. Its lighting
            // is constant across the face. Translucent pixels still need the destination.
            int lastOpaque = 0, shaded = 0;
            double az = q.Z - p.Z, bz = r.Z - p.Z;
            for (int j = top; j < bottom; j++)
            {
                double dy = j + .5 - p.Y;
                double dyBx = dy * bx, dyAx = dy * ax;
                int index = j * Width + left;
                for (int i = left; i < right; i++, index++)
                {
                    double dx = i + .5 - p.X;
                    double s = (dx * by - dyBx) / det, t = (dyAx - dx * ay) / det;
                    if (s < 0 || s >= 1 || t < 0 || t >= 1) continue;
                    double z = p.Z + s * az + t * bz;
                    if (z <= _depth[index]) continue;
                    int color = texture[(ty + (int)(t * th)) * 64 + tx + (int)(s * tw)];
                    int alpha = color >>> 24;
                    if (alpha == 0) continue;
                    if (color == lastOpaque) Pixels[index] = shaded;
                    else
                    {
                        int previous = Pixels[index];
                        int Channel(int shift) => (int)(((color >> shift & 255) * light * alpha +
                            (previous >> shift & 255) * (255 - alpha)) / 255);
                        int pixel = (255 << 24) | Channel(16) << 16 | Channel(8) << 8 | Channel(0);
                        Pixels[index] = pixel;
                        if (alpha == 255) { lastOpaque = color; shaded = pixel; }
                    }
                    _depth[index] = z;
                }
            }
        }
    }
}
