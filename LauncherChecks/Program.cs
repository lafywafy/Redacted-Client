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
if (args is ["--memory", var version])
{
    PerformanceChecks.MeasureMemory(GameRelease.Choices.Single(r => r.Id == version));
    return;
}
if (args is ["--benchmark"])
{
    PerformanceChecks.Run();
    return;
}
if (ReleaseNews.Parse("[]").Length != 0) throw new Exception("Expected empty release feed.");
var news = ReleaseNews.Parse("""
    [
      {"tag_name":"v1","published_at":"2026-01-01T00:00:00Z"},
      {"tag_name":"draft","draft":true,"published_at":"2026-05-01T00:00:00Z"},
      {"tag_name":"v4","published_at":"2026-04-01T00:00:00Z","body":"## Changes\n- Improved startup"},
      {"tag_name":"v3","published_at":"2026-03-01T00:00:00Z","prerelease":true},
      {"tag_name":"v2","published_at":"2026-02-01T00:00:00Z"}
    ]
    """);
if (!news.Select(r => r.Tag).SequenceEqual(["v4", "v3", "v2"]) ||
    news[0].Summary() != "Improved startup" || !news[1].Preview)
    throw new Exception("Unexpected GitHub release ordering or summary.");
if (args.Contains("--check-join"))
{
    await VerifyJoin();
    return;

    static async Task VerifyJoin()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Redacted Client");
        foreach (var release in GameRelease.Choices)
        {
            var path = new CmlLib.Core.MinecraftPath(Path.Combine(root, "instances", release.Id));
            var parameters = CmlLib.Core.MinecraftLauncherParameters.CreateDefault(path);
            parameters.VersionLoader = new LocalJsonVersionLoader(path);
            var launcher = new CmlLib.Core.MinecraftLauncher(parameters);
            foreach (var address in new string?[] { null, "hypixel.net", "[::1]:25570" })
            {
                var server = address == null ? null : JavaServer.Parse(address, "")!;
                var options = new CmlLib.Core.ProcessBuilder.MLaunchOption
                {
                    Session = new CmlLib.Core.Auth.MSession { Username = "Fixture", UUID = Guid.NewGuid().ToString("N"), AccessToken = "fixture", UserType = "msa" },
                    JavaPath = "javaw.exe"
                };
                MainWindow.SetJoinTarget(options, release, server);
                using var process = await launcher.BuildProcessAsync(release.Id, options, default);
                var arguments = process.StartInfo.ArgumentList.ToList();
                if (arguments.Count == 0)
                    arguments = process.StartInfo.Arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Select(arg => arg.Trim('"')).ToList();
                bool Has(string key, string value)
                {
                    int index = arguments.IndexOf(key);
                    return index >= 0 && arguments.ElementAtOrDefault(index + 1) == value;
                }
                if (server == null)
                {
                    if (arguments.Any(arg => arg is "--server" or "--port" or "--quickPlayMultiplayer"))
                        throw new Exception($"Standalone launch for {release.Id} included a server.");
                    continue;
                }
                bool valid = release.Id == "1.8"
                    ? Has("--server", server.Host) && (Has("--port", server.Port.ToString()) ||
                        (server.Port == 25565 && !arguments.Contains("--port")))
                    : Has("--quickPlayMultiplayer", server.Address);
                if (!valid) throw new Exception($"Incorrect server arguments for {release.Id} and {address}");
                Console.WriteLine($"{release.Id} launch target verified: {address}");
            }
        }
    }
}
static void WaitForServers(MainWindow window)
{
    var started = System.Diagnostics.Stopwatch.StartNew();
    while (!window.ServersReady.IsCompleted)
    {
        if (started.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException("Server startup timed out.");
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(1);
    }
    window.ServersReady.GetAwaiter().GetResult();
}
if (args.Contains("--sync-installed"))
{
    var live = new MainWindow(null) { Width = 1000, Height = 600 };
    live.Show();
    WaitForServers(live);
    Dispatcher.UIThread.RunJobs();
    live.UpdateLayout();
    var rows = live.FindControl<ItemsControl>("ServerRows")!;
    var hint = live.FindControl<TextBlock>("ServerHint")!;
    Console.WriteLine($"{rows.ItemCount} servers. {hint.Text}");
    using var page = new RenderTargetBitmap(new PixelSize(1000, 600));
    page.Render(live);
    page.Save(Path.Combine(AppContext.BaseDirectory, "servers.png"), new PngBitmapEncoderOptions());
    live.Close();
    return;
}
var skinRoot = Directory.CreateTempSubdirectory("RedactedSkinCheck-");
var testList = new ServerStore(Path.Combine(skinRoot.FullName, "servers.json"));
testList.Add(JavaServer.Parse("127.0.0.1:25579", "Example")!);
var instanceFiles = GameRelease.Choices.Select(version =>
    Path.Combine(Directory.CreateDirectory(Path.Combine(skinRoot.FullName, "instances", version.Id)).FullName, "servers.dat")).ToArray();
var window = new MainWindow(skinRoot.FullName) { Width = 1000, Height = 600 };
if (window.Icon is null) throw new Exception("Missing window and tray icon.");
window.Show();
WaitForServers(window);
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
if (!window.Animating) throw new Exception("Home animations should start enabled.");
var forest = window.GetVisualDescendants().OfType<DuskForest>().Single();
if (forest.IsHitTestVisible) throw new Exception("Background intercepts input.");
byte[] CaptureForest()
{
    using var image = new RenderTargetBitmap(new PixelSize(1000, 544));
    image.Render(forest);
    using var bytes = new MemoryStream();
    image.Save(bytes, new PngBitmapEncoderOptions());
    return bytes.ToArray();
}
var initialForest = CaptureForest();
bool BlueSky()
{
    using var sky = SkiaSharp.SKBitmap.Decode(CaptureForest());
    int balance = 0;
    for (int x = 770; x < 830; x++)
    {
        var pixel = sky.GetPixel(x, 12);
        balance += pixel.Blue - pixel.Red;
    }
    return balance > 0;
}
using (var scene = SkiaSharp.SKBitmap.Decode(initialForest))
{
    var moon = scene.GetPixel(712, 91);
    var trees = scene.GetPixel(712, 380);
    if (moon.Red < 220 || moon.Blue < 200 || trees.Red >= moon.Red - 50)
        throw new Exception("Expected a bright square moon above the forest.");
}
T Find<T>(string name) where T : Control => window.FindControl<T>(name)!;
void ClickButton(string name)
{
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
    var button = Find<Button>(name);
    var center = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
    window.MouseDown(center, MouseButton.Left);
    window.MouseUp(center, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
}
var detailPage = Find<Border>("DetailPage");
var testServer = JavaServer.Parse("play.example.org:25579", "Example")!;
var joinsRequested = new List<JavaServer>();
var serverRows = Find<ItemsControl>("ServerRows");
MainWindow.ServerRow RowAt(int index) => serverRows.ContainerFromIndex(index)!.GetVisualDescendants().OfType<MainWindow.ServerRow>().Single();
var savedRow = RowAt(0);
var originalFiles = instanceFiles.Select(File.ReadAllBytes).ToArray();
Button PromptButton(string text) => savedRow.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == text);
Activate(savedRow.Remove);
PreviewPage("remove-server");
Activate(PromptButton("Cancel"));
Activate(savedRow.Remove);
window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
testList.Load();
if (!savedRow.Remove.IsEffectivelyVisible || testList.Entries.Count != 1 ||
    instanceFiles.Where((path, i) => !File.ReadAllBytes(path).SequenceEqual(originalFiles[i])).Any())
    throw new Exception("Dismissing removal changed a server list.");
Activate(savedRow.Remove);
Activate(PromptButton("Remove"));
ClickButton("RefreshServers");
testList.Load();
if (serverRows.ItemCount != 0 || testList.Entries.Count != 0 ||
    instanceFiles.Any(path => ((fNbt.NbtList)new fNbt.NbtFile(path).RootTag.Get("servers")!).Count != 0))
    throw new Exception("Confirmed server removal failed.");
Console.WriteLine("Server Cancel, Escape, and removal across both instances passed.");
var emptyList = File.ReadAllBytes(instanceFiles[0]);
File.WriteAllBytes(instanceFiles[0], originalFiles[0]);
ClickButton("RefreshServers");
if (serverRows.ItemCount != 1) throw new Exception("Instance addition missing from sidebar.");
File.WriteAllBytes(instanceFiles[1], emptyList);
ClickButton("RefreshServers");
if (serverRows.ItemCount != 0) throw new Exception("Deleted server still visible.");
using (var serverRow = new MainWindow.ServerRow(testServer, joinsRequested.Add))
{
    serverRows.Items.Add(serverRow);
    window.UpdateLayout();
    using (var iconStream = typeof(PlayerModel).Assembly.GetManifestResourceStream("fallback.png")!)
    using (var iconBytes = new MemoryStream())
    {
        iconStream.CopyTo(iconBytes);
        serverRow.UpdateStatus(new ServerStatus("Test", "1 online", iconBytes.ToArray()));
        var image = serverRow.GetVisualDescendants().OfType<Image>().Single();
        var firstIcon = image.Source;
        serverRow.UpdateStatus(new ServerStatus("Test", "2 online", iconBytes.ToArray()));
        if (firstIcon == null || firstIcon != image.Source || serverRow.Status.Text != "2 online")
            throw new Exception("Identical server icon was decoded again or status did not update.");
        serverRow.UpdateStatus(new ServerStatus("Test", "Online", null));
        if (image.Source != null) throw new Exception("Stale server icon.");
    }
    window.UpdateLayout();
    var joinPoint = serverRow.TranslatePoint(new Point(18, 15), window)!.Value;
    void ClickAt(Point location)
    {
        window.MouseDown(location, MouseButton.Left);
        window.MouseUp(location, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
    ClickAt(joinPoint);
    if (joinsRequested.Count != 0) throw new Exception("Single click started a game.");
    ClickAt(joinPoint);
    if (!joinsRequested.SequenceEqual([testServer])) throw new Exception("Server double-click failed.");
    var removePoint = serverRow.Remove.TranslatePoint(new Rect(serverRow.Remove.Bounds.Size).Center, window)!.Value;
    ClickAt(removePoint);
    ClickAt(removePoint);
    if (joinsRequested.Count != 1) throw new Exception("Remove triggered a join.");
    serverRows.Items.Remove(serverRow);
    Console.WriteLine("Server double-click and separate remove action passed.");
}
// Exercise the real row template with local responses, without contacting any hosts.
for (int i = 0; i < 100; i++)
    serverRows.Items.Add(new MainWindow.ServerEntry(testServer with { Name = $"Example {i}" })
        { LastStatus = new ServerStatus("Test", $"{i} online", null) });
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
if (serverRows.GetRealizedContainers().Count() >= 25 || RowAt(0).Status.Text != "0 online")
    throw new Exception("Server list eagerly created off-screen rows or lost the initial status.");
serverRows.ScrollIntoView(99);
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
if (RowAt(99).Status.Text != "99 online" || serverRows.GetRealizedContainers().Count() >= 25 ||
    serverRows.Items.OfType<MainWindow.ServerEntry>().Count(s => s.VisibleRow != null) >= 25)
    throw new Exception("Server list did not restore the correct status after scrolling.");
serverRows.ScrollIntoView(0);
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
if (RowAt(0).Status.Text != "0 online" || !RowAt(0).Remove.IsVisible)
    throw new Exception("Returning to the first server did not restore its actions and status.");
serverRows.Items.Clear();
Console.WriteLine("Large server list and off-screen status checks passed.");
foreach (int width in new[] { 800, 1280, 1000 })
{
    window.Width = width;
    Dispatcher.UIThread.RunJobs();
    window.UpdateLayout();
    var first = Find<Button>("WardrobeTab");
    var last = Find<Button>("ShopTab");
    double left = first.TranslatePoint(default, window)!.Value.X;
    double right = last.TranslatePoint(new Point(last.Bounds.Width, 0), window)!.Value.X;
    if (Math.Abs((left + right) / 2 - window.ClientSize.Width / 2) > 1 ||
        right >= Find<Button>("LoginButton").TranslatePoint(default, window)!.Value.X)
        throw new Exception($"Navigation alignment failed at {width}.");
}
var sidebar = Find<Border>("ServerPanel");
{
    var side = Find<Grid>("RightSidebar");
    if (Math.Abs(Find<Border>("LeftSidebar").Bounds.Height - side.Bounds.Height) > 1)
        throw new Exception("Left sidebar should span the full height of the right sidebar.");
    var upper = side.Children[0].Bounds;
    var lower = side.Children[1].Bounds;
    if (Math.Abs(upper.Height - lower.Height) > 1 || Math.Abs(lower.Top - upper.Bottom - 16) > 1)
        throw new Exception("Expected two equal sidebar panels with a 16px gap.");
}
var editor = sidebar.Child;
void PreviewPage(string name)
{
    if (!args.Contains("--preview")) return;
    using var page = new RenderTargetBitmap(new PixelSize(1000, 600));
    page.Render(window);
    page.Save(Path.Combine(AppContext.BaseDirectory, name + ".png"), new PngBitmapEncoderOptions());
}
ClickButton("ShopTab");
var message = Find<TextBlock>("ShopMessage");
var middle = message.TranslatePoint(new Rect(message.Bounds.Size).Center, window)!.Value;
if (!message.IsEffectivelyVisible || message.Text != "Come back later" || !Find<Border>("ShopBar").IsEffectivelyVisible
    || detailPage.Bounds != new Rect(14, 70, 972, 516) || Math.Abs(middle.X - 500) > 1 || Math.Abs(middle.Y - 328) > 1)
    throw new Exception("Shop layout failed.");
PreviewPage("shop");
if (!Find<Button>("CloseWindow").IsEffectivelyVisible) throw new Exception("Missing Shop window controls.");
ClickButton("HomeTab");
if (detailPage.IsVisible || sidebar.Child != editor) throw new Exception("Shop navigation failed.");
ClickButton("WardrobeTab");
if (message.IsEffectivelyVisible) throw new Exception("Shop message remained visible after leaving Shop.");
var wardrobe = Find<WardrobeView>("Wardrobe");
var font = Find<PlayerNameTag>("PlayerName").GameFont;
if (font != wardrobe.FindControl<PlayerNameTag>("TagName")!.GameFont)
    throw new Exception("Home and Wardrobe are using different fonts.");
if (font != null && (font.Get('i')?.Width >= font.Get('W')?.Width || font.Get('_') == null))
    throw new Exception("Incorrect game font metrics.");
Console.WriteLine($"Nametag font: {font?.Source ?? "built-in fallback"}");
if (!wardrobe.IsEffectivelyVisible || !Find<Border>("WardrobeBar").IsEffectivelyVisible ||
    detailPage.Bounds != new Rect(14, 70, 972, 516)) throw new Exception("Wardrobe navigation failed.");
var categories = wardrobe.FindControl<StackPanel>("Categories")!;
var items = wardrobe.FindControl<ItemsControl>("Items")!;
Button TileAt(int index) => items.ContainerFromIndex(index)!.GetVisualDescendants().OfType<Button>().Single();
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
if (categories.Children.Count != 7 || items.ItemCount == 0) throw new Exception("Wardrobe missing categories or skin.");
PreviewPage("skins");
var equip = wardrobe.FindControl<Button>("EquipSkin")!;
var home = Find<PlayerPreview>("Avatar");
foreach (int index in new[] { 0, 1, 2, 4, 5 })
{
    Activate(categories.Children[index]);
    if (items.ItemCount != 0 || equip.IsEnabled || !equip.IsEffectivelyVisible)
        throw new Exception($"Unexpected starter items or equip state for slot {index}");
}
Activate(categories.Children[3]);
if (items.ItemCount != 3) throw new Exception("Missing starter capes.");
var firstTile = TileAt(0);
Activate(firstTile);
if (TileAt(0) != firstTile) throw new Exception("Preview rebuilt the inventory.");
var mantle = doll.Model.Cape?.ToArray() ?? throw new Exception("Missing cape preview.");
if (home.Model.Cape != null) throw new Exception("Preview leaked to Home.");
Activate(equip);
if (home.Model.Cape == null || !home.Model.Cape.SequenceEqual(mantle)) throw new Exception("Cape equip failed.");
Activate(equip);
if (home.Model.Cape != null || doll.Model.Cape != null) throw new Exception("Cape removal failed.");
Activate(TileAt(0));
Activate(equip);
PreviewPage("wardrobe");
var glacier = TileAt(1).DataContext;
filter.Text = "glacier";
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
if (items.ItemCount != 1 || !ReferenceEquals(TileAt(0).DataContext, glacier)) throw new Exception("Cosmetic search failed.");
Activate(TileAt(0));
if (doll.Model.Cape == null || doll.Model.Cape.SequenceEqual(mantle) ||
    home.Model.Cape == null || !home.Model.Cape.SequenceEqual(mantle))
    throw new Exception("Trying on another cape changed the saved outfit.");
Activate(categories.Children[6]);
if (!wardrobe.FindControl<Button>("ImportButton")!.IsEffectivelyVisible || equip.IsEnabled ||
    equip.Content as string != "Equipped") throw new Exception("Incorrect initial skin state.");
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
Activate(TileAt(1));
wardrobe.FindControl<CheckBox>("Slim")!.IsChecked = true;
Activate(wardrobe.FindControl<Button>("EquipSkin")!);
if (Find<PlayerPreview>("Avatar").Equipped?.Name != "Fixture" || !Find<PlayerPreview>("Avatar").Model.Slim)
    throw new Exception("Home did not update after equipping.");
if (EquippedSkin.Load(wardrobe.FolderFor(Guid.NewGuid())) != null) throw new Exception("Skin leaked across accounts.");
if (equip.IsEnabled || equip.Content as string != "Equipped") throw new Exception("Equipped state did not update.");
var spareSkin = Path.Combine(folder, "Spare.png");
File.WriteAllBytes(spareSkin, sample.Png);
Activate(wardrobe.FindControl<Button>("TrashButton")!);
if (items.ItemCount != 1) throw new Exception("Default or equipped skin could be removed.");
Activate(TileAt(0));
Activate(wardrobe.FindControl<Button>("ConfirmDelete")!);
Activate(wardrobe.FindControl<Button>("CancelDelete")!);
if (!File.Exists(spareSkin)) throw new Exception("Cancelling deletion removed a skin.");
if (args.Contains("--preview")) PreviewPage("equip");
if (!ReferenceEquals(doll.Model.Pixels, home.Model.Pixels) || ReferenceEquals(doll.Model, home.Model))
    throw new Exception("Preview buffer or outfit isolation failed.");
var lastSkin = EquippedSkin.Capture("Last", new PlayerModel());
for (int i = 0; i < 80; i++)
    File.WriteAllBytes(Path.Combine(folder, $"Test{i:00}.png"), i == 79 ? lastSkin.Png : sample.Png);
Activate(categories.Children[6]);
if (items.ItemCount != 83 || items.GetRealizedContainers().Count() >= 20)
    throw new Exception("Off-screen wardrobe items consumed controls.");
items.ScrollIntoView(82);
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
Activate(TileAt(82));
if (!doll.Model.Skin.SequenceEqual(SkinTexture.Fallback) || !home.Model.Skin.SequenceEqual(testSkin.Skin))
    throw new Exception("A recycled button previewed the wrong skin or changed Home.");
filter.Text = "Test03";
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
if (items.ItemCount != 1) throw new Exception("Filtering a scrolled wardrobe failed.");
Activate(TileAt(0));
if (!doll.Model.Skin.SequenceEqual(testSkin.Skin)) throw new Exception("Filtered preview did not update.");
Console.WriteLine("Large wardrobe, scrolling, filtering and shared render buffers passed.");
ClickButton("HomeTab");
if (items.ItemCount != 0) throw new Exception("Closing the wardrobe retained the inventory.");
Console.WriteLine("Wardrobe navigation, previews, local filtering and deletion cancellation passed.");
if (detailPage.IsVisible || sidebar.Child != editor) throw new Exception("Wardrobe lost the Home editor.");
if (Find<Button>("SettingsButton").Content is not PathIcon { IsEffectivelyVisible: true })
    throw new Exception("Missing settings icon.");
ClickButton("SettingsButton");
var ram = Find<Slider>("RamSlider");
var trayToggle = Find<ToggleSwitch>("TraySetting");
var gpu = Find<ToggleSwitch>("GpuSetting");
var pauseNews = Find<ToggleSwitch>("PauseNewsSetting");
var reduceMotion = Find<ToggleSwitch>("ReduceMotionSetting");
var searchDrives = Find<ToggleSwitch>("SearchAllDrivesSetting");
if (window.Animating || reduceMotion.IsChecked != false || searchDrives.IsChecked != false)
    throw new Exception("Settings should suspend animations and default performance toggles to off.");
if (pauseNews.IsChecked != false) throw new Exception("Release checks should start enabled.");
var runtimeTarget = Find<ComboBox>("JavaTarget");
if (gpu.IsChecked != true || runtimeTarget.ItemCount != GameRelease.Choices.Length)
    throw new Exception("Missing default GPU preference or runtime choices.");
if (GameGpuPreference.WithGpu("Other=1;GpuPreference=1;", true) != "Other=1;GpuPreference=2;" ||
    GameGpuPreference.WithGpu(null, false) != "GpuPreference=1;")
    throw new Exception("Incorrect Windows GPU selection.");
if (!ram.IsEffectivelyVisible || ram.Value != 2 || trayToggle.IsChecked != false ||
    Find<ToggleSwitch>("StartupSetting").IsChecked != false || window.CloseToTray)
    throw new Exception("Incorrect settings defaults.");
if (initialForest.SequenceEqual(CaptureForest())) throw new Exception("Forest particles did not move.");
Console.WriteLine("Forest rendering, motion and input transparency passed.");
PreviewPage("settings");
var colors = Find<StackPanel>("AccentChoices");
if (colors.Children.Count != 8 || colors.GetVisualAncestors().OfType<ScrollViewer>().Any())
    throw new Exception("Accent presets should stay outside the scrolling settings.");
var accentBrush = (Avalonia.Media.ISolidColorBrush)Find<Border>("HomeBar").Background!;
var originalAccent = accentBrush.Color;
Activate(colors.Children[5]);
var chosenAccent = accentBrush.Color;
if (chosenAccent == originalAccent || !BlueSky()) throw new Exception("Missing live accent preview.");
var advanced = Find<Expander>("AdvancedSettings");
advanced.IsExpanded = true;
window.UpdateLayout();
Dispatcher.UIThread.RunJobs();
if (!Find<TextBox>("BeforeInput").IsEffectivelyVisible)
    throw new Exception("Advanced launch settings did not open.");
advanced.IsExpanded = false;
window.UpdateLayout();
ram.Value = 1.5;
trayToggle.IsChecked = true;
gpu.IsChecked = false;
pauseNews.IsChecked = true;
runtimeTarget.SelectedIndex = 1;
if (gpu.IsChecked != false || ram.Value != 1.5) throw new Exception("Runtime change reset shared settings.");
Find<TextBox>("GameInput").Text = "--width 1280";
ClickButton("SaveSettingsButton");
if (Find<Grid>("SettingsOverlay").IsVisible)
    throw new Exception($"Settings did not save. {Find<TextBlock>("SettingsError").Text}");
if (!window.Animating) throw new Exception("Closing Settings should resume animations.");
var instanceButtons = Find<StackPanel>("InstanceList").Children;
if (instanceButtons.Count != 2 || !Find<Button>("GitHubButton").IsEffectivelyVisible)
    throw new Exception("Missing sidebar controls.");
foreach (var row in instanceButtons.Cast<Grid>())
{
    if (row.Children.Count != 2 || row.Children[1] is not Button { Content: PathIcon } ||
        !row.GetVisualDescendants().OfType<Image>().Any(image => image.Source != null))
        throw new Exception("Missing instance artwork or launch button.");
}
Activate(((Grid)instanceButtons[1]).Children[0]);
ClickButton("JavaShortcut");
if (runtimeTarget.SelectedIndex != 1 || Find<TextBlock>("JavaSummary").Text != "25")
    throw new Exception("Instance selection did not update Java settings.");
ClickButton("DiscardSettingsButton");
ClickButton("AdvancedShortcut");
if (!advanced.IsExpanded) throw new Exception("Advanced shortcut did not expand launch options.");
ClickButton("DiscardSettingsButton");
ClickButton("RamShortcut");
Activate(colors.Children[0]);
using (var redSky = SkiaSharp.SKBitmap.Decode(CaptureForest()))
{
    foreach (int start in new[] { 220, 770 })
    {
        int redness = 0;
        for (int x = start; x < start + 60; x++)
        {
            var pixel = redSky.GetPixel(x, 12);
            redness += pixel.Red - Math.Max(pixel.Green, pixel.Blue);
        }
        if (redness < 60 * 35) throw new Exception("Red preset should tint both horizons red.");
    }
}
ram.Value = 1;
trayToggle.IsChecked = false;
gpu.IsChecked = true;
reduceMotion.IsChecked = searchDrives.IsChecked = true;
ClickButton("DiscardSettingsButton");
ClickButton("SettingsButton");
if (!BlueSky() || accentBrush.Color != chosenAccent || ram.Value != 1.5 || trayToggle.IsChecked != true || gpu.IsChecked != false ||
    reduceMotion.IsChecked != false || searchDrives.IsChecked != false)
    throw new Exception("Cancel changed saved preferences.");
reduceMotion.IsChecked = searchDrives.IsChecked = true;
Activate(colors.Children[0]);
window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
Dispatcher.UIThread.RunJobs();
if (Find<Grid>("SettingsOverlay").IsVisible || !window.Animating || accentBrush.Color != chosenAccent)
    throw new Exception("Escape did not discard the preview.");
var savedOptions = new CmlLib.Core.ProcessBuilder.MLaunchOption();
var preferences = LauncherSettings.Load(Path.Combine(skinRoot.FullName, "settings.json"));
if (preferences.ReduceMotion || preferences.SearchAllDrives) throw new Exception("Dismissed settings persisted.");
if (!preferences.PauseNews) throw new Exception("Release pause did not persist.");
if (preferences.AccentName != "Blue") throw new Exception("Accent did not persist.");
if (preferences.PreferDiscreteGpu) throw new Exception("GPU opt-out did not persist.");
preferences.Apply(savedOptions);
if (savedOptions.MaximumRamMb != 1536 || savedOptions.ExtraGameArguments.Single().Values.Last() != "1280")
    throw new Exception("Saved launch options were not applied.");
if (args.Contains("--preview"))
{
    using var preview = new RenderTargetBitmap(new PixelSize(1000, 600));
    preview.Render(window);
    preview.Save(Path.Combine(AppContext.BaseDirectory, "preview.png"), new PngBitmapEncoderOptions());
}
if (window.FindControl<Button>("PlayButton") != null || window.FindControl<StackPanel>("VersionSelector") != null)
    throw new Exception("Unexpected Home launch controls.");
var tag = Find<PlayerNameTag>("PlayerName");
var center = home.TranslatePoint(new Rect(home.Bounds.Size).Center, window)!.Value;
if (!home.Idle || home.Focusable || home.IsHitTestVisible || Math.Abs(center.X - window.ClientSize.Width / 2) > 1 ||
    tag.TranslatePoint(default, window)!.Value.Y >= center.Y)
    throw new Exception("Home preview placement or interaction failed.");
var model = new PlayerModel();
model.Draw(-.43, 0);
var resting = model.Pixels.ToArray();
model.Draw(-.43, 1);
if (resting.SequenceEqual(model.Pixels)) throw new Exception("Idle pose did not change.");
void Call(string method, params object[] args) =>
    typeof(MainWindow).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, args);
Call("SetBusy", true);
Call("ShowProgress", "Installing example.jar", 42.8);
window.UpdateLayout();
if (!Find<Border>("InstallPanel").IsVisible || Find<TextBlock>("InstallPercent").Text != "42%"
    || Find<ProgressBar>("InstallBar").Value != 42.8 || Find<TextBlock>("InstallItem").Text != "Installing example.jar")
    throw new Exception("Incorrect progress display");
Call("SetBusy", false);
if (Find<Border>("InstallPanel").IsVisible) throw new Exception("Progress remained visible");
if (window.WindowDecorations != WindowDecorations.BorderOnly) throw new Exception("Native caption still enabled.");
ClickButton("MaximizeWindow");
if (window.WindowState != WindowState.FullScreen) throw new Exception("Fullscreen failed.");
ClickButton("MaximizeWindow");
if (window.WindowState != WindowState.Normal) throw new Exception("Restore failed.");
ClickButton("MinimizeWindow");
if (window.WindowState != WindowState.Minimized || window.Animating) throw new Exception("Minimize failed.");
window.WindowState = WindowState.Normal;
window.UpdateLayout();
window.Closing += window.HideToTray;
ClickButton("CloseWindow");
if (window.IsVisible || window.Animating) throw new Exception("Hide to tray failed.");
window.RestoreFromTray();
if (!window.IsVisible || !window.Animating) throw new Exception("Tray restore failed.");
window.Closing -= window.HideToTray;
ClickButton("SettingsButton");
if (reduceMotion.IsChecked != false || searchDrives.IsChecked != false)
    throw new Exception("Escape changed the next settings draft.");
searchDrives.BringIntoView();
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
PreviewPage("performance-settings");
Activate(reduceMotion);
Activate(searchDrives);
if (reduceMotion.IsChecked != true || searchDrives.IsChecked != true)
    throw new Exception($"Performance preferences could not be toggled. Motion {reduceMotion.IsChecked}, drives {searchDrives.IsChecked}.");
ClickButton("SaveSettingsButton");
var performance = LauncherSettings.Load(Path.Combine(skinRoot.FullName, "settings.json"));
if (window.Animating || !performance.ReduceMotion || !performance.SearchAllDrives)
    throw new Exception("Performance preferences did not apply on save.");
Console.WriteLine("Animation lifecycle, performance preferences, Cancel and Escape passed.");
window.Close();
Console.WriteLine("Custom window controls passed.");
var reopened = new MainWindow(skinRoot.FullName);
if (reopened.FindControl<TextBlock>("JavaSummary")!.Text != "25")
    throw new Exception("Selected instance did not persist.");
if (!reopened.CloseToTray) throw new Exception("Saved tray preference did not persist.");
reopened.Show();
WaitForServers(reopened);
if (reopened.Animating) throw new Exception("Reduce motion did not survive restart.");
var restored = reopened.FindControl<PlayerPreview>("Avatar")!;
if (!restored.Model.Skin.SequenceEqual(testSkin.Skin) || !restored.Model.Slim)
    throw new Exception("Saved skin did not reopen.");
if (restored.Model.Cape == null || !restored.Model.Cape.SequenceEqual(mantle))
    throw new Exception("Equipped cape did not survive launcher restart.");
Console.WriteLine("Cape preview, equip, removal and persistence passed.");
reopened.Close();
skinRoot.Delete(recursive: true);
Console.WriteLine("Equip, Home update, profile isolation and restart passed.");
Console.WriteLine("Settings icon, avatar alignment and launch progress passed.");

var scratch = Directory.CreateTempSubdirectory("RedactedInstallCheck-");
try
{
    var jar = Path.Combine(scratch.FullName, "font.jar");
    using (var archive = System.IO.Compression.ZipFile.Open(jar, System.IO.Compression.ZipArchiveMode.Create))
    using (var stream = archive.CreateEntry("assets/minecraft/textures/font/ascii.png").Open())
    using (var atlas = new SkiaSharp.SKBitmap(128, 128))
    {
        atlas.Erase(SkiaSharp.SKColors.White);
        using var encoded = atlas.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        encoded.SaveTo(stream);
    }
    var loaded = GameFont.Read(jar);
    if (loaded == null || GameFont.Read(jar) != loaded) throw new Exception("Unchanged game font was reloaded.");
    using (var archive = System.IO.Compression.ZipFile.Open(jar, System.IO.Compression.ZipArchiveMode.Update))
        archive.Comment = "Archive with a comment";
    if (GameFont.Read(jar)?.Get('W')?.Width != 8) throw new Exception("Font fallback for commented JAR failed.");
    var largeJar = Path.Combine(scratch.FullName, "many-entries.jar");
    using (var archive = System.IO.Compression.ZipFile.Open(largeJar, System.IO.Compression.ZipArchiveMode.Create))
    {
        archive.CreateEntry(new string('x', 640));
        for (int i = 0; i < 4000; i++) archive.CreateEntry($"unused/{i}");
        using var entry = archive.CreateEntry("assets/minecraft/textures/font/ascii.png",
            System.IO.Compression.CompressionLevel.NoCompression).Open();
        using var source = System.IO.Compression.ZipFile.OpenRead(jar);
        using var png = source.Entries[0].Open();
        png.CopyTo(entry);
    }
    long beforeRead = GC.GetAllocatedBytesForCurrentThread();
    var largeFont = GameFont.Read(largeJar);
    if (largeFont?.Get('W')?.Width != 8 || GC.GetAllocatedBytesForCurrentThread() - beforeRead > 512 * 1024)
        throw new Exception("Font lookup indexed the entire archive or missed the stored PNG.");
    File.WriteAllBytes(jar, [1, 2, 3]);
    if (GameFont.Read(jar) != null) throw new Exception("Cached game font outlived its archive.");
    Console.WriteLine("Game font reuse and invalidation passed.");
    foreach (var release in GameRelease.Choices)
    {
        var root = Path.Combine(scratch.FullName, release.Id);
        var runtime = Path.Combine(scratch.FullName, "runtime");
        try
        {
            JavaRuntime.Find(release.Java, runtime, new CancellationToken(true), searchAllDrives: true);
            throw new Exception("Java search ignored cancellation.");
        }
        catch (OperationCanceledException) { }
        var fresh = GameInstallation.CreateLauncher(root, runtime, false);
        if (fresh.VersionLoader is LocalJsonVersionLoader || !fresh.FileExtractors.OfType<JavaFileExtractor>().Any())
            throw new Exception("Missing game or Java installer.");
        var external = GameInstallation.CreateLauncher(root, runtime, true);
        if (external.FileExtractors.OfType<JavaFileExtractor>().Any()) throw new Exception("Redundant runtime download.");
    }
}
finally { scratch.Delete(recursive: true); }
Console.WriteLine("Fresh install and existing Java checks passed.");

using var http = new HttpClient(new FakeSkinService());
var session = new MinecraftSession("Test", Guid.NewGuid(), "fake-token", DateTimeOffset.UtcNow.AddHours(1), new(null, false, null));
var updated = sample.UploadAsync(session, default, http).GetAwaiter().GetResult();
if (updated.ProfileUrl != "https://textures.minecraft.net/texture/abc") throw new Exception("Upload failed.");
Console.WriteLine("Mock Minecraft skin upload passed.");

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
