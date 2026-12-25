using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using fNbt;
using Redacted_Client;

// Run with dotnet run --project LauncherChecks -c Release -- --benchmark.
// Compare medians on the same machine. Timing is deliberately not a pass/fail condition.
internal static class PerformanceChecks
{
    // Run each version in a fresh process with --memory 1.8 or --memory 26.4.
    // The test window has its own data folder and uses the installed font, if available.
    public static void MeasureMemory(GameRelease release)
    {
        var temp = Directory.CreateTempSubdirectory("RedactedMemory-");
        try
        {
            File.WriteAllText(Path.Combine(temp.FullName, "selected-version.txt"), release.Id);
            var folder = Directory.CreateDirectory(Path.Combine(temp.FullName, "local"));
            using (var png = typeof(PlayerModel).Assembly.GetManifestResourceStream("fallback.png")!)
            using (var buffer = new MemoryStream())
            {
                png.CopyTo(buffer);
                var bytes = buffer.ToArray();
                for (int i = 0; i < 250; i++)
                    File.WriteAllBytes(Path.Combine(folder.FullName, $"Sample {i:000}.png"), bytes);
            }
            using var process = Process.GetCurrentProcess();
            var window = new MainWindow(temp.FullName) { Width = 1000, Height = 600 };
            window.Show();
            using var surface = new RenderTargetBitmap(new PixelSize(1000, 600));
            void Report(string stage)
            {
                Dispatcher.UIThread.RunJobs();
                if (window.IsVisible)
                {
                    window.UpdateLayout();
                    surface.Render(window);
                }
                process.Refresh();
                const double mb = 1024 * 1024;
                Console.WriteLine($"{stage}: private {process.PrivateMemorySize64 / mb:F1} MiB, " +
                    $"working set {process.WorkingSet64 / mb:F1} MiB, total allocated {GC.GetTotalAllocatedBytes() / mb:F1} MiB, " +
                    $"live managed {GC.GetTotalMemory(true) / mb:F1} MiB");
            }
            void Click(string name)
            {
                var button = window.FindControl<Button>(name)!;
                var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
            }
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(1) || !window.ServersReady.IsCompleted)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            Console.WriteLine($"Minecraft {release.Id}, font: {window.FindControl<PlayerNameTag>("PlayerName")!.GameFont?.Source ?? "fallback"}");
            Report("Home");
            Click("WardrobeTab");
            Report("Wardrobe (250 imported skins)");
            var wardrobe = window.FindControl<WardrobeView>("Wardrobe")!;
            if (!wardrobe.IsEffectivelyVisible || wardrobe.FindControl<ItemsControl>("Items")!.ItemCount != 251)
                throw new Exception("Memory check did not display the full skin collection.");
            Click("HomeTab");
            if (wardrobe.IsVisible) throw new Exception("Memory check did not return to Home.");
            Report("Back on Home");
            window.Hide();
            Report("Hidden");
            window.Close();
        }
        finally { temp.Delete(recursive: true); }
    }

    public static void Run()
    {
        var model = new PlayerModel();
        void Draw(int frame) => model.Draw(-.43, frame / 30d);
        Measure("Home avatar frame", 300, Draw);
        model.Slim = true;
        model.Skin = Enumerable.Repeat(unchecked((int)0xff336699), 4096).ToArray();
        model.Cape = Enumerable.Repeat(unchecked((int)0xffdd8855), 2048).ToArray();
        Measure("Layered avatar with cape", 300, Draw);

        var temp = Directory.CreateTempSubdirectory("RedactedPerf-");
        try
        {
            string root = temp.FullName;
            string first = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "1.8")).FullName, "servers.dat");
            Directory.CreateDirectory(Path.Combine(root, "26.4"));
            string seen = Path.Combine(root, "seen.json");
            var store = new ServerStore(Path.Combine(root, "servers.json"));
            var sync = new InstanceServers(root, seen);
            var servers = Enumerable.Range(1, 100).Select(i => new JavaServer($"mc{i}.example.org", 25565, "")).ToArray();
            void Prepare()
            {
                store.Save(servers);
                if (!sync.Sync(store)) throw new Exception("Server setup failed.");
                var file = new NbtFile(first);
                var list = (NbtList)file.RootTag.Get("servers")!;
                for (int i = 0; i < 25; i++) list.RemoveAt(list.Count - 1);
                File.WriteAllBytes(first, file.SaveToBuffer(NbtCompression.None));
            }
            Measure("Sync 25 removals from 100 servers", 1, _ =>
            {
                if (!sync.Sync(store) || store.Entries.Count != 75) throw new Exception("Server sync failed.");
            }, Prepare);
            Measure("Unchanged server poll", 100, _ => sync.Sync(store, false));
        }
        finally { temp.Delete(recursive: true); }
    }

    private static void Measure(string name, int count, Action<int> action, Action? prepare = null)
    {
        var times = new double[5];
        var allocations = new long[5];
        for (int sample = -1; sample < times.Length; sample++)
        {
            prepare?.Invoke();
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++) action(i);
            if (sample < 0) continue;
            times[sample] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / count;
            allocations[sample] = (GC.GetAllocatedBytesForCurrentThread() - bytes) / count;
        }
        Console.WriteLine($"{name}: {times.Order().ElementAt(2):F3} ms, {allocations.Order().ElementAt(2):N0} B/op");
    }
}
