using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Redacted_Client;

public sealed class PlayerPreview : Control
{
    private PlayerModel? _model;
    private WriteableBitmap? _frame;
    private bool _frameDirty;
    public bool Idle { get; set; }
    private double _angle = -.28;
    private IPointer? _drag;
    private double _lastX;
    private CancellationTokenSource? _loading;
    internal PlayerModel Model => _model ??= new PlayerModel();
    internal event Action? TextureLoaded;
    internal EquippedSkin? Equipped { get; private set; }
    internal int[]? ProfileCape { get; private set; }
    internal bool OverrideCape { get; set; }

    internal void BeginPreview(PlayerPreview avatar) => _model = new PlayerModel(avatar.Model);

    internal void ReleasePreview()
    {
        _model = null;
        _frame?.Dispose();
        _frame = null;
        _frameDirty = true;
    }

    internal void Equip(EquippedSkin skin)
    {
        Equipped = skin;
        Model.Skin = SkinTexture.Decode(skin.Png) ?? throw new InvalidOperationException();
        Model.Slim = skin.Slim;
        Redraw();
        TextureLoaded?.Invoke();
    }

    internal void RefreshPreview(bool? back = null)
    {
        if (back.HasValue) _angle = back.Value ? Math.PI - .28 : -.28;
        Redraw();
    }

    public PlayerPreview()
    {
        Focusable = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        DetachedFromVisualTree += (_, _) =>
        {
            _loading?.Cancel();
            _frame?.Dispose();
            _frame = null;
        };
    }

    internal async Task ShowAsync(Appearance? appearance, EquippedSkin? saved = null)
    {
        _loading?.Cancel();
        Model.Skin = SkinTexture.Fallback;
        Model.Slim = false;
        Model.Cape = Model.Hat = Model.Belt = Model.Boots = Model.Pack = null;
        ProfileCape = null;
        OverrideCape = false;
        _angle = -.28;
        Equipped = null;
        if (saved != null && (appearance == null || saved.ProfileUrl == appearance.Skin?.AbsoluteUri)) Equip(saved);
        else Redraw();
        if (appearance is null) return;
        using var request = new CancellationTokenSource();
        _loading = request;
        try
        {
            var skin = SkinTexture.LoadAsync(Equipped == null ? appearance.Skin : null, false, request.Token);
            var cape = SkinTexture.LoadAsync(appearance.Cape, true, request.Token);
            await Task.WhenAll(skin, cape);
            if (request.IsCancellationRequested) return;
            if (Equipped == null && await skin is { } pixels)
            {
                Model.Skin = pixels;
                Model.Slim = appearance.Slim;
            }
            ProfileCape = await cape;
            if (!OverrideCape) Model.Cape = ProfileCape;
            Redraw();
            TextureLoaded?.Invoke();
        }
        finally
        {
            if (_loading == request) _loading = null;
        }
    }

    private void Redraw()
    {
        // Let Avalonia coalesce idle ticks and texture changes into a single rendered frame.
        _frameDirty = true;
        if (!Idle && IsEffectivelyVisible && TopLevel.GetTopLevel(this) != null) DrawFrame();
        InvalidateVisual();
    }

    private void DrawFrame()
    {
        var model = Model;
        model.Draw(Idle ? -.43 : _angle, Idle ? Environment.TickCount64 * .001 : null);
        _frame ??= new WriteableBitmap(new PixelSize(PlayerModel.Width, PlayerModel.Height),
            new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Premul);
        using (var buffer = _frame.Lock())
        {
            if (buffer.RowBytes == PlayerModel.Width * sizeof(int))
                Marshal.Copy(model.Pixels, 0, buffer.Address, model.Pixels.Length);
            else
                for (int row = 0; row < PlayerModel.Height; row++)
                    Marshal.Copy(model.Pixels, row * PlayerModel.Width, buffer.Address + row * buffer.RowBytes, PlayerModel.Width);
        }
        _frameDirty = false;
    }

    public override void Render(DrawingContext context)
    {
        if (IsHitTestVisible) context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_frameDirty || _frame == null) DrawFrame();
        context.DrawImage(_frame!, new Rect(Bounds.Size));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        _drag = e.Pointer;
        _lastX = e.GetPosition(this).X;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer != _drag) return;
        double x = e.GetPosition(this).X;
        _angle += (x - _lastX) * Math.PI / Bounds.Width;
        _lastX = x;
        Redraw();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer == _drag) e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is not (Key.Left or Key.Right)) return;
        _angle += e.Key == Key.Left ? -Math.PI / 12 : Math.PI / 12;
        Redraw();
        e.Handled = true;
    }
}
