using Typemend.Core;

namespace Typemend;

/// <summary>
/// First-run window: downloads the grammar engine (LanguageTool) and a Java runtime with visible progress,
/// so nobody has to run Install-LanguageTool.ps1 by hand.
/// </summary>
internal sealed class SetupForm : Form
{
    private readonly Label _step = new() { AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Color.FromArgb(105, 105, 110) };
    private readonly ProgressBar _bar = new() { Width = 400, Height = 8, Maximum = 1000, Visible = false };
    private readonly Button _action = new() { Text = "Install", AutoSize = true };
    private readonly Button _later = new() { Text = "Later", AutoSize = true };
    private CancellationTokenSource? _cts;

    public event Action? Installed;

    public SetupForm()
    {
        Text = "Set up Typemend";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 9.5f);
        try { Icon = AppIcon.Get(); } catch { }

        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(18), WrapContents = false };
        layout.Controls.Add(new Label { Text = "One more step: the grammar engine", AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold) });
        layout.Controls.Add(new Label
        {
            Text = "Typemend checks your writing with LanguageTool, which runs on this computer so your text stays private. " +
                   "It's a one-time download of about 300 MB and needs no admin rights.",
            AutoSize = true, MaximumSize = new Size(400, 0), Margin = new Padding(3, 8, 3, 8),
        });
        layout.Controls.Add(_bar);
        _step.Text = "Ready to install.";
        layout.Controls.Add(_step);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Width = 400, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.Add(_action);
        buttons.Controls.Add(_later);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = _action;

        _action.Click += (_, _) => { if (_cts is null) _ = RunAsync(); };
        _later.Click += (_, _) => Close();
        FormClosed += (_, _) => _cts?.Cancel();
    }

    public void StartNow() => _ = RunAsync();

    private async Task RunAsync()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        _action.Enabled = false;
        _later.Text = "Cancel";
        _bar.Visible = true;
        _bar.Style = ProgressBarStyle.Marquee;
        var progress = new Progress<InstallProgress>(p =>
        {
            _step.Text = p.Step;
            if (p.Fraction is { } f) { _bar.Style = ProgressBarStyle.Continuous; _bar.Value = (int)Math.Clamp(f * 1000, 0, 1000); }
        });
        try
        {
            Log.Write("setup: installing LanguageTool");
            await LanguageToolInstaller.InstallAsync(AppSettings.DataHome, needJava: LanguageToolHost.FindJava() is null, progress, _cts.Token);
            Log.Write("setup: LanguageTool installed");
            _step.Text = "Done. Starting the grammar engine…";
            Installed?.Invoke();
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += (_, _) => { t.Dispose(); Close(); };
            t.Start();
        }
        catch (OperationCanceledException) { Log.Write("setup: cancelled"); }
        catch (Exception e)
        {
            Log.Write("setup failed: " + e.GetType().Name + ": " + e.Message);
            if (IsDisposed) return;
            _step.Text = "The download didn't finish: " + e.Message + "\nCheck your internet connection and try again.";
            _step.ForeColor = Color.FromArgb(160, 30, 30);
            _bar.Visible = false;
            _action.Text = "Try again";
            _action.Enabled = true;
            _later.Text = "Later";
            _cts = null;
        }
    }
}
