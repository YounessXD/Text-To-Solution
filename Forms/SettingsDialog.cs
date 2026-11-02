using System;
using System.Drawing;
using System.Windows.Forms;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Services;

namespace DataverseAI.TextToSolution.Forms
{
    public class SettingsDialog : Form
    {
        private ComboBox _cboProvider;
        private TextBox _txtGeminiKey;
        private ComboBox _cboGeminiModel;
        private ComboBox _cboGeminiThinking;
        private CheckBox _chkShowGeminiKey;

        private TextBox _txtClaudeKey;
        private ComboBox _cboClaudeModel;
        private CheckBox _chkShowClaudeKey;

        private TextBox _txtPrefix;
        private TextBox _txtPublisherName;
        private Button _btnTest;
        private Button _btnSave;
        private Button _btnCancel;

        public PluginSettings CurrentSettings { get; private set; }

        public SettingsDialog(PluginSettings settings)
        {
            CurrentSettings = settings ?? new PluginSettings();
            InitializeComponent();
            LoadSettings();
        }

        private void InitializeComponent()
        {
            this.Text = "AI Solution Architect — Configuration";
            this.Size = new Size(540, 560);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.BackColor = Color.White;

            var mainPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(15),
                ColumnCount = 1,
                RowCount = 5,
                AutoScroll = true
            };

            // 1. Provider Selection Group
            var pnlProvider = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
            var lblProvider = new Label { Text = "Preferred AI Engine:", AutoSize = true, Padding = new Padding(0, 6, 10, 0), Font = new Font("Segoe UI", 9.5F, FontStyle.Bold) };
            _cboProvider = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
            _cboProvider.Items.AddRange(new object[] { "Google Gemini", "Anthropic Claude" });
            _cboProvider.SelectedIndex = 0;
            pnlProvider.Controls.AddRange(new Control[] { lblProvider, _cboProvider });
            mainPanel.Controls.Add(pnlProvider);

