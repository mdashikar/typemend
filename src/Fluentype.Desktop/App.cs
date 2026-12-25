using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Fluentype.Desktop.Platform;

namespace Fluentype.Desktop;

internal sealed class App : Application
{
    private IPlatform? _platform;
    private Controller? _controller;
    private Ipc? _ipc;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Light;
        Name = "Fluentype";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _platform = PlatformFactory.Create();
        if (OperatingSystem.IsMacOS()) InstallMacScaling();
        _controller = new Controller(_platform);
        _ipc = new Ipc(cmd => Avalonia.Threading.Dispatcher.UIThread.Post(() => _controller.OnCommand(cmd)));

        var status = new NativeMenuItem("LanguageTool: checking…") { IsEnabled = false };
        var check = new NativeMenuItem($"Check selected text ({_controller.HotkeyLabel})");
        check.Click += (_, _) => _controller.OnHotkey();
        var live = new NativeMenuItem("Live checking") { ToggleType = MenuItemToggleType.CheckBox, IsChecked = _controller.LiveEnabled };
        live.Click += (_, _) => { _controller.ToggleLive(); live.IsChecked = _controller.LiveEnabled; };
        var pause = new NativeMenuItem("Pause") { ToggleType = MenuItemToggleType.CheckBox };
        pause.Click += (_, _) => { _controller.TogglePause(); pause.IsChecked = _controller.Paused; };
        var settings = new NativeMenuItem("Settings…");
        settings.Click += (_, _) => _controller.ShowSettings();
        var logs = new NativeMenuItem("Open log folder");
        logs.Click += (_, _) => OpenFolder(Settings.Folder);
        var quit = new NativeMenuItem("Quit Fluentype");
        quit.Click += (_, _) => desktop.Shutdown();
        var menu = new NativeMenu();
        foreach (var item in new NativeMenuItemBase[] { check, live, pause, new NativeMenuItemSeparator(), status, settings, logs, new NativeMenuItemSeparator(), quit })
            menu.Items.Add(item);

        var tray = new TrayIcon
        {
            Icon = new WindowIcon(typeof(App).Assembly.GetManifestResourceStream("Fluentype.app.ico")!),
            ToolTipText = $"Fluentype: select text, press {_controller.HotkeyLabel}",
            Menu = menu,
            IsVisible = true,
        };
        TrayIcon.SetIcons(this, new TrayIcons { tray });

        _controller.StatusChanged += s => status.Header = s;
        _controller.Notify += (title, message) => Log.Write($"notice: {title}");
        _controller.Notify += ShowNotice;
        _controller.Start();

        desktop.Exit += (_, _) =>
        {
            _controller.Dispose();
            _ipc?.Dispose();
            _platform.Dispose();
        };
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>A short message near the pointer that fades after a few seconds (tray balloons aren't available everywhere).</summary>
    private void ShowNotice(string title, string message)
    {
        var w = Ui.Look.Popup(title);
        w.SizeToContent = SizeToContent.WidthAndHeight;
        w.ShowActivated = false;
        var panel = new StackPanel { Margin = new Thickness(14, 10), Spacing = 4, MaxWidth = 380 };
        panel.Children.Add(new TextBlock { Text = title, FontWeight = Avalonia.Media.FontWeight.SemiBold });
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Ui.Look.Muted });
        w.Content = new Border { BorderBrush = Ui.Look.Border, BorderThickness = new Thickness(1), Child = panel };
        var at = _platform?.PointerPosition() ?? new PixelPoint(200, 200);
        w.Position = Ui.Look.Near(w, at, 400, 80);
        w.PointerPressed += (_, _) => w.Close();
        w.Show();
        Avalonia.Threading.DispatcherTimer.RunOnce(() => { if (w.IsVisible) w.Close(); }, TimeSpan.FromSeconds(5));
    }

    /// <summary>macOS reports positions in points; Avalonia places windows in pixels.</summary>
    private void InstallMacScaling()
    {
        var probe = new Window();
        MacPlatform.ToPixels = (x, y) =>
        {
            var screens = probe.Screens.All;
            var s = screens.FirstOrDefault(sc =>
            {
                var b = sc.Bounds; var k = sc.Scaling;
                return x * k >= b.X && x * k < b.Right && y * k >= b.Y && y * k < b.Bottom;
            }) ?? probe.Screens.Primary;
            var scale = s?.Scaling ?? 1;
            return new PixelPoint((int)(x * scale), (int)(y * scale));
        };
    }

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        try { Process.Start(OperatingSystem.IsMacOS() ? "open" : "xdg-open", path); } catch { }
    }
}
