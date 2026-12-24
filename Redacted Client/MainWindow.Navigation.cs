using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace Redacted_Client;

public partial class MainWindow
{
    private void ShowPage(Button tab)
    {
        if (Wardrobe.IsVisible && tab != WardrobeTab) Wardrobe.ClosePreview();
        HomeBar.IsVisible = tab == HomeTab;
        WardrobeBar.IsVisible = Wardrobe.IsVisible = tab == WardrobeTab;
        ShopBar.IsVisible = ShopMessage.IsVisible = tab == ShopTab;
        DetailPage.IsVisible = tab != HomeTab;
        tab.Focus();
    }

    private void OpenShop(object? sender, RoutedEventArgs e) => ShowPage(ShopTab);

    private void OpenWardrobe(object? sender, RoutedEventArgs e)
    {
        if (Wardrobe.IsVisible) return;
        ShowPage(WardrobeTab);
        Wardrobe.Open(_auth.Session, Avatar);
    }

    private void CloseDetailPage(object? sender, RoutedEventArgs e) => ShowPage(HomeTab);

    private void OnPageKey(object? sender, KeyEventArgs e)
    {
        if (!DetailPage.IsVisible || e.Key != Key.Escape) return;
        CloseDetailPage(sender, e);
        e.Handled = true;
    }

    private static (StackPanel Panel, Button Cancel) RemovalPrompt(string question, Action dismiss, Action confirm)
    {
        var panel = new StackPanel { Spacing = 4, Background = Brush.Parse("#352025"), Margin = new Thickness(0, 3) };
        panel.Children.Add(new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(5, 4, 5, 0), FontSize = 13 });
        var cancel = new Button { Content = "Cancel", Padding = new Thickness(6, 4), FontSize = 12 };
        var remove = new Button { Content = "Remove", Padding = new Thickness(6, 4), FontSize = 12,
            Background = Brush.Parse("#B51B20"), Foreground = Brushes.White };
        cancel.Click += (_, _) => dismiss();
        remove.Click += (_, _) => confirm();
        panel.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            dismiss();
        };
        panel.Children.Add(new WrapPanel { Orientation = Orientation.Horizontal,
            Margin = new Thickness(4), Children = { cancel, remove } });
        return (panel, cancel);
    }
}
