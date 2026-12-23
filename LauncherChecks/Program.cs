using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Redacted_Client;
using CmlLib.Core.FileExtractors;
using CmlLib.Core.VersionLoader;

AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
{
    UseHeadlessDrawing = false
}).SetupWithoutStarting();
var skinRoot = Directory.CreateTempSubdirectory("RedactedSkinCheck-");
var window = new MainWindow(skinRoot.FullName) { Width = 1000, Height = 600 };
window.Show();
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
var lava = window.GetVisualDescendants().OfType<LavaBubbles>().Single();
if (lava.IsHitTestVisible) throw new Exception("Background intercepts input.");
byte[] CaptureBubbles()
{
    using var image = new RenderTargetBitmap(new PixelSize(1000, 544));
    image.Render(lava);
    using var bytes = new MemoryStream();
    image.Save(bytes, new PngBitmapEncoderOptions());
    return bytes.ToArray();
}
var initialBubbles = CaptureBubbles();
T Find<T>(string name) where T : Control => window.FindControl<T>(name)!;
void ClickButton(string name)
{
    var button = Find<Button>(name);
    var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
    window.MouseDown(center, MouseButton.Left);
    window.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
}
var friendsPage = Find<Border>("SocialPage");
foreach (int width in new[] { 800, 1280, 1000 })
{
    window.Width = width;
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
    var first = Find<Button>("FriendsTab");
    var last = Find<Button>("ShopTab");
    double left = first.TranslatePoint(default, window)!.Value.X;
    double right = last.TranslatePoint(new Point(last.Bounds.Width, 0), window)!.Value.X;
    if (Math.Abs((left + right) / 2 - window.ClientSize.Width / 2) > 1 ||
        right >= Find<Button>("LoginButton").TranslatePoint(default, window)!.Value.X)
        throw new Exception($"Navigation alignment failed at {width}.");
}
var sidebar = Find<Border>("UpperPanel");
var editor = sidebar.Child;
ClickButton("FriendsTab");
if (!friendsPage.IsVisible || friendsPage.Bounds != new Rect(14, 14, 972, 572)
    || Find<Border>("TopBar").IsVisible || Find<Border>("FriendsContent").Child != editor)
    throw new Exception($"Friends layout failed: {friendsPage.Bounds}");
if (args.Contains("--preview"))
{
    using var page = new RenderTargetBitmap(new PixelSize(1000, 600));
    page.Render(window);
    page.Save(Path.Combine(AppContext.BaseDirectory, "friends.png"), new PngBitmapEncoderOptions());
}
ClickButton("BackHome");
if (friendsPage.IsVisible || sidebar.Child != editor) throw new Exception("Home navigation failed.");
ClickButton("ChatsTab");
if (!Find<Grid>("ChatsContent").IsEffectivelyVisible || Find<TextBlock>("SocialTitle").Text != "Chats"
    || friendsPage.Bounds != new Rect(14, 14, 972, 572) || Find<Border>("TopBar").IsVisible)
    throw new Exception("Chats layout failed.");
void PreviewPage(string name)
{
    if (!args.Contains("--preview")) return;
    using var page = new RenderTargetBitmap(new PixelSize(1000, 600));
    page.Render(window);
    page.Save(Path.Combine(AppContext.BaseDirectory, name + ".png"), new PngBitmapEncoderOptions());
}
PreviewPage("chats");
ClickButton("BackHome");
ClickButton("ShopTab");
var message = Find<TextBlock>("ShopMessage");
var middle = message.TranslatePoint(new Rect(message.Bounds.Size).Center, window)!.Value;
if (!message.IsEffectivelyVisible || message.Text != "Come back later" || Find<TextBlock>("SocialTitle").Text != "Shop"
    || friendsPage.Bounds != new Rect(14, 14, 972, 572) || Math.Abs(middle.X - 500) > 1 || Math.Abs(middle.Y - 300) > 1)
    throw new Exception("Shop layout failed.");
