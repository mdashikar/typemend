using GrammarFix.Core;

namespace GrammarFix;

internal sealed class SettingsForm : Form
{
    private readonly AppSettings _s;
    private readonly ComboBox _hotkey = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly TextBox _ltUrl = new() { Width = 260 };
    private readonly CheckBox _autoStart = new() { Text = "Start the local LanguageTool server automatically", AutoSize = true };
    private readonly ComboBox _language = new() { Width = 220 };
    private readonly ComboBox _english = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    private readonly ComboBox _mother = new() { Width = 120 };
    private readonly CheckBox _picky = new() { Text = "Picky mode (more style suggestions)", AutoSize = true };
    private readonly CheckBox _live = new() { Text = "Live checking: show an issue badge on the box I'm typing in", AutoSize = true };
    private readonly CheckBox _tab = new() { Text = "Show the corrected text above the box; press Tab to apply it", AutoSize = true };
    private readonly CheckBox _predict = new() { Text = "Predict the rest of my sentence (needs an AI provider below); Tab accepts", AutoSize = true };
    private readonly TextBox _blocked = new() { Width = 260, Multiline = true, Height = 48, ScrollBars = ScrollBars.Vertical };
    private readonly CheckBox _selectAll = new() { Text = "If nothing is selected, check the whole text box", AutoSize = true };
    private readonly ComboBox _provider = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly TextBox _aiUrl = new() { Width = 260 };
    private readonly TextBox _key = new() { Width = 260, UseSystemPasswordChar = true };
    private readonly TextBox _model = new() { Width = 260 };
    private readonly ComboBox _aiCheck = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly Label _aiNote = new() { AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(440, 0) };
    private readonly Button _aiTest = new() { Text = "Test", AutoSize = true };
    private readonly CheckBox _startWithWindows = new() { Text = "Start GrammarFix when I sign in to Windows", AutoSize = true };
    private readonly Label _ltState = new() { AutoSize = true, ForeColor = Color.DimGray };

    public SettingsForm(AppSettings settings)
    {
        _s = settings;
        Text = "GrammarFix settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font("Segoe UI", 9.5f);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        TopMost = true;

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Fill };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Controls.Add(grid);

        void Row(string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
            c.Margin = new Padding(0, 4, 0, 4);
            grid.Controls.Add(c);
        }
        void Full(Control c, int top = 4)
        {
            c.Margin = new Padding(0, top, 0, 4);
            grid.Controls.Add(c);
            grid.SetColumnSpan(c, 2);
        }
        Label Heading(string t) => new() { Text = t, AutoSize = true, Font = new Font("Segoe UI Semibold", 10f) };

        Full(Heading("Checking"), 0);
        foreach (var h in HotkeyChoice.All) _hotkey.Items.Add(h.Label);
        Row("Hotkey", _hotkey);
        _language.Items.AddRange(new object[] { "auto", "en-US", "en-GB", "en-AU", "en-CA", "en-NZ", "en-ZA", "de-DE", "fr", "es", "pt-BR", "pt-PT", "it", "nl", "pl-PL", "ru-RU", "uk-UA", "ca-ES", "sv", "da-DK", "ar" });
        Row("Language", _language);
        _english.Items.AddRange(new object[] { "en-US", "en-GB", "en-AU", "en-CA", "en-NZ", "en-ZA" });
        Row("English variant (auto)", _english);
        // Only languages LanguageTool knows; it has no Bengali, Hindi or Urdu module.
        _mother.DropDownStyle = ComboBoxStyle.DropDownList;
        _mother.Items.AddRange(new object[] { "", "ar", "de", "es", "fa", "fr", "it", "ja-JP", "nl", "pl-PL", "pt", "ru-RU", "uk-UA", "zh-CN" });
        Row("Your first language (optional)", _mother);
        Full(_picky);
        Full(_selectAll);
        Full(_live);
        Full(_tab);
        Full(_predict);
        Row("Never live-check in", _blocked);

        Full(Heading("LanguageTool (runs on this PC)"), 12);
        Row("Server URL", _ltUrl);
        Full(_autoStart);
        Full(_ltState);

        Full(Heading("AI: deeper grammar check and rewrites (optional)"), 12);
        foreach (var p in AiProviders.All) _provider.Items.Add(p.Label);
        Row("Provider", _provider);
        Row("Server URL", _aiUrl);
        Row("Model", _model);
        Row("API key", _key);
        _aiCheck.Items.AddRange(new object[] { "Off (Rewrite button only)", "In the card (hotkey or badge click)", "Also while typing (badge and Tab strip)" });
        Row("AI grammar check", _aiCheck);
        var testRow = new FlowLayoutPanel { AutoSize = true };
        testRow.Controls.Add(_aiTest);
        Row("", testRow);
        Full(_aiNote);
        _provider.SelectedIndexChanged += (_, _) => OnProviderChanged(userChange: true);
        _aiTest.Click += async (_, _) => await TestAi();

