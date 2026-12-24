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

    private async void PlayClick(object? sender, RoutedEventArgs e) => await LaunchAsync(null);

    private async Task LaunchAsync(JavaServer? server)
    {
        if (_launch != null)
        {
            if (server == null) _launch.Cancel();
            return;
        }
        if (_pending != null)
        {
            if (server == null && InstallPanel.IsVisible) _pending.Cancel();
            return;
        }
        var release = GameRelease.Choices[_selected];
        var settings = _settings;
        LaunchStatus.Text = "";
        LoginNotice.IsVisible = false;
        if (_auth.Session == null)
        {
            SetBusy(true);
            ShowProgress("Waiting for Microsoft sign-in…");
            try { await AuthenticateAsync(refresh: false); }
            finally { SetBusy(false); }
            if (_launch != null) return;
        }
        if (_auth.Session is not { } session) return;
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
            string? java;
            bool automatic = !settings.JavaPaths.TryGetValue(release.Java, out var selected);
            if (automatic) java = await Task.Run(() => JavaRuntime.Find(release.Java, component, ct), ct);
            else if (string.IsNullOrEmpty(selected)) java = null;
            else if (ValidJava(selected, release.Java)) java = selected;
            else
            {
                LaunchStatus.Text = $"Choose a valid Java {release.Java} runtime in Settings.";
                return;
            }
            ct.ThrowIfCancellationRequested();
            bool managed = java != null && java.StartsWith(component + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (automatic && java != null && !managed && !java.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar,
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

            ct.ThrowIfCancellationRequested();
            // Let the installer verify and repair Mojang runtimes alongside the game.
            if (automatic && managed) java = null;
            var launcher = GameInstallation.CreateLauncher(instance, runtime, java != null);
            await InstallGame(launcher, release, ct);
            ct.ThrowIfCancellationRequested();
            UpdateNameTags();

            if (settings.Before.Length > 0)
            {
                ShowProgress("Running pre-launch command…");
                if (!await settings.RunBeforeAsync(instance, ct))
                {
                    LaunchStatus.Text = "Pre-launch command failed. Check Advanced launch options.";
                    return;
                }
                ct.ThrowIfCancellationRequested();
            }

            if (_auth.Session is not { } current || current.Id != session.Id || current.Expires <= DateTimeOffset.UtcNow)
            {
                LaunchStatus.Text = "Please sign in again to play.";
                return;
            }
            var player = new MSession
            {
                Username = current.Name, UUID = current.Id.ToString("N"),
                AccessToken = current.AccessToken, UserType = "msa", Xuid = current.Xuid
            };
            ShowProgress(server == null ? $"Starting Minecraft {release.Id}…" :
                $"Starting {release.Id} to join {server.Address}…", 100);
            var options = new MLaunchOption
            {
                Session = player,
                ClientId = MinecraftAuth.ClientId,
                GameLauncherName = "Redacted Client"
            };
            settings.Apply(options);
            if (server != null) SetJoinTarget(options, release, server);
            if (java != null) options.JavaPath = java;
            using var process = await launcher.BuildProcessAsync(release.Id, options, ct);
            ct.ThrowIfCancellationRequested();
            if (_auth.Session?.Id != session.Id) return;
            SyncServers();
            if (!process.Start()) throw new InvalidOperationException();
            LaunchStatus.Text = server == null ? $"Minecraft {release.Id} started." :
                $"Minecraft {release.Id} started. Joining {server.Address}…";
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

    internal static void SetJoinTarget(MLaunchOption options, GameRelease release, JavaServer server)
    {
        // CmlLib combines host and port for Quick Play, but passes them separately on 1.8.
        options.ServerIp = release.Id != "1.8" && server.Host.Contains(':') ? $"[{server.Host}]" : server.Host;
        options.ServerPort = server.Port;
    }
}
