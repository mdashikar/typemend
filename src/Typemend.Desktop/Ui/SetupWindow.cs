using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Typemend.Core;

namespace Typemend.Desktop.Ui;

/// <summary>
/// First-run window: downloads the grammar engine (LanguageTool) and a Java runtime with visible progress,
/// so nobody has to open a terminal. Raises <see cref="Installed"/> when it's done.
/// </summary>
public sealed class SetupWindow : Window
{
    private readonly TextBlock _step = new() { TextWrapping = TextWrapping.Wrap, Foreground = Look.Muted };
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1, Height = 6 };
    private readonly Button _action = new() { Content = "Install", IsDefault = true, Background = Look.Accent, Foreground = Brushes.White };
    private readonly Button _later = new() { Content = "Later" };
    private CancellationTokenSource? _cts;

    public event Action? Installed;

    public SetupWindow()
    {
        Title = "Set up Typemend";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        var heading = new TextBlock { Text = "One more step: the grammar engine", FontSize = 16, FontWeight = FontWeight.SemiBold };
        var body = new TextBlock
        {
            Text = "Typemend checks your writing with LanguageTool, which runs on this computer so your text stays private. " +
                   "It's a one-time download of about 300 MB and needs no admin password.",
            TextWrapping = TextWrapping.Wrap,
        };
        _step.Text = "Ready to install.";
        _bar.IsVisible = false;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_later);
        buttons.Children.Add(_action);

        Content = new StackPanel
        {
            Margin = new Thickness(20, 18),
            Spacing = 12,
            Children = { heading, body, _bar, _step, buttons },
        };

        _action.Click += (_, _) => { if (_cts is null) _ = RunAsync(); };
        _later.Click += (_, _) => Close();
        Closed += (_, _) => _cts?.Cancel();
    }

    /// <summary>Starts the download straight away (first launch), instead of waiting for the Install button.</summary>
    public void StartNow() => _ = RunAsync();

    private async Task RunAsync()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        _action.IsEnabled = false;
        _later.Content = "Cancel";
        _bar.IsVisible = true;
        _bar.IsIndeterminate = true;
        var progress = new Progress<InstallProgress>(p =>
        {
            _step.Text = p.Step;
            if (p.Fraction is { } f) { _bar.IsIndeterminate = false; _bar.Value = f; }
        });
        try
        {
            Log.Write("setup: installing LanguageTool");
            await LanguageToolInstaller.InstallAsync(Settings.DataHome, needJava: LanguageToolHost.FindJava() is null, progress, _cts.Token);
            Log.Write("setup: LanguageTool installed");
            _step.Text = "Done. Starting the grammar engine…";
            Installed?.Invoke();
            DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(1.5));
        }
        catch (OperationCanceledException)
        {
            Log.Write("setup: cancelled");
        }
        catch (Exception e)
        {
            Log.Write("setup failed: " + e.GetType().Name + ": " + e.Message);
            _step.Text = "The download didn't finish: " + e.Message + "\nCheck your internet connection and try again.";
            _step.Foreground = Look.Error;
            _bar.IsVisible = false;
            _action.Content = "Try again";
            _action.IsEnabled = true;
            _later.Content = "Later";
            _cts = null;
        }
    }
}
