using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using CmlLib.Core;
using CmlLib.Core.FileExtractors;
using CmlLib.Core.VersionLoader;

namespace Redacted_Client;

internal sealed class GameInstallation(string instance, string runtime, string version)
{
    private readonly string _pending = Path.Combine(instance, ".installation-pending");

    // Both the client jar and Java can appear before the installer finishes all its tasks.
    public void Begin()
    {
        Directory.CreateDirectory(instance);
        File.WriteAllText(_pending, version);
    }

    public void Complete() => File.Delete(_pending);

    public bool IsReady()
    {
        string prefix = Path.Combine(instance, "versions", version, version);
        if (File.Exists(_pending) || !File.Exists(prefix + ".json") || !File.Exists(prefix + ".jar"))
            return false;
        try
        {
            using var metadata = JsonDocument.Parse(File.ReadAllBytes(prefix + ".json"));
            var root = metadata.RootElement;
            var size = root.GetProperty("downloads").GetProperty("client").GetProperty("size").GetInt64();
            if (size <= 0 || new FileInfo(prefix + ".jar").Length != size) return false;
            string? index = root.GetProperty("assetIndex").GetProperty("id").GetString();
            if (!File.Exists(Path.Combine(instance, "assets", "indexes", index + ".json"))) return false;
            foreach (var library in root.GetProperty("libraries").EnumerateArray())
            {
                // Platform-specific libraries are filtered by the launcher's rules.
                if (library.TryGetProperty("rules", out _) ||
                    !library.GetProperty("downloads").TryGetProperty("artifact", out var artifact)) continue;
                string? relative = artifact.GetProperty("path").GetString();
                if (relative == null || !File.Exists(Path.Combine(instance, "libraries", relative))) return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException
            or System.Collections.Generic.KeyNotFoundException or FormatException)
        {
            return false;
        }
    }

    public MinecraftLauncher CreateLauncher(bool localOnly, bool useExistingJava)
    {
        var path = new MinecraftPath(instance) { Runtime = runtime };
        var parameters = MinecraftLauncherParameters.CreateDefault(path);
        if (localOnly) parameters.VersionLoader = new LocalJsonVersionLoader(path);
        var launcher = new MinecraftLauncher(parameters);
        if (useExistingJava)
        {
            foreach (var extractor in launcher.FileExtractors.Where(f => f is JavaFileExtractor or LegacyJavaFileExtractor).ToArray())
                launcher.FileExtractors.Remove(extractor);
        }
        return launcher;
    }
}