            // 2. Gemini Settings Group
            var grpGemini = new GroupBox { Text = " Google Gemini Configuration ", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 12), Padding = new Padding(10) };
            var layoutGemini = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            layoutGemini.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            layoutGemini.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            layoutGemini.Controls.Add(new Label { Text = "API Key:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _txtGeminiKey = new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill };
            layoutGemini.Controls.Add(_txtGeminiKey, 1, 0);

            _chkShowGeminiKey = new CheckBox { Text = "Show API Key", AutoSize = true, Margin = new Padding(0, 4, 0, 8) };
            _chkShowGeminiKey.CheckedChanged += (s, e) => _txtGeminiKey.UseSystemPasswordChar = !_chkShowGeminiKey.Checked;
            layoutGemini.Controls.Add(_chkShowGeminiKey, 1, 1);

            layoutGemini.Controls.Add(new Label { Text = "Model Name:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
            _cboGeminiModel = new ComboBox { Dock = DockStyle.Fill };
            _cboGeminiModel.Items.AddRange(new object[] { "gemini-3.5-flash-lite", "gemini-2.5-flash", "gemini-2.5-pro" });
            _cboGeminiModel.Text = "gemini-3.5-flash-lite";
            layoutGemini.Controls.Add(_cboGeminiModel, 1, 2);

            layoutGemini.Controls.Add(new Label { Text = "Thinking Level:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
            _cboGeminiThinking = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboGeminiThinking.Items.AddRange(new object[] { "HIGH", "MEDIUM", "LOW", "OFF" });
            _cboGeminiThinking.Text = "HIGH";
            layoutGemini.Controls.Add(_cboGeminiThinking, 1, 3);

            var lblGeminiHint = new Label
            {
                Text = "Note: Uses your preferred exact model 'gemini-3.5-flash-lite'.\nThinking level controls reasoning depth (HIGH = best reasoning, LOW = fast, OFF = standard).\nGet free key at: https://aistudio.google.com",
                ForeColor = Color.DimGray,
                AutoSize = true,
                Margin = new Padding(0, 6, 0, 4)
            };
            layoutGemini.Controls.Add(lblGeminiHint, 1, 4);
            grpGemini.Controls.Add(layoutGemini);
            mainPanel.Controls.Add(grpGemini);

            // 3. Claude Settings Group
            var grpClaude = new GroupBox { Text = " Anthropic Claude Configuration ", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 12), Padding = new Padding(10) };
            var layoutClaude = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            layoutClaude.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            layoutClaude.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            layoutClaude.Controls.Add(new Label { Text = "API Key:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _txtClaudeKey = new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill };
            layoutClaude.Controls.Add(_txtClaudeKey, 1, 0);

            _chkShowClaudeKey = new CheckBox { Text = "Show API Key", AutoSize = true, Margin = new Padding(0, 4, 0, 8) };
            _chkShowClaudeKey.CheckedChanged += (s, e) => _txtClaudeKey.UseSystemPasswordChar = !_chkShowClaudeKey.Checked;
            layoutClaude.Controls.Add(_chkShowClaudeKey, 1, 1);

            layoutClaude.Controls.Add(new Label { Text = "Model Name:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
            _cboClaudeModel = new ComboBox { Dock = DockStyle.Fill };
            _cboClaudeModel.Items.AddRange(new object[] { "claude-3-5-sonnet-20241022", "claude-3-5-haiku-20241022" });
            _cboClaudeModel.Text = "claude-3-5-sonnet-20241022";
            layoutClaude.Controls.Add(_cboClaudeModel, 1, 2);

            grpClaude.Controls.Add(layoutClaude);
            mainPanel.Controls.Add(grpClaude);

            // 4. Dataverse Default Settings Group
            var grpDataverse = new GroupBox { Text = " Dataverse Customization Defaults ", Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 15), Padding = new Padding(10) };
            var layoutDv = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true };
            layoutDv.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150F));
            layoutDv.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            layoutDv.Controls.Add(new Label { Text = "Publisher Prefix:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            _txtPrefix = new TextBox { Text = "ai", Dock = DockStyle.Fill };
            layoutDv.Controls.Add(_txtPrefix, 1, 0);

            layoutDv.Controls.Add(new Label { Text = "Publisher Name:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            _txtPublisherName = new TextBox { Text = "AI Architect", Dock = DockStyle.Fill };
            layoutDv.Controls.Add(_txtPublisherName, 1, 1);

            grpDataverse.Controls.Add(layoutDv);
            mainPanel.Controls.Add(grpDataverse);

            // 5. Action Buttons Panel
            var pnlButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                Padding = new Padding(0, 10, 0, 0)
            };

            _btnCancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = new Size(85, 30), BackColor = Color.WhiteSmoke };
            _btnSave = new Button { Text = "Save", DialogResult = DialogResult.OK, Size = new Size(85, 30), BackColor = Color.FromArgb(0, 120, 212), ForeColor = Color.White };
            _btnSave.Click += BtnSave_Click;

            _btnTest = new Button { Text = "Test AI Connection", Size = new Size(140, 30), BackColor = Color.FromArgb(243, 242, 241), Margin = new Padding(0, 0, 15, 0) };
            _btnTest.Click += BtnTest_Click;

            pnlButtons.Controls.AddRange(new Control[] { _btnCancel, _btnSave, _btnTest });
            mainPanel.Controls.Add(pnlButtons);

            this.Controls.Add(mainPanel);
        }

        private void LoadSettings()
        {
            _cboProvider.SelectedIndex = string.Equals(CurrentSettings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            _txtGeminiKey.Text = CurrentSettings.GeminiApiKey ?? string.Empty;
            _cboGeminiModel.Text = string.IsNullOrWhiteSpace(CurrentSettings.GeminiModel) ? "gemini-3.5-flash-lite" : CurrentSettings.GeminiModel;
            _cboGeminiThinking.Text = string.IsNullOrWhiteSpace(CurrentSettings.GeminiThinkingLevel) ? "HIGH" : CurrentSettings.GeminiThinkingLevel;

            _txtClaudeKey.Text = CurrentSettings.ClaudeApiKey ?? string.Empty;
            _cboClaudeModel.Text = string.IsNullOrWhiteSpace(CurrentSettings.ClaudeModel) ? "claude-3-5-sonnet-20241022" : CurrentSettings.ClaudeModel;

            _txtPrefix.Text = string.IsNullOrWhiteSpace(CurrentSettings.DefaultPublisherPrefix) ? "ai" : CurrentSettings.DefaultPublisherPrefix;
            _txtPublisherName.Text = string.IsNullOrWhiteSpace(CurrentSettings.DefaultPublisherName) ? "AI Architect" : CurrentSettings.DefaultPublisherName;

            UpdateProviderVisibility();
        }

        private void UpdateProviderVisibility()
        {
        }

        private async void BtnTest_Click(object sender, EventArgs e)
        {
            _btnTest.Enabled = false;
            _btnTest.Text = "Testing...";

            var tempSettings = new PluginSettings
            {
                AiProvider = _cboProvider.SelectedIndex == 1 ? "Claude" : "Gemini",
                GeminiApiKey = _txtGeminiKey.Text.Trim(),
                GeminiModel = _cboGeminiModel.Text.Trim(),
                GeminiThinkingLevel = _cboGeminiThinking.Text.Trim(),
                ClaudeApiKey = _txtClaudeKey.Text.Trim(),
                ClaudeModel = _cboClaudeModel.Text.Trim()
            };

            try
            {
                var aiService = new AiService();
                string result = await aiService.TestConnectionAsync(tempSettings);
                string activeModel = (tempSettings.AiProvider == "Gemini" ? tempSettings.GeminiModel : tempSettings.ClaudeModel);
                string msg = string.Format("AI Connection Succeeded!\n\nProvider: {0}\nModel: {1}\nResponse: {2}", tempSettings.AiProvider, activeModel, result);
                MessageBox.Show(this, msg, "Connection Successful", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                string errMsg = string.Format("Failed to connect to {0}:\n\n{1}", tempSettings.AiProvider, ex.Message);
                MessageBox.Show(this, errMsg, "Connection Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _btnTest.Enabled = true;
                _btnTest.Text = "Test AI Connection";
            }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            CurrentSettings.AiProvider = _cboProvider.SelectedIndex == 1 ? "Claude" : "Gemini";
            CurrentSettings.GeminiApiKey = _txtGeminiKey.Text.Trim();
            CurrentSettings.GeminiModel = string.IsNullOrWhiteSpace(_cboGeminiModel.Text) ? "gemini-3.5-flash-lite" : _cboGeminiModel.Text.Trim();
            CurrentSettings.GeminiThinkingLevel = string.IsNullOrWhiteSpace(_cboGeminiThinking.Text) ? "HIGH" : _cboGeminiThinking.Text.Trim();

            CurrentSettings.ClaudeApiKey = _txtClaudeKey.Text.Trim();
            CurrentSettings.ClaudeModel = string.IsNullOrWhiteSpace(_cboClaudeModel.Text) ? "claude-3-5-sonnet-20241022" : _cboClaudeModel.Text.Trim();

            CurrentSettings.DefaultPublisherPrefix = string.IsNullOrWhiteSpace(_txtPrefix.Text) ? "ai" : _txtPrefix.Text.Trim().ToLowerInvariant();
            CurrentSettings.DefaultPublisherName = string.IsNullOrWhiteSpace(_txtPublisherName.Text) ? "AI Architect" : _txtPublisherName.Text.Trim();

            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }
}