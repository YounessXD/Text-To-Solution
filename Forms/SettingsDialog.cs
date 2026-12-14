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
        private Button _btnFetchGeminiModels;
        private ComboBox _cboGeminiThinking;
        private CheckBox _chkShowGeminiKey;

        private TextBox _txtClaudeKey;
        private ComboBox _cboClaudeModel;
        private Button _btnFetchClaudeModels;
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
            this.Size = new Size(680, 700);
            this.MinimumSize = new Size(600, 560);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.BackColor = Color.White;

            var mainPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(15, 14, 15, 10),
                ColumnCount = 1,
                RowCount = 4,
                AutoScroll = true
            };
            mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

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
            var pnlGeminiModelRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0) };
            pnlGeminiModelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pnlGeminiModelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128F));

            _cboGeminiModel = new ComboBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 6, 2) };
            _cboGeminiModel.Items.AddRange(new object[]
            {
                "gemini-3.5-flash-lite",
                "gemini-3.8-flash",
                "gemini-3.6-flash",
                "gemini-3.1-pro",
                "gemini-3.1-flash-lite",
                "gemini-3-flash",
                "gemini-4-hydrogen",
                "gemini-4-neon",
                "gemini-4-carbon",
                "gemini-4-argon",
                "gemini-2.5-flash",
                "gemini-2.5-pro",
                "gemini-2.5-flash-lite"
            });
            _cboGeminiModel.Text = "gemini-3.5-flash-lite";

            _btnFetchGeminiModels = new Button
            {
                Text = "🔄 Fetch Models",
                Dock = DockStyle.Fill,
                Height = 24,
                BackColor = Color.FromArgb(243, 244, 246),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 1, 0, 1)
            };
            _btnFetchGeminiModels.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            _btnFetchGeminiModels.Click += BtnFetchGeminiModels_Click;

            pnlGeminiModelRow.Controls.Add(_cboGeminiModel, 0, 0);
            pnlGeminiModelRow.Controls.Add(_btnFetchGeminiModels, 1, 0);
            layoutGemini.Controls.Add(pnlGeminiModelRow, 1, 2);

            layoutGemini.Controls.Add(new Label { Text = "Thinking Level:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
            _cboGeminiThinking = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboGeminiThinking.Items.AddRange(new object[] { "HIGH", "MEDIUM", "LOW", "OFF" });
            _cboGeminiThinking.Text = "HIGH";
            layoutGemini.Controls.Add(_cboGeminiThinking, 1, 3);

            var lblGeminiHint = new Label
            {
                Text = "Default: gemini-3.5-flash-lite. Click 'Fetch Models' to load live models for your key, or type any model ID.\nThinking level controls reasoning depth (HIGH = best reasoning, LOW = fast, OFF = standard).\nGet a Gemini API key at: https://aistudio.google.com",
                ForeColor = Color.DimGray,
                AutoSize = true,
                MaximumSize = new Size(440, 0),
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
            var pnlClaudeModelRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0) };
            pnlClaudeModelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pnlClaudeModelRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 128F));

            _cboClaudeModel = new ComboBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 6, 2) };
            _cboClaudeModel.Items.AddRange(new object[]
            {
                "claude-sonnet-5-5",
                "claude-opus-5-5",
                "claude-fable-5-2",
                "claude-haiku-5-5",
                "claude-sonnet-4-6",
                "claude-opus-4-6",
                "claude-haiku-4-5"
            });
            _cboClaudeModel.Text = "claude-sonnet-5-5";

            _btnFetchClaudeModels = new Button
            {
                Text = "🔄 Fetch Models",
                Dock = DockStyle.Fill,
                Height = 24,
                BackColor = Color.FromArgb(243, 244, 246),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 1, 0, 1)
            };
            _btnFetchClaudeModels.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            _btnFetchClaudeModels.Click += BtnFetchClaudeModels_Click;

            pnlClaudeModelRow.Controls.Add(_cboClaudeModel, 0, 0);
            pnlClaudeModelRow.Controls.Add(_btnFetchClaudeModels, 1, 0);
            layoutClaude.Controls.Add(pnlClaudeModelRow, 1, 2);

            var lblClaudeHint = new Label
            {
                Text = "Default: claude-sonnet-5-5. Click 'Fetch Models' to load live models for your Anthropic key, or type any model ID.\nGet a Claude API key at: https://console.anthropic.com",
                ForeColor = Color.DimGray,
                AutoSize = true,
                MaximumSize = new Size(440, 0),
                Margin = new Padding(0, 6, 0, 4)
            };
            layoutClaude.Controls.Add(lblClaudeHint, 1, 3);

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

            // 5. Pinned Footer Action Buttons Bar (always visible regardless of DPI/scroll)
            var pnlFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 56,
                BackColor = Color.FromArgb(248, 249, 250),
                Padding = new Padding(15, 11, 15, 11)
            };
            pnlFooter.Paint += (s, e) =>
            {
                using (var pen = new Pen(Color.FromArgb(221, 226, 233)))
                    e.Graphics.DrawLine(pen, 0, 0, pnlFooter.Width, 0);
            };

            var pnlButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent
            };

            _btnCancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = new Size(90, 32), BackColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            _btnSave = new Button { Text = "Save", DialogResult = DialogResult.OK, Size = new Size(90, 32), BackColor = Color.FromArgb(0, 120, 212), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 0, 8, 0) };
            _btnSave.FlatAppearance.BorderSize = 0;
            _btnSave.Click += BtnSave_Click;

            _btnTest = new Button { Text = "Test AI Connection", Size = new Size(150, 32), BackColor = Color.White, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 14, 0) };
            _btnTest.FlatAppearance.BorderColor = Color.FromArgb(209, 213, 219);
            _btnTest.Click += BtnTest_Click;

            pnlButtons.Controls.AddRange(new Control[] { _btnCancel, _btnSave, _btnTest });
            pnlFooter.Controls.Add(pnlButtons);

            this.AcceptButton = _btnSave;
            this.CancelButton = _btnCancel;
            this.Controls.Add(mainPanel);
            this.Controls.Add(pnlFooter);
        }

        private void LoadSettings()
        {
            _cboProvider.SelectedIndex = string.Equals(CurrentSettings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            _txtGeminiKey.Text = CurrentSettings.GeminiApiKey ?? string.Empty;
            _cboGeminiModel.Text = string.IsNullOrWhiteSpace(CurrentSettings.GeminiModel) ? "gemini-3.5-flash-lite" : CurrentSettings.GeminiModel;
            _cboGeminiThinking.Text = string.IsNullOrWhiteSpace(CurrentSettings.GeminiThinkingLevel) ? "HIGH" : CurrentSettings.GeminiThinkingLevel;

            _txtClaudeKey.Text = CurrentSettings.ClaudeApiKey ?? string.Empty;
            _cboClaudeModel.Text = string.IsNullOrWhiteSpace(CurrentSettings.ClaudeModel) ? "claude-sonnet-5-5" : CurrentSettings.ClaudeModel;

            _txtPrefix.Text = string.IsNullOrWhiteSpace(CurrentSettings.DefaultPublisherPrefix) ? "ai" : CurrentSettings.DefaultPublisherPrefix;
            _txtPublisherName.Text = string.IsNullOrWhiteSpace(CurrentSettings.DefaultPublisherName) ? "AI Architect" : CurrentSettings.DefaultPublisherName;

            UpdateProviderVisibility();
        }

        private void UpdateProviderVisibility()
        {
        }

        private void SafeUi(Action action)
        {
            if (action == null) return;
            try
            {
                if (this.IsDisposed || this.Disposing || !this.IsHandleCreated) return;
                if (this.InvokeRequired)
                {
                    this.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (!this.IsDisposed && !this.Disposing && this.IsHandleCreated) action();
                        }
                        catch { }
                    }));
                }
                else
                {
                    action();
                }
            }
            catch { }
        }

        private async void BtnFetchGeminiModels_Click(object sender, EventArgs e)
        {
            string key = _txtGeminiKey.Text.Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                MessageBox.Show(this, "Please enter your Gemini API Key first to fetch available models.", "API Key Required", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _txtGeminiKey.Focus();
                return;
            }

            _btnFetchGeminiModels.Enabled = false;
            _btnFetchGeminiModels.Text = "Loading...";
            try
            {
                var aiService = new AiService();
                var models = await aiService.FetchAvailableGeminiModelsAsync(key);
                if (this.IsDisposed || !this.IsHandleCreated) return;
                if (models != null && models.Count > 0)
                {
                    string currentSelection = _cboGeminiModel.Text.Trim();
                    _cboGeminiModel.Items.Clear();
                    foreach (var m in models)
                    {
                        _cboGeminiModel.Items.Add(m);
                    }

                    if (!string.IsNullOrWhiteSpace(currentSelection))
                    {
                        _cboGeminiModel.Text = currentSelection;
                    }
                    else
                    {
                        _cboGeminiModel.SelectedIndex = 0;
                    }

                    MessageBox.Show(this, string.Format("Loaded {0} available Gemini text models from Google AI.", models.Count), "Models Updated", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show(this, "No compatible text generation models were returned for this API key.", "No Models Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                if (!this.IsDisposed && this.IsHandleCreated)
                    MessageBox.Show(this, "Could not fetch Gemini models:\n\n" + ex.Message, "Fetch Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SafeUi(() =>
                {
                    if (_btnFetchGeminiModels != null && !_btnFetchGeminiModels.IsDisposed && !_btnFetchGeminiModels.Disposing && _btnFetchGeminiModels.IsHandleCreated)
                    {
                        _btnFetchGeminiModels.Text = "🔄 Fetch Models";
                        _btnFetchGeminiModels.Enabled = true;
                    }
                });
            }
        }

        private async void BtnFetchClaudeModels_Click(object sender, EventArgs e)
        {
            string key = _txtClaudeKey.Text.Trim();
            if (string.IsNullOrWhiteSpace(key))
            {
                MessageBox.Show(this, "Please enter your Claude API Key first to fetch available models.", "API Key Required", MessageBoxButtons.OK, MessageBoxIcon.Information);
                _txtClaudeKey.Focus();
                return;
            }

            _btnFetchClaudeModels.Enabled = false;
            _btnFetchClaudeModels.Text = "Loading...";
            try
            {
                var aiService = new AiService();
                var models = await aiService.FetchAvailableClaudeModelsAsync(key);
                if (this.IsDisposed || !this.IsHandleCreated) return;
                if (models != null && models.Count > 0)
                {
                    string currentSelection = _cboClaudeModel.Text.Trim();
                    _cboClaudeModel.Items.Clear();
                    foreach (var m in models)
                    {
                        _cboClaudeModel.Items.Add(m);
                    }

                    if (!string.IsNullOrWhiteSpace(currentSelection))
                    {
                        _cboClaudeModel.Text = currentSelection;
                    }
                    else
                    {
                        _cboClaudeModel.SelectedIndex = 0;
                    }

                    MessageBox.Show(this, string.Format("Loaded {0} available Claude models from Anthropic.", models.Count), "Models Updated", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show(this, "No models were returned for this Anthropic API key.", "No Models Found", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                if (!this.IsDisposed && this.IsHandleCreated)
                    MessageBox.Show(this, "Could not fetch Claude models:\n\n" + ex.Message, "Fetch Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SafeUi(() =>
                {
                    if (_btnFetchClaudeModels != null && !_btnFetchClaudeModels.IsDisposed && !_btnFetchClaudeModels.Disposing && _btnFetchClaudeModels.IsHandleCreated)
                    {
                        _btnFetchClaudeModels.Text = "🔄 Fetch Models";
                        _btnFetchClaudeModels.Enabled = true;
                    }
                });
            }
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
                if (this.IsDisposed || !this.IsHandleCreated) return;
                string activeModel = (tempSettings.AiProvider == "Gemini" ? tempSettings.GeminiModel : tempSettings.ClaudeModel);
                string msg = string.Format("AI Connection Succeeded!\n\nProvider: {0}\nModel: {1}\nResponse: {2}", tempSettings.AiProvider, activeModel, result);
                MessageBox.Show(this, msg, "Connection Successful", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                if (!this.IsDisposed && this.IsHandleCreated)
                {
                    string errMsg = string.Format("Failed to connect to {0}:\n\n{1}", tempSettings.AiProvider, ex.Message);
                    MessageBox.Show(this, errMsg, "Connection Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                SafeUi(() =>
                {
                    if (_btnTest != null && !_btnTest.IsDisposed && !_btnTest.Disposing && _btnTest.IsHandleCreated)
                    {
                        _btnTest.Text = "Test AI Connection";
                        _btnTest.Enabled = true;
                    }
                });
            }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            CurrentSettings.AiProvider = _cboProvider.SelectedIndex == 1 ? "Claude" : "Gemini";
            CurrentSettings.GeminiApiKey = _txtGeminiKey.Text.Trim();
            CurrentSettings.GeminiModel = string.IsNullOrWhiteSpace(_cboGeminiModel.Text) ? "gemini-3.5-flash-lite" : _cboGeminiModel.Text.Trim();
            CurrentSettings.GeminiThinkingLevel = string.IsNullOrWhiteSpace(_cboGeminiThinking.Text) ? "HIGH" : _cboGeminiThinking.Text.Trim();

            CurrentSettings.ClaudeApiKey = _txtClaudeKey.Text.Trim();
            CurrentSettings.ClaudeModel = string.IsNullOrWhiteSpace(_cboClaudeModel.Text) ? "claude-sonnet-5-5" : _cboClaudeModel.Text.Trim();

            CurrentSettings.DefaultPublisherPrefix = string.IsNullOrWhiteSpace(_txtPrefix.Text) ? "ai" : _txtPrefix.Text.Trim().ToLowerInvariant();
            CurrentSettings.DefaultPublisherName = string.IsNullOrWhiteSpace(_txtPublisherName.Text) ? "AI Architect" : _txtPublisherName.Text.Trim();

            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }
}