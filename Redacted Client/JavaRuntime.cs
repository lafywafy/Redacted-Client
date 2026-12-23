using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Redacted_Client;

internal sealed record GameRelease(string Id, int Java, string Component)
{
    internal static readonly GameRelease[] Choices = [new("1.8", 8, "jre-legacy"), new("26.4", 25, "java-runtime-epsilon")];
}

internal static class JavaRuntime
{
    private static readonly EnumerationOptions Shallow = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline
    };

    internal static bool Compatible(string file, int major)
    {
        try
        {
            if (!File.Exists(file)) return false;
            var bin = Path.GetDirectoryName(file)!;
            string vm = Path.Combine(bin, "server", "jvm.dll");
            if (!File.Exists(vm)) return false;
            // Read version resources and the PE architecture without starting discovered programs.
            var version = FileVersionInfo.GetVersionInfo(file);
            int actual = version.FileMajorPart == 1 ? version.FileMinorPart : version.FileMajorPart;
            if (actual != major) return false;
            using var reader = new BinaryReader(File.OpenRead(vm));
            reader.BaseStream.Position = 0x3c;
            reader.BaseStream.Position = reader.ReadUInt32();
            return reader.ReadUInt32() == 0x4550 && reader.ReadUInt16() == 0x8664;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    internal static string? Find(int major, string managed, CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Candidates(managed, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (seen.Add(file) && Compatible(file, major)) return file;
        }
        return null;
    }

    private static IEnumerable<string> Candidates(string managed, CancellationToken ct)
    {
        yield return Path.Combine(managed, "bin", "javaw.exe");
        var home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (home != null && Path.IsPathFullyQualified(home) && !home.StartsWith(@"\\"))
            yield return Path.Combine(home, "bin", "javaw.exe");
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] roots = [Path.Combine(programs, "Java"), Path.Combine(programs, "Eclipse Adoptium"),
            Path.Combine(programs, "Microsoft"), Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.ApplicationData), ".minecraft", "runtime")];
        foreach (var root in roots.Concat(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
                     .Select(d => d.RootDirectory.FullName)))
        {
            if (!Directory.Exists(root)) continue;
            // Walking one directory at a time keeps cancellation responsive even on large drives.
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.TryPop(out var dir))
            {
                ct.ThrowIfCancellationRequested();
                if (Path.GetFileName(dir).Equals("bin", StringComparison.OrdinalIgnoreCase))
                {
                    yield return Path.Combine(dir, "javaw.exe");
                    yield return Path.Combine(dir, "java.exe");
                }
                try
                {
                    foreach (var child in Directory.EnumerateDirectories(dir, "*", Shallow)) pending.Push(child);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

}