PreviewPage("shop");
if (!Find<Button>("CloseWindow").IsEffectivelyVisible) throw new Exception("Missing Shop window controls.");
ClickButton("BackHome");
if (friendsPage.IsVisible || sidebar.Child != editor) throw new Exception("Shop navigation failed.");
ClickButton("WardrobeTab");
if (message.IsEffectivelyVisible) throw new Exception("Shop message remained visible after leaving Shop.");
var wardrobe = Find<WardrobeView>("Wardrobe");
var font = Find<PlayerNameTag>("PlayerName").GameFont;
if (font != wardrobe.FindControl<PlayerNameTag>("TagName")!.GameFont)
    throw new Exception("Home and Wardrobe are using different fonts.");
if (font != null && (font.Get('i')?.Width >= font.Get('W')?.Width || font.Get('_') == null))
    throw new Exception("Incorrect game font metrics.");
Console.WriteLine($"Nametag font: {font?.Source ?? "built-in fallback"}");
if (!wardrobe.IsEffectivelyVisible || Find<TextBlock>("SocialTitle").Text != "Wardrobe" ||
    friendsPage.Bounds != new Rect(14, 14, 972, 572)) throw new Exception("Wardrobe navigation failed.");
var categories = wardrobe.FindControl<StackPanel>("Categories")!;
var items = wardrobe.FindControl<StackPanel>("Items")!;
var doll = wardrobe.FindControl<PlayerPreview>("Doll")!;
var filter = wardrobe.FindControl<TextBox>("Filter")!;
void Activate(Control button)
{
    var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
    window.MouseDown(center, MouseButton.Left);
    window.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
}
if (categories.Children.Count != 7 || items.Children.Count == 0) throw new Exception("Wardrobe missing categories or skin.");
PreviewPage("skins");
var equip = wardrobe.FindControl<Button>("EquipSkin")!;
var home = Find<PlayerPreview>("Avatar");
foreach (int index in new[] { 0, 1, 2, 4, 5 })
{
    Activate(categories.Children[index]);
    if (items.Children.Count != 0 || equip.IsEnabled || !equip.IsEffectivelyVisible)
        throw new Exception($"Unexpected starter items or equip state for slot {index}");
}
Activate(categories.Children[3]);
if (items.Children.Count != 3) throw new Exception("Missing starter capes.");
Activate(items.Children[0]);
var mantle = doll.Model.Cape?.ToArray() ?? throw new Exception("Missing cape preview.");
if (home.Model.Cape != null) throw new Exception("Preview leaked to Home.");
Activate(equip);
if (home.Model.Cape == null || !home.Model.Cape.SequenceEqual(mantle)) throw new Exception("Cape equip failed.");
Activate(equip);
if (home.Model.Cape != null || doll.Model.Cape != null) throw new Exception("Cape removal failed.");
Activate(items.Children[0]);
Activate(equip);
PreviewPage("wardrobe");
filter.Text = "glacier";
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
if (items.Children.Count != 1) throw new Exception("Cosmetic search failed.");
Activate(items.Children[0]);
if (doll.Model.Cape == null || doll.Model.Cape.SequenceEqual(mantle) ||
    home.Model.Cape == null || !home.Model.Cape.SequenceEqual(mantle))
    throw new Exception("Trying on another cape changed the saved outfit.");
Activate(categories.Children[6]);
if (!wardrobe.FindControl<Button>("FindSkin")!.IsEffectivelyVisible ||
    WardrobeView.SkindexUrl("Blue Fox").AbsoluteUri != "https://www.minecraftskins.com/search/skin/blue-fox/1/")
    throw new Exception("Skindex search failed.");
if (!SkindexBrowser.Allowed(WardrobeView.SkindexUrl("Blue Fox").AbsoluteUri) ||
    SkindexBrowser.Allowed("https://minecraftskins.com.example.org/skin") ||
    SkindexBrowser.Allowed("file:///C:/test.png") || SkindexBrowser.Allowed("http://www.minecraftskins.com/"))
    throw new Exception("Unexpected Skindex navigation permissions.");