        Full(Heading("General"), 12);
        Full(_startWithWindows);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 0) };
        var save = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);
        Full(buttons);
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += (_, _) => SaveSettings();

        _hotkey.SelectedItem = HotkeyChoice.Find(_s.Hotkey).Label;
        _language.Text = _s.Language;
        _english.SelectedItem = _s.PreferredEnglish;
        if (_english.SelectedIndex < 0) _english.SelectedIndex = 0;
        _mother.SelectedItem = _mother.Items.Contains(_s.MotherTongue) ? _s.MotherTongue : "";
        _picky.Checked = _s.Picky;
        _selectAll.Checked = _s.SelectAllIfNothingSelected;
        _live.Checked = _s.LiveMode;
        _tab.Checked = _s.TabToApply;
        _predict.Checked = _s.PredictText;
        _blocked.Text = _s.BlockedApps;
        _ltUrl.Text = _s.LanguageToolUrl;
        _autoStart.Checked = _s.AutoStartLocalServer;
        _provider.SelectedIndex = Array.FindIndex(AiProviders.All, p => p.Kind == _s.AiProvider);
        _aiUrl.Text = _s.AiBaseUrl;
        _model.Text = _s.AiModel;
        _key.Text = _s.GetClaudeKey() ?? "";
        _aiCheck.SelectedIndex = (int)_s.AiCheck;
        OnProviderChanged(userChange: false);
        try { _startWithWindows.Checked = AppSettings.StartWithWindows; } catch { }
        _ltState.Text = LanguageToolHost.IsInstalled
            ? $"Local server found in {AppSettings.DataHome}"
            : "Local server not installed yet: run Install-LanguageTool.ps1 (see README).";
    }

    private AiPreset SelectedPreset => AiProviders.All[Math.Max(0, _provider.SelectedIndex)];

    private void OnProviderChanged(bool userChange)
    {
        var p = SelectedPreset;
        bool on = p.Kind != AiProviderKind.None;
        _aiUrl.Enabled = on && p.Kind != AiProviderKind.Claude;
        _model.Enabled = _key.Enabled = _aiCheck.Enabled = _aiTest.Enabled = on;
        if (userChange)
        {
            _aiUrl.Text = p.BaseUrl;
            _model.Text = p.DefaultModel;
        }
        _model.PlaceholderText = p.DefaultModel.Length > 0 ? p.DefaultModel : "model name from your provider";
        _key.PlaceholderText = p.NeedsKey ? "required" : "not needed";
        _aiNote.Text = !on
            ? "AI is off. LanguageTool still checks spelling and grammar on this PC."
            : p.Local
                ? "Runs on this PC: nothing leaves it. Install the app (ollama.com or lmstudio.ai) and download the model first. " +
                  "Small models (3-4B) are fast enough on most PCs."
                : "Your text is sent to this provider when the AI checks or rewrites it. Chat subscriptions (Claude Pro, " +
                  "ChatGPT Plus) don't include API access: you need an API key from the provider's developer console. " +
                  "The key is stored encrypted for your Windows account.";
    }

    private async Task TestAi()
    {
        var ai = AiProviders.Create(SelectedPreset.Kind, _aiUrl.Text, _model.Text, _key.Text);
        if (ai is null) { MessageBox.Show(this, "Fill in the model and API key first.", "GrammarFix"); return; }
        _aiTest.Enabled = false;
        _aiTest.Text = "Testing…";
        try
        {
            var r = await ai.RewriteAsync("he dont know what he are doing", RewriteStyle.Fix);
            MessageBox.Show(this, $"It works. The AI corrected the test sentence to:\n\n{r}", "GrammarFix");
        }
        catch (Exception e)
        {
            MessageBox.Show(this, "The AI didn't answer:\n\n" + e.Message, "GrammarFix", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _aiTest.Text = "Test";
            _aiTest.Enabled = true;
        }
    }

    private void SaveSettings()
    {
        _s.Hotkey = (string?)_hotkey.SelectedItem ?? HotkeyChoice.All[0].Label;
        _s.Language = string.IsNullOrWhiteSpace(_language.Text) ? "auto" : _language.Text.Trim();
        _s.PreferredEnglish = (string?)_english.SelectedItem ?? "en-US";
        _s.MotherTongue = (string?)_mother.SelectedItem ?? "";
        _s.Picky = _picky.Checked;
        _s.SelectAllIfNothingSelected = _selectAll.Checked;
        _s.LiveMode = _live.Checked;
        _s.TabToApply = _tab.Checked;
        _s.PredictText = _predict.Checked;
        _s.BlockedApps = _blocked.Text.Trim();
        _s.LanguageToolUrl = string.IsNullOrWhiteSpace(_ltUrl.Text) ? "http://127.0.0.1:8081" : _ltUrl.Text.Trim();
        _s.AutoStartLocalServer = _autoStart.Checked;
        _s.AiProvider = SelectedPreset.Kind;
        _s.AiBaseUrl = _aiUrl.Text.Trim();
        _s.AiModel = _model.Text.Trim();
        _s.AiCheck = (AiCheckMode)Math.Max(0, _aiCheck.SelectedIndex);
        _s.SetClaudeKey(_key.Text);
        _s.Save();
        try { AppSettings.StartWithWindows = _startWithWindows.Checked; } catch (Exception e) { Log.Write("run key: " + e.Message); }
    }
}
