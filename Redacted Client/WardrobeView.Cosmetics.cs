using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Avalonia.Media;

namespace Redacted_Client;

public partial class WardrobeView
{
    // Cache the pixels too so a profile cape can be restored while offline.
    private sealed record Cosmetic(Item Item, int[]? Texture);
    private Dictionary<Slot, Cosmetic> _equipped = new();
    private Dictionary<Slot, Cosmetic> _preview = new();
    private PlayerNameTag? _homeName;
    private bool _uploading;

    internal void LoadCosmetics(string folder, PlayerPreview avatar, PlayerNameTag name)
    {
        _homeName = name;
        _equipped.Clear();
        try
        {
            var file = new FileInfo(Path.Combine(folder, "cosmetics.json"));
            if (file.Exists && file.Length <= 512 * 1024 &&
                JsonSerializer.Deserialize<Dictionary<Slot, Cosmetic>>(File.ReadAllBytes(file.FullName)) is { } saved)
            {
                foreach (var (slot, entry) in saved)
                {
                    if (!Enum.IsDefined(slot) || slot == Slot.Skin || entry?.Item == null) continue;
                    if (slot == Slot.Nametag ? entry.Item.Color != null && Color.TryParse(entry.Item.Color, out _) : entry.Texture?.Length == 2048)
                        Put(_equipped, slot, entry);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // An unreadable outfit should never prevent the launcher from opening.
        }
        ApplyHome(avatar);
    }

    private static void Put(Dictionary<Slot, Cosmetic> outfit, Slot slot, Cosmetic entry)
    {
        if (slot == Slot.Back) outfit.Remove(Slot.Cape);
        if (slot == Slot.Cape) outfit.Remove(Slot.Back);
        outfit[slot] = entry;
    }

    private static void ApplyOutfit(Dictionary<Slot, Cosmetic> outfit, PlayerModel model, PlayerNameTag name, int[]? profileCape)
    {
        model.Hat = outfit.GetValueOrDefault(Slot.Head)?.Texture;
        model.Belt = outfit.GetValueOrDefault(Slot.Waist)?.Texture;
        model.Boots = outfit.GetValueOrDefault(Slot.Shoes)?.Texture;
        model.Pack = outfit.GetValueOrDefault(Slot.Back)?.Texture;
        model.Cape = model.Pack != null ? null : outfit.GetValueOrDefault(Slot.Cape)?.Texture ?? profileCape;
        name.Foreground = outfit.TryGetValue(Slot.Nametag, out var tag) ? Brush.Parse(tag.Item.Color) : Brushes.White;
    }

    private void ApplyHome(PlayerPreview avatar)
    {
        avatar.OverrideCape = _equipped.ContainsKey(Slot.Cape) || _equipped.ContainsKey(Slot.Back);
        ApplyOutfit(_equipped, avatar.Model, _homeName!, avatar.ProfileCape);
        avatar.RefreshPreview();
    }

    private void UpdateEquipButton()
    {
        if (_slot == Slot.Skin)
        {
            bool current = _avatar != null && Doll.Model.Slim == _avatar.Model.Slim &&
                Doll.Model.Skin.AsSpan().SequenceEqual(_avatar.Model.Skin);
            EquipSkin.Content = _uploading ? "Equipping…" : current ? "Equipped" : _session == null ? "Equip" : "Equip on Minecraft";
            EquipSkin.IsEnabled = !current && !_uploading && !_removing && (!_featured || _chosenSkin != null);
            TrashButton.IsEnabled = !_uploading;
            SaveOnline.IsEnabled = _chosenSkin != null && _results.ContainsKey(_chosenSkin);
            return;
        }
        var selection = _preview.GetValueOrDefault(_slot);
        EquipSkin.Content = selection != null && selection == _equipped.GetValueOrDefault(_slot) ? "Unequip" : "Equip";
        EquipSkin.IsEnabled = selection != null && _capeRequest == null;
    }

    private void EquipCosmetic()
    {
        if (_avatar == null || !_preview.TryGetValue(_slot, out var selection)) return;
        var next = new Dictionary<Slot, Cosmetic>(_equipped);
        bool remove = selection == next.GetValueOrDefault(_slot);
        if (remove) next.Remove(_slot);
        else Put(next, _slot, selection);
        try
        {
            Directory.CreateDirectory(SkinFolder);
            string path = Path.Combine(SkinFolder, "cosmetics.json");
            File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(next));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice.Text = "Couldn’t save your outfit. Check your wardrobe folder.";
            return;
        }
        _equipped = next;
        if (remove) _preview.Remove(_slot);
        ApplyHome(_avatar);
        SyncAvatar();
        ListItems();
        Notice.Text = remove ? "Removed from Home." : "Equipped on Home. Drag your model to rotate it.";
    }
}
