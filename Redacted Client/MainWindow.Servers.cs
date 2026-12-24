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
    private readonly Dictionary<JavaServer, ServerRow> _serverViews = new();
    private readonly SemaphoreSlim _slots = new(4);
    private readonly CancellationTokenSource _stopServers = new();

    private void InitializeServers(string? testRoot)
    {
        string folder = testRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Redacted Client");
        _servers = new ServerStore(Path.Combine(folder, "servers.json"));
        try { _servers.Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ServerHint.Text = "Couldn’t read servers.json. Your list was left unchanged.";
            NewServer.IsEnabled = RefreshServers.IsEnabled = false;
            return;
        }
        _instances = new InstanceServers(Path.Combine(testRoot ?? GameRoot, "instances"),
            Path.Combine(folder, "servers.seen.json"), GameRelease.Choices.Select(r => r.Id).ToArray());
        SyncServers();
        _syncTimer.Tick += (_, _) => SyncServers(false);
        _syncTimer.Start();
        Activated += (_, _) => SyncServers();
        _serverTimer.Tick += (_, _) => RefreshAll();
        _serverTimer.Start();
        Closed += (_, _) =>
        {
            _serverTimer.Stop();
            _syncTimer.Stop();
            _stopServers.Cancel();
            foreach (var row in _serverViews.Values) row.Dispose();
        };
    }

    private void SyncServers(bool force = true)
    {
        if (_instances == null) return;
        bool previous = _syncProblem;
        try { _syncProblem = !_instances.Sync(_servers, force); }
        catch (Exception ex) when (InstanceServers.FileError(ex)) { _syncProblem = true; }
        bool changed = _servers.Entries.Count != _serverViews.Count;
        foreach (var server in _serverViews.Keys.Except(_servers.Entries).ToArray())
        {
            RemoveRow(server);
            changed = true;
        }
        foreach (var server in _servers.Entries)
            if (!_serverViews.ContainsKey(server)) AddRow(server);
        if (force || changed || previous != _syncProblem) ShowServerHint();
    }

    private void ShowServerHint()
    {
        ServerHint.Text = _syncProblem ? "Some instance lists couldn’t sync. Retrying…"
            : _serverViews.Count == 0 && !ServerForm.IsVisible ? "Use + to add a Java server." : "";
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
        var row = new ServerRow(server, target => _ = LaunchAsync(target));
        _serverViews.Add(server, row);
        ServerRows.Children.Insert(first ? 0 : ServerRows.Children.Count, row);
        row.Remove.Click += (_, _) => ConfirmServerRemoval(server, row);
        _ = RefreshRowAsync(server, row);
    }

    private void RemoveRow(JavaServer server)
    {
        if (!_serverViews.Remove(server, out var row)) return;
        ServerRows.Children.Remove(row);
        row.Dispose();
    }

    private void ConfirmServerRemoval(JavaServer server, ServerRow row)
    {
        void Dismiss()
        {
            row.HideConfirmation();
            row.Remove.Focus();
        }

        void Confirm()
        {
            if (_instances == null || row.Removed) return;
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
        row.ShowConfirmation(panel);
        cancel.Focus();
    }

    private void OnRefreshServers(object? sender, RoutedEventArgs e)
    {
        SyncServers();
        RefreshAll();
    }

    private void RefreshAll()
    {
        foreach (var (server, row) in _serverViews) _ = RefreshRowAsync(server, row);
    }

    private async Task RefreshRowAsync(JavaServer server, ServerRow row)
    {
        if (row.Busy) return;
        row.Busy = true;
        var ct = _stopServers.Token;
        try
        {
            await _slots.WaitAsync(ct);
            try
            {
                if (row.Removed) return;
                var result = await server.QueryAsync(ct);
                if (!row.Removed) row.UpdateStatus(result);
            }
            finally { _slots.Release(); }
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException
            or OperationCanceledException or InvalidDataException or JsonException or ArgumentException)
        {
            if (!row.Removed) row.Status.Text = "Unavailable";
        }
        finally { row.Busy = false; }
    }

    internal sealed class ServerRow : Grid, IDisposable
    {
        public readonly Button Remove = new() { Content = "×", Padding = new Thickness(5, 2), Background = Brushes.Transparent };
        public readonly TextBlock Status = new() { Text = "Checking…", FontSize = 12, Foreground = Brush.Parse("#B4B4BD"),
            TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Image _icon = new();
        private readonly TextBlock _fallback = new() { Text = "◆", Foreground = Accent.BrushFor("#FF4149"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly JavaServer _server;
        private readonly Grid _target;
        private StackPanel? _confirmation;
        public bool Busy, Removed;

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
                if (!Removed) join(server);
            };
            target.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || Removed) return;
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
            var old = _icon.Source as Bitmap;
            _icon.Source = null;
            _fallback.IsVisible = true;
            old?.Dispose();
            if (status.Icon == null) return;
            try
            {
                using var stream = new MemoryStream(status.Icon);
                _icon.Source = new Bitmap(stream);
                _fallback.IsVisible = false;
            }
            catch (Exception) { /* An invalid server image leaves the default icon in place. */ }
        }

        public void Dispose()
        {
            Removed = true;
            (_icon.Source as Bitmap)?.Dispose();
        }
    }
}