var before = doll.Model.Pixels.ToArray();
var origin = doll.TranslatePoint(new Rect(doll.Bounds.Size).Center, window)!.Value;
window.MouseDown(origin, MouseButton.Left);
window.MouseMove(origin + new Vector(65,0), RawInputModifiers.LeftMouseButton);
window.MouseUp(origin + new Vector(65,0), MouseButton.Left);
if (before.SequenceEqual(doll.Model.Pixels)) throw new Exception("Wardrobe rotation failed.");
var testSkin = new PlayerModel { Skin = Enumerable.Repeat(unchecked((int)0xff336699), 4096).ToArray(), Slim = true };
var sample = EquippedSkin.Capture("Fixture", testSkin);
var folder = wardrobe.FolderFor(null);
Directory.CreateDirectory(folder);
File.WriteAllBytes(Path.Combine(folder, "Fixture.png"), sample.Png);
Activate(categories.Children[6]);
Activate(items.Children[1]);
wardrobe.FindControl<CheckBox>("Slim")!.IsChecked = true;
Activate(wardrobe.FindControl<Button>("EquipSkin")!);
if (Find<PlayerPreview>("Avatar").Equipped?.Name != "Fixture" || !Find<PlayerPreview>("Avatar").Model.Slim)
    throw new Exception("Home did not update after equipping.");
if (EquippedSkin.Load(wardrobe.FolderFor(Guid.NewGuid())) != null) throw new Exception("Skin leaked across accounts.");
if (args.Contains("--preview")) PreviewPage("equip");
ClickButton("BackHome");
Console.WriteLine("Wardrobe navigation, categories, filtering, preview, rotation and search URL passed.");
if (friendsPage.IsVisible || sidebar.Child != editor) throw new Exception("Chats lost the Home editor.");
var form = Find<Grid>("AddPlayerForm");
var draft = Find<TextBox>("PlayerInput");
form.IsVisible = true;
draft.Text = "DraftName";
ClickButton("FriendsTab");
if (!draft.IsEffectivelyVisible || draft.Text != "DraftName" || draft.Bounds.Width < 300)
    throw new Exception("Friends editor didn't expand or preserve the draft.");
draft.Focus();
window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
if (friendsPage.IsVisible || sidebar.Child != editor || draft.Text != "DraftName")
    throw new Exception("Friends escape failed.");
