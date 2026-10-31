using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using XrmToolBox.Extensibility;
using XrmToolBox.Extensibility.Interfaces;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Services;
using DataverseAI.TextToSolution.AppCode.Helpers;
using DataverseAI.TextToSolution.Forms;

namespace DataverseAI.TextToSolution
{
    public class TextToSolutionControl : PluginControlBase, IXrmToolBoxPluginControl
    {
        private PluginSettings _settings;
        private SolutionPlan _currentPlan;
        private readonly AiService _aiService;

        // UI Controls
        private ToolStrip _toolStrip;
        private ToolStripButton _tsbSettings;
        private ToolStripButton _tsbDeploy;
        private ToolStripButton _tsbCleanSolution;
        private ToolStripButton _tsbExportJson;
        private ToolStripButton _tsbImportJson;
        private ToolStripButton _tsbClearChat;
        private ToolStripLabel _tslConnectionStatus;

        private TabControl _tabControl;
        private TabPage _tabChat;
        private TabPage _tabSchema;
        private TabPage _tabLogs;

        // Chat Tab
        private RichTextBox _rtbChat;
        private TextBox _txtPrompt;
        private Button _btnSend;
        private Label _lblChatStatus;
        private CheckBox _chkEnterpriseMode;
        private Panel _pnlGenerating;
        private Label _lblGeneratingTitle;
        private Label _lblGeneratingDetail;
        private ProgressBar _pbGenerating;
        private Timer _generationTimer;
        private int _secondsElapsed;
        private bool _isGenerating;

        // Schema Review Tab
        private TextBox _txtSolDisplayName;
        private TextBox _txtSolUniqueName;
        private TextBox _txtSolPrefix;
        private TextBox _txtSolVersion;
        private CheckBox _chkArrangeForm;
        private CheckBox _chkConfigureViews;
        private CheckBox _chkAddToSiteMap;
        private CheckBox _chkGenerateClientScript;
        private TreeView _treeSchema;
        private RichTextBox _rtbSummary;
        private Button _btnDeployFromSchema;
        private Button _btnCleanFromSchema;

        // Logs Tab
        private Label _lblLogStatus;
        private ProgressBar _progressBar;
        private RichTextBox _rtbLogs;
        private Button _btnCopyLogs;
        private Button _btnClearLogs;

        public TextToSolutionControl()
        {
            _aiService = new AiService();
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.BackColor = Color.FromArgb(248, 249, 250);

            // 1. ToolStrip
            _toolStrip = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, BackColor = Color.White, ImageScalingSize = new Size(16, 16) };
            _tsbSettings = new ToolStripButton("AI Settings (Gemini / Claude)", null, TsbSettings_Click) { Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            _tsbDeploy = new ToolStripButton("Deploy to Dataverse", null, (s, e) => StartDeployment()) { Enabled = false, ForeColor = Color.FromArgb(0, 120, 212), Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            _tsbCleanSolution = new ToolStripButton("🗑️ Clean / Delete Solution Components", null, (s, e) => StartSolutionCleanup()) { ForeColor = Color.FromArgb(180, 0, 0), Font = new Font("Segoe UI", 9F, FontStyle.Bold), ToolTipText = "Wipe an unmanaged solution and its components from Dataverse" };
            _tsbExportJson = new ToolStripButton("Export Schema", null, TsbExportJson_Click) { Enabled = false };
            _tsbImportJson = new ToolStripButton("Import Schema", null, TsbImportJson_Click);
            _tsbClearChat = new ToolStripButton("Clear Chat", null, TsbClearChat_Click);

            _tslConnectionStatus = new ToolStripLabel("Not connected") { Alignment = ToolStripItemAlignment.Right, ForeColor = Color.Red, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };

            _toolStrip.Items.AddRange(new ToolStripItem[]
            {
                _tsbSettings,
                new ToolStripSeparator(),
                _tsbDeploy,
                _tsbCleanSolution,
                new ToolStripSeparator(),
                _tsbExportJson,
                _tsbImportJson,
                new ToolStripSeparator(),
                _tsbClearChat,
                _tslConnectionStatus
            });

            // 2. TabControl
            _tabControl = new TabControl { Dock = DockStyle.Fill, Padding = new Point(12, 6) };

            _tabChat = new TabPage("💬 AI Chat Assistant");
            _tabSchema = new TabPage("📋 Schema Review & Architecture");
            _tabLogs = new TabPage("🚀 Deployment & Logs");

            SetupChatTab();
            SetupSchemaTab();
            SetupLogsTab();

            _tabControl.TabPages.AddRange(new TabPage[] { _tabChat, _tabSchema, _tabLogs });

            this.Controls.Add(_tabControl);
            this.Controls.Add(_toolStrip);

            this.Load += TextToSolutionControl_Load;
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #region Setup Tabs

        private void SetupChatTab()
        {
            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterDistance = 220,
                Panel1MinSize = 180
            };

            // Left panel: Starter templates
            var pnlLeft = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), BackColor = Color.White };
            var lblTemplates = new Label { Text = "Prompt Templates", Font = new Font("Segoe UI", 10F, FontStyle.Bold), Dock = DockStyle.Top, Height = 25 };
            var lblTemplatesHint = new Label { Text = "Click to load sample requirements:", ForeColor = Color.Gray, Dock = DockStyle.Top, Height = 20 };

