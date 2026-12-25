using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Redacted_Client;

public partial class MainWindow
{
    private ServerStore _servers = null!;
    private InstanceServers? _instances;
    private bool _syncProblem;
    private readonly DispatcherTimer _syncTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _serverTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    // Keep the latest response for each address, but only build controls and decode
    // icons for the visible part of the list and the adjacent scroll buffer.
    internal sealed class ServerEntry(JavaServer server)
    {
        internal JavaServer Server { get; } = server;
        internal ServerStatus? LastStatus;
        internal ServerRow? VisibleRow;
        internal bool Busy, Removed, Unavailable, Confirming;
    }

    private readonly Dictionary<JavaServer, ServerEntry> _serverEntries = new();
    private readonly SemaphoreSlim _slots = new(4);
    private readonly CancellationTokenSource _stopServers = new();
    internal Task ServersReady { get; }

    private async Task InitializeServersAsync(string? testRoot)
    {
        ServerRows.ItemTemplate = new FuncDataTemplate<ServerEntry>((entry, _) =>
            entry == null ? null : CreateRow(entry));
        Closed += (_, _) =>
        {
            _serverTimer.Stop();
            _syncTimer.Stop();
            _stopServers.Cancel();
            foreach (var entry in _serverEntries.Values) entry.Removed = true;
            ServerRows.Items.Clear();
            _serverEntries.Clear();
        };
        NewServer.IsEnabled = RefreshServers.IsEnabled = false;
        ServerHint.Text = "Loading servers…";
        string folder = testRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Redacted Client");
        _servers = new ServerStore(Path.Combine(folder, "servers.json"));
        var instances = new InstanceServers(Path.Combine(testRoot ?? GameRoot, "instances"),
            Path.Combine(folder, "servers.seen.json"), GameRelease.Choices.Select(r => r.Id).ToArray());
        // Keep edits and polling disabled until the initial disk merge has finished.
        try
        {
            _syncProblem = !await Task.Run(() =>
            {
                _servers.Load();
                return _stopServers.IsCancellationRequested || TrySync(instances, true);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ServerHint.Text = "Couldn’t read servers.json. Your list was left unchanged.";
            return;
        }
        if (_stopServers.IsCancellationRequested) return;
        _instances = instances;
        NewServer.IsEnabled = true;
        foreach (var server in _servers.Entries) AddRow(server);
        ShowServerHint();
        _syncTimer.Tick += (_, _) => SyncServers(false);
        Activated += (_, _) => SyncServers(false);
        _serverTimer.Tick += (_, _) => RefreshAll();
        PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty || change.Property == WindowStateProperty) UpdateTimers();
        };
        UpdateTimers();

        void UpdateTimers()
        {
            if (IsVisible && WindowState != WindowState.Minimized)
            {
                _syncTimer.Start();
                _serverTimer.Start();
            }
            else
            {
                _syncTimer.Stop();
                _serverTimer.Stop();
            }
        }
    }

    private bool TrySync(InstanceServers instances, bool force)
    {
        try { return instances.Sync(_servers, force); }
        catch (Exception ex) when (InstanceServers.FileError(ex)) { return false; }
    }

    private void SyncServers(bool force = true)
    {
        if (_instances == null) return;
        bool previous = _syncProblem;
        var entries = _servers.Entries;
        _syncProblem = !TrySync(_instances, force);
        if (!force && previous == _syncProblem && entries == _servers.Entries) return;
        bool changed = _servers.Entries.Count != _serverEntries.Count;
        foreach (var server in _serverEntries.Keys.Except(_servers.Entries).ToArray())
        {
            RemoveRow(server);
            changed = true;
        }
        foreach (var server in _servers.Entries)
            if (!_serverEntries.ContainsKey(server)) AddRow(server);
        if (force || changed || previous != _syncProblem) ShowServerHint();
    }

    private void ShowServerHint()
    {
        ServerHint.Text = _syncProblem ? "Some instance lists couldn’t sync. Retrying…"
            : _serverEntries.Count == 0 && !ServerForm.IsVisible ? "Use + to add a Java server." : "";
        RefreshServers.IsEnabled = true;
    }

