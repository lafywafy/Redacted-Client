using System;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Redacted_Client;

public partial class MainWindow
{
    private LocalFriends? _friends;
    private LocalFriends? _sampleFriends;
    private Button? _activeTab;

    private void ShowPage(Button tab)
    {
        _activeTab = tab;
        SocialTitle.Text = tab.Content?.ToString();
        FriendsBody.IsVisible = tab == FriendsTab;
        ChatsContent.IsVisible = tab == ChatsTab;
        Wardrobe.IsVisible = tab == WardrobeTab;
        ShopMessage.IsVisible = tab == ShopTab;
        var controls = HomeControls.Child;
        HomeControls.Child = null;
        PageControls.Child = controls;
        SocialPage.IsVisible = true;
        BackHome.Focus();
    }

    private void OpenShop(object? sender, RoutedEventArgs e) => ShowPage(ShopTab);

    private void OpenWardrobe(object? sender, RoutedEventArgs e)
    {
        ShowPage(WardrobeTab);
        Wardrobe.Open(SkinAccount, Avatar);
    }

    private void OpenChats(object? sender, RoutedEventArgs e)
    {
        ShowPage(ChatsTab);
        LoadChats();
    }

    private void OpenFriends(object? sender, RoutedEventArgs e)
    {
        // Move the existing editor so the list, draft and validation survive navigation.
        var editor = UpperPanel.Child;
        UpperPanel.Child = null;
        FriendsContent.Child = editor;
        ShowPage(FriendsTab);
    }

    private void CloseSocialPage(object? sender, RoutedEventArgs e)
    {
        if (FriendsContent.Child is { } editor)
        {
            FriendsContent.Child = null;
            UpperPanel.Child = editor;
        }
        var controls = PageControls.Child;
        PageControls.Child = null;
        HomeControls.Child = controls;
        SocialPage.IsVisible = false;
        if (Wardrobe.IsVisible) Wardrobe.ClosePreview();
        _activeTab?.Focus();
    }

    private void OnSocialKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        CloseSocialPage(sender, e);
        e.Handled = true;
    }

    private void SwitchFriends(MinecraftSession? session)
    {
        _sampleThreads.Clear();
        _chatDrafts.Clear();
        _chatName = null;
        ChatFriends.ItemsSource = null;
        ChatMessages.Children.Clear();
        ChatInput.Text = "";
        _friends = null;
        PlayerInput.Text = "";
        LocalRows.Children.Clear();
        LocalCount.Text = "";
        AddPlayerForm.IsVisible = false;
        LocalHint.Text = "Log in to see your launcher friends.";
        if (_sampleFriends == null && session == null)
        {
            if (ChatsContent.IsEffectivelyVisible) LoadChats();
            return;
        }
        try
        {
            _friends = _sampleFriends ?? new LocalFriends(session!.Id, session.Name);
            AddPlayerForm.IsVisible = true;
            RenderFriends();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LocalHint.Text = "Couldn’t read this account’s local friends file.";
        }
        if (ChatsContent.IsEffectivelyVisible) LoadChats();
    }

    private void OnPlayerKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        EditFriends();
    }

    private void OnAddPlayer(object? sender, RoutedEventArgs e) => EditFriends();

    private void EditFriends(string? remove = null)
    {
        if (_friends == null) return;
        try
        {
            if (remove != null)
            {
                _friends.Remove(remove);
                _sampleThreads.Remove(remove);
                _chatDrafts.Remove(remove);
            }
            else
            {
                if (_friends.Add(PlayerInput.Text ?? "") is { } error)
                {
                    LocalHint.Text = error;
                    return;
                }
                PlayerInput.Text = "";
                PlayerInput.Focus();
            }
            RenderFriends();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LocalHint.Text = "Couldn’t save changes on this computer.";
        }
    }

    private void RenderFriends()
    {
        if (_friends == null) return;
        LocalRows.Children.Clear();
        LocalCount.Text = _friends.Players.Count.ToString();
        LocalHint.Text = _friends.Players.Count == 0 ? "Add a username to get started." : "";
        foreach (var name in _friends.Players)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(label, name);
            row.Children.Add(label);
            var remove = new Button { Content = "×", Background = Brushes.Transparent,
                Foreground = Brush.Parse("#BCBCC6"), Padding = new Thickness(8, 3) };
            ToolTip.SetTip(remove, $"Remove {name}");
            Avalonia.Automation.AutomationProperties.SetName(remove, $"Remove {name}");
            remove.Click += (_, _) => EditFriends(name);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            LocalRows.Children.Add(row);
        }
    }
}
