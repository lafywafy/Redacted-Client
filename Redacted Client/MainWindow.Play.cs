using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using CmlLib.Core;
using CmlLib.Core.Auth;
using CmlLib.Core.ProcessBuilder;

namespace Redacted_Client;

public partial class MainWindow
{
    private static readonly string GameRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Redacted Client");
    private static readonly string SelectionFile = Path.Combine(GameRoot, "selected-version.txt");
    private int _selected;
    private CancellationTokenSource? _launch;
    private TaskCompletionSource<bool>? _javaChoice;
    private int _brandPresses;
    private bool _tester;
    private readonly DispatcherTimer _modeNotice = new() { Interval = TimeSpan.FromSeconds(3) };
    private const string NormalModeMessage = "Normal mode enabled";

    private void OnBrandPress(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed
            || _launch != null || _pending != null) return;
        if (++_brandPresses < 10) return;
        _brandPresses = 0;
        _tester = !_tester;
        LoadHomeSkin();
        _sampleFriends = _tester ? LocalFriends.CreateSample() : null;
        SwitchFriends(_auth.Session);
        TesterBadge.IsVisible = _tester;
        LoginNotice.IsVisible = false;
        _modeNotice.Stop();
        LaunchStatus.Text = _tester ? "Tester mode enabled" : NormalModeMessage;
        if (!_tester) _modeNotice.Start();
    }

    private void SetBusy(bool busy)
    {
        PlayButton.IsVisible = VersionSelector.IsEnabled = !busy;
        InstallPanel.IsVisible = busy;
        if (!busy) InstallBar.IsIndeterminate = false;
    }

    private void ShowProgress(string item, double? percent = null)
    {
        InstallItem.Text = item;
        ToolTip.SetTip(InstallItem, item);
        InstallBar.IsIndeterminate = !percent.HasValue;
        InstallBar.Value = Math.Clamp(percent ?? 0, 0, 100);
        InstallPercent.Text = percent.HasValue ? $"{Math.Floor(InstallBar.Value)}%" : "";
    }

    private async Task InstallGame(MinecraftLauncher launcher, GameRelease release, CancellationToken ct)
    {
        string file = $"Minecraft {release.Id}";
        double? percent = null;
        var sync = new object();
        launcher.FileProgressChanged += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(args.Name)) return;
            lock (sync) file = Path.GetFileName(args.Name);
        };
        launcher.ByteProgressChanged += (_, args) =>
        {
            if (args.TotalBytes <= 0) return;
            lock (sync) percent = 100d * args.ProgressedBytes / args.TotalBytes;
        };
        // The installer can report thousands of events per second from parallel workers.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            lock (sync) ShowProgress($"Installing {file}", percent);
        };
        ShowProgress($"Preparing Minecraft {release.Id}…");
        timer.Start();
        try { await launcher.InstallAsync(release.Id, ct); }
        finally { timer.Stop(); }
    }

    private void InitializePlay()
    {
        _modeNotice.Tick += (_, _) =>
        {
            _modeNotice.Stop();
            if (LaunchStatus.Text == NormalModeMessage) LaunchStatus.Text = "";
        };
        Closed += (_, _) => _modeNotice.Stop();
        try
        {
            if (File.Exists(SelectionFile))
            {
                string saved = File.ReadAllText(SelectionFile).Trim();
                _selected = Math.Max(0, Array.FindIndex(GameRelease.Choices, v => v.Id == saved));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        UpdateSelection();
    }

    private void UpdateNameTags()
    {
        PlayerName.GameFont = Wardrobe.TagName.GameFont = GameFont.Load(GameRoot, GameRelease.Choices[_selected].Id);
    }

    private void UpdateSelection()
    {
        UpdateNameTags();
        VersionLabel.Content = $"Minecraft {GameRelease.Choices[_selected].Id}";
        Button[] rows = [VersionOne, VersionTwo];
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i].Content = $"Minecraft {GameRelease.Choices[i].Id}" + (i == _selected ? "     ✓" : "");
            rows[i].Background = Brush.Parse(i == _selected ? "#A81B25" : "#26262C");
            rows[i].Foreground = Brushes.White;
        }
    }

    private void SelectVersion(int index)
    {
        _selected = index;
        LaunchStatus.Text = "";
        UpdateSelection();
        try
        {
            Directory.CreateDirectory(GameRoot);
            File.WriteAllText(SelectionFile, GameRelease.Choices[index].Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LaunchStatus.Text = "Version selected for this session only.";
        }
    }

    private void CycleVersion(object? sender, RoutedEventArgs e)
    {
        int step = (sender as Button)?.Tag?.ToString() == "-1" ? -1 : 1;
        int size = GameRelease.Choices.Length;
        SelectVersion((_selected + step + size) % size);
    }

    private void PickVersion(object? sender, RoutedEventArgs e)
    {
        SelectVersion(sender == VersionOne ? 0 : 1);
        CloseVersions(sender, e);
    }

    private void OpenVersions(object? sender, RoutedEventArgs e)
    {
        PlayArea.IsVisible = false;
        LaunchStatus.IsVisible = false;
        VersionPanel.IsEnabled = VersionPanel.IsHitTestVisible = true;
        VersionPanel.Opacity = 1;
        (_selected == 0 ? VersionOne : VersionTwo).Focus();
    }

    private void CloseVersions(object? sender, RoutedEventArgs e)
    {
        VersionPanel.Opacity = 0;
        VersionPanel.IsEnabled = VersionPanel.IsHitTestVisible = false;
        PlayArea.IsVisible = LaunchStatus.IsVisible = true;
        VersionLabel.Focus();
    }

    private void OnVersionKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && VersionPanel.IsEnabled)
        {
            CloseVersions(sender, e);
            e.Handled = true;
        }
    }

    private void UseJava(object? sender, RoutedEventArgs e) => _javaChoice?.TrySetResult(true);
    private void DownloadJava(object? sender, RoutedEventArgs e) => _javaChoice?.TrySetResult(false);

    private async void PlayClick(object? sender, RoutedEventArgs e)
    {
        if (_launch != null)
        {
            _launch.Cancel();
            return;
        }
        if (_pending != null)
        {
            if (InstallPanel.IsVisible) _pending.Cancel();
            return;
        }
        LaunchStatus.Text = "";
        LoginNotice.IsVisible = false;
        if (!_tester && _auth.Session == null)
        {
            SetBusy(true);
            ShowProgress("Waiting for Microsoft sign-in…");
            try { await AuthenticateAsync(refresh: false); }
            finally { SetBusy(false); }
            if (_auth.Session == null || _launch != null) return;
        }
        var session = _auth.Session;
        var release = GameRelease.Choices[_selected];
        using var launch = new CancellationTokenSource();
        _launch = launch;
        var ct = launch.Token;
        SetBusy(true);
        LoginButton.IsEnabled = false;
        try
        {
            string runtime = Path.Combine(GameRoot, "runtime");
            string instance = Path.Combine(GameRoot, "instances", release.Id);
            ShowProgress($"Looking for Java {release.Java}…");
            string component = Path.Combine(runtime, "windows-x64", release.Component);
            var java = await Task.Run(() => JavaRuntime.Find(release.Java, component, ct), ct);
            ct.ThrowIfCancellationRequested();
            bool managed = java != null && java.StartsWith(component + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (java != null && !managed && !java.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                _javaChoice = new(TaskCreationOptions.RunContinuationsAsynchronously);
                RuntimePath.Text = java;
                RuntimePanel.IsVisible = true;
                PlayArea.IsVisible = LaunchStatus.IsVisible = false;
                if (!await _javaChoice.Task.WaitAsync(ct)) java = null;
                RuntimePanel.IsVisible = false;
                PlayArea.IsVisible = LaunchStatus.IsVisible = true;
            }

            var installation = new GameInstallation(instance, runtime, release.Id);
            bool localOnly = _tester && java != null && await Task.Run(installation.IsReady, ct);
            ct.ThrowIfCancellationRequested();
            // Let the installer verify and repair Mojang runtimes alongside the game.
            if (managed && !localOnly) java = null;
            var launcher = installation.CreateLauncher(localOnly, java != null);
            if (!localOnly)
            {
                installation.Begin();
                await InstallGame(launcher, release, ct);
                ct.ThrowIfCancellationRequested();
                installation.Complete();
                UpdateNameTags();
            }
            MSession player;
            if (_tester)
            {
                player = MSession.CreateOfflineSession("Tester");
                if (Avatar.Equipped is { } skin) player.UUID = TesterSkinPack.TesterId(skin.Slim);
            }
            else
            {
                if (_auth.Session is not { } current || current.Id != session?.Id || current.Expires <= DateTimeOffset.UtcNow)
                {
                    LaunchStatus.Text = "Please sign in again to play.";
                    return;
                }
                player = new MSession
                {
                    Username = current.Name, UUID = current.Id.ToString("N"),
                    AccessToken = current.AccessToken, UserType = "msa", Xuid = current.Xuid
                };
            }
            ShowProgress($"Starting Minecraft {release.Id}…", localOnly ? null : 100);
            var options = new MLaunchOption
            {
                Session = player,
                ClientId = Environment.GetEnvironmentVariable("REDACTED_CLIENT_ID"),
                GameLauncherName = "Redacted Client"
            };
            if (java != null) options.JavaPath = java;
            using var process = await launcher.BuildProcessAsync(release.Id, options, ct);
            ct.ThrowIfCancellationRequested();
            if (!_tester && _auth.Session?.Id != session?.Id) return;
            TesterSkinPack.Configure(instance, release.Id, _tester ? Avatar.Equipped : null);
            if (!process.Start()) throw new InvalidOperationException();
            LaunchStatus.Text = $"Minecraft {release.Id} started.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            LaunchStatus.Text = "Launch canceled.";
        }
        catch (Exception ex)
        {
            // Launch arguments can contain account tokens. Never display raw exceptions.
            LaunchStatus.Text = ex switch
            {
                System.Net.Http.HttpRequestException => "Missing game or Java files need internet access. Reconnect and press Play.",
                UnauthorizedAccessException => "Check write access to the Redacted Client folder in AppData.",
                IOException => "Check available disk space and close any running copy of the game.",
                System.ComponentModel.Win32Exception => $"Couldn’t start Java {release.Java}. Check your runtime.",
                _ => $"Couldn’t prepare Minecraft {release.Id}. Check your connection and try again."
            };
        }
        finally
        {
            _launch = null;
            _javaChoice = null;
            RuntimePanel.IsVisible = false;
            PlayArea.IsVisible = LaunchStatus.IsVisible = true;
            SetBusy(false);
            LoginButton.IsEnabled = true;
        }
    }
}
