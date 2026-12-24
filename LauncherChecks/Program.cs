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
if (args.Contains("--sync-installed"))
{
    var live = new MainWindow(null) { Width = 1000, Height = 600 };
    live.Show();
    Dispatcher.UIThread.RunJobs();
    live.UpdateLayout();
    var rows = live.FindControl<StackPanel>("ServerRows")!;
    var hint = live.FindControl<TextBlock>("ServerHint")!;
    Console.WriteLine($"{rows.Children.Count} servers. {hint.Text}");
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
window.Show();
Dispatcher.UIThread.RunJobs();
window.UpdateLayout();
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
var serverRows = Find<StackPanel>("ServerRows");
var savedRow = serverRows.Children.OfType<MainWindow.ServerRow>().Single();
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
if (serverRows.Children.Count != 0 || testList.Entries.Count != 0 ||
    instanceFiles.Any(path => ((fNbt.NbtList)new fNbt.NbtFile(path).RootTag.Get("servers")!).Count != 0))
    throw new Exception("Confirmed server removal failed.");
Console.WriteLine("Server Cancel, Escape, and removal across both instances passed.");
var emptyList = File.ReadAllBytes(instanceFiles[0]);
File.WriteAllBytes(instanceFiles[0], originalFiles[0]);
ClickButton("RefreshServers");
if (serverRows.Children.Count != 1) throw new Exception("Instance addition missing from sidebar.");
File.WriteAllBytes(instanceFiles[1], emptyList);
ClickButton("RefreshServers");
if (serverRows.Children.Count != 0) throw new Exception("Deleted server still visible.");
using (var serverRow = new MainWindow.ServerRow(testServer, joinsRequested.Add))
{
    serverRows.Children.Add(serverRow);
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
    serverRows.Children.Remove(serverRow);
    Console.WriteLine("Server double-click and separate remove action passed.");
}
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
if (!wardrobe.FindControl<Button>("FindSkin")!.IsEffectivelyVisible || equip.IsEnabled ||
    equip.Content as string != "Equipped") throw new Exception("Incorrect initial skin state.");
var catalog = MineSkin.Results("""
    {"skins":[
      {"name":"Fox","url":"http://textures.minecraft.net/texture/5ce3d0f1a7476920b30b4399b59bc0faf2f538886a854a38674cc8d51698d5d8"},
      {"name":null,"texture":"60911a028701ccac5672fee3266be7ae065ba81bcff62ad0c7994bb06b423d21"},
      {"texture":"../invalid"}
    ]}
    """).ToArray();
if (catalog.Length != 2 || catalog.Any(s => s.Texture.Scheme != "https" || s.Texture.Host != "textures.minecraft.net"))
    throw new Exception("Unexpected public skin results.");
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
if (equip.IsEnabled || equip.Content as string != "Equipped") throw new Exception("Equipped state did not update.");
var spareSkin = Path.Combine(folder, "Spare.png");
File.WriteAllBytes(spareSkin, sample.Png);
Activate(wardrobe.FindControl<Button>("TrashButton")!);
if (items.Children.Count != 1) throw new Exception("Default or equipped skin could be removed.");
Activate(items.Children[0]);
Activate(wardrobe.FindControl<Button>("ConfirmDelete")!);
Activate(wardrobe.FindControl<Button>("CancelDelete")!);
if (!File.Exists(spareSkin)) throw new Exception("Cancelling deletion removed a skin.");
if (args.Contains("--preview")) PreviewPage("equip");
ClickButton("HomeTab");
Console.WriteLine("Wardrobe navigation, previews, MineSkin parsing and deletion cancellation passed.");
if (detailPage.IsVisible || sidebar.Child != editor) throw new Exception("Wardrobe lost the Home editor.");
if (Find<Button>("SettingsButton").Content is not PathIcon { IsEffectivelyVisible: true })
    throw new Exception("Missing settings icon.");
ClickButton("SettingsButton");
var ram = Find<Slider>("RamSlider");
var trayToggle = Find<ToggleSwitch>("TraySetting");
var gpu = Find<ToggleSwitch>("GpuSetting");
var pauseNews = Find<ToggleSwitch>("PauseNewsSetting");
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
if (Find<Grid>("SettingsOverlay").IsVisible) throw new Exception("Settings did not save.");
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
ClickButton("DiscardSettingsButton");
ClickButton("SettingsButton");
if (!BlueSky() || accentBrush.Color != chosenAccent || ram.Value != 1.5 || trayToggle.IsChecked != true || gpu.IsChecked != false)
    throw new Exception("Cancel changed saved preferences.");
ClickButton("DiscardSettingsButton");
var savedOptions = new CmlLib.Core.ProcessBuilder.MLaunchOption();
var preferences = LauncherSettings.Load(Path.Combine(skinRoot.FullName, "settings.json"));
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
if (window.WindowState != WindowState.Minimized) throw new Exception("Minimize failed.");
window.WindowState = WindowState.Normal;
window.UpdateLayout();
window.Closing += window.HideToTray;
ClickButton("CloseWindow");
if (window.IsVisible) throw new Exception("Hide to tray failed.");
window.RestoreFromTray();
if (!window.IsVisible) throw new Exception("Tray restore failed.");
window.Closing -= window.HideToTray;
window.Close();
Console.WriteLine("Custom window controls passed.");
var reopened = new MainWindow(skinRoot.FullName);
if (reopened.FindControl<TextBlock>("JavaSummary")!.Text != "25")
    throw new Exception("Selected instance did not persist.");
if (!reopened.CloseToTray) throw new Exception("Saved tray preference did not persist.");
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
Console.WriteLine("Settings icon, avatar alignment and launch progress passed.");

var scratch = Directory.CreateTempSubdirectory("RedactedInstallCheck-");
try
{
    foreach (var release in GameRelease.Choices)
    {
        var root = Path.Combine(scratch.FullName, release.Id);
        var runtime = Path.Combine(scratch.FullName, "runtime");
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
