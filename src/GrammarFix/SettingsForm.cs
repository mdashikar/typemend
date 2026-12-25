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
    private readonly TextBox _blocked = new() { Width = 260, Multiline = true, Height = 48, ScrollBars = ScrollBars.Vertical };
    private readonly CheckBox _selectAll = new() { Text = "If nothing is selected, check the whole text box", AutoSize = true };
    private readonly TextBox _key = new() { Width = 260, UseSystemPasswordChar = true, PlaceholderText = "sk-ant-…  (optional)" };
    private readonly TextBox _model = new() { Width = 220 };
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
        Row("Never live-check in", _blocked);

        Full(Heading("LanguageTool (runs on this PC)"), 12);
        Row("Server URL", _ltUrl);
        Full(_autoStart);
        Full(_ltState);

        Full(Heading("AI rewrites (optional)"), 12);
        Row("Claude API key", _key);
        Row("Model", _model);
        Full(new Label
        {
            Text = "Only used when you click Rewrite. Just the selected text is sent to Claude.\nThe key is stored encrypted for your Windows account.",
            AutoSize = true, ForeColor = Color.DimGray,
        });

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
        _blocked.Text = _s.BlockedApps;
        _ltUrl.Text = _s.LanguageToolUrl;
        _autoStart.Checked = _s.AutoStartLocalServer;
        _model.Text = _s.ClaudeModel;
        _key.Text = _s.GetClaudeKey() ?? "";
        try { _startWithWindows.Checked = AppSettings.StartWithWindows; } catch { }
        _ltState.Text = LanguageToolHost.IsInstalled
            ? $"Local server found in {AppSettings.DataHome}"
            : "Local server not installed yet: run Install-LanguageTool.ps1 (see README).";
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
        _s.BlockedApps = _blocked.Text.Trim();
        _s.LanguageToolUrl = string.IsNullOrWhiteSpace(_ltUrl.Text) ? "http://127.0.0.1:8081" : _ltUrl.Text.Trim();
        _s.AutoStartLocalServer = _autoStart.Checked;
        _s.ClaudeModel = string.IsNullOrWhiteSpace(_model.Text) ? ClaudeRewriter.DefaultModel : _model.Text.Trim();
        _s.SetClaudeKey(_key.Text);
        _s.Save();
        try { AppSettings.StartWithWindows = _startWithWindows.Checked; } catch (Exception e) { Log.Write("run key: " + e.Message); }
    }
}
