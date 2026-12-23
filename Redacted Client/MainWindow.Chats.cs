using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Redacted_Client;

internal sealed record Contact(string Name, IBrush Color)
{
    public string Initial => Name[..1].ToUpperInvariant();
}

public partial class MainWindow
{
    private sealed record Message(string Text, bool Mine, string Time);
    private readonly Dictionary<string, List<Message>> _sampleThreads = new();
    private readonly Dictionary<string, string> _chatDrafts = new();
    private string? _chatName;

    private void LoadChats()
    {
        string? selected = _chatName;
        string[] colors = ["#9D303B", "#386276", "#65467C", "#38665B", "#92512C"];
        var contacts = (_friends?.Players ?? []).Select((name, i) =>
            new Contact(name, Brush.Parse(colors[i % colors.Length]))).ToArray();
        ChatFriends.ItemsSource = contacts;
        NoChatFriends.IsVisible = contacts.Length == 0;
        NoChatFriends.Text = _friends == null ? "Log in from Home to see your friends." : "Add a friend in Friends.";
        ChatPrompt.Text = contacts.Length == 0 ? "No conversations yet" : "Choose a friend to open a conversation.";
        ChatFriends.SelectedItem = contacts.FirstOrDefault(c => c.Name == selected)
            ?? (_tester ? contacts.FirstOrDefault() : null);
        ShowConversation();
    }

    private void OnChatSelected(object? sender, SelectionChangedEventArgs e) => ShowConversation();

    private void ShowConversation()
    {
        if (_tester && _chatName != null) _chatDrafts[_chatName] = ChatInput.Text ?? "";
        _chatName = (ChatFriends.SelectedItem as Contact)?.Name;
        ChatMessages.Children.Clear();
        ChatThread.IsVisible = _chatName != null;
        ChatEmpty.IsVisible = _chatName == null;
        if (_chatName == null) return;
        ChatName.Text = _chatName;
        SampleComposer.IsVisible = _tester;
        NoMessages.IsVisible = !_tester;
        if (!_tester) return;
        ChatInput.Text = _chatDrafts.GetValueOrDefault(_chatName, "");
        if (!_sampleThreads.TryGetValue(_chatName, out var messages))
            _sampleThreads[_chatName] = messages = SampleConversation(_chatName);
        foreach (var message in messages) AddBubble(message);
        Dispatcher.UIThread.Post(ChatScroll.ScrollToEnd, DispatcherPriority.Loaded);
    }

    private static List<Message> SampleConversation(string name)
    {
        var (question, reply, followUp, answer) = name switch
        {
            "AshQuartz" => ("Still building that castle?", "Yeah, just finished the west tower!", "Need more stone bricks?", "Two stacks would be perfect."),
            "BirchByte" => ("Found a cherry grove!", "Send the coordinates?", "X 320, Z -680. There’s a village too.", "On my way."),
            "BlockBard" => ("Want to hear my note block song?", "Is it ready?", "Almost. Bring a lever.", "I’ve got one."),
            "CaveFinch" => ("I found a huge cave under spawn.", "Any diamonds?", "Six so far. Got a spare pick?", "I’ll bring two."),
            "CopperFox_7" => ("The roof turned green overnight.", "Did you wax the copper?", "I knew I forgot something.", "I have honeycomb!"),
            "EnderEcho" => ("Ready for the End?", "Just brewing slow falling.", "I packed the beds.", "Meet at the portal."),
            "FrostMint" => ("Ice boat race tonight?", "Same track?", "I added a shortcut under the bridge.", "You’re going down."),
            "GlowSquid42" => ("The signs look great!", "Did the glow ink work?", "Yep, even underwater.", "Perfect."),
            "LavaLoop" => ("Bring a bucket.", "Water or lava?", "Water. Definitely water.", "Uh oh. Coming!"),
            "MossyPebble" => ("Can I use the farm?", "Sure, what do you need?", "Just some carrots.", "Check the barrel by the gate."),
            "NightOwl_17" => ("Are you still on?", "One last build.", "You said that an hour ago.", "One more roof, I promise."),
            "PixelPine" => ("I finished the map art.", "Can I see?", "Look above the fireplace.", "That’s incredible!"),
            "QuartzKnight" => ("Duel in the arena?", "Best of three?", "No potions this time.", "Deal."),
            "RedstoneRook" => ("The sorter works!", "Even for the overflow chest?", "Yep. Try throwing in some dirt.", "Testing now."),
            "Sky" => ("Got spare rockets?", "How many?", "Enough to reach the mountains.", "Check your mailbox."),
            "TorchTrail" => ("Follow the torches.", "All the way down?", "Turn left by the mineshaft.", "Found you!"),
            _ => ($"Hey, it’s {name}!", "Welcome!", "Want to play later?", "Sure!")
        };
        return [new(question, false, "18:30"), new(reply, true, "18:31"),
            new(followUp, false, "18:32"), new(answer, true, "18:33")];
    }

    private void AddBubble(Message message)
    {
        var line = new StackPanel
        {
            HorizontalAlignment = message.Mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 390, Spacing = 3
        };
        line.Children.Add(new Border
        {
            Background = Brush.Parse(message.Mine ? "#A51F2A" : "#29292F"),
            CornerRadius = message.Mine ? new(12, 12, 3, 12) : new(12, 12, 12, 3),
            Padding = new Thickness(14, 9),
            Child = new TextBlock { Text = message.Text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White }
        });
        line.Children.Add(new TextBlock { Text = message.Time, FontSize = 11, Foreground = Brush.Parse("#A7A7B0"),
            HorizontalAlignment = line.HorizontalAlignment });
        ChatMessages.Children.Add(line);
    }

    private void OnChatKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SendSample(sender, e);
    }

    private void SendSample(object? sender, RoutedEventArgs e)
    {
        if (!_tester || _chatName == null || string.IsNullOrWhiteSpace(ChatInput.Text)) return;
        var message = new Message(ChatInput.Text.Trim(), true, DateTime.Now.ToString("HH:mm"));
        _sampleThreads[_chatName].Add(message);
        AddBubble(message);
        ChatInput.Text = "";
        ChatInput.Focus();
        Dispatcher.UIThread.Post(ChatScroll.ScrollToEnd, DispatcherPriority.Loaded);
    }
}
