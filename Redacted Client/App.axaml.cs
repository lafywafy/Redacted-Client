using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Redacted_Client;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            if (System.OperatingSystem.IsWindows())
            {
                var open = new NativeMenuItem("Open Redacted Client");
                var exit = new NativeMenuItem("Exit");
                var tray = new TrayIcon
                {
                    Icon = window.Icon,
                    ToolTipText = window.Title,
                    Menu = new NativeMenu { Items = { open, new NativeMenuItemSeparator(), exit } },
                    IsVisible = window.CloseToTray
                };
                window.TrayPreferenceChanged += enabled => tray.IsVisible = enabled;
                tray.Clicked += (_, _) => window.RestoreFromTray();
                open.Click += (_, _) => window.RestoreFromTray();
                exit.Click += (_, _) => desktop.Shutdown();
                window.Closing += window.HideToTray;
                TrayIcon.SetIcons(this, new TrayIcons { tray });
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                desktop.Exit += (_, _) => tray.Dispose();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
