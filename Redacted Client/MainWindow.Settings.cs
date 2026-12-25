using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Redacted_Client;

public partial class MainWindow
{
    private LauncherSettings _settings = new();
    private string _settingsFile = "";
    private GameRelease _editingRelease = GameRelease.Choices[0];
    private Dictionary<int, string> _javaDraft = new();
    private CancellationTokenSource? _detection;
    private bool _startup;
    private bool _desktopSettings;
    internal bool CloseToTray => _settings.ToTray;
    internal event Action<bool>? TrayPreferenceChanged;

    private void InitializeSettings(string? testRoot)
    {
        _desktopSettings = testRoot == null && OperatingSystem.IsWindows();
        _settingsFile = Path.Combine(testRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Redacted Client"), "settings.json");
        _settings = LauncherSettings.Load(_settingsFile);
        InitializeAccents();
        JavaTarget.ItemsSource = GameRelease.Choices.Select(r => $"Java {r.Java} · Minecraft {r.Id}").ToArray();
        JavaTarget.SelectionChanged += (_, _) =>
        {
            if (SettingsOverlay.IsVisible && JavaTarget.SelectedIndex >= 0) ShowRuntime();
        };
        RamSlider.Maximum = LauncherSettings.MaxGb;
        RamSlider.ValueChanged += (_, _) => UpdateRamLabel();
        Closed += (_, _) => _detection?.Cancel();
    }

    private void UpdateRamLabel() => RamLabel.Text = $"{RamSlider.Value:0.#} GB";

    private void UpdateQuickSettings()
    {
        JavaSummary.Text = GameRelease.Choices[_selected].Java.ToString();
        RamSummary.Text = $"{_settings.RamMb / 1024d:0.#} GB";
        GpuSummary.Text = _settings.PreferDiscreteGpu ? "Discrete" : "Power save";
    }

    private void OpenSettings(object? sender, RoutedEventArgs e)
    {
        _javaDraft = new(_settings.JavaPaths);
        PreviewAccent(_settings.AccentName);
        JavaTarget.SelectedIndex = _selected;
        GpuSetting.IsChecked = _settings.PreferDiscreteGpu;
        PauseNewsSetting.IsChecked = _settings.PauseNews;
        ReduceMotionSetting.IsChecked = _settings.ReduceMotion;
        SearchAllDrivesSetting.IsChecked = _settings.SearchAllDrives;
        SettingsError.Text = "";
        RamSlider.Value = _settings.RamMb / 1024d;
        UpdateRamLabel();
        JvmInput.Text = _settings.Jvm;
        GameInput.Text = _settings.Game;
        BeforeInput.Text = _settings.Before;
        TraySetting.IsChecked = _settings.ToTray;
        StartupSetting.IsEnabled = _desktopSettings;
        try { _startup = _desktopSettings && LauncherSettings.StartsWithWindows(); }
        catch (Exception)
        {
            StartupSetting.IsEnabled = false;
            SettingsError.Text = "Windows startup preferences are unavailable.";
        }
        StartupSetting.IsChecked = _startup;
        AdvancedSettings.IsExpanded = sender == AdvancedShortcut;
        SettingsScroll.Offset = default;
        SettingsOverlay.IsVisible = true;
        UpdateAnimation();
        ShowRuntime();
        Control target = sender == RamShortcut ? RamSlider :
            sender == GpuShortcut ? GpuSetting :
            sender == AdvancedShortcut ? JvmInput :
            sender == JavaShortcut ? JavaTarget : BrowseJava;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!SettingsOverlay.IsVisible) return;
            target.Focus();
            target.BringIntoView();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void ShowRuntime()
    {
        _editingRelease = GameRelease.Choices[JavaTarget.SelectedIndex];
        if (_javaDraft.TryGetValue(_editingRelease.Java, out var path)) SetJavaDraft(path);
        else DetectRuntime();
    }

    private void SetJavaDraft(string? path)
    {
        _detection?.Cancel();
        if (path == null) _javaDraft.Remove(_editingRelease.Java);
        else _javaDraft[_editingRelease.Java] = path;
        JavaLocation.Text = path switch
        {
            null => "Looking for Java…",
            "" => "Launcher-managed Java",
            _ => path
        };
        ToolTip.SetTip(JavaLocation, JavaLocation.Text);
    }

    private void AutoJava(object? sender, RoutedEventArgs e) => DetectRuntime();

    private async void DetectRuntime()
    {
        SetJavaDraft(null);
        using var search = new CancellationTokenSource();
        _detection = search;
        var release = _editingRelease;
        var component = Path.Combine(GameRoot, "runtime", "windows-x64", release.Component);
        try
        {
            bool searchAllDrives = _settings.SearchAllDrives;
            var path = await Task.Run(() => JavaRuntime.Find(release.Java, component, search.Token, searchAllDrives), search.Token);
            if (search.IsCancellationRequested) return;
            JavaLocation.Text = path ?? "Java will be installed on launch";
            ToolTip.SetTip(JavaLocation, JavaLocation.Text);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!search.IsCancellationRequested) JavaLocation.Text = "Detection failed. Choose Java or clear the path.";
        }
        finally { if (_detection == search) _detection = null; }
    }

