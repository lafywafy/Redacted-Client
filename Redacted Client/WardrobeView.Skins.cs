using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Microsoft.VisualBasic.FileIO;

namespace Redacted_Client;

public partial class WardrobeView
{
    private readonly Dictionary<Item, MineSkin> _results = new();
    private readonly HashSet<string> _marked = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _search;
    private bool _featured, _removing, _confirming;

    private void LeaveSkinMode()
    {
        _search?.Cancel();
        _results.Clear();
        _marked.Clear();
        _featured = _removing = _confirming = false;
        DeleteActions.IsVisible = OnlineSearch.IsVisible = SaveOnline.IsVisible = false;
        SkinActions.IsVisible = ImportButton.IsVisible = TrashButton.IsVisible = true;
        FindSkin.IsEnabled = Filter.IsEnabled = Items.IsEnabled = true;
        FindSkin.Content = "Featured";
        ItemScroll.Offset = default;
    }

    private void ToggleFeatured(object? sender, RoutedEventArgs e)
    {
        if (_featured) { Reset(); SelectSlot(Slot.Skin); return; }
        _featured = OnlineSearch.IsVisible = SaveOnline.IsVisible = true;
        ImportButton.IsVisible = TrashButton.IsVisible = false;
        FindSkin.Content = "My skins";
        Filter.PlaceholderText = "Search MineSkin";
        RunSearch(sender, e);
    }

    private async void RunSearch(object? sender, RoutedEventArgs e)
    {
        if (!_featured) return;
        _search?.Cancel();
        using var request = new CancellationTokenSource();
        _search = request;
        var query = Filter.Text?.Trim() ?? "";
        SectionTitle.Text = query.Length == 0 ? "Featured" : "Search results";
        _results.Clear();
        Items.Children.Clear();
        ItemScroll.Offset = default;
        Total.Text = "";
        _chosenSkin = null;
        SyncAvatar();
        Notice.Text = "Loading MineSkin previews…";
        try
        {
            var matches = await MineSkin.SearchAsync(query, request.Token);
            if (request.IsCancellationRequested) return;
            foreach (var skin in matches)
                _results[new Item(skin.Name, "MineSkin", "#FFFFFF", skin.Texture)] = skin;
            ListItems();
        }
        catch (Exception)
        {
            if (!request.IsCancellationRequested) Notice.Text = "MineSkin unavailable. Retry with Search or return to My skins.";
        }
        finally { if (_search == request) _search = null; }
    }

    private void SaveFeatured(object? sender, RoutedEventArgs e)
    {
        if (_chosenSkin == null || !_results.TryGetValue(_chosenSkin, out var skin)) return;
        try { SaveSkin(skin.Name, skin.Png); }
        catch (Exception) { Notice.Text = "Couldn't save the skin. Check folder access."; }
    }

    private void SaveSkin(string title, byte[] bytes)
    {
        if (bytes.Length > 1024 * 1024 || SkinTexture.Decode(bytes) == null) throw new InvalidDataException();
        string name = Regex.Replace(title, @"[^\p{L}\p{N} _-]", "_").Trim();
        if (name.Length == 0) name = "Skin";
        if (name.Length > 80) name = name[..80];
        Directory.CreateDirectory(SkinFolder);
        string target = Path.Combine(SkinFolder, name + ".png");
        for (int n = 2; File.Exists(target); n++) target = Path.Combine(SkinFolder, $"{name} ({n}).png");
        using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write)) file.Write(bytes);
        SelectSlot(Slot.Skin);
        TryOn(new(Path.GetFileNameWithoutExtension(target), "Imported", "#B798F4", File: target));
    }

    private void StartRemoval(object? sender, RoutedEventArgs e)
    {
        Reset();
        _removing = DeleteActions.IsVisible = true;
        FindSkin.IsEnabled = Filter.IsEnabled = SkinActions.IsVisible = TrashButton.IsVisible = false;
        ConfirmDelete.Content = "Delete selected";
        ConfirmDelete.IsEnabled = false;
        ListItems();
    }

    private void MarkSkin(string path)
    {
        if (!_marked.Add(path)) _marked.Remove(path);
        ConfirmDelete.Content = $"Delete selected ({_marked.Count})";
        ConfirmDelete.IsEnabled = _marked.Count > 0;
        ListItems();
    }

    private void CancelRemoval(object? sender, RoutedEventArgs e) => SelectSlot(Slot.Skin);

    private void ConfirmRemoval(object? sender, RoutedEventArgs e)
    {
        if (!_removing || _marked.Count == 0 || _uploading) return;
        if (!_confirming)
        {
            _confirming = true;
            Items.IsEnabled = false;
            Notice.Text = $"Move {_marked.Count} selected skin(s) to the Windows Recycle Bin?";
            ConfirmDelete.Content = "Move to Recycle Bin";
            CancelDelete.Focus();
            return;
        }
        int failed = 0;
        foreach (var path in _marked)
        {
            var folder = Path.GetDirectoryName(path);
            if ((folder != SkinFolder && folder != FolderFor(null)) ||
                !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileNameWithoutExtension(path) == _avatar?.Equipped?.Name) continue;
            try
            {
                FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            catch (Exception) { failed++; }
        }
        SelectSlot(Slot.Skin);
        if (failed > 0) Notice.Text = "Some skins could not be moved to the Recycle Bin.";
    }

    private sealed class SkinFace(int[] pixels) : Control
    {
        public override void Render(DrawingContext context)
        {
            double size = Math.Floor(Math.Min(Bounds.Width, Bounds.Height) / 8);
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                int index = (8 + y) * 64 + 8 + x;
                var rect = new Rect(1 + x * size, 1 + y * size, size, size);
                context.FillRectangle(new SolidColorBrush(Color.FromUInt32((uint)pixels[index])), rect);
                if ((pixels[index + 32] >>> 24) != 0)
                    context.FillRectangle(new SolidColorBrush(Color.FromUInt32((uint)pixels[index + 32])), rect);
            }
        }
    }
}