    private void OnNewServer(object? sender, RoutedEventArgs e)
    {
        ServerForm.IsVisible = true;
        ShowServerHint();
        ServerAddress.Focus();
        ServerForm.BringIntoView();
    }

    private void CloseServerForm(object? sender, RoutedEventArgs e)
    {
        ServerForm.IsVisible = false;
        ServerAddress.Text = ServerName.Text = "";
        ShowServerHint();
    }

    private void ServerKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SaveServer(sender, e);
        else if (e.Key == Key.Escape) CloseServerForm(sender, e);
        else return;
        e.Handled = true;
    }

    private void SaveServer(object? sender, RoutedEventArgs e)
    {
        var server = JavaServer.Parse(ServerAddress.Text ?? "", ServerName.Text ?? "");
        if (server == null)
        {
            ServerHint.Text = "Enter an IP or host with an optional port (1–65535).";
            return;
        }
        try
        {
            if (!_servers.Add(server))
            {
                ServerHint.Text = "This server is already saved.";
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ServerHint.Text = "Couldn’t save this server.";
            return;
        }
        AddRow(server, true);
        CloseServerForm(sender, e);
        SyncServers();
    }

    private void AddRow(JavaServer server, bool first = false)
    {
        var entry = new ServerEntry(server);
        _serverEntries.Add(server, entry);
        ServerRows.Items.Insert(first ? 0 : ServerRows.ItemCount, entry);
        _ = RefreshRowAsync(entry);
    }

    private ServerRow CreateRow(ServerEntry entry)
    {
        var row = new ServerRow(entry.Server, target => { if (!entry.Removed) _ = LaunchAsync(target); })
        {
            Margin = new Thickness(0, 0, 0, 12)
        };
        row.Remove.Click += (_, _) => ConfirmServerRemoval(entry, row);
        row.AttachedToVisualTree += (_, _) =>
        {
            entry.VisibleRow = row;
            if (entry.LastStatus != null) row.UpdateStatus(entry.LastStatus);
            if (entry.Unavailable) row.Status.Text = "Unavailable";
        };
        row.DetachedFromVisualTree += (_, _) =>
        {
            if (entry.VisibleRow == row) entry.VisibleRow = null;
            row.ReleaseIcon();
        };
        if (entry.Confirming) ConfirmServerRemoval(entry, row, focus: false);
        return row;
    }

    private void RemoveRow(JavaServer server)
    {
        if (!_serverEntries.Remove(server, out var entry)) return;
        entry.Removed = true;
        ServerRows.Items.Remove(entry);
    }

    private void ConfirmServerRemoval(ServerEntry entry, ServerRow row, bool focus = true)
    {
        var server = entry.Server;
        void Dismiss()
        {
            entry.Confirming = false;
            row.HideConfirmation();
            row.Remove.Focus();
        }

        void Confirm()
        {
            if (_instances == null || entry.Removed) return;
            try { _instances.Remove(_servers, server); }
            catch (Exception ex) when (InstanceServers.FileError(ex))
            {
                Dismiss();
                ServerHint.Text = "Couldn’t update all server lists. Close Minecraft and try again.";
                return;
            }
            RemoveRow(server);
            ShowServerHint();
        }

        var (panel, cancel) = RemovalPrompt($"Remove {server.Address} from the launcher and both Minecraft versions?", Dismiss, Confirm);
        entry.Confirming = true;
        row.ShowConfirmation(panel);
        if (focus) cancel.Focus();
    }

    private void OnRefreshServers(object? sender, RoutedEventArgs e)
    {
        SyncServers();
        RefreshAll();
    }

    private void RefreshAll()
    {
        foreach (var entry in _serverEntries.Values) _ = RefreshRowAsync(entry);
    }

    private async Task RefreshRowAsync(ServerEntry entry)
    {
        if (entry.Busy) return;
        entry.Busy = true;
        var ct = _stopServers.Token;
        try
        {
            await _slots.WaitAsync(ct);
            try
            {
                if (entry.Removed) return;
                var result = await entry.Server.QueryAsync(ct);
                if (entry.Removed) return;
                entry.LastStatus = result;
                entry.Unavailable = false;
                entry.VisibleRow?.UpdateStatus(result);
            }
            finally { _slots.Release(); }
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException
            or OperationCanceledException or InvalidDataException or JsonException or ArgumentException)
        {
            entry.Unavailable = true;
            if (!entry.Removed && entry.VisibleRow is { } row) row.Status.Text = "Unavailable";
        }
        finally { entry.Busy = false; }
    }

    internal sealed class ServerRow : Grid, IDisposable
    {
        public readonly Button Remove = new() { Content = "×", Padding = new Thickness(5, 2), Background = Brushes.Transparent };
        public readonly TextBlock Status = new() { Text = "Checking…", FontSize = 12, Foreground = Brush.Parse("#B4B4BD"),
            TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Image _icon = new();
        private byte[]? _iconBytes;
        private readonly TextBlock _fallback = new() { Text = "◆", Foreground = Accent.BrushFor("#FF4149"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly JavaServer _server;
        private readonly Grid _target;
        private StackPanel? _confirmation;
        private bool _removed;

        public void ShowConfirmation(StackPanel panel)
        {
            _target.IsVisible = Remove.IsVisible = false;
            Grid.SetColumnSpan(panel, 2);
            Children.Add(_confirmation = panel);
        }

        public void HideConfirmation()
        {
            if (_confirmation != null) Children.Remove(_confirmation);
            _confirmation = null;
            _target.IsVisible = Remove.IsVisible = true;
        }

        public ServerRow(JavaServer server, Action<JavaServer> join)
        {
            _server = server;
            ColumnDefinitions = new ColumnDefinitions("*,Auto");
            var target = _target = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"), Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand), Focusable = true
            };
            Children.Add(target);
            ToolTip.SetTip(target, $"{server.Address}\nDouble-click to join with the selected version");
            AutomationProperties.SetName(target, $"Join {server.Address}");
            target.DoubleTapped += (_, e) =>
            {
                e.Handled = true;
                if (!_removed) join(server);
            };
            target.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || _removed) return;
                e.Handled = true;
                join(server);
            };
            _title.Text = server.Name.Length > 0 ? server.Name : server.Address;
            RenderOptions.SetBitmapInterpolationMode(_icon, BitmapInterpolationMode.None);
            target.Children.Add(new Grid { Width = 32, Height = 32, Background = Brush.Parse("#29292D"),
                Children = { _fallback, _icon } });
            var labels = new StackPanel { Margin = new Thickness(8, 0, 0, 0), Children = { _title, Status } };
            SetColumn(labels, 1);
            target.Children.Add(labels);
            SetColumn(Remove, 1);
            AutomationProperties.SetName(Remove, $"Remove {server.Address}");
            ToolTip.SetTip(Remove, "Remove server");
            Children.Add(Remove);
        }

        public void UpdateStatus(ServerStatus status)
        {
            if (_server.Name.Length == 0)
                _title.Text = status.Description.Length > 0 ? status.Description : _server.Address;
            Status.Text = status.Count;
            ToolTip.SetTip(_title, $"{_title.Text}\n{_server.Address}\nDouble-click to join");
            if (status.Icon.AsSpan().SequenceEqual(_iconBytes))
            {
                _iconBytes = status.Icon;
                return;
            }
            ReleaseIcon();
            if (status.Icon == null) return;
            _iconBytes = status.Icon;
            try
            {
                using var stream = new MemoryStream(status.Icon);
                _icon.Source = new Bitmap(stream);
                _fallback.IsVisible = false;
            }
            catch (Exception) { /* An invalid server image leaves the default icon in place. */ }
        }

        internal void ReleaseIcon()
        {
            _iconBytes = null;
            var old = _icon.Source as Bitmap;
            _icon.Source = null;
            _fallback.IsVisible = true;
            old?.Dispose();
        }

        public void Dispose()
        {
            _removed = true;
            ReleaseIcon();
        }
    }
}