    private async void ChooseJava(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"Choose Java {_editingRelease.Java}",
                FileTypeFilter = [new FilePickerFileType("Java executable") { Patterns = ["javaw.exe", "java.exe"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path || !SettingsOverlay.IsVisible) return;
            if (!ValidJava(path, _editingRelease.Java))
            {
                SettingsError.Text = $"Choose javaw.exe or java.exe from a 64-bit Java {_editingRelease.Java} installation.";
                return;
            }
            SettingsError.Text = "";
            SetJavaDraft(path);
        }
        catch (Exception) { SettingsError.Text = "Could not open the Java file. Check file access."; }
    }

    private static bool ValidJava(string path, int major) =>
        Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") &&
        Path.GetFileName(path).ToLowerInvariant() is "java.exe" or "javaw.exe" &&
        JavaRuntime.Compatible(path, major);

    private void ClearJava(object? sender, RoutedEventArgs e)
    {
        SettingsError.Text = "";
        SetJavaDraft("");
    }

    private void SaveSettings(object? sender, RoutedEventArgs e)
    {
        var draft = _settings with
        {
            JavaPaths = new(_javaDraft),
            PreferDiscreteGpu = GpuSetting.IsChecked == true,
            PauseNews = PauseNewsSetting.IsChecked == true,
            ReduceMotion = ReduceMotionSetting.IsChecked == true,
            SearchAllDrives = SearchAllDrivesSetting.IsChecked == true,
            AccentName = _accentDraft,
            RamMb = (int)Math.Round(RamSlider.Value * 1024),
            Jvm = JvmInput.Text?.Trim() ?? "",
            Game = GameInput.Text?.Trim() ?? "",
            Before = BeforeInput.Text?.Trim() ?? "",
            ToTray = TraySetting.IsChecked == true
        };
        try
        {
            bool startup = StartupSetting.IsChecked == true;
            draft.Save(_settingsFile, StartupSetting.IsEnabled && startup != _startup ? startup : null);
            bool trayChanged = draft.ToTray != _settings.ToTray;
            bool newsChanged = draft.PauseNews != _settings.PauseNews;
            _settings = draft;
            if (newsChanged) ConfigureNews();
            UpdateQuickSettings();
            if (trayChanged) TrayPreferenceChanged?.Invoke(draft.ToTray);
            CancelSettings(sender, e);
        }
        catch (ArgumentException ex) { SettingsError.Text = ex.Message; }
        catch (Exception) { SettingsError.Text = "Could not save settings. Check file and Windows startup permissions."; }
    }

    private void CancelSettings(object? sender, RoutedEventArgs e)
    {
        _detection?.Cancel();
        PreviewAccent(_settings.AccentName);
        SettingsOverlay.IsVisible = false;
        UpdateAnimation();
        SettingsButton.Focus();
    }

    private void SettingsKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CancelSettings(sender, e);
    }
}
