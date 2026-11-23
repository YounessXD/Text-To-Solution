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
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services.Modification;
using DataverseAI.TextToSolution.AppCode.Services;
using DataverseAI.TextToSolution.AppCode.Helpers;
using DataverseAI.TextToSolution.Forms;
using ChangeType = DataverseAI.TextToSolution.AppCode.Models.Modification.ChangeType;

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
        private ToolStripComboBox _tscSolutions;
        private ToolStripButton _tsbLoadSolution;
        private ToolStripButton _tsbRefreshSolutions;
        private ToolStripButton _tsbDeploy;
        private ToolStripButton _tsbHistory;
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

        // Schema Review Tab & AI Copilot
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

        // Copilot Controls
        private Button _btnTargetTableDropdown;
        private ToolStripDropDown _popupTargetTable;
        private CheckedListBox _clbTargetTables;
        private CheckBox _chkScopeMainForm;
        private CheckBox _chkScopeViews;
        private CheckBox _chkScopeOtherForms;
        private CheckBox _chkScopeMetadata;
        private CheckBox _chkScopeFormulas;
        private CheckBox _chkScopeJavaScript;
        private Label _lblScopeSummary;
        private TextBox _txtCopilotPrompt;
        private Button _btnApplyCopilot;
        private Button _btnCopilotHistory;
        private Label _lblCopilotStatus;

        // Previews & Tree ContextMenu
        private TabControl _tcPreviews;
        private RichTextBox _rtbJsPreview;
        private RichTextBox _rtbFormPreview;
        private ContextMenuStrip _cmsTreeAction;
        private TablePlan _focusedTable;
        private bool _isLiveSolutionLoaded = false;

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

            _tscSolutions = new ToolStripComboBox("SolutionsDropdown")
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 220,
                ToolTipText = "Select an unmanaged solution from connected Dataverse environment"
            };
            _tscSolutions.SelectedIndexChanged += (s, e) =>
            {
                _tsbLoadSolution.Enabled = (_tscSolutions.SelectedItem != null && this.Service != null);
            };

            _tsbLoadSolution = new ToolStripButton("📂 Load Solution", null, (s, e) => LoadSelectedSolution())
            {
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 90, 158),
                Enabled = false,
                ToolTipText = "Reverse-engineer the selected live solution into SolutionPlan"
            };

            _tsbRefreshSolutions = new ToolStripButton("🔄", null, (s, e) => LoadUnmanagedSolutionsDropdown())
            {
                ToolTipText = "Refresh list of unmanaged solutions from Dataverse"
            };

            _tsbDeploy = new ToolStripButton("Deploy to Dataverse", null, (s, e) => StartDeployment()) { Enabled = false, ForeColor = Color.FromArgb(0, 120, 212), Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            _tsbHistory = new ToolStripButton("🕒 Git History & Rollback", null, (s, e) => OpenVersionHistoryDialog())
            {
                ForeColor = Color.FromArgb(111, 66, 193),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ToolTipText = "Open Git-style Version History, inspect Before/After XML & layout diffs, and rollback to any previous state"
            };
            _tsbCleanSolution = new ToolStripButton("🗑️ Clean / Delete Solution Components", null, (s, e) => StartSolutionCleanup()) { ForeColor = Color.FromArgb(180, 0, 0), Font = new Font("Segoe UI", 9F, FontStyle.Bold), ToolTipText = "Wipe an unmanaged solution and its components from Dataverse" };
            _tsbExportJson = new ToolStripButton("Export Schema", null, TsbExportJson_Click) { Enabled = false };
            _tsbImportJson = new ToolStripButton("Import Schema", null, TsbImportJson_Click);
            _tsbClearChat = new ToolStripButton("Clear Chat", null, TsbClearChat_Click);

            _tslConnectionStatus = new ToolStripLabel("Not connected") { Alignment = ToolStripItemAlignment.Right, ForeColor = Color.Red, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };

            _toolStrip.Items.AddRange(new ToolStripItem[]
            {
                _tsbSettings,
                new ToolStripSeparator(),
                new ToolStripLabel("Live Solution:") { Font = new Font("Segoe UI", 8.5F, FontStyle.Italic) },
                _tscSolutions,
                _tsbLoadSolution,
                _tsbRefreshSolutions,
                new ToolStripSeparator(),
                _tsbDeploy,
                _tsbHistory,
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
                SplitterDistance = 460
            };

            // Left: TreeView with Action Legend
            var pnlTreeContainer = new Panel { Dock = DockStyle.Fill };
            var pnlLegend = new Panel
            {
                Dock = DockStyle.Top,
                Height = 26,
                BackColor = Color.FromArgb(243, 242, 241),
                Padding = new Padding(6, 4, 6, 4)
            };
            var lblLegend = new Label
            {
                Text = "🟢 [+ Create]   🟡 [~ Update]   🔴 [- Delete]   ⚪ [Unchanged]",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = Color.FromArgb(64, 64, 64)
            };
            pnlLegend.Controls.Add(lblLegend);

            _treeSchema = new TreeView
            {
                Dock = DockStyle.Fill,
                CheckBoxes = true,
                Font = new Font("Segoe UI", 9.5F),
                BorderStyle = BorderStyle.FixedSingle
            };
            _treeSchema.AfterCheck += TreeSchema_AfterCheck;
            _treeSchema.AfterSelect += TreeSchema_AfterSelect;
            _treeSchema.NodeMouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Right)
                {
                    _treeSchema.SelectedNode = e.Node;
                    UpdateFocusedTableFromNode(e.Node);
                }
            };

            SetupTreeContextMenu();
            _treeSchema.ContextMenuStrip = _cmsTreeAction;

            pnlTreeContainer.Controls.Add(_treeSchema);
            pnlTreeContainer.Controls.Add(pnlLegend);
            split.Panel1.Controls.Add(pnlTreeContainer);

            // Right: AI Copilot panel (top) and multi-tab previews (bottom)
            var splitRight = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 220,
                Panel1MinSize = 180
            };

            var pnlCopilot = SetupCopilotPanel();
            splitRight.Panel1.Controls.Add(pnlCopilot);

            _tcPreviews = new TabControl { Dock = DockStyle.Fill, Padding = new Point(10, 5) };
            var tpSummary = new TabPage("📋 Architecture & Diff Summary");
            var tpJs = new TabPage("📜 JavaScript Code Preview");
            var tpForm = new TabPage("📐 Form Layout Preview");

            _rtbSummary = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9.5F),
                BorderStyle = BorderStyle.FixedSingle
            };
            tpSummary.Controls.Add(_rtbSummary);

            _rtbJsPreview = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.FromArgb(220, 220, 220),
                Font = new Font("Consolas", 9.5F),
                BorderStyle = BorderStyle.FixedSingle,
                Text = "// Select a table to view its client-side JavaScript WebResource"
            };
            tpJs.Controls.Add(_rtbJsPreview);

            _rtbFormPreview = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(250, 250, 252),
                ForeColor = Color.FromArgb(40, 40, 40),
                Font = new Font("Consolas", 9.5F),
                BorderStyle = BorderStyle.FixedSingle,
                Text = "// Select a table to view its Main Form layout architecture"
            };
            tpForm.Controls.Add(_rtbFormPreview);

            _tcPreviews.TabPages.AddRange(new TabPage[] { tpSummary, tpJs, tpForm });
            splitRight.Panel2.Controls.Add(_tcPreviews);

            split.Panel2.Controls.Add(splitRight);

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

        #region AI Copilot Panel & Visual Diff

        private Control SetupCopilotPanel()
        {
            var gbCopilot = new GroupBox
            {
                Text = " 💬 AI Copilot — Modify Solution & Form Layout ",
                Dock = DockStyle.Fill,
                Padding = new Padding(8),
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };

            var pnlTop = new Panel { Dock = DockStyle.Top, Height = 62, Padding = new Padding(0, 0, 0, 4) };

            var pnlRow1 = new Panel { Dock = DockStyle.Top, Height = 28 };
            var lblTable = new Label
            {
                Text = "🎯 Target Table:",
                AutoSize = true,
                Dock = DockStyle.Left,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 90, 158),
                Padding = new Padding(0, 4, 8, 0)
            };

            _clbTargetTables = new CheckedListBox
            {
                CheckOnClick = true,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                Width = 340,
                Height = 160
            };
            _clbTargetTables.ItemCheck += ClbTargetTables_ItemCheck;

            var host = new ToolStripControlHost(_clbTargetTables)
            {
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                AutoSize = false,
                Width = 340,
                Height = 160
            };

            _popupTargetTable = new ToolStripDropDown
            {
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                DropShadowEnabled = true
            };
            _popupTargetTable.Items.Add(host);

            _btnTargetTableDropdown = new Button
            {
                Text = "🎯 Select Target Table...  ▼",
                Width = 340,
                Dock = DockStyle.Left,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                BackColor = Color.White,
                FlatStyle = FlatStyle.Standard,
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.Hand
            };
            _btnTargetTableDropdown.Click += (s, e) =>
            {
                if (_popupTargetTable.Visible)
                {
                    _popupTargetTable.Close();
                }
                else
                {
                    _popupTargetTable.Show(_btnTargetTableDropdown, 0, _btnTargetTableDropdown.Height);
                }
            };

            _lblScopeSummary = new Label
            {
                Text = "Target: [None] | Active Scopes: Main Form",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                ForeColor = Color.FromArgb(0, 90, 158)
            };

            pnlRow1.Controls.Add(_lblScopeSummary);
            pnlRow1.Controls.Add(_btnTargetTableDropdown);
            pnlRow1.Controls.Add(lblTable);

            var pnlRow2 = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 28,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 2, 0, 0)
            };

            var lblScopes = new Label
            {
                Text = "Scopes:",
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(80, 80, 80),
                Margin = new Padding(0, 4, 8, 0)
            };

            _chkScopeMainForm = new CheckBox
            {
                Text = "Main Form",
                Checked = true,
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                Margin = new Padding(0, 3, 12, 0)
            };
            _chkScopeMainForm.CheckedChanged += (s, e) => UpdateScopeSummary();

            _chkScopeViews = new CheckBox
            {
                Text = "Views",
                Checked = false,
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                Margin = new Padding(0, 3, 12, 0)
            };
            _chkScopeViews.CheckedChanged += (s, e) => UpdateScopeSummary();

            _chkScopeOtherForms = new CheckBox
            {
                Text = "Other Forms",
                Checked = false,
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                Margin = new Padding(0, 3, 12, 0)
            };
            _chkScopeOtherForms.CheckedChanged += (s, e) => UpdateScopeSummary();

            _chkScopeMetadata = new CheckBox
            {
                Text = "Metadata",
                Checked = false,
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                Margin = new Padding(0, 3, 12, 0)
            };
            _chkScopeMetadata.CheckedChanged += (s, e) => UpdateScopeSummary();

            _chkScopeFormulas = new CheckBox
            {
                Text = "Formulas",
                Checked = false,
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                Margin = new Padding(0, 3, 12, 0)
            };
            _chkScopeFormulas.CheckedChanged += (s, e) => UpdateScopeSummary();

            _chkScopeJavaScript = new CheckBox
            {
                Text = "JavaScript",
                Checked = false,
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                Margin = new Padding(0, 3, 12, 0)
            };
            _chkScopeJavaScript.CheckedChanged += (s, e) => UpdateScopeSummary();

            pnlRow2.Controls.AddRange(new Control[]
            {
                lblScopes,
                _chkScopeMainForm,
                _chkScopeViews,
                _chkScopeOtherForms,
                _chkScopeMetadata,
                _chkScopeFormulas,
                _chkScopeJavaScript
            });

            pnlTop.Controls.Add(pnlRow2);
            pnlTop.Controls.Add(pnlRow1);

            _txtCopilotPrompt = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
                Text = "Describe your desired modifications (e.g., 'Place Code, Name, and Status side-by-side in a new 3-column section called General Info...')"
            };
            _txtCopilotPrompt.GotFocus += (s, e) =>
            {
                if (_txtCopilotPrompt.Text.StartsWith("Describe your desired modifications")) _txtCopilotPrompt.Text = "";
            };
            _txtCopilotPrompt.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && e.Control)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    BtnApplyCopilot_Click(_btnApplyCopilot, EventArgs.Empty);
                }
            };

            var pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(0, 4, 0, 0) };

            var flowChips = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 28,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };

            flowChips.Controls.AddRange(new Control[]
            {
                CreateChipButton("📐 3-Col Layout", "Create a 3-column section and place fields side by side: "),
                CreateChipButton("➕ Add Section", "Add a new section called "),
                CreateChipButton("🔄 Move Field", "Move field to section "),
                CreateChipButton("⚡ Business Rule", "When field equals value, show/hide or lock field: "),
                CreateChipButton("👁️ Filter View", "In the public view, add column at position 2 and filter where "),
                CreateChipButton("❌ Remove Field", "Remove field from form: ")
            });

            var pnlActionRow = new Panel { Dock = DockStyle.Bottom, Height = 32 };
            _lblCopilotStatus = new Label
            {
                Text = "Ready. Select a target table and enter instructions.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Italic),
                ForeColor = Color.Gray
            };

            _btnCopilotHistory = new Button
            {
                Text = "🕒 History / Undo",
                Dock = DockStyle.Right,
                Width = 135,
                BackColor = Color.FromArgb(111, 66, 193),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnCopilotHistory.Click += (s, e) => OpenVersionHistoryDialog();

            var pnlBtnSpacer = new Panel { Dock = DockStyle.Right, Width = 6 };

            _btnApplyCopilot = new Button
            {
                Text = "✨ Plan & Preview Changes",
                Dock = DockStyle.Right,
                Width = 215,
                BackColor = Color.FromArgb(0, 120, 212),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnApplyCopilot.Click += BtnApplyCopilot_Click;

            pnlActionRow.Controls.Add(_lblCopilotStatus);
            pnlActionRow.Controls.Add(_btnCopilotHistory);
            pnlActionRow.Controls.Add(pnlBtnSpacer);
            pnlActionRow.Controls.Add(_btnApplyCopilot);

            pnlBottom.Controls.Add(pnlActionRow);
            pnlBottom.Controls.Add(flowChips);

            gbCopilot.Controls.Add(_txtCopilotPrompt);
            gbCopilot.Controls.Add(pnlBottom);
            gbCopilot.Controls.Add(pnlTop);

            return gbCopilot;
        }

        private void UpdateScopeSummary()
        {
            if (_lblScopeSummary == null) return;
            string tableName = _focusedTable != null
                ? string.Format("{0} ({1})", _focusedTable.DisplayName, _focusedTable.SchemaName)
                : "No table selected";

            var scopes = new List<string>();
            if (_chkScopeMainForm != null && _chkScopeMainForm.Checked) scopes.Add("Main Form");
            if (_chkScopeViews != null && _chkScopeViews.Checked) scopes.Add("Views");
            if (_chkScopeOtherForms != null && _chkScopeOtherForms.Checked) scopes.Add("Other Forms");
            if (_chkScopeMetadata != null && _chkScopeMetadata.Checked) scopes.Add("Metadata");
            if (_chkScopeFormulas != null && _chkScopeFormulas.Checked) scopes.Add("Formulas");
            if (_chkScopeJavaScript != null && _chkScopeJavaScript.Checked) scopes.Add("JavaScript");

            string scopesStr = scopes.Count > 0 ? string.Join(", ", scopes) : "None";
            _lblScopeSummary.Text = string.Format("🎯 Target: {0} | 📋 Active Scopes: {1}", tableName, scopesStr);
        }

        private void ClbTargetTables_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (e.NewValue == CheckState.Checked)
            {
                // Uncheck other items so single table is targeted
                for (int i = 0; i < _clbTargetTables.Items.Count; i++)
                {
                    if (i != e.Index)
                    {
                        _clbTargetTables.SetItemChecked(i, false);
                    }
                }

                var selected = _clbTargetTables.Items[e.Index] as TablePlan;
                if (selected != null)
                {
                    _focusedTable = selected;
                    _btnTargetTableDropdown.Text = string.Format("🎯 {0} ({1})  ▼", selected.DisplayName, selected.SchemaName);
                    UpdateScopeSummary();
                    this.BeginInvoke(new Action(() => _popupTargetTable.Close()));
                }
            }
        }

        private void PopulateTargetTableDropdown()
        {
            if (_clbTargetTables == null) return;
            var prevSelected = _focusedTable;
            _clbTargetTables.Items.Clear();
            if (_currentPlan != null && _currentPlan.Tables != null)
            {
                foreach (var table in _currentPlan.Tables)
                {
                    _clbTargetTables.Items.Add(table);
                }
            }

            if (prevSelected != null && _currentPlan != null && _currentPlan.Tables != null)
            {
                for (int i = 0; i < _clbTargetTables.Items.Count; i++)
                {
                    var tp = _clbTargetTables.Items[i] as TablePlan;
                    if (tp != null && string.Equals(tp.SchemaName, prevSelected.SchemaName, StringComparison.OrdinalIgnoreCase))
                    {
                        _clbTargetTables.SetItemChecked(i, true);
                        _focusedTable = tp;
                        _btnTargetTableDropdown.Text = string.Format("🎯 {0} ({1})  ▼", tp.DisplayName, tp.SchemaName);
                        break;
                    }
                }
            }
            else if (_clbTargetTables.Items.Count > 0)
            {
                _clbTargetTables.SetItemChecked(0, true);
                var first = _clbTargetTables.Items[0] as TablePlan;
                _focusedTable = first;
                _btnTargetTableDropdown.Text = string.Format("🎯 {0} ({1})  ▼", first.DisplayName, first.SchemaName);
            }
            else
            {
                _btnTargetTableDropdown.Text = "🎯 Select Target Table...  ▼";
            }
            UpdateScopeSummary();
        }

        private Button CreateChipButton(string title, string appendText)
        {
            var btn = new Button
            {
                Text = title,
                Height = 24,
                AutoSize = true,
                Margin = new Padding(0, 0, 6, 0),
                BackColor = Color.FromArgb(243, 242, 241),
                Font = new Font("Segoe UI", 8F, FontStyle.Regular),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderColor = Color.FromArgb(210, 210, 210);
            btn.Click += (s, e) =>
            {
                if (_txtCopilotPrompt.Text.StartsWith("Type changes")) _txtCopilotPrompt.Text = "";
                _txtCopilotPrompt.AppendText(appendText);
                _txtCopilotPrompt.Focus();
                _txtCopilotPrompt.SelectionStart = _txtCopilotPrompt.Text.Length;
            };
            return btn;
        }

        private void SetupTreeContextMenu()
        {
            _cmsTreeAction = new ContextMenuStrip();
            var tsmiUnchanged = new ToolStripMenuItem("⚪ Mark as [Unchanged]", null, (s, e) => SetSelectedNodeAction(ComponentAction.Unchanged));
            var tsmiCreate = new ToolStripMenuItem("🟢 Mark as [+ Create]", null, (s, e) => SetSelectedNodeAction(ComponentAction.Create));
            var tsmiUpdate = new ToolStripMenuItem("🟡 Mark as [~ Update]", null, (s, e) => SetSelectedNodeAction(ComponentAction.Update));
            var tsmiDelete = new ToolStripMenuItem("🔴 Mark as [- Delete]", null, (s, e) => SetSelectedNodeAction(ComponentAction.Delete));
            var tsmiSep = new ToolStripSeparator();
            var tsmiFocus = new ToolStripMenuItem("💬 Focus in AI Copilot", null, (s, e) =>
            {
                if (_treeSchema.SelectedNode != null)
                {
                    UpdateFocusedTableFromNode(_treeSchema.SelectedNode);
                    _txtCopilotPrompt.Focus();
                }
            });

            _cmsTreeAction.Items.AddRange(new ToolStripItem[]
            {
                tsmiUnchanged,
                tsmiCreate,
                tsmiUpdate,
                tsmiDelete,
                tsmiSep,
                tsmiFocus
            });
        }

        private void SetSelectedNodeAction(ComponentAction action)
        {
            var node = _treeSchema.SelectedNode;
            if (node == null || node.Tag == null) return;

            if (node.Tag is TablePlan)
            {
                var table = (TablePlan)node.Tag;
                table.Action = action;
                ApplyActionStyling(node, action, string.Format("Table: {0} [{1}]", table.DisplayName, table.SchemaName));
            }
            else if (node.Tag is AttributePlan)
            {
                var attr = (AttributePlan)node.Tag;
                attr.Action = action;
                string details = attr.DataType;
                if (attr.DataType == "Choice" && attr.ChoiceOptions != null) details += string.Format(" [{0}]", string.Join(", ", attr.ChoiceOptions));
                ApplyActionStyling(node, action, string.Format("• {0} [{1}] — {2}{3}", attr.DisplayName, attr.SchemaName, details, (attr.IsRequired ? " *" : "")));
            }
            else if (node.Tag is RelationshipPlan)
            {
                var rel = (RelationshipPlan)node.Tag;
                rel.Action = action;
                ApplyActionStyling(node, action, string.Format("Lookup: {0} -> Parent: {1}", rel.LookupAttributeDisplayName, rel.ParentTable));
            }
            else if (node.Tag is ClientScriptPlan)
            {
                var script = (ClientScriptPlan)node.Tag;
                script.Action = action;
                ApplyActionStyling(node, action, string.Format("📜 {0} ({1} handlers)", script.ScriptName, (script.EventHandlers != null ? script.EventHandlers.Count : 0)));
            }

            UpdateDiffSummary();
        }

        private void ApplyActionStyling(TreeNode node, ComponentAction action, string baseText)
        {
            if (node == null) return;

            switch (action)
            {
                case ComponentAction.Create:
                    node.Text = "[+ CREATE] " + baseText;
                    node.ForeColor = Color.ForestGreen;
                    node.NodeFont = new Font(_treeSchema.Font, FontStyle.Bold);
                    break;
                case ComponentAction.Update:
                    node.Text = "[~ UPDATE] " + baseText;
                    node.ForeColor = Color.DarkOrange;
                    node.NodeFont = new Font(_treeSchema.Font, FontStyle.Bold);
                    break;
                case ComponentAction.Delete:
                    node.Text = "[- DELETE] " + baseText;
                    node.ForeColor = Color.Crimson;
                    node.NodeFont = new Font(_treeSchema.Font, FontStyle.Strikeout | FontStyle.Bold);
                    break;
                default:
                    node.Text = baseText;
                    node.ForeColor = Color.FromArgb(60, 60, 60);
                    node.NodeFont = new Font(_treeSchema.Font, FontStyle.Regular);
                    break;
            }
        }

        private void TreeSchema_AfterSelect(object sender, TreeViewEventArgs e)
        {
            UpdateFocusedTableFromNode(e.Node);
        }

        private void UpdateFocusedTableFromNode(TreeNode node)
        {
            if (node == null) return;

            TablePlan table = null;
            if (node.Tag is TablePlan)
            {
                table = (TablePlan)node.Tag;
            }
            else if (node.Parent != null && node.Parent.Tag is TablePlan)
            {
                table = (TablePlan)node.Parent.Tag;
            }
            else if (node.Parent != null && node.Parent.Parent != null && node.Parent.Parent.Tag is TablePlan)
            {
                table = (TablePlan)node.Parent.Parent.Tag;
            }

            if (table != null)
            {
                _focusedTable = table;
                if (_clbTargetTables != null && _clbTargetTables.Items.Count > 0)
                {
                    for (int i = 0; i < _clbTargetTables.Items.Count; i++)
                    {
                        var tp = _clbTargetTables.Items[i] as TablePlan;
                        bool match = tp != null && string.Equals(tp.SchemaName, table.SchemaName, StringComparison.OrdinalIgnoreCase);
                        _clbTargetTables.SetItemChecked(i, match);
                    }
                    _btnTargetTableDropdown.Text = string.Format("🎯 {0} ({1})  ▼", table.DisplayName, table.SchemaName);
                }
                UpdateScopeSummary();

                if (_rtbJsPreview != null)
                {
                    var jsPreviewSb = new System.Text.StringBuilder();
                    if (table.BusinessRules != null && table.BusinessRules.Count > 0)
                    {
                        jsPreviewSb.AppendLine("// ==========================================================================");
                        jsPreviewSb.AppendLine(string.Format("// NATIVE DATAVERSE BUSINESS RULES (Règles métier — workflow category=2) [{0}]", table.BusinessRules.Count));
                        jsPreviewSb.AppendLine("// ==========================================================================");
                        foreach (var br in table.BusinessRules)
                        {
                            if (br == null) continue;
                            string wfTag = br.WorkflowId.HasValue && br.WorkflowId.Value != Guid.Empty
                                ? string.Format("Active Process ID: {0}", br.WorkflowId.Value)
                                : "Native Dataverse Business Rule (PBL XAML)";
                            jsPreviewSb.AppendLine(string.Format("// • {0} ({1}) — [{2}]", br.Name, br.RuleId, wfTag));
                            if (!string.IsNullOrWhiteSpace(br.Description))
                                jsPreviewSb.AppendLine(string.Format("//   Logic: {0}", br.Description));
                        }
                        jsPreviewSb.AppendLine();
                    }

                    if (table.ClientScripts != null && table.ClientScripts.Count > 0 && !string.IsNullOrWhiteSpace(table.ClientScripts[0].JavaScriptCode))
                    {
                        jsPreviewSb.AppendLine(table.ClientScripts[0].JavaScriptCode);
                    }
                    else if (jsPreviewSb.Length == 0)
                    {
                        jsPreviewSb.AppendLine(string.Format("// No custom script or business rule defined for table '{0}'.\n// Ask AI Copilot to generate native Business Rules or Client Scripts!", table.DisplayName));
                    }

                    _rtbJsPreview.Text = jsPreviewSb.ToString().TrimEnd();
                }

                if (_rtbFormPreview != null)
                {
                    _rtbFormPreview.Text = RenderFormLayoutAscii(table);
                }
            }
        }

        private string RenderFormLayoutAscii(TablePlan table)
        {
            if (table == null) return "No table selected.";
            if (table.FormLayout == null || table.FormLayout.Tabs == null || table.FormLayout.Tabs.Count == 0)
            {
                return string.Format("Table: {0} ({1})\nStandard Multi-Section Architecture:\n• Tab: Général\n  - Section 1.1: Synthèse & Identification (2 Columns)\n  - Section 1.2: Données & Paramètres (3 Columns)\n  - Section 1.3: Notes & Descriptions (1 Column)\n• Tab: Sous-Grilles & Commissions (2 Columns)",
                    table.DisplayName, table.SchemaName);
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(string.Format("FORM LAYOUT ARCHITECTURE: {0} [{1}]", table.DisplayName, table.SchemaName));
            sb.AppendLine("==================================================================");

            for (int t = 0; t < table.FormLayout.Tabs.Count; t++)
            {
                var tab = table.FormLayout.Tabs[t];
                sb.AppendLine(string.Format("\n📁 TAB {0}: {1} [{2}]", (t + 1), tab.DisplayName, tab.Name));
                sb.AppendLine("------------------------------------------------------------------");

                if (tab.Sections != null)
                {
                    for (int s = 0; s < tab.Sections.Count; s++)
                    {
                        var sec = tab.Sections[s];
                        sb.AppendLine(string.Format("   📂 Section: {0} [{1}] — {2} Column(s)", sec.DisplayName, sec.Name, sec.Columns));

                        if (sec.Fields != null && sec.Fields.Count > 0)
                        {
                            sb.AppendLine("      Fields: " + string.Join(", ", sec.Fields));
                        }

                        if (sec.Subgrids != null && sec.Subgrids.Count > 0)
                        {
                            foreach (var sg in sec.Subgrids)
                            {
                                sb.AppendLine(string.Format("      📊 Subgrid: '{0}' (Target: {1}, Rel: {2})", sg.Title, sg.TargetEntity, sg.RelationshipName));
                            }
                        }
                    }
                }
            }

            if (table.ViewColumns != null && table.ViewColumns.Count > 0)
            {
                sb.AppendLine("\n👁️ ACTIVE LIST VIEW COLUMNS (savedquery):");
                sb.AppendLine("   " + string.Join(", ", table.ViewColumns));
            }

            var activeRules = (table.BusinessRules != null && table.BusinessRules.Count > 0)
                ? table.BusinessRules
                : DataverseAtomicArsenal.ExtractBusinessRulesFromScripts(table);
            if (activeRules != null && activeRules.Count > 0)
            {
                sb.AppendLine("\n⚡ ACTIVE BUSINESS RULES & PROCESS LOGIC:");
                foreach (var br in activeRules)
                {
                    if (br == null) continue;
                    sb.AppendLine(string.Format("   • [{0}] {1}: {2}", br.RuleId, br.Name, br.Description));
                }
            }

            return sb.ToString();
        }

        private void UpdateDiffSummary()
        {
            if (_currentPlan == null) return;

            int createCount = 0;
            int updateCount = 0;
            int deleteCount = 0;
            int unchangedCount = 0;

            foreach (var t in _currentPlan.Tables)
            {
                if (t.Action == ComponentAction.Create) createCount++;
                else if (t.Action == ComponentAction.Update) updateCount++;
                else if (t.Action == ComponentAction.Delete) deleteCount++;
                else unchangedCount++;

                if (t.Attributes != null)
                {
                    foreach (var a in t.Attributes)
                    {
                        if (a.Action == ComponentAction.Create) createCount++;
                        else if (a.Action == ComponentAction.Update) updateCount++;
                        else if (a.Action == ComponentAction.Delete) deleteCount++;
                        else unchangedCount++;
                    }
                }

                if (t.Relationships != null)
                {
                    foreach (var r in t.Relationships)
                    {
                        if (r.Action == ComponentAction.Create) createCount++;
                        else if (r.Action == ComponentAction.Delete) deleteCount++;
                        else unchangedCount++;
                    }
                }

                if (t.ClientScripts != null)
                {
                    foreach (var s in t.ClientScripts)
                    {
                        if (s.Action == ComponentAction.Create) createCount++;
                        else if (s.Action == ComponentAction.Update) updateCount++;
                        else if (s.Action == ComponentAction.Delete) deleteCount++;
                        else unchangedCount++;
                    }
                }
            }

            _rtbSummary.Clear();
            _rtbSummary.SelectionFont = new Font("Segoe UI", 12F, FontStyle.Bold);
            _rtbSummary.SelectionColor = Color.FromArgb(0, 120, 212);
            _rtbSummary.AppendText("📋 Architecture & Delta Diff Overview\n\n");

            _rtbSummary.SelectionFont = new Font("Segoe UI", 10F, FontStyle.Bold);
            _rtbSummary.AppendText("Delta Plan Status:\n");
            _rtbSummary.SelectionFont = new Font("Segoe UI", 9.5F, FontStyle.Regular);

            _rtbSummary.SelectionColor = Color.ForestGreen;
            _rtbSummary.AppendText(string.Format("  🟢 [+ CREATE]:  {0} component(s)\n", createCount));

            _rtbSummary.SelectionColor = Color.DarkOrange;
            _rtbSummary.AppendText(string.Format("  🟡 [~ UPDATE]:  {0} component(s)\n", updateCount));

            _rtbSummary.SelectionColor = Color.Crimson;
            _rtbSummary.AppendText(string.Format("  🔴 [- DELETE]:  {0} component(s)\n", deleteCount));

            _rtbSummary.SelectionColor = Color.Gray;
            _rtbSummary.AppendText(string.Format("  ⚪ [Unchanged]: {0} component(s)\n\n", unchangedCount));

            _rtbSummary.SelectionColor = Color.Black;
            if (createCount > 0 || updateCount > 0 || deleteCount > 0)
            {
                _rtbSummary.SelectionFont = new Font("Segoe UI", 10F, FontStyle.Bold);
                _rtbSummary.AppendText("Pending Delta Modifications:\n");
                _rtbSummary.SelectionFont = new Font("Segoe UI", 9.5F, FontStyle.Regular);

                foreach (var t in _currentPlan.Tables)
                {
                    bool tableTouched = t.Action != ComponentAction.Unchanged ||
                        (t.Attributes != null && t.Attributes.Any(a => a.Action != ComponentAction.Unchanged)) ||
                        (t.Relationships != null && t.Relationships.Any(r => r.Action != ComponentAction.Unchanged)) ||
                        (t.ClientScripts != null && t.ClientScripts.Any(s => s.Action != ComponentAction.Unchanged));

                    if (!tableTouched) continue;

                    _rtbSummary.AppendText(string.Format("\n• Table '{0}' [{1}] (Action: {2}):\n", t.DisplayName, t.SchemaName, t.Action));

                    if (t.Attributes != null)
                    {
                        foreach (var a in t.Attributes.Where(a => a.Action != ComponentAction.Unchanged))
                        {
                            _rtbSummary.AppendText(string.Format("    - [{0}] Column: {1} ({2})\n", a.Action, a.DisplayName, a.SchemaName));
                        }
                    }

                    if (t.Relationships != null)
                    {
                        foreach (var r in t.Relationships.Where(r => r.Action != ComponentAction.Unchanged))
                        {
                            _rtbSummary.AppendText(string.Format("    - [{0}] Relationship: {1} -> {2}\n", r.Action, r.LookupAttributeDisplayName, r.ParentTable));
                        }
                    }

                    if (t.ClientScripts != null)
                    {
                        foreach (var s in t.ClientScripts.Where(s => s.Action != ComponentAction.Unchanged))
                        {
                            _rtbSummary.AppendText(string.Format("    - [{0}] ClientScript: {1}\n", s.Action, s.ScriptName));
                        }
                    }

                    if (t.FormLayout != null && t.FormLayout.Tabs != null && t.FormLayout.Tabs.Count > 0)
                    {
                        _rtbSummary.AppendText(string.Format("    - [Layout] Custom FormLayout with {0} tab(s)\n", t.FormLayout.Tabs.Count));
                    }

                    if (t.ViewColumns != null && t.ViewColumns.Count > 0)
                    {
                        _rtbSummary.AppendText(string.Format("    - [View] List View columns: [{0}]\n", string.Join(", ", t.ViewColumns)));
                    }
                }
            }
            else
            {
                _rtbSummary.AppendText("All components match live Dataverse state (Unchanged).\nSelect a table and use the AI Copilot above to request additions, deletions, layout adjustments, or script modifications.\n");
            }

            if (!string.IsNullOrWhiteSpace(_currentPlan.Summary))
            {
                _rtbSummary.AppendText("\nArchitect Summary:\n" + _currentPlan.Summary + "\n");
            }
        }

        private async void BtnApplyCopilot_Click(object sender, EventArgs e)
        {
            if (_currentPlan == null)
            {
                MessageBox.Show("Please load or generate a solution first.", "No Solution", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var targetTable = _focusedTable;
            if (targetTable == null)
            {
                MessageBox.Show("Please select a target table from the dropdown checklist first.", "Target Table Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string prompt = (_txtCopilotPrompt != null) ? _txtCopilotPrompt.Text.Trim() : "";
            if (string.IsNullOrWhiteSpace(prompt) || prompt.StartsWith("Describe your desired modifications"))
            {
                MessageBox.Show("Please enter an instruction describing the modifications you want to make.", "Instruction Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_settings == null || (string.IsNullOrWhiteSpace(_settings.GeminiApiKey) && string.IsNullOrWhiteSpace(_settings.ClaudeApiKey)))
            {
                MessageBox.Show("Please configure your AI API key in Settings first.", "API Key Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                TsbSettings_Click(null, null);
                return;
            }

            _btnApplyCopilot.Enabled = false;
            _lblCopilotStatus.Text = "AI Copilot is planning modifications...";
            _lblCopilotStatus.ForeColor = Color.FromArgb(0, 120, 212);

            try
            {
                // 1. Fetch fresh live state at planning time if connected to Dataverse
                if (this.Service != null)
                {
                    try
                    {
                        _lblCopilotStatus.Text = string.Format("Fetching fresh live form XML for '{0}' from Dataverse...", targetTable.DisplayName);
                        var loader = new DataverseSolutionLoader(this.Service, (msg, lvl) => { });
                        loader.RefreshMainForm(targetTable);
                    }
                    catch (Exception refreshEx)
                    {
                        AppendLogEntry(new DeploymentLogEntry
                        {
                            Message = string.Format("Notice: Could not refresh live form from Dataverse ({0}); planning against cached schema.", refreshEx.Message),
                            Level = LogLevel.Warning
                        });
                    }
                }

                // Collect selected UI scope checkboxes as explicit prompt guidance
                var uiScopes = new List<string>();
                if (_chkScopeMainForm != null && _chkScopeMainForm.Checked) uiScopes.Add("Main Form");
                if (_chkScopeViews != null && _chkScopeViews.Checked) uiScopes.Add("Views");
                if (_chkScopeOtherForms != null && _chkScopeOtherForms.Checked) uiScopes.Add("Other Forms");
                if (_chkScopeMetadata != null && _chkScopeMetadata.Checked) uiScopes.Add("Metadata");
                if (_chkScopeFormulas != null && _chkScopeFormulas.Checked) uiScopes.Add("Formulas");
                if (_chkScopeJavaScript != null && _chkScopeJavaScript.Checked) uiScopes.Add("JavaScript");

                // 2. Call AI service to generate desired state layout patch
                _lblCopilotStatus.Text = string.Format("Querying {0} for declarative layout patch...", _settings.AiProvider);
                var desiredResponse = await _aiService.PlanMainFormModificationAsync(
                    targetTable,
                    _currentPlan,
                    prompt,
                    _settings,
                    status =>
                    {
                        if (this.InvokeRequired) this.Invoke(new Action(() => _lblCopilotStatus.Text = status));
                        else _lblCopilotStatus.Text = status;
                    },
                    uiScopes);

                // 3. Validate desired response strictly
                var valResult = ModificationValidator.ValidateMainFormResponse(desiredResponse, targetTable, _currentPlan.Tables);
                if (valResult.HasErrors)
                {
                    string errBody = "The AI response failed validation:\n\n• " + string.Join("\n• ", valResult.Errors);
                    MessageBox.Show(errBody, "Validation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    _lblCopilotStatus.Text = "❌ Validation failed. No changes applied.";
                    _lblCopilotStatus.ForeColor = Color.Red;
                    return;
                }

                // Check if the AI returned clarifications (ambiguous request) -> BLOCK deployment and prompt user
                if (valResult.Clarifications != null && valResult.Clarifications.Count > 0)
                {
                    string clarifyMsg = "The AI Copilot needs clarification before it can plan modifications for '" + targetTable.DisplayName + "':\n\n• " +
                        string.Join("\n• ", valResult.Clarifications) +
                        "\n\nPlease clarify your instructions in the prompt box above.";
                    MessageBox.Show(clarifyMsg, "AI Clarification Required", MessageBoxButtons.OK, MessageBoxIcon.Question);
                    _lblCopilotStatus.Text = "Clarification needed. Please clarify your instruction above.";
                    _lblCopilotStatus.ForeColor = Color.FromArgb(125, 95, 0);
                    _txtCopilotPrompt.Focus();
                    return;
                }

                // 4. Compute strongly-typed ChangeSet using DiffEngine
                var changeSet = DiffEngine.ComputeMainFormDiff(targetTable, desiredResponse);
                targetTable.PlannedChangeSet = changeSet;

                if (changeSet.Count == 0)
                {
                    MessageBox.Show("The AI evaluated your instruction, but no changes were necessary.", "No Changes Planned", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    _lblCopilotStatus.Text = "No changes needed.";
                    _lblCopilotStatus.ForeColor = Color.Gray;
                    return;
                }

                // 5. Present DiffPreviewDialog for user review and confirmation
                using (var previewDlg = new DiffPreviewDialog(changeSet, desiredResponse.Clarifications))
                {
                    if (previewDlg.ShowDialog(this) == DialogResult.OK)
                    {
                        // Capture BEFORE state snapshot for Git-style Version History & Rollback
                        string histPrefix = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix))
                            ? _currentPlan.Solution.PublisherPrefix : "dxc";
                        string histSolName = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
                            ? _currentPlan.Solution.UniqueName : "DefaultSolution";
                        string beforePlanJson = SolutionHistoryService.SerializeSolutionPlan(_currentPlan);
                        var beforeSnap = SolutionHistoryService.CaptureTableSnapshot(this.Service, targetTable, histPrefix);

                        // User confirmed the changes
                        if (this.Service != null)
                        {
                            _lblCopilotStatus.Text = "Deploying surgical live XML modifications to Dataverse...";
                            _lblCopilotStatus.ForeColor = Color.FromArgb(0, 120, 212);

                            var deployWarnings = new List<string>();
                            AppendLogEntry(new DeploymentLogEntry
                            {
                                Message = string.Format("Starting AI Copilot surgical deployment ({0} planned change(s)) for '{1}'...",
                                    changeSet.Count, targetTable.DisplayName),
                                Level = LogLevel.Info
                            });

                            var deployer = new DataverseDeploymentService(
                                this.Service,
                                (msg, lvl) =>
                                {
                                    if (lvl == LogLevel.Warning || lvl == LogLevel.Error)
                                    {
                                        lock (deployWarnings) { deployWarnings.Add(msg); }
                                    }
                                    AppendLogEntry(new DeploymentLogEntry { Message = msg, Level = lvl });
                                },
                                (pct, status) => { }
                            );

                            await deployer.DeployMainFormChangeSetAsync(
                                targetTable,
                                changeSet,
                                _currentPlan,
                                status =>
                                {
                                    if (this.InvokeRequired) this.Invoke(new Action(() => _lblCopilotStatus.Text = status));
                                    else _lblCopilotStatus.Text = status;
                                });

                            if (deployWarnings.Count > 0)
                            {
                                _lblCopilotStatus.Text = string.Format("⚠ Deployed {0} change(s) to '{1}' with {2} warning(s) — check Deployment Logs.",
                                    changeSet.Count, targetTable.DisplayName, deployWarnings.Count);
                                _lblCopilotStatus.ForeColor = Color.FromArgb(180, 90, 0);
                                string warnSummary = string.Join("\n• ", deployWarnings.Take(5));
                                MessageBox.Show(
                                    string.Format("Surgical modifications ({0} changes) completed with {1} warning(s):\n\n• {2}",
                                        changeSet.Count, deployWarnings.Count, warnSummary),
                                    "Deployment Completed with Warnings",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Warning);
                            }
                            else
                            {
                                _lblCopilotStatus.Text = string.Format("✅ Successfully deployed {0} change(s) to '{1}' in Dataverse!", changeSet.Count, targetTable.DisplayName);
                                _lblCopilotStatus.ForeColor = Color.FromArgb(16, 124, 65);
                                MessageBox.Show(string.Format("Surgical modifications ({0} changes) deployed and published successfully!", changeSet.Count), "Deployment Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }

                            // Apply changes to in-memory layout read model for UI display, then mark synced with Dataverse
                            ApplyMainFormResponseToInMemoryLayout(targetTable, desiredResponse);
                            targetTable.Action = ComponentAction.Unchanged;
                            if (targetTable.Attributes != null)
                            {
                                foreach (var a in targetTable.Attributes)
                                    if (a.Action == ComponentAction.Update || a.Action == ComponentAction.Create)
                                        a.Action = ComponentAction.Unchanged;
                            }
                            if (targetTable.BusinessRules != null)
                            {
                                foreach (var br in targetTable.BusinessRules)
                                    if (br.Action != ComponentAction.Delete)
                                        br.Action = ComponentAction.Unchanged;
                            }
                        }
                        else
                        {
                            _lblCopilotStatus.Text = string.Format("✅ Applied {0} change(s) to in-memory plan!", changeSet.Count);
                            _lblCopilotStatus.ForeColor = Color.FromArgb(16, 124, 65);
                            // Apply changes to in-memory layout read model for UI display
                            ApplyMainFormResponseToInMemoryLayout(targetTable, desiredResponse);
                        }

                        // Capture AFTER state snapshot & record commit in Git Version History
                        string afterPlanJson = SolutionHistoryService.SerializeSolutionPlan(_currentPlan);
                        var afterSnap = SolutionHistoryService.CaptureTableSnapshot(this.Service, targetTable, histPrefix);
                        var commitBullets = changeSet.Changes != null
                            ? changeSet.Changes.Select(c => c.Description).ToList()
                            : new List<string>();
                        string histSolDisplayName = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.DisplayName))
                            ? _currentPlan.Solution.DisplayName : histSolName;
                        var recordedCommit = SolutionHistoryService.RecordCommit(
                            histSolName,
                            histSolDisplayName,
                            targetTable.SchemaName,
                            targetTable.DisplayName,
                            "AI Copilot Patch",
                            prompt,
                            commitBullets,
                            beforeSnap,
                            afterSnap,
                            beforePlanJson,
                            afterPlanJson
                        );

                        RenderSchemaPlan(_currentPlan);

                        AppendChatMessage("AI Copilot", string.Format("Applied {0} planned change(s) to table '{1}' [Commit #{2}] based on instruction:\n\"{3}\"\n(Click '🕒 Git History & Rollback' anytime to inspect Before/After diffs or undo this commit.)",
                            changeSet.Count, targetTable.DisplayName, recordedCommit.CommitId, prompt));
                        _txtCopilotPrompt.Text = "";
                    }
                    else
                    {
                        _lblCopilotStatus.Text = "Modification cancelled by user.";
                        _lblCopilotStatus.ForeColor = Color.Gray;
                    }
                }
            }
            catch (Exception ex)
            {
                bool isNetworkOrEndpointError =
                    !(ex is System.ServiceModel.FaultException) && (
                        ex is System.ServiceModel.EndpointNotFoundException ||
                        ex is System.ServiceModel.CommunicationException ||
                        ex is TimeoutException ||
                        (ex.InnerException != null && !(ex.InnerException is System.ServiceModel.FaultException) && (
                            ex.InnerException is System.ServiceModel.EndpointNotFoundException ||
                            ex.InnerException is System.ServiceModel.CommunicationException ||
                            ex.InnerException is System.Net.WebException)) ||
                        (ex.Message != null && ex.Message.IndexOf("no endpoint listening", StringComparison.OrdinalIgnoreCase) >= 0)
                    );

                if (isNetworkOrEndpointError)
                {
                    _lblCopilotStatus.Text = "⚠️ Dataverse connection unreachable (check VPN / Reconnect in XrmToolBox).";
                    _lblCopilotStatus.ForeColor = Color.FromArgb(209, 52, 56);
                    MessageBox.Show(
                        "Dataverse / CRM Server Connection Unreachable:\n\n" +
                        ex.Message + "\n\n" +
                        "💡 Troubleshooting:\n" +
                        "1. Verify your VPN or corporate network connection to the CRM server (e.g. 10.100.1.51).\n" +
                        "2. Click 'Connect' in the top-left XrmToolBox toolbar to refresh your active session.",
                        "CRM Connection Lost / Unreachable",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                else
                {
                    _lblCopilotStatus.Text = "Error applying AI changes: " + ex.Message;
                    _lblCopilotStatus.ForeColor = Color.Red;
                    MessageBox.Show("AI Copilot encountered an error:\n\n" + ex.Message, "Copilot Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                _btnApplyCopilot.Enabled = true;
            }
        }

        private void ApplyMainFormResponseToInMemoryLayout(TablePlan targetTable, MainFormDesiredStateResponse response)
        {
            if (targetTable == null || response == null) return;
            if (targetTable.Attributes == null) targetTable.Attributes = new List<AttributePlan>();

            // 1. Add or Recreate attributes from NewAttributes
            if (response.NewAttributes != null && response.NewAttributes.Count > 0)
            {
                foreach (var na in response.NewAttributes)
                {
                    if (na == null || string.IsNullOrWhiteSpace(na.LogicalName)) continue;
                    var existing = DataverseAtomicArsenal.FindAttribute(targetTable, na.LogicalName);
                    if (existing == null)
                    {
                        targetTable.Attributes.Add(new AttributePlan
                        {
                            SchemaName = na.LogicalName,
                            DisplayName = na.DisplayName,
                            DataType = na.DataType,
                            IsRequired = na.IsRequired,
                            ChoiceOptions = na.ChoiceOptions != null ? na.ChoiceOptions : new List<string>(),
                            LookupTargetTable = na.LookupTargetEntity,
                            Action = ComponentAction.Create
                        });
                    }
                    else
                    {
                        if (!string.IsNullOrWhiteSpace(na.DisplayName)) existing.DisplayName = na.DisplayName;
                        if (!string.IsNullOrWhiteSpace(na.DataType)) existing.DataType = na.DataType;
                        existing.IsRequired = na.IsRequired;
                        if (na.ChoiceOptions != null && na.ChoiceOptions.Count > 0) existing.ChoiceOptions = na.ChoiceOptions;
                        existing.Action = ComponentAction.Update;
                    }
                }
            }

            // 1b. Apply UpdatedAttributes (Renames, Type Conversions, Option updates)
            if (response.UpdatedAttributes != null && response.UpdatedAttributes.Count > 0)
            {
                foreach (var ua in response.UpdatedAttributes)
                {
                    if (ua == null) continue;
                    var existing = DataverseAtomicArsenal.FindAttribute(targetTable, ua.LogicalName ?? ua.DisplayName);
                    if (existing != null)
                    {
                        if (!string.IsNullOrWhiteSpace(ua.DisplayName)) existing.DisplayName = ua.DisplayName.Trim();
                        if (!string.IsNullOrWhiteSpace(ua.NewDataType)) existing.DataType = ua.NewDataType.Trim();
                        if (ua.IsRequired.HasValue) existing.IsRequired = ua.IsRequired.Value;
                        if (ua.ChoiceOptions != null && ua.ChoiceOptions.Count > 0) existing.ChoiceOptions = ua.ChoiceOptions;
                        if (ua.AddedOptions != null && ua.AddedOptions.Count > 0)
                        {
                            if (existing.ChoiceOptions == null) existing.ChoiceOptions = new List<string>();
                            foreach (var ao in ua.AddedOptions)
                            {
                                if (!existing.ChoiceOptions.Contains(ao, StringComparer.OrdinalIgnoreCase))
                                    existing.ChoiceOptions.Add(ao);
                            }
                        }
                        if (ua.RemovedOptions != null && ua.RemovedOptions.Count > 0 && existing.ChoiceOptions != null)
                        {
                            var remSet = new HashSet<string>(ua.RemovedOptions, StringComparer.OrdinalIgnoreCase);
                            existing.ChoiceOptions.RemoveAll(o => remSet.Contains(o));
                        }
                        existing.Action = ComponentAction.Update;
                    }
                }
            }

            // 1c. Apply AtomicOperations to in-memory attributes and ViewColumns
            if (response.AtomicOperations != null && response.AtomicOperations.Count > 0)
            {
                foreach (var op in response.AtomicOperations)
                {
                    if (op == null || string.IsNullOrWhiteSpace(op.Op)) continue;
                    string act = op.Op.Trim().ToLowerInvariant();
                    if (act == "rename_attribute_label" || act == "recreate_attribute_change_type" || act == "change_attribute_type")
                    {
                        var existing = DataverseAtomicArsenal.FindAttribute(targetTable, op.Target);
                        if (existing != null)
                        {
                            if (!string.IsNullOrWhiteSpace(op.DisplayName)) existing.DisplayName = op.DisplayName.Trim();
                            if (!string.IsNullOrWhiteSpace(op.DataType)) existing.DataType = op.DataType.Trim();
                            if (op.Options != null && op.Options.Count > 0) existing.ChoiceOptions = op.Options;
                            existing.Action = ComponentAction.Update;
                        }
                    }
                    else if (act.Contains("view") || op.ColumnPosition.HasValue)
                    {
                        string dummyLayout = null;
                        string dummyFetch = null;
                        if (targetTable.ViewColumns != null && targetTable.ViewColumns.Count > 0)
                        {
                            var row = new System.Xml.Linq.XElement("row",
                                new System.Xml.Linq.XAttribute("name", "result"),
                                new System.Xml.Linq.XAttribute("id", (targetTable.SchemaName ?? "record").ToLowerInvariant() + "id"));
                            foreach (var vc in targetTable.ViewColumns)
                            {
                                row.Add(new System.Xml.Linq.XElement("cell",
                                    new System.Xml.Linq.XAttribute("name", vc),
                                    new System.Xml.Linq.XAttribute("width", "150")));
                            }
                            dummyLayout = new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement("grid", row)).ToString();
                        }
                        DataverseAtomicArsenal.ApplySurgicalViewPatch(targetTable, op, ref dummyLayout, ref dummyFetch, null);
                        if (!string.IsNullOrWhiteSpace(dummyLayout))
                        {
                            try
                            {
                                var lDoc = System.Xml.Linq.XDocument.Parse(dummyLayout);
                                var cols = lDoc.Descendants("cell")
                                    .Select(c => (string)c.Attribute("name"))
                                    .Where(n => !string.IsNullOrWhiteSpace(n))
                                    .ToList();
                                if (cols.Count > 0) targetTable.ViewColumns = cols;
                            }
                            catch { }
                        }
                    }
                    else if (act == "upsert_business_rule" || act == "create_business_rule" ||
                             act == "modify_business_rule" || act == "update_business_rule" ||
                             act == "add_field_visibility_rule" ||
                             act == "add_field_lock_rule" || act == "add_field_requirement_rule" ||
                             act == "add_set_field_value_rule" || act == "add_calculated_field_rule" ||
                             act == "add_error_notification_rule")
                    {
                        string fnName;
                        List<string> trigFields;
                        BusinessRulePlan brPlan;
                        DataverseAtomicArsenal.SynthesizeBusinessRuleJs(targetTable, op, out fnName, out trigFields, out brPlan);
                        if (brPlan != null)
                        {
                            if (targetTable.BusinessRules == null) targetTable.BusinessRules = new List<BusinessRulePlan>();
                            var existingDeployed = targetTable.BusinessRules.FirstOrDefault(r =>
                                (brPlan.WorkflowId.HasValue && r.WorkflowId.HasValue && r.WorkflowId.Value == brPlan.WorkflowId.Value) ||
                                string.Equals(r.RuleId, fnName, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(r.Name, brPlan.Name, StringComparison.OrdinalIgnoreCase) ||
                                (!string.IsNullOrWhiteSpace(fnName) && !string.IsNullOrWhiteSpace(r.Description) &&
                                 r.Description.IndexOf("[" + fnName + "]", StringComparison.OrdinalIgnoreCase) >= 0));
                            if (existingDeployed != null)
                            {
                                brPlan.WorkflowId = existingDeployed.WorkflowId;
                                brPlan.IsNativeWorkflow = existingDeployed.IsNativeWorkflow;
                                if (!string.IsNullOrWhiteSpace(existingDeployed.RawXaml))
                                    brPlan.RawXaml = existingDeployed.RawXaml;
                            }
                            else
                            {
                                brPlan.IsNativeWorkflow = !DataverseAtomicArsenal.RequiresClientJavaScriptFallback(targetTable, op);
                            }
                            brPlan.Action = ComponentAction.Update;
                            targetTable.BusinessRules.RemoveAll(r =>
                                (brPlan.WorkflowId.HasValue && r.WorkflowId.HasValue && r.WorkflowId.Value == brPlan.WorkflowId.Value) ||
                                string.Equals(r.RuleId, fnName, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(r.Name, brPlan.Name, StringComparison.OrdinalIgnoreCase) ||
                                (!string.IsNullOrWhiteSpace(fnName) && !string.IsNullOrWhiteSpace(r.Description) &&
                                 r.Description.IndexOf("[" + fnName + "]", StringComparison.OrdinalIgnoreCase) >= 0));
                            targetTable.BusinessRules.Add(brPlan);
                        }
                    }
                    else if (act == "delete_business_rule" || act == "remove_business_rule")
                    {
                        string rId = !string.IsNullOrWhiteSpace(op.RuleId)
                            ? op.RuleId.Trim()
                            : (!string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName.Trim() : op.Target);
                        if (targetTable.BusinessRules != null && !string.IsNullOrWhiteSpace(rId))
                        {
                            targetTable.BusinessRules.RemoveAll(r => string.Equals(r.RuleId, rId, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                }
            }

            // 2. Remove attributes
            var allRemovals = new List<string>();
            if (response.RemovedAttributes != null) allRemovals.AddRange(response.RemovedAttributes);
            if (response.DeletedAttributes != null)
            {
                foreach (var da in response.DeletedAttributes)
                {
                    bool recreated = response.NewAttributes != null &&
                        response.NewAttributes.Any(n => string.Equals(n.LogicalName, da, StringComparison.OrdinalIgnoreCase));
                    if (!recreated) allRemovals.Add(da);
                }
            }

            if (allRemovals.Count > 0)
            {
                var removedSet = new HashSet<string>(allRemovals, StringComparer.OrdinalIgnoreCase);
                if (targetTable.Attributes != null)
                {
                    targetTable.Attributes.RemoveAll(a => removedSet.Contains(a.SchemaName) || removedSet.Contains(a.DisplayName));
                }
                if (targetTable.FormLayout != null && targetTable.FormLayout.Tabs != null)
                {
                    foreach (var tab in targetTable.FormLayout.Tabs)
                    {
                        if (tab.Sections != null)
                        {
                            foreach (var sec in tab.Sections)
                            {
                                if (sec.Rows != null)
                                {
                                    foreach (var row in sec.Rows)
                                    {
                                        row.RemoveAll(f => removedSet.Contains(f));
                                    }
                                    sec.Rows.RemoveAll(r => r.Count == 0);
                                }
                            }
                        }
                    }
                }
            }

            // 3. Apply desired sections and rows to FormLayout
            if (response.MainForm != null && response.MainForm.Tabs != null)
            {
                if (targetTable.FormLayout == null) targetTable.FormLayout = new FormLayoutPlan();
                if (targetTable.FormLayout.Tabs == null) targetTable.FormLayout.Tabs = new List<FormTabPlan>();

                foreach (var dt in response.MainForm.Tabs)
                {
                    var liveTab = targetTable.FormLayout.Tabs.FirstOrDefault(t =>
                        string.Equals(t.Name, dt.Name, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t.DisplayName, dt.DisplayName, StringComparison.OrdinalIgnoreCase));

                    if (liveTab == null)
                    {
                        liveTab = new FormTabPlan
                        {
                            Name = !string.IsNullOrWhiteSpace(dt.Name) ? dt.Name : ("tab_" + Guid.NewGuid().ToString("N").Substring(0, 8)),
                            DisplayName = !string.IsNullOrWhiteSpace(dt.DisplayName) ? dt.DisplayName : "General",
                            Sections = new List<FormSectionPlan>()
                        };
                        targetTable.FormLayout.Tabs.Add(liveTab);
                    }

                    if (dt.Sections != null)
                    {
                        if (liveTab.Sections == null) liveTab.Sections = new List<FormSectionPlan>();

                        foreach (var ds in dt.Sections)
                        {
                            var liveSec = liveTab.Sections.FirstOrDefault(s =>
                                string.Equals(s.Name, ds.Name, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(s.DisplayName, ds.DisplayName, StringComparison.OrdinalIgnoreCase));

                            if (liveSec == null)
                            {
                                liveSec = new FormSectionPlan
                                {
                                    Name = !string.IsNullOrWhiteSpace(ds.Name) ? ds.Name : ("sec_" + Guid.NewGuid().ToString("N").Substring(0, 8)),
                                    DisplayName = !string.IsNullOrWhiteSpace(ds.DisplayName) ? ds.DisplayName : "Section",
                                    Columns = ds.Columns > 0 ? ds.Columns : 1,
                                    Rows = new List<List<string>>()
                                };
                                liveTab.Sections.Add(liveSec);
                            }

                            if (ds.Columns > 0) liveSec.Columns = ds.Columns;

                            if (ds.Rows != null && ds.Rows.Count > 0)
                            {
                                // Remove these fields from other sections
                                var fieldsToPlace = new HashSet<string>(ds.Rows.SelectMany(r => r), StringComparer.OrdinalIgnoreCase);
                                foreach (var otherTab in targetTable.FormLayout.Tabs)
                                {
                                    if (otherTab.Sections != null)
                                    {
                                        foreach (var otherSec in otherTab.Sections)
                                        {
                                            if (otherSec == liveSec || otherSec.Rows == null) continue;
                                            foreach (var row in otherSec.Rows)
                                            {
                                                row.RemoveAll(f => fieldsToPlace.Contains(f));
                                            }
                                            otherSec.Rows.RemoveAll(r => r.Count == 0);
                                        }
                                    }
                                }

                                liveSec.Rows = ds.Rows;
                            }

                            if (ds.Subgrids != null && ds.Subgrids.Count > 0)
                            {
                                if (liveSec.Subgrids == null) liveSec.Subgrids = new List<SubgridPlan>();
                                foreach (var sg in ds.Subgrids)
                                {
                                    if (!liveSec.Subgrids.Any(s => string.Equals(s.Name, sg.Name, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        liveSec.Subgrids.Add(new SubgridPlan
                                        {
                                            Name = sg.Name,
                                            Label = sg.Label,
                                            TargetEntity = sg.TargetEntity,
                                            RelationshipName = sg.RelationshipName
                                        });
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        #endregion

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

            AppendChatMessage("System", "Welcome to Text-to-Solution AI!\nDescribe the tables, fields, and relationships you need, or select a template on the left. You can also load an existing unmanaged solution from Dataverse using the dropdown above to reverse-engineer and modify it with the AI Copilot!");
            UpdateConnectionStatus();
            if (this.Service != null)
            {
                LoadUnmanagedSolutionsDropdown();
            }
        }

        public override void UpdateConnection(Microsoft.Xrm.Sdk.IOrganizationService newService, McTools.Xrm.Connection.ConnectionDetail detail, string actionName, object parameter)
        {
            base.UpdateConnection(newService, detail, actionName, parameter);
            UpdateConnectionStatus();
            if (this.Service != null)
            {
                LoadUnmanagedSolutionsDropdown();
            }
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
                if (_tsbLoadSolution != null) _tsbLoadSolution.Enabled = (_tscSolutions != null && _tscSolutions.SelectedItem != null);
            }
            else
            {
                _tslConnectionStatus.Text = string.Format("Not connected to Dataverse | Solution Version: {0}", solVersion);
                _tslConnectionStatus.ForeColor = Color.Red;
                if (_tsbLoadSolution != null) _tsbLoadSolution.Enabled = false;
            }
        }

        private void LoadUnmanagedSolutionsDropdown()
        {
            if (this.Service == null) return;

            WorkAsync(new WorkAsyncInfo
            {
                Message = "Querying unmanaged solutions from Dataverse...",
                Work = (worker, args) =>
                {
                    var loader = new DataverseSolutionLoader(this.Service, null, null);
                    args.Result = loader.GetUnmanagedSolutions();
                },
                PostWorkCallBack = (args) =>
                {
                    if (args.Error != null)
                    {
                        AppendChatMessage("System", "Notice querying solutions: " + args.Error.Message);
                        return;
                    }

                    var solutions = args.Result as List<SolutionSummary>;
                    if (solutions != null && _tscSolutions != null)
                    {
                        _tscSolutions.Items.Clear();
                        foreach (var sol in solutions)
                        {
                            _tscSolutions.Items.Add(sol);
                        }

                        if (_tscSolutions.Items.Count > 0)
                        {
                            _tscSolutions.SelectedIndex = 0;
                            _tsbLoadSolution.Enabled = true;
                        }
                    }
                }
            });
        }

        private void LoadSelectedSolution()
        {
            if (this.Service == null)
            {
                MessageBox.Show("Please connect to Dataverse first.", "Not Connected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var selected = _tscSolutions != null ? _tscSolutions.SelectedItem as SolutionSummary : null;
            if (selected == null)
            {
                MessageBox.Show("Please select an unmanaged solution from the dropdown.", "No Solution Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string solUniqueName = selected.UniqueName;

            _tabControl.SelectedTab = _tabLogs;
            _lblLogStatus.Text = string.Format("Reverse-engineering solution '{0}' ({1}) from Dataverse...", selected.FriendlyName, selected.UniqueName);
            _progressBar.Value = 0;
            _rtbLogs.Clear();

            _tsbLoadSolution.Enabled = false;
            _tsbDeploy.Enabled = false;
            _btnDeployFromSchema.Enabled = false;

            WorkAsync(new WorkAsyncInfo
            {
                Message = string.Format("Reverse-engineering '{0}' metadata, forms & scripts...", selected.FriendlyName),
                Work = (worker, args) =>
                {
                    var loader = new DataverseSolutionLoader(
                        this.Service,
                        (msg, level) => worker.ReportProgress(0, new DeploymentLogEntry { Message = msg, Level = level }),
                        (pct, status) => worker.ReportProgress(pct, status)
                    );

                    var loadedPlan = loader.LoadSolution(solUniqueName);
                    if (loadedPlan != null && loadedPlan.Tables != null)
                    {
                        string pfx = (loadedPlan.Solution != null && !string.IsNullOrWhiteSpace(loadedPlan.Solution.PublisherPrefix))
                            ? loadedPlan.Solution.PublisherPrefix : "dxc";
                        string planJson = SolutionHistoryService.SerializeSolutionPlan(loadedPlan);
                        var existingCommits = SolutionHistoryService.GetCommits(solUniqueName);

                        foreach (var tbl in loadedPlan.Tables)
                        {
                            bool hasCommitForTable = existingCommits.Any(c => string.Equals(c.TargetTableLogicalName, tbl.SchemaName, StringComparison.OrdinalIgnoreCase));
                            if (!hasCommitForTable)
                            {
                                var initialSnap = SolutionHistoryService.CaptureTableSnapshot(this.Service, tbl, pfx);
                                string solDisp = (loadedPlan.Solution != null && !string.IsNullOrWhiteSpace(loadedPlan.Solution.DisplayName))
                                    ? loadedPlan.Solution.DisplayName : solUniqueName;
                                SolutionHistoryService.RecordCommit(
                                    solUniqueName,
                                    solDisp,
                                    tbl.SchemaName,
                                    tbl.DisplayName,
                                    "Baseline Load",
                                    string.Format("Initial baseline state captured on solution load for '{0}' ({1} attributes, {2} views, {3} rules)",
                                        tbl.DisplayName,
                                        tbl.Attributes != null ? tbl.Attributes.Count : 0,
                                        initialSnap.Views != null ? initialSnap.Views.Count : 0,
                                        tbl.BusinessRules != null ? tbl.BusinessRules.Count : 0),
                                    new List<string> { "Captured initial Main Form XML, SavedQuery Views XML, WebResources & Business Rules from Dataverse." },
                                    initialSnap,
                                    initialSnap,
                                    planJson,
                                    planJson
                                );
                            }
                        }
                    }

                    args.Result = loadedPlan;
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
                    _tsbLoadSolution.Enabled = true;

                    if (args.Error != null)
                    {
                        _lblLogStatus.Text = "Failed to load solution.";
                        AppendLogEntry(new DeploymentLogEntry { Level = LogLevel.Error, Message = "CRITICAL LOAD ERROR: " + args.Error.Message });
                        MessageBox.Show("Error loading solution from Dataverse:\n\n" + args.Error.Message, "Load Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }

                    var plan = args.Result as SolutionPlan;
                    if (plan != null)
                    {
                        _currentPlan = plan;
                        _isLiveSolutionLoaded = true;
                        RenderSchemaPlan(plan);
                        _tabControl.SelectedTab = _tabSchema;

                        _tsbDeploy.Enabled = true;
                        _btnDeployFromSchema.Enabled = true;
                        _btnDeployFromSchema.Text = "🚀 Deploy Delta Changes to Dataverse";
                        _tsbDeploy.Text = "🚀 Deploy Delta";

                        AppendChatMessage("System", string.Format("✅ Successfully loaded live solution '{0}' ({1} tables, {2} client scripts) from Dataverse!\nSelect any table in Schema Review and use the 💬 AI Copilot panel to request additions, layout changes, or script updates.",
                            plan.Solution.DisplayName, plan.Tables.Count, plan.Tables.Sum(t => t.ClientScripts != null ? t.ClientScripts.Count : 0)));
                    }
                }
            });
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

            PopulateTargetTableDropdown();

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
                ApplyActionStyling(tableNode, table.Action, string.Format("📁 Table: {0} [{1}]", table.DisplayName, table.SchemaName));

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

                        string attrBaseText = string.Format("• {0} [{1}] — {2}{3}", attr.DisplayName, attr.SchemaName, details, (attr.IsRequired ? " *" : ""));
                        var attrNode = new TreeNode(attrBaseText)
                        {
                            Checked = attr.IsSelected,
                            Tag = attr
                        };
                        ApplyActionStyling(attrNode, attr.Action, attrBaseText);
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
                        string relBaseText = string.Format("Lookup: {0} -> Parent: {1}", rel.LookupAttributeDisplayName, rel.ParentTable);
                        var relNode = new TreeNode(relBaseText)
                        {
                            Checked = rel.IsSelected,
                            Tag = rel
                        };
                        ApplyActionStyling(relNode, rel.Action, relBaseText);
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
                        string scriptBaseText = string.Format("📜 {0} ({1} handlers)", script.ScriptName, handlerCount);
                        var scriptNode = new TreeNode(scriptBaseText)
                        {
                            Checked = true,
                            Tag = script
                        };
                        ApplyActionStyling(scriptNode, script.Action, scriptBaseText);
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

                // Business Rules (IF / THEN / ELSE)
                if (table.BusinessRules != null && table.BusinessRules.Count > 0)
                {
                    var brGroupNode = new TreeNode(string.Format("⚡ Business Rules ({0})", table.BusinessRules.Count))
                    {
                        Checked = true,
                        ForeColor = Color.FromArgb(111, 66, 193)
                    };
                    foreach (var br in table.BusinessRules)
                    {
                        string condStr = !string.IsNullOrWhiteSpace(br.ConditionsSummary) ? br.ConditionsSummary : "Always";
                        var brNode = new TreeNode(string.Format("⚡ {0} [{1}] — IF ({2})", br.Name, br.RuleId, condStr))
                        {
                            Checked = true,
                            ForeColor = Color.FromArgb(85, 45, 160),
                            Tag = br
                        };
                        if (!string.IsNullOrWhiteSpace(br.ThenActionsSummary))
                        {
                            brNode.Nodes.Add(new TreeNode("✔ THEN: " + br.ThenActionsSummary)
                            {
                                Checked = true,
                                ForeColor = Color.FromArgb(16, 124, 65)
                            });
                        }
                        if (!string.IsNullOrWhiteSpace(br.ElseActionsSummary))
                        {
                            brNode.Nodes.Add(new TreeNode("✖ ELSE: " + br.ElseActionsSummary)
                            {
                                Checked = true,
                                ForeColor = Color.FromArgb(180, 60, 0)
                            });
                        }
                        brGroupNode.Nodes.Add(brNode);
                    }
                    tableNode.Nodes.Add(brGroupNode);
                }

                // List View Columns
                if (table.ViewColumns != null && table.ViewColumns.Count > 0)
                {
                    var viewsNode = new TreeNode(string.Format("👁️ List View Columns ({0})", table.ViewColumns.Count))
                    {
                        Checked = true,
                        ForeColor = Color.DarkSlateBlue
                    };
                    foreach (var vc in table.ViewColumns)
                    {
                        viewsNode.Nodes.Add(new TreeNode("• " + vc) { Checked = true, ForeColor = Color.FromArgb(0, 90, 158) });
                    }
                    tableNode.Nodes.Add(viewsNode);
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

            // Render Diff Summary and architecture details
            UpdateDiffSummary();

            // Pre-select first table if available
            if (plan.Tables.Count > 0 && root.Nodes.Count > 0)
            {
                _treeSchema.SelectedNode = root.Nodes[0];
                UpdateFocusedTableFromNode(root.Nodes[0]);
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

                    string pfx = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix))
                        ? _currentPlan.Solution.PublisherPrefix : "dxc";
                    string solName = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
                        ? _currentPlan.Solution.UniqueName : "DefaultSolution";
                    string beforePlanJson = SolutionHistoryService.SerializeSolutionPlan(_currentPlan);
                    var beforeSnaps = new Dictionary<string, TableStateSnapshot>(StringComparer.OrdinalIgnoreCase);
                    if (_currentPlan != null && _currentPlan.Tables != null)
                    {
                        foreach (var t in _currentPlan.Tables.Where(tb => tb.IsSelected))
                        {
                            beforeSnaps[t.SchemaName] = SolutionHistoryService.CaptureTableSnapshot(this.Service, t, pfx);
                        }
                    }

                    bool hasDeltaActions = _currentPlan != null && _currentPlan.Tables != null &&
                        _currentPlan.Tables.Any(t => t.Action == ComponentAction.Update || t.Action == ComponentAction.Delete ||
                            (t.Attributes != null && t.Attributes.Any(a => a.Action == ComponentAction.Update || a.Action == ComponentAction.Delete)) ||
                            (t.Relationships != null && t.Relationships.Any(r => r.Action == ComponentAction.Update || r.Action == ComponentAction.Delete)) ||
                            (t.ClientScripts != null && t.ClientScripts.Any(s => s.Action == ComponentAction.Update || s.Action == ComponentAction.Delete)) ||
                            (t.BusinessRules != null && t.BusinessRules.Any(b => b.Action != ComponentAction.Unchanged)));

                    if (hasDeltaActions || _isLiveSolutionLoaded)
                    {
                        deployer.DeployDelta(_currentPlan);
                    }
                    else
                    {
                        deployer.Deploy(_currentPlan);
                    }

                    string afterPlanJson = SolutionHistoryService.SerializeSolutionPlan(_currentPlan);
                    string solDispName = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.DisplayName))
                        ? _currentPlan.Solution.DisplayName : solName;
                    if (_currentPlan != null && _currentPlan.Tables != null)
                    {
                        foreach (var t in _currentPlan.Tables.Where(tb => tb.IsSelected))
                        {
                            TableStateSnapshot beforeSnap;
                            beforeSnaps.TryGetValue(t.SchemaName, out beforeSnap);
                            var afterSnap = SolutionHistoryService.CaptureTableSnapshot(this.Service, t, pfx);
                            SolutionHistoryService.RecordCommit(
                                solName,
                                solDispName,
                                t.SchemaName,
                                t.DisplayName,
                                hasDeltaActions || _isLiveSolutionLoaded ? "Delta Deployment" : "Full Solution Deployment",
                                string.Format("Deployed '{0}' ({1}) to Dataverse", t.DisplayName, t.SchemaName),
                                new List<string> { string.Format("Deployed table '{0}' form, views, attributes, and scripts to Dataverse.", t.DisplayName) },
                                beforeSnap ?? afterSnap,
                                afterSnap,
                                beforePlanJson,
                                afterPlanJson
                            );
                        }
                    }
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
                        if (_currentPlan != null)
                        {
                            RenderSchemaPlan(_currentPlan);
                        }
                        MessageBox.Show("Dataverse Solution, Tables, Form Layouts, Client Scripts, and SiteMap navigation have been deployed and published successfully!", "Deployment Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
            if (entry == null || _rtbLogs == null || _rtbLogs.IsDisposed) return;
            if (_rtbLogs.InvokeRequired)
            {
                try { _rtbLogs.BeginInvoke(new Action<DeploymentLogEntry>(AppendLogEntry), entry); }
                catch { }
                return;
            }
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

        private void OpenVersionHistoryDialog()
        {
            if (_currentPlan == null)
            {
                MessageBox.Show(
                    "Please load an existing solution from Dataverse or generate a solution schema first so Version History knows which solution to inspect.",
                    "No Solution Loaded",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new SolutionHistoryDialog(
                this.Service,
                _currentPlan,
                _focusedTable,
                (msg, lvl) => AppendLogEntry(new DeploymentLogEntry { Message = msg, Level = lvl })))
            {
                dlg.ShowDialog(this);
                if (dlg.WasStateRestored)
                {
                    if (dlg.RestoredPlan != null)
                    {
                        _currentPlan = dlg.RestoredPlan;
                    }
                    if (_currentPlan != null)
                    {
                        RenderSchemaPlan(_currentPlan);
                    }
                    if (_lblCopilotStatus != null)
                    {
                        _lblCopilotStatus.Text = "⏪ Restored solution/table state from Git Version History!";
                        _lblCopilotStatus.ForeColor = Color.FromArgb(16, 124, 65);
                    }
                    AppendChatMessage("Git Rollback Engine", "⏪ Successfully restored state from Version History and synchronized in-memory architecture & live Dataverse XML.");
                }
            }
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
