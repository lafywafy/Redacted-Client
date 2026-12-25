using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Identity.Client;

namespace Redacted_Client;

public partial class MainWindow : Window
{
    private readonly TranslateTransform _glowPosition = new();
    private readonly MinecraftAuth _auth = new();
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _animation = new() { Interval = TimeSpan.FromMilliseconds(33) };
    internal bool Animating => _animation.IsEnabled;
    private CancellationTokenSource? _pending;

    public MainWindow() : this(null) { }
    internal MainWindow(string? skinRoot)
    {
        InitializeComponent();
        InitializeSettings(skinRoot);
        UpdateMaximizeButton();
        _animation.Tick += (_, _) =>
        {
            ForestBackdrop.AdvanceParticles();
            if (Avatar.IsEffectivelyVisible) Avatar.RefreshPreview();
        };
        PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowStateProperty) UpdateMaximizeButton();
            if (change.Property == WindowStateProperty || change.Property == IsVisibleProperty)
                UpdateAnimation();
        };
        if (skinRoot != null) Wardrobe.SkinRoot = skinRoot;
        LoadHomeSkin();
        InitializePlay(skinRoot);
        ServersReady = InitializeServersAsync(skinRoot);
        if (skinRoot == null) InitializeNews();
        PointerGlow.RenderTransform = _glowPosition;
        _refresh.Tick += async (_, _) =>
        {
            if (_auth.Session is { } session && session.Expires <= DateTimeOffset.UtcNow.AddMinutes(2))
                await AuthenticateAsync(refresh: true);
        };
        Closed += (_, _) =>
        {
            _fontRequest++;
            _launch?.Cancel();
            _gameGpu.Dispose();
            _animation.Stop();
            _refresh.Stop();
            _pending?.Cancel();
            _auth.SignOut();
        };
    }

    private void UpdateAnimation()
    {
        bool active = IsVisible && WindowState != WindowState.Minimized &&
            !SettingsOverlay.IsVisible && !_settings.ReduceMotion;
        if (active) _animation.Start();
        else
        {
            _animation.Stop();
            PointerGlow.IsVisible = false;
        }
        ForestBackdrop.SetAnimating(active);
    }

    private void UpdateMaximizeButton()
    {
        bool restore = WindowState is WindowState.FullScreen or WindowState.Maximized;
        string label = restore ? "Restore" : "Full screen";
        ToolTip.SetTip(MaximizeWindow, label);
        AutomationProperties.SetName(MaximizeWindow, label);
        MaximizeIcon.Data = Geometry.Parse(restore
            ? "M0 3H9V12H0Z M1 4V11H8V4Z M3 0H12V9H10V8H11V1H4V2H3Z"
            : "M0 0H12V12H0Z M1 1V11H11V1Z");
    }

    private void DragHeader(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2) ToggleMaximize();
        else if (WindowState != WindowState.FullScreen) BeginMoveDrag(e);
        e.Handled = true;
    }

    private void ToggleMaximize() =>
        WindowState = WindowState is WindowState.FullScreen or WindowState.Maximized
            ? WindowState.Normal : WindowState.FullScreen;

    internal void HideToTray(object? sender, WindowClosingEventArgs e)
    {
        if (!_settings.ToTray || e.CloseReason is not (WindowCloseReason.WindowClosing or WindowCloseReason.Undefined)) return;
        e.Cancel = true;
        Hide();
    }

    internal void RestoreFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void MaximizeClick(object? sender, RoutedEventArgs e) => ToggleMaximize();
    private void MinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnLoginClick(object? sender, RoutedEventArgs e)
    {
        if (_pending is not null)
        {
            _pending.Cancel();
            return;
        }
        if (_auth.Session is not null)
        {
            _refresh.Stop();
            _auth.SignOut();
            UpdateAccount();
            return;
        }
        await AuthenticateAsync(refresh: false);
    }

    private async Task AuthenticateAsync(bool refresh)
    {
        _refresh.Stop();
        LoginNotice.IsVisible = false;
        MicrosoftIcon.IsVisible = false;
        LoginLabel.Text = "Cancel";
        AccountStatus.Text = refresh ? "Refreshing session…" : "Signing in…";
        using var pending = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        _pending = pending;
        try
        {
            if (refresh) await _auth.RefreshAsync(pending.Token);
            else await _auth.SignInAsync(pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            _refresh.Start();
        }
        catch (Exception error)
        {
            _auth.SignOut();
            LoginMessage.Text = error switch
            {
                LoginException ex => ex.Message,
                OperationCanceledException => "Sign-in was canceled or timed out.",
                MsalUiRequiredException => "Your session expired. Please log in again.",
                MsalException ex => $"Microsoft sign-in failed ({ex.ErrorCode}). Please try again.",
                HttpRequestException => "Unable to connect. Check your internet connection and try again.",
                _ => "Could not verify the Minecraft account. Please try again."
            };
            LoginNotice.IsVisible = true;
        }
        finally
        {
            _pending = null;
            UpdateAccount();
        }
    }

    private (Guid? Id, Appearance? Look) _displayed;

    private void UpdateAccount()
    {
        var current = (_auth.Session?.Id, _auth.Session?.Appearance);
        if (current != _displayed)
        {
            _displayed = current;
            LoadHomeSkin();
        }
        AccountStatus.Text = _auth.Session?.Name;
        MicrosoftIcon.IsVisible = _auth.Session is null;
        LoginLabel.Text = _auth.Session is null ? "Microsoft login" : "Sign out";
    }

    internal Guid? CurrentSkinId => _auth.Session?.Id;

    private void LoadHomeSkin()
    {
        var account = _auth.Session;
        PlayerName.Text = account?.Name ?? "Steve";
        var folder = Wardrobe.FolderFor(account?.Id);
        _ = Avatar.ShowAsync(account?.Appearance, EquippedSkin.Load(folder));
        Wardrobe.LoadCosmetics(folder, Avatar, PlayerName);
        if (Wardrobe.IsEffectivelyVisible) Wardrobe.Open(account, Avatar);
    }

    private void UpdateGlow(object? sender, PointerEventArgs e)
    {
        if (!Animating || sender is not Grid layout) return;

        var position = e.GetPosition(layout);
        _glowPosition.X = position.X - PointerGlow.Width / 2;
        _glowPosition.Y = position.Y - PointerGlow.Height / 2;
        PointerGlow.IsVisible = true;
    }

    private void HideGlow(object? sender, PointerEventArgs e)
    {
        PointerGlow.IsVisible = false;
    }
}