            var flowTemplates = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoScroll = true, WrapContents = false };
            flowTemplates.Controls.AddRange(new Control[]
            {
                CreateTemplateButton("Fleet & Vehicles", "Create a Fleet Management solution. Include a Vehicle table (License Plate, Model, Year, VIN, Status: Active/Maintenance/Retired) and a Maintenance Record table (Service Date, Cost, Description, Service Type: Oil/Tires/Inspection/Repair) linked to the Vehicle."),
                CreateTemplateButton("Gym Memberships", "Create a Gym Management solution with a Member table (Full Name, Email, Phone, Join Date, Membership Type: Bronze/Silver/Gold, Is Active) and a Workout Session table (Date, Duration in Minutes, Calories Burned, Notes) linked to Member."),
                CreateTemplateButton("Event Registration", "Create an Event Management solution with an Event table (Event Name, Start Date, End Date, Max Capacity, Ticket Price, Location) and Attendee table (Full Name, Email, Organization, Ticket Type: VIP/General/Student) linked to the Event."),
                CreateTemplateButton("HR Onboarding", "Create an Employee Onboarding solution. Include Candidate table (Full Name, Personal Email, Position, Start Date, Department) and Onboarding Task table (Task Name, Due Date, Completed, Assigned To) linked to Candidate."),
                CreateTemplateButton("Asset Inventory", "Create an IT Asset Inventory system with Hardware Asset table (Asset Tag, Serial Number, Category: Laptop/Monitor/Server, Purchase Date, Purchase Price) and Assignment table (Assigned Date, Returned Date, Condition) linked to Asset.")
            });

            pnlLeft.Controls.Add(flowTemplates);
            pnlLeft.Controls.Add(lblTemplatesHint);
            pnlLeft.Controls.Add(lblTemplates);
            split.Panel1.Controls.Add(pnlLeft);

