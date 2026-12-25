using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CmlLib.Core.ProcessBuilder;
using Microsoft.Win32;

namespace Redacted_Client;

internal sealed record LauncherSettings
{
    // Missing means automatic detection. An empty path forces managed Java.
    public Dictionary<int, string> JavaPaths { get; init; } = new();
    public int RamMb { get; init; } = 2048;
    public string Jvm { get; init; } = "";
    public string Game { get; init; } = "";
    public string Before { get; init; } = "";
    public bool ToTray { get; init; }
    public bool PreferDiscreteGpu { get; init; } = true;
    public bool PauseNews { get; init; }
    public bool ReduceMotion { get; init; }
    public bool SearchAllDrives { get; init; }
    public string AccentName { get; init; } = "Red";

    internal static int MaxGb => Math.Max(2, (int)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes >> 30) - 1);
    internal static LauncherSettings Load(string path)
    {
        if (!File.Exists(path)) return new();
        try
        {
            var value = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllBytes(path));
            if (value is not { JavaPaths: not null, Jvm: not null, Game: not null, Before: not null }) return new();
            value.ValidateArguments();
            return value with { RamMb = Math.Clamp(value.RamMb, 1024, MaxGb * 1024) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return new();
        }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "Redacted Client";
    internal static bool StartsWithWindows()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(AppName) is string;
    }

    internal void Save(string path, bool? startupChange)
    {
        ValidateArguments();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(this));
            if (startupChange == null || !OperatingSystem.IsWindows())
            {
                File.Move(temp, path, true);
                return;
            }
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            var previous = key.GetValue(AppName) as string;
            if (startupChange.Value)
                key.SetValue(AppName, "\"" + (Environment.ProcessPath ?? throw new IOException()) + "\"");
            else key.DeleteValue(AppName, false);
            try { File.Move(temp, path, true); }
            catch
            {
                if (previous == null) key.DeleteValue(AppName, false);
                else key.SetValue(AppName, previous);
                throw;
            }
        }
        finally { File.Delete(temp); }
    }

    private void ValidateArguments()
    {
        if (Jvm.Length > 0 && MArgument.FromCommandLine(Jvm).Values.Any(arg =>
            arg.StartsWith("-Xmx", StringComparison.OrdinalIgnoreCase) ||
            arg.StartsWith("-Xms", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Use the RAM slider instead of -Xmx or -Xms.");
        if (Game.Length > 0) _ = MArgument.FromCommandLine(Game);
    }

    internal void Apply(MLaunchOption options)
    {
        options.MaximumRamMb = RamMb;
        if (Jvm.Length > 0) options.ExtraJvmArguments = [MArgument.FromCommandLine(Jvm)];
        if (Game.Length > 0) options.ExtraGameArguments = [MArgument.FromCommandLine(Game)];
    }

    internal async Task<bool> RunBeforeAsync(string instance, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = "/d /s /c \"" + Before + "\"",
            WorkingDirectory = instance,
            UseShellExecute = false,
            CreateNoWindow = true
        }) ?? throw new IOException();
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            throw;
        }
        return process.ExitCode == 0;
    }
}
