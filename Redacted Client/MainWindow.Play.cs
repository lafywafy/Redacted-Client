using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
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
    private string _selectionFile = "";
    private int _selected;
    private CancellationTokenSource? _launch;
    private readonly GameGpuPreference _gameGpu = new();
    private TaskCompletionSource<bool>? _javaChoice;

    private void SetBusy(bool busy)
    {
        InstanceList.IsEnabled = !busy;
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
            lock (sync) file = args.Name;
        };
        launcher.ByteProgressChanged += (_, args) =>
        {
            if (args.TotalBytes <= 0) return;
            lock (sync) percent = 100d * args.ProgressedBytes / args.TotalBytes;
        };
        // The installer can report thousands of events per second from parallel workers.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        (string File, double? Percent) displayed = default;
        timer.Tick += (_, _) =>
        {
            (string File, double? Percent) current;
            lock (sync) current = (file, percent);
            if (current == displayed) return;
            displayed = current;
            ShowProgress($"Installing {Path.GetFileName(current.File)}", current.Percent);
        };
        ShowProgress($"Preparing Minecraft {release.Id}…");
        timer.Start();
        try { await Task.Run(async () => await launcher.InstallAsync(release.Id, ct), ct); }
        finally { timer.Stop(); }
    }

    private void InitializePlay(string? testRoot)
    {
        _selectionFile = Path.Combine(testRoot ?? GameRoot, "selected-version.txt");
        try
        {
            if (File.Exists(_selectionFile))
            {
                string saved = File.ReadAllText(_selectionFile).Trim();
                _selected = Math.Max(0, Array.FindIndex(GameRelease.Choices, v => v.Id == saved));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        foreach (var release in GameRelease.Choices)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,32") };
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 7,
                    Children =
                    {
                        InstanceIcons.For(release),
                        new TextBlock { Text = release.Id, VerticalAlignment = VerticalAlignment.Center,
                            FontSize = 14, FontWeight = FontWeight.SemiBold }
                    }
                },
                Padding = new Avalonia.Thickness(6, 9), BorderThickness = new Avalonia.Thickness(3, 0, 0, 0)
            };
            ToolTip.SetTip(button, $"Select Minecraft {release.Id} for server joins");
            button.Click += (_, _) => SelectInstance(release);
            var play = new Button
            {
                Content = new PathIcon { Width = 11, Height = 13, Data = Geometry.Parse("M0 0 L11 6.5 L0 13 Z") },
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
                Padding = new Avalonia.Thickness(0), Foreground = Brushes.White
            };
            string label = $"Play Minecraft {release.Id}";
            ToolTip.SetTip(play, label);
            Avalonia.Automation.AutomationProperties.SetName(play, label);
            play.Click += async (_, _) =>
            {
                if (_launch != null || _pending != null) return;
                SelectInstance(release);
                await LaunchAsync(null);
            };
            Grid.SetColumn(play, 1);
            row.Children.Add(button);
            row.Children.Add(play);
            InstanceList.Children.Add(row);
        }
        RefreshInstances();
    }

    private void SelectInstance(GameRelease release)
    {
        int index = Array.IndexOf(GameRelease.Choices, release);
        if (_launch != null || _selected == index) return;
        _selected = index;
        RefreshInstances();
        LaunchStatus.Text = "";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_selectionFile)!);
            File.WriteAllText(_selectionFile, release.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LaunchStatus.Text = "Instance selected for this session only.";
        }
    }

    private void RefreshInstances()
    {
        for (int i = 0; i < InstanceList.Children.Count; i++)
        {
            var row = (Grid)InstanceList.Children[i];
            var button = (Button)row.Children[0];
            button.BorderBrush = i == _selected ? Accent.BrushFor("#FF353D") : Brushes.Transparent;
            row.Background = i == _selected ? Accent.BrushFor("#452127") : Brush.Parse("#232327");
            Avalonia.Automation.AutomationProperties.SetName(button,
                $"Minecraft {GameRelease.Choices[i].Id}" + (i == _selected ? ", selected" : ""));
        }
        UpdateNameTags();
        UpdateQuickSettings();
    }

    private void OpenGitHub(object? sender, RoutedEventArgs e) =>
        OpenProjectPage(sender == AllReleases ? "/releases" : "");

    private void OpenProjectPage(string path)
    {
        try
        {
            using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                $"https://github.com/{ReleaseNews.Repository}{path}") { UseShellExecute = true });
        }
        catch (Exception) { LaunchStatus.Text = "Could not open GitHub in your browser."; }
    }

    private int _fontRequest;

    private async void UpdateNameTags()
    {
        // Show the built-in glyphs immediately. Reading a game JAR can index thousands of entries.
        int request = ++_fontRequest;
        string version = GameRelease.Choices[_selected].Id;
        var font = await Task.Run(() => GameFont.Load(GameRoot, version));
        if (request == _fontRequest)
            PlayerName.GameFont = Wardrobe.TagName.GameFont = font;
    }

    private void UseJava(object? sender, RoutedEventArgs e) => _javaChoice?.TrySetResult(true);
    private void DownloadJava(object? sender, RoutedEventArgs e) => _javaChoice?.TrySetResult(false);

    private void CancelLaunch(object? sender, RoutedEventArgs e)
    {
        if (_launch != null) _launch.Cancel();
        else if (InstallPanel.IsVisible) _pending?.Cancel();
    }

    private async Task LaunchAsync(JavaServer? server)
    {
        if (_launch != null || _pending != null) return;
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
            if (automatic) java = await Task.Run(() => JavaRuntime.Find(release.Java, component, ct, settings.SearchAllDrives), ct);
            else if (string.IsNullOrEmpty(selected)) java = null;
            else if (await Task.Run(() => ValidJava(selected, release.Java), ct)) java = selected;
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
                LaunchProgress.IsVisible = LaunchStatus.IsVisible = false;
                if (!await _javaChoice.Task.WaitAsync(ct)) java = null;
                RuntimePanel.IsVisible = false;
                LaunchProgress.IsVisible = LaunchStatus.IsVisible = true;
            }

            ct.ThrowIfCancellationRequested();
            // Let the installer verify and repair Mojang runtimes alongside the game.
            if (automatic && managed) java = null;
            var launcher = await Task.Run(() => GameInstallation.CreateLauncher(instance, runtime, java != null), ct);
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
            SetJoinTarget(options, release, server);
            if (java != null) options.JavaPath = java;
            using var process = await Task.Run(async () => await launcher.BuildProcessAsync(release.Id, options, ct), ct);
            await ServersReady.WaitAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (_auth.Session?.Id != session.Id) return;
            SyncServers();
            bool gpuConfigured = _gameGpu.Start(process, settings.PreferDiscreteGpu);
            LaunchStatus.Text = server == null ? $"Minecraft {release.Id} started." :
                $"Minecraft {release.Id} started. Joining {server.Address}…";
            if (!gpuConfigured) LaunchStatus.Text += " Windows GPU preference unavailable.";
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
                System.Net.Http.HttpRequestException => "Missing game or Java files need internet access. Reconnect and try again.",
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
            LaunchProgress.IsVisible = LaunchStatus.IsVisible = true;
            SetBusy(false);
            LoginButton.IsEnabled = true;
        }
    }

    internal static void SetJoinTarget(MLaunchOption options, GameRelease release, JavaServer? server)
    {
        if (server == null) return;
        // CmlLib combines host and port for Quick Play, but passes them separately on 1.8.
        options.ServerIp = release.Id != "1.8" && server.Host.Contains(':') ? $"[{server.Host}]" : server.Host;
        options.ServerPort = server.Port;
    }
}
