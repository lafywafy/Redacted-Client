using System;
using System.Collections.Generic;
using System.IO;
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
    private readonly ServerStore _servers = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Redacted Client", "servers.json"));
    private readonly DispatcherTimer _serverTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly Dictionary<JavaServer, ServerRow> _serverViews = new();
    private readonly SemaphoreSlim _slots = new(4);
    private readonly CancellationTokenSource _stopServers = new();

    private void InitializeServers()
    {
        try { _servers.Load(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ServerHint.Text = "Couldn’t read servers.json. Your list was left unchanged.";
            NewServer.IsEnabled = RefreshServers.IsEnabled = false;
            return;
        }
        foreach (var server in _servers.Entries) AddRow(server);
        ShowServerHint();
        _serverTimer.Tick += (_, _) => RefreshAll();
        _serverTimer.Start();
        Closed += (_, _) =>
        {
            _serverTimer.Stop();
            _stopServers.Cancel();
            foreach (var row in _serverViews.Values) row.Dispose();
        };
    }

    private void ShowServerHint()
    {
        ServerHint.Text = _serverViews.Count == 0 && !ServerForm.IsVisible ? "Use + to add a Java server." : "";
        RefreshServers.IsEnabled = _serverViews.Count > 0;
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
    }

    private void AddRow(JavaServer server, bool first = false)
    {
        var row = new ServerRow(server);
        _serverViews.Add(server, row);
        ServerRows.Children.Insert(first ? 0 : ServerRows.Children.Count, row);
        row.Remove.Click += (_, _) =>
        {
            try { _servers.Remove(server); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ServerHint.Text = "Couldn’t remove this server.";
                return;
            }
            _serverViews.Remove(server);
            ServerRows.Children.Remove(row);
            row.Dispose();
            ShowServerHint();
        };
        _ = RefreshRowAsync(server, row);
    }

    private void OnRefreshServers(object? sender, RoutedEventArgs e) => RefreshAll();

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

    private sealed class ServerRow : Grid, IDisposable
    {
        public readonly Button Remove = new() { Content = "×", Padding = new Thickness(5, 2), Background = Brushes.Transparent };
        public readonly TextBlock Status = new() { Text = "Checking…", FontSize = 12, Foreground = Brush.Parse("#B4B4BD"),
            TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Image _icon = new();
        private readonly TextBlock _fallback = new() { Text = "◆", Foreground = Brush.Parse("#FF4149"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly JavaServer _server;
        public bool Busy, Removed;

        public ServerRow(JavaServer server)
        {
            _server = server;
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto");
            _title.Text = server.Name.Length > 0 ? server.Name : server.Address;
            RenderOptions.SetBitmapInterpolationMode(_icon, BitmapInterpolationMode.None);
            Children.Add(new Grid { Width = 32, Height = 32, Background = Brush.Parse("#29292D"),
                Children = { _fallback, _icon } });
            var labels = new StackPanel { Margin = new Thickness(8, 0, 0, 0), Children = { _title, Status } };
            SetColumn(labels, 1);
            Children.Add(labels);
            ToolTip.SetTip(labels, server.Address);
            SetColumn(Remove, 2);
            AutomationProperties.SetName(Remove, $"Remove {server.Address}");
            ToolTip.SetTip(Remove, "Remove server");
            Children.Add(Remove);
        }

        public void UpdateStatus(ServerStatus status)
        {
            if (_server.Name.Length == 0)
                _title.Text = status.Description.Length > 0 ? status.Description : _server.Address;
            Status.Text = status.Count;
            ToolTip.SetTip(_title, $"{_title.Text}\n{_server.Address}");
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
