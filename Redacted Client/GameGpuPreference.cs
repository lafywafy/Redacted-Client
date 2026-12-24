using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using Avalonia.Threading;
using Microsoft.Win32;

namespace Redacted_Client;

// Windows keys graphics preferences by executable, not by JVM arguments.
// Limit the override to game startup so other Java programs keep their defaults.
internal sealed class GameGpuPreference : IDisposable
{
    private const string Key = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string? _path, _previous, _applied;
    private Process? _game;
    private int _seconds;

    internal static string WithGpu(string? original, bool discrete)
    {
        var fields = (original ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(s => !s.TrimStart().StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase));
        return string.Join(";", fields.Append(discrete ? "GpuPreference=2" : "GpuPreference=1")) + ";";
    }

    internal GameGpuPreference()
    {
        _timer.Tick += (_, _) =>
        {
            try
            {
                _game?.Refresh();
                if (_game == null || _game.HasExited || _game.MainWindowHandle != IntPtr.Zero || ++_seconds >= 120)
                    Dispose();
            }
            catch (Exception) { Dispose(); }
        };
    }

    [SupportedOSPlatform("windows")]
    private bool Apply(string file, bool discrete)
    {
        if (!Path.IsPathFullyQualified(file) ||
            Path.GetFileName(file).ToLowerInvariant() is not ("java.exe" or "javaw.exe")) return false;
        using var key = Registry.CurrentUser.CreateSubKey(Key);
        var original = key.GetValue(file);
        if (original != null && key.GetValueKind(file) != RegistryValueKind.String) return false;
        _previous = original as string;
        _applied = WithGpu(_previous, discrete);
        if (_previous == _applied) return true;
        key.SetValue(file, _applied);
        _path = file;
        return true;
    }

    internal bool Start(Process process, bool discrete)
    {
        Dispose();
        bool configured = false;
        if (OperatingSystem.IsWindows())
        {
            try { configured = Apply(process.StartInfo.FileName, discrete); }
            catch (Exception) { /* Launch with system defaults if registry access is restricted. */ }
        }
        try
        {
            if (!process.Start()) throw new InvalidOperationException();
        }
        catch
        {
            Dispose();
            throw;
        }
        if (_path != null)
        {
            try
            {
                // The caller disposes its Process after launch.
                _game = Process.GetProcessById(process.Id);
                _seconds = 0;
                _timer.Start();
            }
            catch (Exception) { Dispose(); }
        }
        return configured;
    }

    public void Dispose()
    {
        _timer.Stop();
        _game?.Dispose();
        _game = null;
        if (_path == null || !OperatingSystem.IsWindows()) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            // Preserve changes made in Windows Settings during startup.
            if (key == null || !Equals(key.GetValue(_path), _applied)) return;
            if (_previous == null) key.DeleteValue(_path, false);
            else key.SetValue(_path, _previous);
        }
        catch (Exception ex) { Debug.WriteLine($"GPU preference restore failed: {ex.Message}"); }
        finally { _path = null; }
    }
}
