using System.Linq;
using CmlLib.Core;
using CmlLib.Core.FileExtractors;

namespace Redacted_Client;

internal static class GameInstallation
{
    public static MinecraftLauncher CreateLauncher(string instance, string runtime, bool useExistingJava)
    {
        var path = new MinecraftPath(instance) { Runtime = runtime };
        var parameters = MinecraftLauncherParameters.CreateDefault(path);
        var launcher = new MinecraftLauncher(parameters);
        if (useExistingJava)
        {
            foreach (var extractor in launcher.FileExtractors.Where(f => f is JavaFileExtractor or LegacyJavaFileExtractor).ToArray())
                launcher.FileExtractors.Remove(extractor);
        }
        return launcher;
    }
}
