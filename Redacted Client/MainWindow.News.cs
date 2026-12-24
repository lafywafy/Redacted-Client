using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Redacted_Client;

public partial class MainWindow
{
    private DispatcherTimer? _newsTimer;
    private CancellationTokenSource? _newsRequest;

    private void InitializeNews()
    {
        _newsTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _newsTimer.Tick += async (_, _) => await RefreshNewsAsync();
        Opened += (_, _) => ConfigureNews();
        Closed += (_, _) =>
        {
            _newsTimer.Stop();
            _newsRequest?.Cancel();
        };
    }

    private void ConfigureNews()
    {
        if (_newsTimer == null) return;
        if (_settings.PauseNews)
        {
            _newsTimer.Stop();
            _newsRequest?.Cancel();
            _newsRequest = null;
            SetNewsStatus("Release checks paused.");
        }
        else if (!_newsTimer.IsEnabled)
        {
            _newsTimer.Start();
            _ = RefreshNewsAsync();
        }
    }

    private void SetNewsStatus(string? text)
    {
        NewsStatus.Text = text;
        NewsStatus.IsVisible = text != null;
    }

    private async Task RefreshNewsAsync()
    {
        if (_newsRequest != null || _settings.PauseNews) return;
        using var request = new CancellationTokenSource();
        _newsRequest = request;
        try
        {
            var releases = await ReleaseNews.FetchAsync(request.Token);
            if (request.IsCancellationRequested) return;
            ReleaseRows.Children.Clear();
            SetNewsStatus(releases.Length == 0 ? "No releases yet." : null);
            foreach (var release in releases)
                ReleaseRows.Children.Add(ReleaseButton(release, ReleaseRows.Children.Count == 0));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            if (!request.IsCancellationRequested)
                SetNewsStatus(ReleaseRows.Children.Count == 0 ? "Releases unavailable." : "Couldn't refresh releases.");
        }
        finally { if (_newsRequest == request) _newsRequest = null; }
    }

    private Button ReleaseButton(ReleaseNews release, bool latest)
    {
        var content = new StackPanel { Spacing = 3 };
        content.Children.Add(new TextBlock
        {
            Text = release.Tag, FontSize = 14, FontWeight = FontWeight.SemiBold,
            Foreground = latest ? Accent.BrushFor("#FF777D") : Brushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        content.Children.Add(new TextBlock
        {
            Text = $"{release.Published:dd MMM yyyy}" + (release.Preview ? " · Preview" : ""),
            FontSize = 11, Foreground = Brush.Parse("#A9A9B2"), TextWrapping = TextWrapping.Wrap
        });
        if (latest && release.Summary() is { } summary)
            content.Children.Add(new TextBlock
            {
                Text = summary, FontSize = 12, Foreground = Brush.Parse("#D0D0D6"),
                TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis
            });
        var button = new Button
        {
            Content = content, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent,
            Padding = new Thickness(0, 3), BorderThickness = new Thickness(0)
        };
        ToolTip.SetTip(button, $"Open {release.Tag} on GitHub");
        button.Click += (_, _) => OpenProjectPage("/releases/tag/" + Uri.EscapeDataString(release.Tag));
        return button;
    }
}