form.IsVisible = false;
draft.Text = "";
Console.WriteLine("Friends page margins, editor reuse and Home navigation passed.");
var r = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "R");
var point = r.TranslatePoint(new Rect(r.Bounds.Size).Center, window)!.Value;
var badge = Find<TextBlock>("TesterBadge");
for (int i = 1; i <= 20; i++)
{
    window.MouseDown(point, MouseButton.Left);
    window.MouseUp(point, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
    if (badge.IsVisible != (i >= 10 && i < 20)) throw new Exception($"Toggle failed at {i}");
    if (i == 10)
    {
        ClickButton("FriendsTab");
        var rows = Find<StackPanel>("LocalRows");
        if (!rows.IsEffectivelyVisible || rows.Children.Count != 16 || Find<Grid>("ChatsContent").IsEffectivelyVisible)
            throw new Exception("Tester friends missing.");
        PreviewPage("tester-friends");
        if (Find<Button>("FriendsLogin").IsEffectivelyVisible) throw new Exception("Tester login prompt visible.");
        draft.Text = "SampleEdit";
        draft.Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        if (rows.Children.Count != 17) throw new Exception("Sample add failed.");
        ClickButton("BackHome");
        ClickButton("ChatsTab");
        var contacts = Find<ListBox>("ChatFriends");
        var messages = Find<StackPanel>("ChatMessages");
        if (contacts.ItemCount != 17 || messages.Children.Count != 4) throw new Exception("Missing sample conversations");
        PreviewPage("tester-chats");
        var input = Find<TextBox>("ChatInput");
        input.Text = "Testing";
        input.Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        if (messages.Children.Count != 5) throw new Exception("Sample reply failed.");
        var second = contacts.ContainerFromIndex(1)!;
        var pos = second.TranslatePoint(new Rect(second.Bounds.Size).Center, window)!.Value;
        window.MouseDown(pos, MouseButton.Left);
        window.MouseUp(pos, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        if (Find<TextBlock>("ChatName").Text != "BirchByte" || messages.Children.Count != 4)
            throw new Exception("Selecting another conversation failed.");
        contacts.SelectedIndex = 0;
        if (messages.Children.Count != 5) throw new Exception("Reply did not persist.");
        ClickButton("BackHome");
    }
}
if (form.IsVisible || Find<StackPanel>("LocalRows").Children.Count != 0)
    throw new Exception("Sample friends leaked into normal mode.");
Console.WriteLine("Chats layout and temporary tester friends passed.");
ClickButton("FriendsTab");
if (!Find<Button>("FriendsLogin").IsEffectivelyVisible || Find<StackPanel>("ChatMessages").Children.Count != 0)
    throw new Exception("Normal login or chat reset failed.");
ClickButton("BackHome");
var status = Find<TextBlock>("LaunchStatus");
if (status.Text != "Normal mode enabled") throw new Exception("Missing normal mode message.");
var elapsed = System.Diagnostics.Stopwatch.StartNew();
var frame = new DispatcherFrame();
status.PropertyChanged += (_, e) =>
{
    if (e.Property == TextBlock.TextProperty && status.Text == "") frame.Continue = false;
};
_ = Task.Delay(5000).ContinueWith(_ => Dispatcher.UIThread.Post(() => frame.Continue = false));
Dispatcher.UIThread.PushFrame(frame);
if (status.Text != "" || elapsed.ElapsedMilliseconds < 2700) throw new Exception($"Notice timeout failed at {elapsed.ElapsedMilliseconds}ms: {status.Text}");
Console.WriteLine($"Mode message cleared after {elapsed.ElapsedMilliseconds}ms.");
if (initialBubbles.SequenceEqual(CaptureBubbles())) throw new Exception("Bubbles did not move.");
Console.WriteLine("Background motion and input transparency passed.");
if (args.Contains("--preview"))
{
    using var preview = new RenderTargetBitmap(new PixelSize(1000, 600));
    preview.Render(window);
    preview.Save(Path.Combine(AppContext.BaseDirectory, "preview.png"), new PngBitmapEncoderOptions());
}
var play = Find<Button>("PlayButton");
if (play.TranslatePoint(default, window)!.Value.Y < 440) throw new Exception("Play is not bottom aligned.");
void Call(string method, params object[] args) =>
    typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);
Call("SetBusy", true);
Call("ShowProgress", "Installing example.jar", 42.8);
window.UpdateLayout();
if (play.IsVisible || !Find<Border>("InstallPanel").IsVisible || Find<TextBlock>("InstallPercent").Text != "42%"
    || Find<ProgressBar>("InstallBar").Value != 42.8 || Find<TextBlock>("InstallItem").Text != "Installing example.jar")
    throw new Exception("Incorrect progress display");
Call("SetBusy", false);
if (!play.IsVisible || Find<Border>("InstallPanel").IsVisible) throw new Exception("Play did not return");
if (window.WindowDecorations != WindowDecorations.BorderOnly) throw new Exception("Native caption still enabled.");
ClickButton("MaximizeWindow");
if (window.WindowState != WindowState.Maximized) throw new Exception("Maximize failed.");
ClickButton("MaximizeWindow");
if (window.WindowState != WindowState.Normal) throw new Exception("Restore failed.");
ClickButton("MinimizeWindow");
if (window.WindowState != WindowState.Minimized) throw new Exception("Minimize failed.");
window.WindowState = WindowState.Normal;
window.UpdateLayout();
ClickButton("CloseWindow");
if (window.IsVisible) throw new Exception("Close failed.");
Console.WriteLine("Custom window controls passed.");
var reopened = new MainWindow(skinRoot.FullName);
reopened.Show();
var restored = reopened.FindControl<PlayerPreview>("Avatar")!;
if (!restored.Model.Skin.SequenceEqual(testSkin.Skin) || !restored.Model.Slim)
    throw new Exception("Saved skin did not reopen.");
if (restored.Model.Cape == null || !restored.Model.Cape.SequenceEqual(mantle))
    throw new Exception("Equipped cape did not survive launcher restart.");
Console.WriteLine("Cape preview, equip, removal and persistence passed.");
reopened.Close();
skinRoot.Delete(recursive: true);
Console.WriteLine("Equip, Home update, profile isolation and restart passed.");
Console.WriteLine("Both ten-click toggles, Play alignment, progress display and button restoration passed.");

var scratch = Directory.CreateTempSubdirectory("RedactedInstallCheck-");
try
{
    foreach (var release in GameRelease.Choices)
    {
        var root = Path.Combine(scratch.FullName, release.Id);
        var install = new GameInstallation(root, Path.Combine(scratch.FullName, "runtime"), release.Id);
        if (install.IsReady()) throw new Exception("Missing game treated as installed.");
        var fresh = install.CreateLauncher(false, false);
        if (fresh.VersionLoader is LocalJsonVersionLoader || !fresh.FileExtractors.OfType<JavaFileExtractor>().Any())
            throw new Exception("Missing game or Java installer.");
        var external = install.CreateLauncher(false, true);
        if (external.FileExtractors.OfType<JavaFileExtractor>().Any()) throw new Exception("Redundant runtime download.");
        install.Begin();
        var files = Directory.CreateDirectory(Path.Combine(root, "versions", release.Id));
        var prefix = Path.Combine(files.FullName, release.Id);
        File.WriteAllText(prefix + ".json", """
            {"downloads":{"client":{"size":4}},"assetIndex":{"id":"fixture"},"libraries":[]}
            """);
        File.WriteAllBytes(prefix + ".jar", [0,1,2,3]);
        var indexes = Directory.CreateDirectory(Path.Combine(root, "assets", "indexes"));
        File.WriteAllText(Path.Combine(indexes.FullName, "fixture.json"), "{}");
        if (install.IsReady()) throw new Exception("Interrupted install treated as complete.");
        install.Complete();
        string options = Path.Combine(root, "options.txt");
        File.WriteAllText(options, "music:0.5\nresourcePacks:[\"Original.zip\"]\n");
        foreach (bool slim in new[] { true, false })
        {
            TesterSkinPack.Configure(root, release.Id, sample with { Slim = slim });
            using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(root, "resourcepacks", "Redacted-Tester-Skin.zip"));
            var png = zip.Entries.Single(e => e.FullName.EndsWith(".png"));
            if (png.Length != sample.Png.Length || !File.ReadAllText(options).Contains("Original.zip"))
                throw new Exception("Skin pack did not preserve existing packs.");
            var uuid = TesterSkinPack.TesterId(slim);
            int hash = Enumerable.Range(0,4).Aggregate(0,(h,n) => h ^ Convert.ToInt32(uuid.Substring(n*8,8),16));
            if (hash % 18 != (slim ? 1 : 10)) throw new Exception("Unexpected default skin index.");
        }
        TesterSkinPack.Configure(root, release.Id, null);
        if (File.ReadAllLines(options)[1] != "resourcePacks:[\"Original.zip\"]") throw new Exception("Pack cleanup failed.");
        if (!install.IsReady() || install.CreateLauncher(true, true).VersionLoader is not LocalJsonVersionLoader)
            throw new Exception("Complete game should support local launch.");
        File.WriteAllBytes(prefix + ".jar", [0]);
        if (install.IsReady()) throw new Exception("Truncated client treated as complete.");
    }
}
finally { scratch.Delete(recursive: true); }
Console.WriteLine("Fresh install, existing Java, interruption, offline and incomplete game checks passed.");

using var http = new HttpClient(new FakeSkinService());
var session = new MinecraftSession("Test", Guid.NewGuid(), "fake-token", DateTimeOffset.UtcNow.AddHours(1), new(null, false, null));
var updated = sample.UploadAsync(session, default, http).GetAwaiter().GetResult();
if (updated.ProfileUrl != "https://textures.minecraft.net/texture/abc") throw new Exception("Upload failed.");
Console.WriteLine("Mock Minecraft skin upload and tester resource packs passed.");

sealed class FakeSkinService : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri?.AbsoluteUri != "https://api.minecraftservices.com/minecraft/profile/skins" ||
            request.Method != HttpMethod.Post || request.Headers.Authorization?.ToString() != "Bearer fake-token" ||
            request.Content is not MultipartFormDataContent form ||
            form.First().ReadAsStringAsync(ct).Result != "slim" || form.Last().Headers.ContentType?.MediaType != "image/png")
            throw new Exception("Invalid skin upload.");
        return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent("""{"skins":[{"state":"ACTIVE","variant":"SLIM","url":"https://textures.minecraft.net/texture/abc"}]}""")
        });
    }
}
