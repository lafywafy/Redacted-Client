using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Redacted_Client;

public partial class WardrobeView : UserControl
{
    private enum Slot { Waist, Shoes, Back, Cape, Head, Nametag, Skin }
    private sealed record Item(string Name, string Source, string Color, Uri? Url = null, string? File = null);
    private static readonly string[] Icons =
    [
        "M0 5H20V15H0Z M7 7V13H13V7Z M9 9H11V11H9Z",
        "M1 3H9V18H0V12H1Z M11 3H19V12H20V18H11Z",
        "M6 0H14V3H17V6H19V19H1V6H3V3H6Z M8 2V3H12V2Z M5 11V13H15V11Z",
        "M4 1H16L19 19L10 16L1 19Z",
        "M1 1H19V19H1Z M4 8V11H8V8Z M12 8V11H16V8Z M7 14V16H13V14Z",
        "M0 4H20V16H0Z M3 9V11H6V9Z M8 9V11H17V9Z",
        "M6 0H14V7H6Z M2 8H18V15H15V11H14V20H11V16H9V20H6V11H5V15H2Z"
    ];
    private static readonly Item[] Mantles =
    [
        new("Ember mantle", "Starter", "#FF444C"),
        new("Glacier mantle", "Starter", "#56C2ED"),
        new("Sunset mantle", "Starter", "#F5B845")
    ];
    private Item? _chosenSkin;
    private Slot _slot = Slot.Skin;
    private MinecraftSession? _session;
    private PlayerPreview? _avatar;
    private CancellationTokenSource? _capeRequest;
    internal string SkinRoot { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Redacted Client", "Skins");
    internal string FolderFor(Guid? id) => Path.Combine(SkinRoot, id?.ToString("N") ?? "local");
    private string SkinFolder => FolderFor(_session?.Id);

    public WardrobeView()
    {
        InitializeComponent();
        foreach (var slot in Enum.GetValues<Slot>())
        {
            var button = new Button
            {
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 9,
                    Children = { Icon(slot, "#F2F2F6"), new TextBlock { Text = slot.ToString(), FontWeight = FontWeight.SemiBold } }
                },
                HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 13),
                CornerRadius = new CornerRadius(7), Foreground = Brushes.White
            };
            button.Click += (_, _) => SelectSlot(slot);
            Categories.Children.Add(button);
        }
        DetachedFromVisualTree += (_, _) => ClosePreview();
    }

    private static PathIcon Icon(Slot slot, string color) => new()
    {
        Data = Geometry.Parse(Icons[(int)slot]), Width = 17, Height = 17, Foreground = Brush.Parse(color)
    };

    internal void Open(MinecraftSession? session, PlayerPreview avatar)
    {
        ClosePreview();
        _avatar = avatar;
        _session = session;
        avatar.TextureLoaded += SyncAvatar;
        Reset();
        SelectSlot(Slot.Skin);
    }

    internal void ClosePreview()
    {
        CloseBrowser();
        _capeRequest?.Cancel();
        if (_avatar != null) _avatar.TextureLoaded -= SyncAvatar;
        _avatar = null;
        _session = null;
    }

    private void SyncAvatar()
    {
        if (_avatar == null) return;
        if (_chosenSkin == null)
        {
            Doll.Model.Skin = _avatar.Model.Skin;
            SetArms(_avatar.Model.Slim);
        }
        ApplyOutfit(_preview, Doll.Model, TagName, _avatar.ProfileCape);
        Doll.RefreshPreview();
    }

    private void Reset()
    {
        _capeRequest?.Cancel();
        _chosenSkin = null;
        _preview = new(_equipped);
        TagName.Text = _homeName?.Text ?? _session?.Name ?? "Steve";
        SyncAvatar();
    }

    private void ResetPreview(object? sender, RoutedEventArgs e)
    {
        Reset();
        SelectSlot(_slot);
    }

    private void SelectSlot(Slot slot)
    {
        if (slot != _slot && _capeRequest != null) _capeRequest.Cancel();
        _slot = slot;
        for (int i = 0; i < Categories.Children.Count; i++)
            ((Button)Categories.Children[i]).Background = Brush.Parse(i == (int)slot ? "#A81B25" : "#232328");
        SectionTitle.Text = slot == Slot.Skin ? "Whole skin" : slot.ToString();
        SkinOptions.IsVisible = FindSkin.IsVisible = slot == Slot.Skin;
        Filter.PlaceholderText = slot == Slot.Skin ? "Search skins by name" : $"Search {slot.ToString().ToLowerInvariant()} by name";
        Filter.Text = "";
        Doll.RefreshPreview(slot is Slot.Cape or Slot.Back);
        ListItems();
    }

    private IEnumerable<Item> Inventory()
    {
        if (_slot == Slot.Skin)
        {
            if (_session != null) yield return new(_session.Name, "Minecraft profile", "#E1E1EA");
            yield return new("Steve", "Launcher skin", "#3FC7B5");
            var folders = _session == null ? new[] { SkinFolder } : [SkinFolder, FolderFor(null)];
            foreach (string folder in folders.Where(Directory.Exists))
                foreach (var path in Directory.EnumerateFiles(folder, "*.png").Order(StringComparer.OrdinalIgnoreCase))
                    yield return new(Path.GetFileNameWithoutExtension(path), "Imported", "#B798F4", File: path);
            yield break;
        }
        if (_slot == Slot.Cape && _session != null)
            foreach (var cape in _session.Capes) yield return new(cape.Name, "Minecraft profile", "#D7D7E4", cape.Url);
        if (_slot == Slot.Cape)
            foreach (var mantle in Mantles) yield return mantle;
    }

    private void OnFilterChanged(object? sender, TextChangedEventArgs e)
    {
        if (_avatar != null) ListItems();
    }

    private void ListItems()
    {
        UpdateEquipButton();
        Items.Children.Clear();
        string search = Filter.Text?.Trim() ?? "";
        Notice.Text = _slot != Slot.Skin ? "Select a cosmetic to preview it. Equip saves it on Home."
            : _session == null ? "Equip saves this skin for Home and local tester games."
            : "Equip updates your public Minecraft Java skin.";
        try
        {
            foreach (var item in Inventory().Where(x => x.Name.Contains(search, StringComparison.OrdinalIgnoreCase)))
            {
                bool equipped = _slot == Slot.Skin ? (_avatar?.Equipped is { } saved
                    ? saved.Name == item.Name && item.Source != "Minecraft profile"
                    : item.Source == (_session == null ? "Launcher skin" : "Minecraft profile"))
                    : _equipped.GetValueOrDefault(_slot)?.Item == item;
                bool selected = _slot == Slot.Skin ? (_chosenSkin == null ? equipped : _chosenSkin == item)
                    : _preview.GetValueOrDefault(_slot)?.Item == item;
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                row.Children.Add(new Border { Background = Brush.Parse("#151519"), Width = 42, Height = 42,
                    CornerRadius = new CornerRadius(6), Child = Icon(_slot, item.Color) });
                var labels = new StackPanel { Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center };
                labels.Children.Add(new TextBlock { Text = item.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
                labels.Children.Add(new TextBlock { Text = equipped ? $"{item.Source} · Equipped" : item.Source, Foreground = Brush.Parse("#BABAC6"), FontSize = 12 });
                Grid.SetColumn(labels, 1);
                row.Children.Add(labels);
                if (selected)
                {
                    var check = new TextBlock { Text = "✓", FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetColumn(check, 2);
                    row.Children.Add(check);
                }
                var button = new Button { Content = row, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10),
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                    BorderBrush = Brush.Parse(selected ? "#EB404A" : "#37373F"),
                    Background = Brush.Parse(selected ? "#421B22" : "#DE202024") };
                button.Click += (_, _) => TryOn(item);
                Items.Children.Add(button);
            }
            Total.Text = Items.Children.Count == 1 ? "1 item" : $"{Items.Children.Count} items";
            if (Items.Children.Count == 0) Notice.Text = _slot == Slot.Skin
                ? "No local matches. Press Enter to search Skindex." : search.Length == 0 ? "You don’t own any cosmetics in this category yet." : "No matching cosmetics.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice.Text = "Couldn’t read your local skins folder.";
        }
    }

    private void SetArms(bool slim)
    {
        Slim.IsEnabled = Doll.Model.Skin.Length == 4096;
        Slim.IsChecked = Doll.Model.Slim = Slim.IsEnabled && slim;
    }

    private void ChangeArms(object? sender, RoutedEventArgs e)
    {
        if (_avatar == null) return;
        Doll.Model.Slim = Slim.IsChecked == true;
        Doll.RefreshPreview();
    }

    private async void OnEquipSkin(object? sender, RoutedEventArgs e)
    {
        if (_avatar == null || !EquipSkin.IsEnabled) return;
        if (_slot != Slot.Skin) { EquipCosmetic(); return; }
        var avatar = _avatar;
        var account = _session;
        var folder = SkinFolder;
        var selected = _chosenSkin;
        if (account != null && (selected == null || selected.Source == "Minecraft profile") &&
            avatar.Equipped == null)
        {
            Notice.Text = "Your Minecraft profile skin is already equipped.";
            return;
        }
        bool uploaded = false;
        _uploading = true;
        UpdateEquipButton();
        try
        {
            string name = selected == null || selected.Source == "Minecraft profile"
                ? avatar.Equipped?.Name ?? "Steve" : selected.Name;
            var skin = EquippedSkin.Capture(name, Doll.Model);
            if (account != null)
            {
                Notice.Text = "Updating your Minecraft skin…";
                skin = await skin.UploadAsync(account, CancellationToken.None);
                uploaded = true;
            }
            skin.Save(folder);
            if ((TopLevel.GetTopLevel(avatar) as MainWindow)?.CurrentSkinId == account?.Id)
                avatar.Equip(skin);
            if (_avatar != avatar || _session?.Id != account?.Id || _slot != Slot.Skin) return;
            ListItems();
            Notice.Text = uploaded ? "Skin equipped. Restart Minecraft to see it in game."
                : "Skin equipped for Home and your next local tester game.";
        }
        catch (Exception ex)
        {
            if (_avatar != avatar || _session?.Id != account?.Id) return;
            Notice.Text = ex switch
            {
                _ when uploaded => "Minecraft updated, but the local skin could not be saved.",
                System.Net.Http.HttpRequestException or OperationCanceledException =>
                    "Minecraft couldn’t confirm the update. Check your connection and sign in again.",
                _ => "Couldn’t save the equipped skin. Check your skin folder."
            };
        }
        finally { _uploading = false; UpdateEquipButton(); }
    }

    private async void TryOn(Item item)
    {
        var slot = _slot;
        var model = Doll.Model;
        if (slot is Slot.Back or Slot.Cape) _capeRequest?.Cancel();
        if (slot == Slot.Skin)
        {
            try
            {
                model.Skin = item.File != null ? ReadSkin(item.File) :
                    item.Source == "Minecraft profile" ? _avatar!.Model.Skin : SkinTexture.Fallback;
                SetArms(item.Source == "Minecraft profile" ? _avatar!.Model.Slim :
                    model.Skin.Length == 4096 && (model.Skin[20 * 64 + 54] >>> 24) == 0);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                Notice.Text = "Couldn’t load that skin PNG.";
                return;
            }
            _chosenSkin = item;
        }
        else
        {
            if (_equipped.TryGetValue(slot, out var saved) && saved.Item == item)
                Put(_preview, slot, saved);
            else
            {
                int[]? texture = null;
                if (item.Url != null)
                {
                    using var request = new CancellationTokenSource();
                    _capeRequest = request;
                    UpdateEquipButton();
                    Notice.Text = "Loading cape…";
                    try { texture = await SkinTexture.LoadAsync(item.Url, true, request.Token); }
                    finally
                    {
                        if (_capeRequest == request) _capeRequest = null;
                        UpdateEquipButton();
                    }
                    if (request.IsCancellationRequested) return;
                    if (texture == null) { Notice.Text = "Couldn’t load this cape."; return; }
                }
                else if (slot != Slot.Nametag) texture = Fabric(slot, item.Color);
                Put(_preview, slot, new Cosmetic(item, texture));
            }
            ApplyOutfit(_preview, model, TagName, _avatar?.ProfileCape);
        }
        Doll.RefreshPreview();
        ListItems();
        Filter.Focus();
    }

    private static int[] Fabric(Slot slot, string color)
    {
        int accent = unchecked((int)Color.Parse(color).ToUInt32());
        int[] pixels = new int[64 * 32];
        for (int i = 0; i < pixels.Length; i++)
        {
            int x = i % 64, y = i / 64;
            bool trim = slot != Slot.Cape || y == 15 || x is 12 or 21 ||
                Math.Abs(2 * x - 33) + Math.Abs(2 * y - 15) is 6 or 8;
            pixels[i] = trim ? accent : unchecked((int)0xff262636);
        }
        return pixels;
    }

    internal static Uri SkindexUrl(string query)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string slug = Uri.EscapeDataString(string.Join("-", words).Trim('.').ToLowerInvariant());
        return new Uri("https://www.minecraftskins.com/" + (slug.Length == 0 ? "" : $"search/skin/{slug}/1/"));
    }

    private void OnFilterKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _slot != Slot.Skin) return;
        e.Handled = true;
        SearchSkindex(sender, e);
    }

    private void ExternalSearch(object? sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(SkindexUrl(Filter.Text ?? "").AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception) { BrowseStatus.Text = "Couldn’t open Skindex in your browser."; }
    }

    private static int[] ReadSkin(string path)
    {
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException();
        return SkinTexture.Decode(File.ReadAllBytes(path)) ?? throw new InvalidDataException();
    }

    private async void ImportSkin(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } window) return;
        try
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import a Minecraft skin", FileTypeFilter = [new FilePickerFileType("Skin PNG") { Patterns = ["*.png"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } source || _avatar == null) return;
            ReadSkin(source);
            SaveSkin(Path.GetFileNameWithoutExtension(source), File.ReadAllBytes(source));
        }
        catch (InvalidDataException) { Notice.Text = "Choose a 64×64 or 64×32 Minecraft skin PNG under 1 MB."; }
        catch (Exception) { Notice.Text = "Couldn’t import the PNG. Check file access and try again."; }
    }
}
