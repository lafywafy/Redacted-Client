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
    private PlayerModel _model = new();
    private WriteableBitmap? _frame;
    public bool Idle { get; set; }
    private readonly Avalonia.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private double _angle = -.28;
    private IPointer? _drag;
    private double _lastX;
    private CancellationTokenSource? _loading;
    internal PlayerModel Model => _model;
    internal event Action? TextureLoaded;
    internal EquippedSkin? Equipped { get; private set; }
    internal int[]? ProfileCape { get; private set; }
    internal bool OverrideCape { get; set; }

    internal void Equip(EquippedSkin skin)
    {
        Equipped = skin;
        _model.Skin = SkinTexture.Decode(skin.Png) ?? throw new InvalidOperationException();
        _model.Slim = skin.Slim;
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
        _timer.Tick += (_, _) =>
        {
            if (IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { WindowState: not WindowState.Minimized })
                Redraw();
        };
        AttachedToVisualTree += (_, _) =>
        {
            if (Idle) _timer.Start();
            Redraw();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _timer.Stop();
            _loading?.Cancel();
            _frame?.Dispose();
            _frame = null;
        };
    }

    internal async Task ShowAsync(Appearance? appearance, EquippedSkin? saved = null)
    {
        _loading?.Cancel();
        _model = new PlayerModel();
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
                _model.Skin = pixels;
                _model.Slim = appearance.Slim;
            }
            ProfileCape = await cape;
            if (!OverrideCape) _model.Cape = ProfileCape;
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
        _model.Draw(Idle ? -.43 : _angle, Idle ? Environment.TickCount64 * .001 : null);
        _frame ??= new WriteableBitmap(new PixelSize(PlayerModel.Width, PlayerModel.Height),
            new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Premul);
        using (var buffer = _frame.Lock())
            for (int row = 0; row < PlayerModel.Height; row++)
                Marshal.Copy(_model.Pixels, row * PlayerModel.Width, buffer.Address + row * buffer.RowBytes, PlayerModel.Width);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_frame != null) context.DrawImage(_frame, new Rect(Bounds.Size));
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
