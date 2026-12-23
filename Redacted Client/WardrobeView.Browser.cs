using System;
using System.IO;
using System.Text.RegularExpressions;
using Avalonia.Interactivity;

namespace Redacted_Client;

public partial class WardrobeView
{
    private (string Title, byte[] Data)? _download;

    private void SearchSkindex(object? sender, RoutedEventArgs e)
    {
        if (_slot != Slot.Skin || BrowsePanel.IsVisible) return;
        BrowsePanel.IsVisible = true;
        BrowseStatus.Text = "Opening Skindex…";
        var browser = new SkindexBrowser(SkindexUrl(Filter.Text ?? ""));
        browser.Status += message =>
        {
            if (BrowserHost.Child == browser && _download == null) BrowseStatus.Text = message;
        };
        browser.SkinReady += (title, bytes) =>
        {
            if (BrowserHost.Child != browser) return;
            _download = (title, bytes);
            BrowseStatus.Text = $"Skin ready: {title}";
            UseDownload.IsVisible = true;
        };
        BrowserHost.Child = browser;
    }

    private void BrowserBack(object? sender, RoutedEventArgs e) => (BrowserHost.Child as SkindexBrowser)?.Back();
    private void ExitBrowser(object? sender, RoutedEventArgs e) => CloseBrowser();

    private void CloseBrowser()
    {
        BrowserHost.Child = null;
        BrowsePanel.IsVisible = UseDownload.IsVisible = false;
        _download = null;
    }

    private void ImportDownload(object? sender, RoutedEventArgs e)
    {
        if (_download is not { } download) return;
        try
        {
            SaveSkin(download.Title, download.Data);
            CloseBrowser();
        }
        catch (Exception) { BrowseStatus.Text = "Couldn’t save the skin. Check folder access and try again."; }
    }

    private void SaveSkin(string title, byte[] bytes)
    {
        if (bytes.Length > 1024 * 1024 || SkinTexture.Decode(bytes) == null) throw new InvalidDataException();
        string name = Regex.Replace(title, @"[^\p{L}\p{N} _-]", "_").Trim();
        if (name.Length == 0) name = "Skindex skin";
        if (name.Length > 80) name = name[..80];
        Directory.CreateDirectory(SkinFolder);
        string target = Path.Combine(SkinFolder, name + ".png");
        for (int n = 2; File.Exists(target); n++) target = Path.Combine(SkinFolder, $"{name} ({n}).png");
        using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write)) file.Write(bytes);
        SelectSlot(Slot.Skin);
        TryOn(new(Path.GetFileNameWithoutExtension(target), "Imported", "#B798F4", File: target));
    }
}