            // Right panel: Chat messages + Prominent Loading Banner + input
            var pnlRight = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            _rtbChat = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(250, 251, 252),
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9.5F)
            };

            // Dedicated Animated Generation Banner
            _pnlGenerating = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 64,
                BackColor = Color.FromArgb(235, 243, 252), // Modern soft azure accent
                Padding = new Padding(12, 6, 12, 6),
                Visible = false
            };

            _lblGeneratingTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 22,
                Text = "🤖 AI Architect is generating solution schema...",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 120, 212)
            };

            _lblGeneratingDetail = new Label
            {
                Dock = DockStyle.Top,
                Height = 20,
                Text = "Contacting AI model • Designing tables, columns, 3-column forms, scripts & sitemap...",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = Color.FromArgb(80, 90, 100)
            };

            _pbGenerating = new ProgressBar
            {
                Dock = DockStyle.Bottom,
                Height = 8,
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 15
            };

            _pnlGenerating.Controls.Add(_lblGeneratingDetail);
            _pnlGenerating.Controls.Add(_lblGeneratingTitle);
            _pnlGenerating.Controls.Add(_pbGenerating);

            // Input Panel
            var pnlInput = new Panel { Dock = DockStyle.Bottom, Height = 140, Padding = new Padding(10), BackColor = Color.White };

            _txtPrompt = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9.5F),
                Text = "Describe the solution you want to build (e.g., 'Create a solution called RealEstate with Properties and Inspections tables...')"
            };
            _txtPrompt.GotFocus += (s, e) =>
            {
                if (_txtPrompt.Text.StartsWith("Describe the solution")) _txtPrompt.Text = "";
            };
            _txtPrompt.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && e.Control)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    BtnSend_Click(_btnSend, EventArgs.Empty);
                }
            };

            var pnlInputActions = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(0, 6, 0, 0) };
            _lblChatStatus = new Label
            {
                Text = "Ready. Type requirements.",
                ForeColor = Color.Gray,
                AutoSize = true,
                Dock = DockStyle.Left,
                Padding = new Padding(0, 8, 0, 0)
            };
            _btnSend = new Button
            {
                Text = "Generate Solution Schema",
                Dock = DockStyle.Right,
                Width = 240,
                BackColor = Color.FromArgb(0, 120, 212),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnSend.Click += BtnSend_Click;

            pnlInputActions.Controls.Add(_lblChatStatus);

            _chkEnterpriseMode = new CheckBox
            {
                Text = "🏢 Enterprise Multi-Agent (CEO + Deep Workers)",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 120, 212),
                AutoSize = true,
                Checked = true,
                Dock = DockStyle.Right,
                Padding = new Padding(0, 6, 12, 0)
            };

            pnlInputActions.Controls.Add(_chkEnterpriseMode);
            pnlInputActions.Controls.Add(_btnSend);

            pnlInput.Controls.Add(_txtPrompt);
            pnlInput.Controls.Add(pnlInputActions);

            // Proper docking order: Fill, then Bottoms
            pnlRight.Controls.Add(_rtbChat);
            pnlRight.Controls.Add(_pnlGenerating);
            pnlRight.Controls.Add(pnlInput);

            split.Panel2.Controls.Add(pnlRight);
            _tabChat.Controls.Add(split);

            // Live Timer for generation feedback
            _generationTimer = new Timer { Interval = 1000 };
            _generationTimer.Tick += GenerationTimer_Tick;
        }

        private Button CreateTemplateButton(string title, string prompt)
        {
            var btn = new Button
            {
                Text = title,
                Width = 190,
                Height = 32,
                Margin = new Padding(0, 0, 0, 8),
                BackColor = Color.FromArgb(243, 242, 241),
                TextAlign = ContentAlignment.MiddleLeft,
                FlatStyle = FlatStyle.Flat
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(220, 220, 220);
            btn.Click += (s, e) =>
            {
                _txtPrompt.Text = prompt;
                _txtPrompt.Focus();
            };
            return btn;
        }

        private void SetupSchemaTab()
        {
            var pnlTop = new GroupBox
            {
                Text = " Solution Details ",
                Dock = DockStyle.Top,
                Height = 75,
                Padding = new Padding(10),
                BackColor = Color.White
            };

            var layoutSol = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4 };
            layoutSol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));
            layoutSol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));
            layoutSol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15F));
            layoutSol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 15F));

            _txtSolDisplayName = new TextBox { Dock = DockStyle.Fill };
            _txtSolUniqueName = new TextBox { Dock = DockStyle.Fill };
            _txtSolPrefix = new TextBox { Dock = DockStyle.Fill };
            _txtSolVersion = new TextBox { Dock = DockStyle.Fill };
            _txtSolVersion.TextChanged += (s, e) =>
            {
                if (_currentPlan != null && _currentPlan.Solution != null)
                {
                    _currentPlan.Solution.Version = _txtSolVersion.Text.Trim();
                }
                UpdateConnectionStatus();
            };

            layoutSol.Controls.Add(new Label { Text = "Display Name:", AutoSize = true }, 0, 0);
            layoutSol.Controls.Add(new Label { Text = "Unique Name:", AutoSize = true }, 1, 0);
            layoutSol.Controls.Add(new Label { Text = "Prefix:", AutoSize = true }, 2, 0);
            layoutSol.Controls.Add(new Label { Text = "Version:", AutoSize = true }, 3, 0);

            layoutSol.Controls.Add(_txtSolDisplayName, 0, 1);
            layoutSol.Controls.Add(_txtSolUniqueName, 1, 1);
            layoutSol.Controls.Add(_txtSolPrefix, 2, 1);
            layoutSol.Controls.Add(_txtSolVersion, 3, 1);

            pnlTop.Controls.Add(layoutSol);

            // Advanced automation options panel
            var pnlAdvanced = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(10, 5, 10, 5), BackColor = Color.FromArgb(245, 247, 250) };
            var flowOptions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight };

            _chkArrangeForm = new CheckBox { Text = "✨ Enterprise Forms (Tabs, 2/3-Col Sections & Subgrids)", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 18, 0), Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = Color.FromArgb(0, 90, 158) };
            _chkConfigureViews = new CheckBox { Text = "📊 Entity Views (Grid Columns)", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 18, 0), Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = Color.FromArgb(0, 120, 215) };
            _chkAddToSiteMap = new CheckBox { Text = "🗺️ App SiteMap Navigation (Dedicated Zone)", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 18, 0), Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = Color.FromArgb(16, 124, 65) };
            _chkGenerateClientScript = new CheckBox { Text = "📜 Client Script Logic", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 18, 0), Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = Color.FromArgb(112, 76, 178) };

            flowOptions.Controls.AddRange(new Control[] { _chkArrangeForm, _chkConfigureViews, _chkAddToSiteMap, _chkGenerateClientScript });
            pnlAdvanced.Controls.Add(flowOptions);

            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterDistance = 450
            };

            _treeSchema = new TreeView
            {
                Dock = DockStyle.Fill,
                CheckBoxes = true,
                Font = new Font("Segoe UI", 9.5F),
                BorderStyle = BorderStyle.FixedSingle
            };
            _treeSchema.AfterCheck += TreeSchema_AfterCheck;

            _rtbSummary = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9.5F),
                BorderStyle = BorderStyle.FixedSingle
            };

            split.Panel1.Controls.Add(_treeSchema);
            split.Panel2.Controls.Add(_rtbSummary);

            var pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(10), BackColor = Color.White };
            _btnDeployFromSchema = new Button
            {
                Text = "Confirm & Deploy to Dataverse",
                Dock = DockStyle.Right,
                Width = 240,
                BackColor = Color.FromArgb(0, 120, 212),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Enabled = false
            };
            _btnDeployFromSchema.Click += (s, e) => StartDeployment();

            _btnCleanFromSchema = new Button
            {
                Text = "🗑️ Clean Solution Components",
                Dock = DockStyle.Right,
                Width = 230,
                BackColor = Color.FromArgb(216, 59, 1),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnCleanFromSchema.Click += (s, e) => StartSolutionCleanup();

            pnlBottom.Controls.Add(_btnCleanFromSchema);
            pnlBottom.Controls.Add(_btnDeployFromSchema);

            _tabSchema.Controls.Add(split);
            _tabSchema.Controls.Add(pnlBottom);
            _tabSchema.Controls.Add(pnlAdvanced);
            _tabSchema.Controls.Add(pnlTop);
        }

        private void SetupLogsTab()
        {
            var pnlTop = new Panel { Dock = DockStyle.Top, Height = 75, Padding = new Padding(12), BackColor = Color.White };
            _lblLogStatus = new Label { Text = "Deployment Status: Idle", Font = new Font("Segoe UI", 10F, FontStyle.Bold), Dock = DockStyle.Top, Height = 22 };
            _progressBar = new ProgressBar { Dock = DockStyle.Bottom, Height = 24, Minimum = 0, Maximum = 100, Value = 0 };
            pnlTop.Controls.Add(_lblLogStatus);
            pnlTop.Controls.Add(_progressBar);

            _rtbLogs = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.FromArgb(240, 240, 240),
                Font = new Font("Consolas", 9.5F),
                BorderStyle = BorderStyle.None
            };

            var pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(10, 6, 10, 6), BackColor = Color.White };
            _btnCopyLogs = new Button { Text = "Copy Logs", Dock = DockStyle.Right, Width = 100, BackColor = Color.WhiteSmoke };
            _btnCopyLogs.Click += (s, e) => { if (!string.IsNullOrEmpty(_rtbLogs.Text)) Clipboard.SetText(_rtbLogs.Text); };

            _btnClearLogs = new Button { Text = "Clear Logs", Dock = DockStyle.Right, Width = 100, BackColor = Color.WhiteSmoke, Margin = new Padding(0, 0, 10, 0) };
            _btnClearLogs.Click += (s, e) => _rtbLogs.Clear();

            pnlBottom.Controls.AddRange(new Control[] { _btnCopyLogs, _btnClearLogs });

            _tabLogs.Controls.Add(_rtbLogs);
            _tabLogs.Controls.Add(pnlBottom);
            _tabLogs.Controls.Add(pnlTop);
        }

        #endregion

        #region Lifecycle & Connection

        private void TextToSolutionControl_Load(object sender, EventArgs e)
        {
            if (!SettingsManager.Instance.TryLoad(typeof(TextToSolutionControl), out _settings))
            {
                _settings = new PluginSettings();
            }

            AppendChatMessage("System", "Welcome to Text-to-Solution AI!\nDescribe the tables, fields, and relationships you need, or select a template on the left. The AI will generate a complete Dataverse Solution schema with 3-column form layouts and navigation for review before deploying.");
            UpdateConnectionStatus();
        }

        public override void UpdateConnection(Microsoft.Xrm.Sdk.IOrganizationService newService, McTools.Xrm.Connection.ConnectionDetail detail, string actionName, object parameter)
        {
            base.UpdateConnection(newService, detail, actionName, parameter);
            UpdateConnectionStatus();
        }

        private void UpdateConnectionStatus()
        {
            string solVersion = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.Version))
                ? _currentPlan.Solution.Version
                : (_txtSolVersion != null && !string.IsNullOrWhiteSpace(_txtSolVersion.Text) ? _txtSolVersion.Text.Trim() : "1.0.0.0");

            if (this.ConnectionDetail != null)
            {
                _tslConnectionStatus.Text = string.Format("Connected: {0} ({1}) | Solution Version: {2}", 
                    this.ConnectionDetail.OrganizationFriendlyName, 
                    this.ConnectionDetail.Organization, 
                    solVersion);
                _tslConnectionStatus.ForeColor = Color.FromArgb(16, 124, 65); // Green
            }
            else
            {
                _tslConnectionStatus.Text = string.Format("Not connected to Dataverse | Solution Version: {0}", solVersion);
                _tslConnectionStatus.ForeColor = Color.Red;
            }
        }

        #endregion

        #region AI Chat Generation

        private void GenerationTimer_Tick(object sender, EventArgs e)
        {
            _secondsElapsed++;

            string statusText;
            if (_secondsElapsed <= 2)
            {
                statusText = string.Format("Calling {0} ({1})... Sending architectural prompt...", 
                    _settings.AiProvider, 
                    (_settings.AiProvider == "Claude" ? _settings.ClaudeModel : _settings.GeminiModel));
            }
            else if (_secondsElapsed <= 5)
            {
                statusText = "Designing custom Dataverse tables, typed columns & primary name fields...";
            }
            else if (_secondsElapsed <= 8)
            {
                statusText = "Structuring 3-column Form layout, sections & 1:N relationships...";
            }
            else if (_secondsElapsed <= 11)
            {
                statusText = "Generating client JavaScript logic & SiteMap navigation XML...";
            }
            else
            {
                statusText = "Validating JSON schema structure and preparing review architecture...";
            }

            _lblGeneratingTitle.Text = string.Format("🤖 AI is Generating Solution Schema... ({0}s elapsed)", _secondsElapsed);
            _lblGeneratingDetail.Text = statusText;
            _btnSend.Text = string.Format("⏳ Generating ({0}s)...", _secondsElapsed);
            _lblChatStatus.Text = string.Format("⏳ {0} ({1}s)", statusText, _secondsElapsed);

            _pnlGenerating.Refresh();
            _btnSend.Refresh();
            _lblChatStatus.Refresh();
        }

        private async void BtnSend_Click(object sender, EventArgs e)
        {
            if (_isGenerating) return;

            string prompt = _txtPrompt.Text.Trim();
            if (string.IsNullOrWhiteSpace(prompt) || prompt.StartsWith("Describe the solution"))
            {
                MessageBox.Show("Please enter a description for the solution you want to build.", "Prompt Required", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Check API Key
            bool hasKey = (_settings.AiProvider == "Claude") ? !string.IsNullOrWhiteSpace(_settings.ClaudeApiKey) : !string.IsNullOrWhiteSpace(_settings.GeminiApiKey);
            if (!hasKey)
            {
                string msg = string.Format("Your {0} API key is not configured yet.\nWould you like to open Settings now to enter it?", _settings.AiProvider);
                var dialogResult = MessageBox.Show(msg, "API Key Required", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dialogResult == DialogResult.Yes)
                {
                    OpenSettingsDialog();
                }
                return;
            }

            // Set Generating State
            _isGenerating = true;
            _secondsElapsed = 0;
            this.Cursor = Cursors.WaitCursor;

            string activeModel = (_settings.AiProvider == "Claude" ? _settings.ClaudeModel : _settings.GeminiModel);

            // Instant visual feedback: Amber button, visible progress banner, dynamic title
            _btnSend.Text = "⏳ Generating (0s)...";
            _btnSend.BackColor = Color.FromArgb(202, 80, 16); // Amber
            _btnSend.ForeColor = Color.White;

            _lblGeneratingTitle.Text = "🤖 AI Architect is Generating Solution Schema... (0s)";
            _lblGeneratingDetail.Text = string.Format("Contacting {0} ({1}) • Designing tables, columns, 3-column forms, scripts & sitemap...", _settings.AiProvider, activeModel);
            _pnlGenerating.Visible = true;
            _pnlGenerating.BringToFront();

            _lblChatStatus.Text = string.Format("⏳ Calling {0} ({1})...", _settings.AiProvider, activeModel);
            _lblChatStatus.ForeColor = Color.FromArgb(202, 80, 16);

            AppendChatMessage("You", prompt);
            AppendChatMessage("System", string.Format("⏳ Contacting {0} ({1})...\nAI is generating your complete Dataverse Solution with tables, typed columns, 3-column forms, scripts, and sitemap navigation.\nPlease wait a moment...", _settings.AiProvider, activeModel));

            // Force immediate repaint on UI thread
            _pnlGenerating.Refresh();
            _btnSend.Refresh();
            _lblChatStatus.Refresh();
            Application.DoEvents();

            // Start live timer
            _generationTimer.Start();

            try
            {
                SolutionPlan plan;
                if (_chkEnterpriseMode != null && _chkEnterpriseMode.Checked)
                {
                    plan = await _aiService.GenerateEnterpriseSolutionAsync(prompt, _settings, (agentStatus, curr, tot) =>
                    {
                        _lblGeneratingTitle.Text = string.Format("🤖 [Enterprise Mode] {0}", agentStatus);
                        _lblGeneratingDetail.Text = agentStatus;
                        _lblChatStatus.Text = string.Format("⏳ {0}", agentStatus);
                        _pnlGenerating.Refresh();
                        _btnSend.Refresh();
                        _lblChatStatus.Refresh();
                        Application.DoEvents();
                    });
                }
                else
                {
                    plan = await _aiService.GenerateSolutionAsync(prompt, _settings);
                }

                _currentPlan = plan;

                string aiMessage = string.Format(
                    "Solution schema generated successfully!\n\n" +
                    "• Solution: {0} ({1})\n" +
                    "• Tables ({2}): {3}\n" +
                    "• Form Layout: 3 Columns with Sections (General, Details, Notes)\n" +
                    "• Navigation: SiteMap Group auto-injection\n\n" +
                    "{4}\n\n" +
                    "👉 Switched to 'Schema Review' tab so you can review and select what to deploy.",
                    plan.Solution.DisplayName,
                    plan.Solution.UniqueName,
                    plan.Tables.Count,
                    string.Join(", ", plan.Tables.Select(t => t.DisplayName)),
                    plan.Summary);

                AppendChatMessage("AI Architect", aiMessage);

                RenderSchemaPlan(plan);
                _tsbDeploy.Enabled = true;
                _btnDeployFromSchema.Enabled = true;
                _tsbExportJson.Enabled = true;

                _tabControl.SelectedTab = _tabSchema;
                _lblChatStatus.Text = "Schema generated! Review items and click Deploy.";
            }
            catch (Exception ex)
            {
                AppendChatMessage("Error", "Failed to generate solution schema:\n" + ex.Message);
                _lblChatStatus.Text = "Error generating schema. Check API key or prompt.";
                MessageBox.Show("Error generating solution schema:\n\n" + ex.Message, "AI Generation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _generationTimer.Stop();
                _pnlGenerating.Visible = false;
                _btnSend.Text = "Generate Solution Schema";
                _btnSend.BackColor = Color.FromArgb(0, 120, 212);
                _btnSend.ForeColor = Color.White;
                _btnSend.Cursor = Cursors.Hand;
                _lblChatStatus.ForeColor = Color.Gray;
                _isGenerating = false;
                this.Cursor = Cursors.Default;
            }
        }

        private void AppendChatMessage(string sender, string message)
        {
            _rtbChat.SelectionStart = _rtbChat.TextLength;
            _rtbChat.SelectionLength = 0;

            Color headerColor = Color.FromArgb(0, 120, 212);
            if (sender == "You") headerColor = Color.FromArgb(16, 124, 65);
            else if (sender == "Error") headerColor = Color.Red;
            else if (sender == "System") headerColor = Color.DimGray;

            _rtbChat.SelectionFont = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            _rtbChat.SelectionColor = headerColor;
            _rtbChat.AppendText(string.Format("[{0:HH:mm:ss}] {1}:\n", DateTime.Now, sender));

            _rtbChat.SelectionFont = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            _rtbChat.SelectionColor = Color.FromArgb(32, 31, 30);
            _rtbChat.AppendText(message + "\n\n");
            _rtbChat.ScrollToCaret();
        }

        #endregion

        #region Schema Rendering

        private void RenderSchemaPlan(SolutionPlan plan)
        {
            if (plan == null) return;

            _txtSolDisplayName.Text = plan.Solution.DisplayName;
            _txtSolUniqueName.Text = plan.Solution.UniqueName;
            _txtSolPrefix.Text = plan.Solution.PublisherPrefix;
            _txtSolVersion.Text = plan.Solution.Version;
            UpdateConnectionStatus();

            _chkArrangeForm.Checked = plan.Solution.ArrangeFormLayout;
            if (_chkConfigureViews != null) _chkConfigureViews.Checked = plan.Solution.ConfigureViews;
            _chkAddToSiteMap.Checked = plan.Solution.AddToSiteMap;
            _chkGenerateClientScript.Checked = plan.Solution.GenerateClientScript;

            _treeSchema.Nodes.Clear();
            var root = new TreeNode(string.Format("📦 Solution: {0} ({1})", plan.Solution.DisplayName, plan.Solution.UniqueName))
            {
                Checked = true,
                Tag = plan.Solution
            };

            foreach (var table in plan.Tables)
            {
                var tableNode = new TreeNode(string.Format("📁 Table: {0} [{1}]", table.DisplayName, table.SchemaName))
                {
                    Checked = table.IsSelected,
                    Tag = table
                };

                // Primary Attribute
                var primaryNode = new TreeNode(string.Format("🔑 Primary: {0} [{1}] (Text)", table.PrimaryAttributeDisplayName, table.PrimaryAttributeName))
                {
                    Checked = true,
                    ForeColor = Color.DarkSlateBlue
                };
                tableNode.Nodes.Add(primaryNode);

                // Attributes
                if (table.Attributes != null && table.Attributes.Count > 0)
                {
                    var attrsNode = new TreeNode(string.Format("📑 Attributes ({0})", table.Attributes.Count)) { Checked = true };
                    foreach (var attr in table.Attributes)
                    {
                        string details = attr.DataType;
                        if (attr.DataType == "Choice" && attr.ChoiceOptions != null)
                        {
                            details += string.Format(" [{0}]", string.Join(", ", attr.ChoiceOptions));
                        }

                        var attrNode = new TreeNode(string.Format("• {0} [{1}] — {2}{3}", attr.DisplayName, attr.SchemaName, details, (attr.IsRequired ? " *" : "")))
                        {
                            Checked = attr.IsSelected,
                            Tag = attr
                        };
                        attrsNode.Nodes.Add(attrNode);
                    }
                    tableNode.Nodes.Add(attrsNode);
                }

                // Relationships
                if (table.Relationships != null && table.Relationships.Count > 0)
                {
                    var relsNode = new TreeNode(string.Format("🔗 Relationships ({0})", table.Relationships.Count)) { Checked = true };
                    foreach (var rel in table.Relationships)
                    {
                        var relNode = new TreeNode(string.Format("Lookup: {0} -> Parent: {1}", rel.LookupAttributeDisplayName, rel.ParentTable))
                        {
                            Checked = rel.IsSelected,
                            Tag = rel
                        };
                        relsNode.Nodes.Add(relNode);
                    }
                    tableNode.Nodes.Add(relsNode);
                }

                // Client Scripts
                if (table.ClientScripts != null && table.ClientScripts.Count > 0)
                {
                    var scriptsNode = new TreeNode(string.Format("📜 Client Scripts ({0})", table.ClientScripts.Count))
                    {
                        Checked = true,
                        ForeColor = Color.Teal
                    };
                    foreach (var script in table.ClientScripts)
                    {
                        int handlerCount = (script.EventHandlers != null) ? script.EventHandlers.Count : 0;
                        var scriptNode = new TreeNode(string.Format("📜 {0} ({1} handlers)", script.ScriptName, handlerCount))
                        {
                            Checked = true,
                            Tag = script
                        };
                        if (script.EventHandlers != null)
                        {
                            foreach (var eh in script.EventHandlers)
                            {
                                string targetInfo = string.IsNullOrWhiteSpace(eh.FieldTarget) ? "" : string.Format(" (Field: {0})", eh.FieldTarget);
                                var ehNode = new TreeNode(string.Format("• [{0}] {1}{2}", eh.EventType, eh.FunctionName, targetInfo))
                                {
                                    Checked = true,
                                    ForeColor = Color.DarkSlateGray
                                };
                                scriptNode.Nodes.Add(ehNode);
                            }
                        }
                        scriptsNode.Nodes.Add(scriptNode);
                    }
                    tableNode.Nodes.Add(scriptsNode);
                }

                // Automation badges
                var automationsNode = new TreeNode("⚡ Automations: 3-Col Form Layout, JS Script & SiteMap SubArea")
                {
                    Checked = true,
                    ForeColor = Color.DarkGreen
                };
                tableNode.Nodes.Add(automationsNode);

                root.Nodes.Add(tableNode);
            }

            _treeSchema.Nodes.Add(root);
            root.ExpandAll();

            // Render summary and recommendations
            _rtbSummary.Clear();
            _rtbSummary.SelectionFont = new Font("Segoe UI", 11F, FontStyle.Bold);
            _rtbSummary.AppendText("Architecture & Automations Summary\n\n");

            _rtbSummary.SelectionFont = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            _rtbSummary.AppendText(string.Format("• Form Layout: Arranged into 3-column rows across General, Details, and Notes sections.\n" +
                                                 "• SiteMap Navigation: Tables will be automatically added to the active App navigation.\n" +
                                                 "• Client Scripts: Scaffolded JavaScript WebResource registered on form OnLoad.\n\n" +
                                                 "{0}\n\n", plan.Summary ?? "No summary provided."));

            if (plan.Recommendations != null && plan.Recommendations.Count > 0)
            {
                _rtbSummary.SelectionFont = new Font("Segoe UI", 10F, FontStyle.Bold);
                _rtbSummary.AppendText("Architect Recommendations:\n");
                _rtbSummary.SelectionFont = new Font("Segoe UI", 9.5F, FontStyle.Regular);
                foreach (var rec in plan.Recommendations)
                {
                    _rtbSummary.AppendText(string.Format("• {0}\n", rec));
                }
            }
        }

        private void TreeSchema_AfterCheck(object sender, TreeViewEventArgs e)
        {
            if (e.Action == TreeViewAction.Unknown) return;

            bool isChecked = e.Node.Checked;

            if (e.Node.Tag is TablePlan)
            {
                ((TablePlan)e.Node.Tag).IsSelected = isChecked;
            }
            else if (e.Node.Tag is AttributePlan)
            {
                ((AttributePlan)e.Node.Tag).IsSelected = isChecked;
            }
            else if (e.Node.Tag is RelationshipPlan)
            {
                ((RelationshipPlan)e.Node.Tag).IsSelected = isChecked;
            }

            foreach (TreeNode child in e.Node.Nodes)
            {
                child.Checked = isChecked;
            }
        }

        #endregion

        #region Deployment Execution

        private void StartDeployment()
        {
            if (_currentPlan == null)
            {
                MessageBox.Show("Please generate or import a solution schema first.", "No Schema", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (this.Service == null)
            {
                MessageBox.Show("You are not connected to a Dataverse environment.\nPlease connect via the XrmToolBox connection manager first.", "Not Connected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Sync top textboxes & checkboxes back into plan
            _currentPlan.Solution.DisplayName = _txtSolDisplayName.Text.Trim();
            _currentPlan.Solution.UniqueName = _txtSolUniqueName.Text.Trim();
            _currentPlan.Solution.PublisherPrefix = _txtSolPrefix.Text.Trim();
            _currentPlan.Solution.Version = _txtSolVersion.Text.Trim();

            _currentPlan.Solution.ArrangeFormLayout = _chkArrangeForm.Checked;
            _currentPlan.Solution.ConfigureViews = (_chkConfigureViews != null && _chkConfigureViews.Checked);
            _currentPlan.Solution.AddToSiteMap = _chkAddToSiteMap.Checked;
            _currentPlan.Solution.GenerateClientScript = _chkGenerateClientScript.Checked;

            string confirmPrompt = string.Format(
                "Are you sure you want to deploy solution '{0}' into the connected environment '{1}'?\n\n" +
                "This will:\n" +
                "• Create publisher, solution, tables, and typed columns\n" +
                "• Configure 1:N entity relationships\n" +
                (_currentPlan.Solution.ArrangeFormLayout ? "• ✨ Auto-arrange Main Forms into 3-column structured sections\n" : "") +
                (_currentPlan.Solution.ConfigureViews ? "• 📊 Configure entity views with typed business grid columns\n" : "") +
                (_currentPlan.Solution.GenerateClientScript ? "• 📜 Generate & link JavaScript form scripts\n" : "") +
                (_currentPlan.Solution.AddToSiteMap ? "• 🗺️ Create dedicated Zone, Groups, and SubAreas in SiteMap navigation\n" : "") +
                "• Publish all customizations",
                _currentPlan.Solution.DisplayName,
                (this.ConnectionDetail != null ? this.ConnectionDetail.OrganizationFriendlyName : "Connected Org"));

            var confirm = MessageBox.Show(confirmPrompt, "Confirm Deployment", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            _tabControl.SelectedTab = _tabLogs;
            _lblLogStatus.Text = "Deployment in progress...";
            _progressBar.Value = 0;
            _rtbLogs.Clear();

            _tsbDeploy.Enabled = false;
            _btnDeployFromSchema.Enabled = false;

            WorkAsync(new WorkAsyncInfo
            {
                Message = "Deploying solution, 3-column form layouts, scripts, and sitemap to Dataverse...",
                Work = (worker, args) =>
                {
                    var deployer = new DataverseDeploymentService(
                        this.Service,
                        (msg, level) => worker.ReportProgress(0, new DeploymentLogEntry { Message = msg, Level = level }),
                        (pct, status) => worker.ReportProgress(pct, status)
                    );

                    deployer.Deploy(_currentPlan);
                },
                ProgressChanged = (args) =>
                {
                    if (args.UserState is DeploymentLogEntry)
                    {
                        AppendLogEntry((DeploymentLogEntry)args.UserState);
                    }
                    else if (args.UserState is string)
                    {
                        _lblLogStatus.Text = (string)args.UserState;
                        if (args.ProgressPercentage > 0 && args.ProgressPercentage <= 100)
                        {
                            _progressBar.Value = args.ProgressPercentage;
                        }
                    }
                },
                PostWorkCallBack = (args) =>
                {
                    _tsbDeploy.Enabled = true;
                    _btnDeployFromSchema.Enabled = true;

                    if (args.Error != null)
                    {
                        _lblLogStatus.Text = "Deployment failed!";
                        AppendLogEntry(new DeploymentLogEntry { Level = LogLevel.Error, Message = "CRITICAL ERROR: " + args.Error.Message });
                        MessageBox.Show("Deployment encountered an error:\n\n" + args.Error.Message, "Deployment Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        _lblLogStatus.Text = "Deployment completed successfully!";
                        _progressBar.Value = 100;
                        MessageBox.Show("Dataverse Solution, Tables, 3-Column Form Layouts, Client Scripts, and SiteMap navigation have been deployed and published successfully!", "Deployment Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
            });
        }

        private void StartSolutionCleanup()
        {
            if (this.Service == null)
            {
                MessageBox.Show("You are not connected to a Dataverse environment.\nPlease connect via the XrmToolBox connection manager first.", "Not Connected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string initialSol = "AMDIE";
            if (_txtSolUniqueName != null && !string.IsNullOrWhiteSpace(_txtSolUniqueName.Text))
            {
                initialSol = _txtSolUniqueName.Text.Trim();
            }
            else if (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
            {
                initialSol = _currentPlan.Solution.UniqueName;
            }

            string initialPfx = "dxc";
            if (_txtSolPrefix != null && !string.IsNullOrWhiteSpace(_txtSolPrefix.Text))
            {
                initialPfx = _txtSolPrefix.Text.Trim();
            }
            else if (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix))
            {
                initialPfx = _currentPlan.Solution.PublisherPrefix;
            }

            using (var dlg = new CleanSolutionDialog(initialSol, initialPfx))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string targetSol = dlg.SolutionUniqueName;
                string targetPfx = dlg.PublisherPrefix;

                _tabControl.SelectedTab = _tabLogs;
                _lblLogStatus.Text = string.Format("Cleaning solution '{0}' and all '{1}_*' components...", targetSol, targetPfx);
                _progressBar.Value = 0;
                _rtbLogs.Clear();

                _tsbDeploy.Enabled = false;
                _btnDeployFromSchema.Enabled = false;
                _tsbCleanSolution.Enabled = false;
                if (_btnCleanFromSchema != null) _btnCleanFromSchema.Enabled = false;

                WorkAsync(new WorkAsyncInfo
                {
                    Message = string.Format("Cleaning solution '{0}' and '{1}_*' components from Dataverse...", targetSol, targetPfx),
                    Work = (worker, args) =>
                    {
                        var deployer = new DataverseDeploymentService(
                            this.Service,
                            (msg, level) => worker.ReportProgress(0, new DeploymentLogEntry { Message = msg, Level = level }),
                            (pct, status) => worker.ReportProgress(pct, status)
                        );

                        deployer.DeleteSolutionAndComponents(targetSol, targetPfx, _currentPlan);
                    },
                    ProgressChanged = (args) =>
                    {
                        if (args.UserState is DeploymentLogEntry)
                        {
                            AppendLogEntry((DeploymentLogEntry)args.UserState);
                        }
                        else if (args.UserState is string)
                        {
                            _lblLogStatus.Text = (string)args.UserState;
                            if (args.ProgressPercentage > 0 && args.ProgressPercentage <= 100)
                            {
                                _progressBar.Value = args.ProgressPercentage;
                            }
                        }
                    },
                    PostWorkCallBack = (args) =>
                    {
                        _tsbDeploy.Enabled = (_currentPlan != null);
                        _btnDeployFromSchema.Enabled = (_currentPlan != null);
                        _tsbCleanSolution.Enabled = true;
                        if (_btnCleanFromSchema != null) _btnCleanFromSchema.Enabled = true;

                        if (args.Error != null)
                        {
                            _lblLogStatus.Text = "Cleanup failed!";
                            AppendLogEntry(new DeploymentLogEntry { Level = LogLevel.Error, Message = "CRITICAL CLEANUP ERROR: " + args.Error.Message });
                            MessageBox.Show("Cleanup encountered an error:\n\n" + args.Error.Message, "Cleanup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                        else
                        {
                            _lblLogStatus.Text = "Cleanup completed successfully!";
                            _progressBar.Value = 100;
                            MessageBox.Show(
                                string.Format("Solution '{0}' and all '{1}_*' components (tables, lookups, form scripts, and sitemap navigation) were completely wiped from Dataverse!", targetSol, targetPfx),
                                "Cleanup Complete",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                    }
                });
            }
        }

        private void AppendLogEntry(DeploymentLogEntry entry)
        {
            _rtbLogs.SelectionStart = _rtbLogs.TextLength;
            _rtbLogs.SelectionLength = 0;

            Color color = Color.White;
            string prefix = "[INFO]";

            switch (entry.Level)
            {
                case LogLevel.Success:
                    color = Color.LightGreen;
                    prefix = "[SUCCESS]";
                    break;
                case LogLevel.Warning:
                    color = Color.Orange;
                    prefix = "[WARNING]";
                    break;
                case LogLevel.Error:
                    color = Color.Red;
                    prefix = "[ERROR]";
                    break;
            }

            _rtbLogs.SelectionColor = color;
            _rtbLogs.AppendText(string.Format("{0:HH:mm:ss} {1} {2}\n", entry.Timestamp, prefix, entry.Message));
            _rtbLogs.ScrollToCaret();
        }

        #endregion

        #region ToolStrip Actions

        private void TsbSettings_Click(object sender, EventArgs e)
        {
            OpenSettingsDialog();
        }

        private void OpenSettingsDialog()
        {
            using (var dlg = new SettingsDialog(_settings))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _settings = dlg.CurrentSettings;
                    SettingsManager.Instance.Save(typeof(TextToSolutionControl), _settings);
                    string activeModel = (_settings.AiProvider == "Claude" ? _settings.ClaudeModel : _settings.GeminiModel);
                    _lblChatStatus.Text = string.Format("Configured AI: {0} ({1})", _settings.AiProvider, activeModel);
                }
            }
        }

        private void TsbExportJson_Click(object sender, EventArgs e)
        {
            if (_currentPlan == null) return;

            using (var sfd = new SaveFileDialog { Filter = "JSON Files (*.json)|*.json", FileName = string.Format("{0}_schema.json", _currentPlan.Solution.UniqueName) })
            {
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    string json = SchemaJsonParser.Serialize(_currentPlan);
                    File.WriteAllText(sfd.FileName, json);
                    MessageBox.Show("Schema exported successfully!", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void TsbImportJson_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog { Filter = "JSON Files (*.json)|*.json" })
            {
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        string json = File.ReadAllText(ofd.FileName);
                        var plan = SchemaJsonParser.Parse(json);
                        _currentPlan = plan;
                        RenderSchemaPlan(plan);
                        _tsbDeploy.Enabled = true;
                        _btnDeployFromSchema.Enabled = true;
                        _tsbExportJson.Enabled = true;
                        _tabControl.SelectedTab = _tabSchema;
                        MessageBox.Show("Schema imported successfully!", "Import", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Failed to parse JSON file:\n" + ex.Message, "Import Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void TsbClearChat_Click(object sender, EventArgs e)
        {
            _rtbChat.Clear();
            _txtPrompt.Clear();
            AppendChatMessage("System", "Chat cleared. Ready for a new solution requirement!");
        }

        #endregion
    }
}
