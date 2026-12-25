using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Redacted_Client;

public partial class WardrobeView : UserControl
{
    private enum Slot { Waist, Shoes, Back, Cape, Head, Nametag, Skin }
    private sealed record Item(string Name, string Source, string Color, Uri? Url = null, string? File = null);
    private Item[] _inventory = [];
    private static readonly IBrush TileBorder = Brush.Parse("#37373F");
    private static readonly IBrush TileBackground = Brush.Parse("#DE202024");
    private static readonly IBrush IconBackground = Brush.Parse("#151519");
    private static readonly IBrush LabelColor = Brush.Parse("#BABAC6");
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
    private static readonly Geometry[] Shapes = Array.ConvertAll(Icons, Geometry.Parse);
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
        Items.ItemTemplate = new FuncDataTemplate<Item>((_, _) => new Tile(this), supportsRecycling: true);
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
                Foreground = Brushes.White
            };
            button.Click += (_, _) => SelectSlot(slot);
            Categories.Children.Add(button);
        }
        DetachedFromVisualTree += (_, _) => ClosePreview();
    }

    private static PathIcon Icon(Slot slot, string color) => new()
    {
        Data = Shapes[(int)slot], Width = 17, Height = 17, Foreground = Brush.Parse(color)
    };

    internal void Open(MinecraftSession? session, PlayerPreview avatar)
    {
        ClosePreview();
        _avatar = avatar;
        _session = session;
        Doll.BeginPreview(avatar);
        avatar.TextureLoaded += SyncAvatar;
        Reset();
        SelectSlot(Slot.Skin);
    }

    internal void ClosePreview()
    {
        LeaveSkinMode();
        _capeRequest?.Cancel();
        if (_avatar != null)
        {
            _avatar.TextureLoaded -= SyncAvatar;
            Doll.ReleasePreview();
        }
        _avatar = null;
        _session = null;
        _chosenSkin = null;
        _preview.Clear();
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
        UpdateEquipButton();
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
        LeaveSkinMode();
        _slot = slot;
        for (int i = 0; i < Categories.Children.Count; i++)
            ((Button)Categories.Children[i]).Background = i == (int)slot ? Accent.BrushFor("#A81B25") : Brush.Parse("#232328");
        SectionTitle.Text = slot == Slot.Skin ? "Skins" : slot.ToString();
        SkinOptions.IsVisible = slot == Slot.Skin;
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
        if (_avatar != null && !_removing) FilterItems();
    }

    private void ShowInventoryNotice()
    {
        Notice.Text = _slot != Slot.Skin ? "Select a cosmetic to preview it. Equip saves it on Home."
            : _session == null ? "Equip saves this skin for your Home preview."
            : "Equip updates your public Minecraft Java skin.";
        if (_removing) Notice.Text = "Select imported skins to move to the Recycle Bin.";
    }

    private bool IsEquipped(Item item) => _slot == Slot.Skin ? (_avatar?.Equipped is { } saved
        ? saved.Name == item.Name && item.Source != "Minecraft profile"
        : item.Source == (_session == null ? "Launcher skin" : "Minecraft profile"))
        : _equipped.GetValueOrDefault(_slot)?.Item == item;

    private void UpdateSelection()
    {
        UpdateEquipButton();
        foreach (var container in Items.GetRealizedContainers())
            if (container is ContentPresenter { Child: Tile tile }) tile.UpdateSelection();
    }

    private bool IsSelected(Item item) => _removing ? item.File != null && _marked.Contains(item.File)
        : _slot == Slot.Skin ? (_chosenSkin == null ? IsEquipped(item) : _chosenSkin == item)
        : _preview.GetValueOrDefault(_slot)?.Item == item;

    private void FilterItems()
    {
        ShowInventoryNotice();
        string search = Filter.Text?.Trim() ?? "";
        Items.ItemsSource = search.Length == 0 ? _inventory :
            _inventory.Where(item => item.Name.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        Total.Text = Items.ItemCount == 1 ? "1 item" : $"{Items.ItemCount} items";
        if (Items.ItemCount == 0) Notice.Text = _removing ? "No removable skins in this selection." : _slot == Slot.Skin
            ? "No matching skins." : search.Length == 0 ? "You don’t own any cosmetics in this category yet." : "No matching cosmetics.";
    }

    private void ClearInventory()
    {
        _inventory = [];
        Items.ItemsSource = null;
    }

    private void ListItems()
    {
        UpdateEquipButton();
        try
        {
            _inventory = Inventory().Where(item => !_removing || item.File != null && !IsEquipped(item)).ToArray();
            FilterItems();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ClearInventory();
            Notice.Text = "Couldn’t read your local skins folder.";
        }
    }

    // Keep only visible rows and a short scroll buffer. Recycled buttons always act on
    // their current item, even after filtering or switching to removal mode.
    private sealed class Tile : Button
    {
        protected override Type StyleKeyOverride => typeof(Button);
        private readonly WardrobeView _owner;
        private readonly Border _icon = new() { Background = IconBackground, Width = 42, Height = 42 };
        private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _source = new() { Foreground = LabelColor, FontSize = 12 };
        private readonly TextBlock _check = new() { Text = "✓", FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
        private (Slot Slot, string Color)? _symbol;

        public Tile(WardrobeView owner)
        {
            _owner = owner;
            HorizontalAlignment = HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Padding = new Thickness(10);
            Margin = new Thickness(0, 0, 0, 8);
            BorderThickness = new Thickness(1);
            var labels = new StackPanel { Margin = new Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center,
                Children = { _title, _source } };
            Grid.SetColumn(labels, 1);
            Grid.SetColumn(_check, 2);
            Content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { _icon, labels, _check } };
            DataContextChanged += (_, _) =>
            {
                if (DataContext is not Item item) return;
                _title.Text = item.Name;
                _source.Text = owner.IsEquipped(item) ? $"{item.Source} · Equipped" : item.Source;
                if (_symbol != (owner._slot, item.Color))
                {
                    _symbol = (owner._slot, item.Color);
                    _icon.Child = Icon(owner._slot, item.Color);
                }
                UpdateSelection();
            };
            Click += (_, _) =>
            {
                if (DataContext is not Item item) return;
                if (!owner._removing) owner.TryOn(item);
                else if (item.File != null) owner.MarkSkin(item.File);
            };
        }

        public void UpdateSelection()
        {
            if (DataContext is not Item item) return;
            _check.IsVisible = _owner.IsSelected(item);
            BorderBrush = _check.IsVisible ? Accent.BrushFor("#EB404A") : TileBorder;
            Background = _check.IsVisible ? Accent.BrushFor("#421B22") : TileBackground;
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
        UpdateEquipButton();
    }

    private async void OnEquipSkin(object? sender, RoutedEventArgs e)
    {
        if (_avatar == null || !EquipSkin.IsEnabled) return;
        if (_slot != Slot.Skin) { EquipCosmetic(); return; }
        var avatar = _avatar;
        var account = _session;
        var folder = SkinFolder;
        var selected = _chosenSkin;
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
                : "Skin equipped for your Home preview.";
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

    private async void TryOn(Item item, int[]? imported = null)
    {
        var slot = _slot;
        var model = Doll.Model;
        if (slot is Slot.Back or Slot.Cape) _capeRequest?.Cancel();
        if (slot == Slot.Skin)
        {
            try
            {
                model.Skin = imported ?? (item.File != null ? ReadSkin(item.File).Pixels :
                    item.Source == "Minecraft profile" ? _avatar!.Model.Skin : SkinTexture.Fallback);
                SetArms(_avatar != null && model.Skin.AsSpan().SequenceEqual(_avatar.Model.Skin) ? _avatar.Model.Slim :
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
        UpdateSelection();
        ShowInventoryNotice();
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

    private static (byte[] Png, int[] Pixels) ReadSkin(string path)
    {
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException();
        var png = File.ReadAllBytes(path);
        if (png.Length > 1024 * 1024) throw new InvalidDataException();
        return (png, SkinTexture.Decode(png) ?? throw new InvalidDataException());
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
            var skin = ReadSkin(source);
            SaveSkin(Path.GetFileNameWithoutExtension(source), skin.Png, skin.Pixels);
        }
        catch (InvalidDataException) { Notice.Text = "Choose a 64×64 or 64×32 Minecraft skin PNG under 1 MB."; }
        catch (Exception) { Notice.Text = "Couldn’t import the PNG. Check file access and try again."; }
    }
}
