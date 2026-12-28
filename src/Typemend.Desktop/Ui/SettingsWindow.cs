using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Typemend.Core;
using Typemend.Desktop.Platform;

namespace Typemend.Desktop.Ui;

internal sealed class SettingsWindow : Window
{
    private readonly Settings _s;
    private readonly ComboBox _hotkey = new() { ItemsSource = HotkeySpec.All.Select(h => h.Display).ToList(), MinWidth = 200 };
    private readonly ComboBox _language = new() { ItemsSource = new[] { "auto", "en-US", "en-GB", "en-AU", "en-CA", "en-NZ", "en-ZA", "de-DE", "fr", "es", "pt-BR", "pt-PT", "it", "nl", "pl-PL", "ru-RU", "uk-UA", "ca-ES", "sv", "da-DK", "ar" }, MinWidth = 200 };
    private readonly ComboBox _english = new() { ItemsSource = new[] { "en-US", "en-GB", "en-AU", "en-CA", "en-NZ", "en-ZA" }, MinWidth = 200 };
    private readonly ComboBox _mother = new() { ItemsSource = new[] { "", "ar", "de", "es", "fa", "fr", "it", "ja-JP", "nl", "pl-PL", "pt", "ru-RU", "uk-UA", "zh-CN" }, MinWidth = 200 };
    private readonly CheckBox _picky = new() { Content = "Picky mode (more style suggestions)" };
    private readonly CheckBox _selectAll = new() { Content = "If nothing is selected, check the whole text box" };
    private readonly CheckBox _live = new() { Content = "Check while I type (issue badge on the text box)" };
    private readonly CheckBox _tab = new() { Content = "Show the corrected text above the box; Tab applies it" };
    private readonly CheckBox _predict = new() { Content = "Predict the rest of my sentence (needs an AI provider); Tab accepts" };
    private readonly TextBox _blocked = new() { AcceptsReturn = false, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _ltUrl = new();
    private readonly CheckBox _autoStart = new() { Content = "Start the local LanguageTool server automatically" };
    private readonly ComboBox _provider = new() { ItemsSource = AiProviders.All.Select(p => p.Label).ToList(), MinWidth = 260 };
    private readonly TextBox _aiUrl = new();
    private readonly TextBox _aiModel = new();
    private readonly TextBox _aiKey = new() { PasswordChar = '•' };
    private readonly ComboBox _aiCheck = new() { ItemsSource = new[] { "Off (Rewrite button only)", "In the card (hotkey or badge click)", "Also while typing (badge and Tab strip)" }, MinWidth = 260 };
    private readonly TextBlock _testResult = new() { Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap };

    public bool Saved { get; private set; }

    public SettingsWindow(Settings s, string? setupProblem, Action? fixSetup)
    {
        _s = s;
        Title = "Typemend settings";
        Width = 620; Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var form = new StackPanel { Margin = new Thickness(18), Spacing = 6 };
        if (setupProblem is not null)
        {
            var note = new StackPanel { Spacing = 6 };
            note.Children.Add(new TextBlock { Text = setupProblem, TextWrapping = TextWrapping.Wrap, Foreground = Look.Error });
            if (fixSetup is not null)
            {
                var b = new Button { Content = OperatingSystem.IsMacOS() ? "Fix the Accessibility permission" : "Turn it on" };
                b.Click += (_, _) => fixSetup();
                note.Children.Add(b);
            }
            form.Children.Add(new Border { Background = Look.RemovedBack, Padding = new Thickness(10), CornerRadius = new CornerRadius(4), Child = note });
        }

        Heading(form, "Checking");
        Row(form, "Hotkey", _hotkey);
        Row(form, "Language", _language);
        Row(form, "English variant", _english);
        Row(form, "Your first language", _mother);
        form.Children.Add(_picky);
        form.Children.Add(_selectAll);
        form.Children.Add(_live);
        form.Children.Add(_tab);
        form.Children.Add(_predict);
        form.Children.Add(new TextBlock { Text = "Apps where live checking stays off (comma separated):", Foreground = Look.Muted, Margin = new Thickness(0, 6, 0, 0) });
        form.Children.Add(_blocked);

        Heading(form, "AI (grammar check, rewrites and prediction)");
        Row(form, "Provider", _provider);
        Row(form, "Server URL", _aiUrl);
        Row(form, "Model", _aiModel);
        Row(form, "API key", _aiKey);
        Row(form, "AI grammar check", _aiCheck);
        form.Children.Add(new TextBlock
        {
            Text = "Local models (Ollama, LM Studio) are free and keep your text on this computer. Chat subscriptions such as Claude Pro or ChatGPT Plus don't include API access; cloud providers need an API key. The key is stored in your system keychain.",
            Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap,
        });
        var test = new Button { Content = "Test AI" };
        test.Click += async (_, _) => await TestAi();
        var testRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        testRow.Children.Add(test);
        testRow.Children.Add(_testResult);
        form.Children.Add(testRow);

        Heading(form, "LanguageTool");
        Row(form, "Server URL", _ltUrl);
        form.Children.Add(_autoStart);

        var save = new Button { Content = "Save", Background = Look.Accent, Foreground = Brushes.White };
        var cancel = new Button { Content = "Cancel" };
        save.Click += (_, _) => { Save(); Saved = true; Close(); };
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 8) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = form });
        Content = root;

        _provider.SelectionChanged += (_, _) =>
        {
            var p = AiProviders.All[Math.Max(0, _provider.SelectedIndex)];
            if (_s.AiProvider != p.Kind || string.IsNullOrEmpty(_aiUrl.Text)) { _aiUrl.Text = p.BaseUrl; _aiModel.Text = p.DefaultModel; }
            _aiUrl.IsEnabled = p.Kind is not (AiProviderKind.None or AiProviderKind.Claude);
            _aiModel.IsEnabled = _aiKey.IsEnabled = _aiCheck.IsEnabled = p.Kind != AiProviderKind.None;
        };
        Load();
    }

    private static void Heading(Panel p, string text) =>
        p.Children.Add(new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 15, Margin = new Thickness(0, 12, 0, 2) });

    private static void Row(Panel p, string label, Control c)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*") };
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(c, 1);
        g.Children.Add(l);
        g.Children.Add(c);
        p.Children.Add(g);
    }

    private void Load()
    {
        _hotkey.SelectedIndex = Math.Max(0, Array.FindIndex(HotkeySpec.All, h => h.Label == _s.Hotkey));
        _language.SelectedItem = _s.Language;
        _english.SelectedItem = _s.PreferredEnglish;
        _mother.SelectedItem = _s.MotherTongue;
        _picky.IsChecked = _s.Picky;
        _selectAll.IsChecked = _s.SelectAllIfNothingSelected;
        _live.IsChecked = _s.LiveMode;
        _tab.IsChecked = _s.TabToApply;
        _predict.IsChecked = _s.PredictText;
        _blocked.Text = _s.BlockedApps;
        _ltUrl.Text = _s.LanguageToolUrl;
        _autoStart.IsChecked = _s.AutoStartLocalServer;
        _provider.SelectedIndex = Array.FindIndex(AiProviders.All, p => p.Kind == _s.AiProvider);
        var preset = AiProviders.Get(_s.AiProvider);
        _aiUrl.Text = string.IsNullOrEmpty(_s.AiBaseUrl) ? preset.BaseUrl : _s.AiBaseUrl;
        _aiModel.Text = string.IsNullOrEmpty(_s.AiModel) ? preset.DefaultModel : _s.AiModel;
        _aiKey.Text = SecretStore.Get() ?? "";
        _aiCheck.SelectedIndex = (int)_s.AiCheck;
    }

    private void Save()
    {
        _s.Hotkey = HotkeySpec.All[Math.Max(0, _hotkey.SelectedIndex)].Label;
        _s.Language = _language.SelectedItem as string ?? "auto";
        _s.PreferredEnglish = _english.SelectedItem as string ?? "en-US";
        _s.MotherTongue = _mother.SelectedItem as string ?? "";
        _s.Picky = _picky.IsChecked == true;
        _s.SelectAllIfNothingSelected = _selectAll.IsChecked == true;
        _s.LiveMode = _live.IsChecked == true;
        _s.TabToApply = _tab.IsChecked == true;
        _s.PredictText = _predict.IsChecked == true;
        _s.BlockedApps = _blocked.Text ?? "";
        _s.LanguageToolUrl = string.IsNullOrWhiteSpace(_ltUrl.Text) ? "http://127.0.0.1:8081" : _ltUrl.Text.Trim();
        _s.AutoStartLocalServer = _autoStart.IsChecked == true;
        ApplyAi(_s);
        _s.Save();
        SecretStore.Set(_aiKey.Text);
    }

    private void ApplyAi(Settings s)
    {
        s.AiProvider = AiProviders.All[Math.Max(0, _provider.SelectedIndex)].Kind;
        s.AiBaseUrl = _aiUrl.Text?.Trim() ?? "";
        s.AiModel = _aiModel.Text?.Trim() ?? "";
        s.AiCheck = (AiCheckMode)Math.Max(0, _aiCheck.SelectedIndex);
    }

    private async Task TestAi()
    {
        var kind = AiProviders.All[Math.Max(0, _provider.SelectedIndex)].Kind;
        var ai = AiProviders.Create(kind, _aiUrl.Text, _aiModel.Text, _aiKey.Text);
        if (ai is null) { _testResult.Text = "Pick a provider and fill in the model (and key, if it needs one)."; return; }
        _testResult.Text = "Asking…";
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var fixedText = await ai.RewriteAsync("he dont know what he are doing", RewriteStyle.Fix);
            _testResult.Text = $"Works ({sw.ElapsedMilliseconds} ms): “{fixedText}”";
        }
        catch (Exception e) { _testResult.Text = "Failed: " + (e.Message.Length > 120 ? e.Message[..120] + "…" : e.Message); }
    }
}
