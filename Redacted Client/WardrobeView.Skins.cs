using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Avalonia.Interactivity;
using Microsoft.VisualBasic.FileIO;

namespace Redacted_Client;

public partial class WardrobeView
{
    private readonly HashSet<string> _marked = new(StringComparer.OrdinalIgnoreCase);
    private bool _removing, _confirming;

    private void LeaveSkinMode()
    {
        ClearInventory();
        _marked.Clear();
        _removing = _confirming = false;
        DeleteActions.IsVisible = false;
        SkinActions.IsVisible = TrashButton.IsVisible = true;
        Filter.IsEnabled = Items.IsEnabled = true;
        ItemScroll.Offset = default;
    }

    private void SaveSkin(string title, byte[] bytes, int[] pixels)
    {
        if (bytes.Length > 1024 * 1024) throw new InvalidDataException();
        string name = Regex.Replace(title, @"[^\p{L}\p{N} _-]", "_").Trim();
        if (name.Length == 0) name = "Skin";
        if (name.Length > 80) name = name[..80];
        Directory.CreateDirectory(SkinFolder);
        string target = Path.Combine(SkinFolder, name + ".png");
        for (int n = 2; File.Exists(target); n++) target = Path.Combine(SkinFolder, $"{name} ({n}).png");
        using (var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write)) file.Write(bytes);
        SelectSlot(Slot.Skin);
        TryOn(new(Path.GetFileNameWithoutExtension(target), "Imported", "#B798F4", File: target), pixels);
    }

    private void StartRemoval(object? sender, RoutedEventArgs e)
    {
        Reset();
        _removing = DeleteActions.IsVisible = true;
        Filter.IsEnabled = SkinActions.IsVisible = TrashButton.IsVisible = false;
        ConfirmDelete.Content = "Delete selected";
        ConfirmDelete.IsEnabled = false;
        ListItems();
    }

    private void MarkSkin(string path)
    {
        if (!_marked.Add(path)) _marked.Remove(path);
        ConfirmDelete.Content = $"Delete selected ({_marked.Count})";
        ConfirmDelete.IsEnabled = _marked.Count > 0;
        UpdateSelection();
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
}
