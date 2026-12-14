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
    public class TextToSolutionControl : PluginControlBase, IXrmToolBoxPluginControl, IGitHubPlugin, IHelpPlugin, IAboutPlugin
    {
        public string RepositoryName { get { return "Text-To-Solution"; } }
        public string UserName { get { return "YounessXD"; } }
        public string HelpUrl { get { return "https://github.com/YounessXD/Text-To-Solution#readme"; } }

        public void ShowAboutDialog()
        {
            var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
            string versionText = ver != null ? ver.ToString() : "1.2026.12.2";
            string aboutMessage = string.Format(
                "Text-to-Solution AI for XrmToolBox\n" +
                "Version: {0}\n\n" +
                "Conversational AI studio for Microsoft Dataverse & Dynamics 365:\n" +
                "• Generate solutions, tables, columns & relationships from natural language\n" +
                "• Surgically modify Main Forms, Views, JS & native Business Rules with diff previews\n" +
                "• Version History, 1-click Rollback & portable snapshot export/import\n\n" +
                "Author: Youness BARKA\n" +
                "Contact: yns.barka@gmail.com\n" +
                "GitHub: https://github.com/YounessXD/Text-To-Solution\n" +
                "License: MIT License",
                versionText);
            MessageBox.Show(this, aboutMessage, "About Text-to-Solution AI", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        private PluginSettings _settings = new PluginSettings();
        private bool _settingsLoadedFromStore = false;
        private bool _welcomeShown = false;
        private bool _isRenderingPlan = false;
        private bool _isSyncingTableSelection = false;
        private SolutionPlan _currentPlan;
        private readonly AiService _aiService;

        // UI Controls — Top Bar
        private ToolStrip _toolStrip;
        private ToolStripItem _tsbSettings;
        private ToolStripComboBox _tscSolutions;
        private ToolStripButton _tsbLoadSolution;
        private ToolStripButton _tsbRefreshSolutions;
        private ToolStripButton _tsbDeploy;
        private ToolStripButton _tsbHistory;
        private ToolStripItem _tsbCleanSolution;
        private ToolStripItem _tsbExportJson;
        private ToolStripItem _tsbImportJson;
        private ToolStripItem _tsbClearChat;
        private ToolStripLabel _tslConnectionStatus;

        // Studio Shell — Left Navigation Rail & View Host
        private Panel _pnlNavRail;
        private Panel _pnlViewContainer;
        private Panel _pnlViewWorkspace;
        private Panel _pnlViewChat;
        private Panel _pnlViewSettings;
        private Panel _pnlViewLogs;
        private Dictionary<string, Button> _navButtons;
        private Dictionary<string, Panel> _navAccentBars;
        private string _activeViewKey = "chat";
        private Label _lblSidebarSolution;
        private Label _lblExplorerSolution;

        // New Solution (AI Builder) View
        private TextBox _txtNewSolName;
        private TextBox _txtNewSolPrefix;
        private TextBox _txtNewSolVersion;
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

        // Workspace Active Solution Banner
        private Label _lblWorkspaceSolTitle;
        private Label _lblWorkspaceSolMeta;
        private Button _btnWorkspaceDeploy;
        private Button _btnWorkspaceConfig;

        // Solution Config & Schema Explorer Controls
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

        // AI Assistant Controls
        private Button _btnTargetTableDropdown;
        private Button _btnNewAssistantChat;
        private ToolStripDropDown _popupTargetTable;
        private CheckedListBox _clbTargetTables;
        private CheckBox _chkScopeMainForm;
        private CheckBox _chkScopeViews;
        private CheckBox _chkScopeOtherForms;
        private CheckBox _chkScopeMetadata;
        private CheckBox _chkScopeFormulas;
        private CheckBox _chkScopeJavaScript;
        private Label _lblScopeSummary;
        private RichTextBox _rtbAssistantChat;
        private TextBox _txtAssistantPrompt;
        private Button _btnApplyAssistant;
        private Button _btnAssistantHistory;
        private Label _lblAssistantStatus;
        private ContextMenuStrip _cmsQuickPrompts;
        private readonly Dictionary<string, List<AssistantChatTurn>> _assistantConversations =
            new Dictionary<string, List<AssistantChatTurn>>(StringComparer.OrdinalIgnoreCase);

        // Previews & Tree ContextMenu
        private TabControl _tcPreviews;
        private RichTextBox _rtbJsPreview;
        private RichTextBox _rtbFormPreview;
        private ContextMenuStrip _cmsTreeAction;
        private TablePlan _focusedTable;
        private bool _isLiveSolutionLoaded = false;

        // Logs View
        private Label _lblLogStatus;
        private ProgressBar _progressBar;
        private RichTextBox _rtbLogs;
        private Button _btnCopyLogs;
        private Button _btnClearLogs;

        // Palette Constants (Fluent Studio Theme)
        private static readonly Color ColCanvasBg = Color.FromArgb(243, 244, 246);
        private static readonly Color ColCardBorder = Color.FromArgb(221, 226, 233);
        private static readonly Color ColHeaderBg = Color.FromArgb(249, 250, 251);
        private static readonly Color ColNavBg = Color.FromArgb(28, 35, 48);
        private static readonly Color ColNavHover = Color.FromArgb(40, 49, 66);
        private static readonly Color ColNavActive = Color.FromArgb(46, 58, 79);
        private static readonly Color ColPrimary = Color.FromArgb(0, 120, 212);
        private static readonly Color ColSuccess = Color.FromArgb(16, 124, 65);
        private static readonly Color ColDanger = Color.FromArgb(196, 43, 28);
        private static readonly Color ColPurple = Color.FromArgb(107, 70, 193);
        private static readonly Color ColMuted = Color.FromArgb(96, 104, 117);

        public TextToSolutionControl()
        {
            _aiService = new AiService();
            InitializeComponent();
            EnsureSettingsLoaded();
            EnsureWelcomeInitialized();
            this.Disposed += (s, e) =>
            {
                try
                {
                    if (_generationTimer != null)
                    {
                        _generationTimer.Stop();
                        _generationTimer.Dispose();
                    }
                }
                catch { }
            };
        }

        private void EnsureSettingsLoaded()
        {
            if (!_settingsLoadedFromStore)
            {
                try
                {
                    PluginSettings loaded;
                    if (SettingsManager.Instance.TryLoad(typeof(TextToSolutionControl), out loaded) && loaded != null)
                    {
                        _settings = loaded;
                    }
                    else if (_settings == null)
                    {
                        _settings = new PluginSettings();
                    }
                    _settingsLoadedFromStore = true;
                }
                catch
                {
                    if (_settings == null) _settings = new PluginSettings();
                }
            }

            if (_settings == null) _settings = new PluginSettings();
            if (string.IsNullOrWhiteSpace(_settings.AiProvider)) _settings.AiProvider = "Gemini";
            if (_txtNewSolPrefix != null && string.IsNullOrWhiteSpace(_txtNewSolPrefix.Text))
            {
                _txtNewSolPrefix.Text = string.IsNullOrWhiteSpace(_settings.DefaultPublisherPrefix) ? "ai" : _settings.DefaultPublisherPrefix.Trim().ToLowerInvariant();
            }
        }

        private void EnsureWelcomeInitialized()
        {
            if (_welcomeShown) return;
            _welcomeShown = true;
            AppendChatMessage("System", "Welcome to Text-to-Solution AI!\nSet your target Solution Name and Publisher Prefix above (optional), describe the tables, fields, and relationships you need below, and click Generate. You can also load an existing unmanaged solution from Dataverse using the dropdown at the top.");
            UpdateConnectionStatus();
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.BackColor = ColCanvasBg;

            // =====================================================================
            // 1. SLIM, NON-CLIPPING TOP HEADER BAR
            // =====================================================================
            _toolStrip = new ToolStrip
            {
                Dock = DockStyle.Top,
                GripStyle = ToolStripGripStyle.Hidden,
                BackColor = Color.White,
                AutoSize = false,
                Height = 40,
                Padding = new Padding(8, 0, 10, 0),
                RenderMode = ToolStripRenderMode.System
            };
            _toolStrip.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawLine(pen, 0, _toolStrip.Height - 1, _toolStrip.Width, _toolStrip.Height - 1);
            };

            _tscSolutions = new ToolStripComboBox("SolutionsDropdown")
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 215,
                FlatStyle = FlatStyle.Standard,
                ToolTipText = "Select an unmanaged solution from the connected Dataverse environment"
            };
            _tscSolutions.SelectedIndexChanged += (s, e) =>
            {
                _tsbLoadSolution.Enabled = (_tscSolutions.SelectedItem != null && this.Service != null);
            };

            _tsbLoadSolution = new ToolStripButton("📂 Load", null, (s, e) => ExecuteMethod(LoadSelectedSolution))
            {
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = ColPrimary,
                Enabled = false,
                Margin = new Padding(4, 0, 2, 0),
                ToolTipText = "Load & reverse-engineer the selected Dataverse solution"
            };

            _tsbRefreshSolutions = new ToolStripButton("🔄", null, (s, e) => ExecuteMethod(LoadUnmanagedSolutionsDropdown))
            {
                ToolTipText = "Refresh unmanaged solutions list (connects to Dataverse if needed)"
            };

            _tsbDeploy = new ToolStripButton("🚀 Deploy", null, (s, e) => RequestDeployment())
            {
                Enabled = false,
                ForeColor = ColPrimary,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Margin = new Padding(4, 0, 4, 0),
                ToolTipText = "Deploy checked solution changes to Dataverse"
            };

            _tsbHistory = new ToolStripButton("🕒 History", null, (s, e) => OpenVersionHistoryDialog())
            {
                ForeColor = ColPurple,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Margin = new Padding(2, 0, 4, 0),
                ToolTipText = "Open Version History to Deploy/Rollback, Export, or Import Snapshots"
            };

            var tsbTopImport = new ToolStripButton("📥 Import", null, TsbImportJson_Click)
            {
                ForeColor = ColSuccess,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Margin = new Padding(2, 0, 4, 0),
                ToolTipText = "Import an exported Version Snapshot (*.dvsnap.json) or Solution Schema (*.json)"
            };

            // Secondary utilities tucked neatly into a single dropdown menu so the toolbar never overflows
            var tsddMore = new ToolStripDropDownButton("⋯ Tools")
            {
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = Color.FromArgb(45, 52, 64),
                Margin = new Padding(2, 0, 4, 0)
            };

            var miSettings = new ToolStripMenuItem("⚙️ AI Settings (Gemini / Claude)...", null, TsbSettings_Click) { Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            var miExport = new ToolStripMenuItem("📤 Export Schema (.json)...", null, TsbExportJson_Click) { Enabled = false };
            var miClearChat = new ToolStripMenuItem("🧹 Clear AI Chat History", null, TsbClearChat_Click);
            var miClean = new ToolStripMenuItem("🗑️ Clean / Wipe Solution Components...", null, (s, e) => ExecuteMethod(StartSolutionCleanup))
            {
                ForeColor = ColDanger,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold)
            };

            _tsbSettings = miSettings;
            _tsbExportJson = miExport;
            _tsbImportJson = tsbTopImport;
            _tsbClearChat = miClearChat;
            _tsbCleanSolution = miClean;

            tsddMore.DropDownItems.AddRange(new ToolStripItem[]
            {
                miSettings,
                new ToolStripSeparator(),
                miExport,
                miClearChat,
                new ToolStripSeparator(),
                miClean
            });

            _tslConnectionStatus = new ToolStripLabel("● Not connected")
            {
                Alignment = ToolStripItemAlignment.Right,
                ForeColor = ColDanger,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold)
            };

            _toolStrip.Items.AddRange(new ToolStripItem[]
            {
                new ToolStripLabel("Solution:") { Font = new Font("Segoe UI", 8.5F, FontStyle.Bold), ForeColor = ColMuted },
                _tscSolutions,
                _tsbLoadSolution,
                _tsbRefreshSolutions,
                new ToolStripSeparator(),
                _tsbDeploy,
                _tsbHistory,
                tsbTopImport,
                tsddMore,
                _tslConnectionStatus
            });

            // =====================================================================
            // 2. SLIM BOTTOM STATUS BAR
            // =====================================================================
            var pnlStatusBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 26,
                BackColor = Color.White,
                Padding = new Padding(12, 0, 12, 0)
            };
            pnlStatusBar.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawLine(pen, 0, 0, pnlStatusBar.Width, 0);
            };

            _lblScopeSummary = new Label
            {
                Text = "Ready — Load a live solution above or create a new one with AI Builder.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                ForeColor = ColMuted
            };

            var lnkLogs = new LinkLabel
            {
                Text = "📜 Activity Logs",
                Dock = DockStyle.Right,
                Width = 96,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                LinkColor = ColPrimary,
                ActiveLinkColor = ColPrimary,
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            lnkLogs.LinkClicked += (s, e) => SwitchMainView("logs");

            pnlStatusBar.Controls.Add(_lblScopeSummary);
            pnlStatusBar.Controls.Add(lnkLogs);

            // =====================================================================
            // 3. LEFT NAVIGATION RAIL (SLEEK STUDIO SIDEBAR)
            // =====================================================================
            _pnlNavRail = new Panel
            {
                Dock = DockStyle.Left,
                Width = 172,
                BackColor = ColNavBg,
                Padding = new Padding(0, 12, 0, 12)
            };

            var pnlBrand = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(14, 2, 12, 8) };
            var lblBrandTitle = new Label
            {
                Text = "Dataverse AI",
                Dock = DockStyle.Top,
                Height = 22,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.White
            };
            var lblBrandSub = new Label
            {
                Text = "Solution Studio",
                Dock = DockStyle.Top,
                Height = 16,
                Font = new Font("Segoe UI", 8F, FontStyle.Regular),
                ForeColor = Color.FromArgb(148, 163, 184)
            };
            pnlBrand.Controls.Add(lblBrandSub);
            pnlBrand.Controls.Add(lblBrandTitle);

            _navButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
            _navAccentBars = new Dictionary<string, Panel>(StringComparer.OrdinalIgnoreCase);

            var pnlNavList = new Panel { Dock = DockStyle.Top, Height = 200, Padding = new Padding(0, 6, 0, 0) };
            var navLogs = CreateNavItem("logs", "📜  Activity Logs");
            var navSettings = CreateNavItem("settings", "⚙️  Solution Config");
            var navChat = CreateNavItem("chat", "✨  New Solution");
            var navWorkspace = CreateNavItem("workspace", "🧩  Workspace");
            pnlNavList.Controls.Add(navLogs);
            pnlNavList.Controls.Add(navSettings);
            pnlNavList.Controls.Add(navChat);
            pnlNavList.Controls.Add(navWorkspace);

            // Subtle active solution card pinned at bottom of sidebar
            var pnlSidebarFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 68,
                Padding = new Padding(12, 8, 12, 6),
                BackColor = Color.FromArgb(22, 28, 39)
            };
            var lblSolCaption = new Label
            {
                Text = "ACTIVE SOLUTION",
                Dock = DockStyle.Top,
                Height = 15,
                Font = new Font("Segoe UI", 7F, FontStyle.Bold),
                ForeColor = Color.FromArgb(120, 138, 165)
            };
            _lblSidebarSolution = new Label
            {
                Text = "None loaded",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                ForeColor = Color.FromArgb(226, 232, 240)
            };
            pnlSidebarFooter.Controls.Add(_lblSidebarSolution);
            pnlSidebarFooter.Controls.Add(lblSolCaption);

            _pnlNavRail.Controls.Add(pnlNavList);
            _pnlNavRail.Controls.Add(pnlBrand);
            _pnlNavRail.Controls.Add(pnlSidebarFooter);

            // =====================================================================
            // 4. MAIN CONTENT VIEW HOST (4 FOCUSED, UNCLUTTERED PAGES)
            // =====================================================================
            _pnlViewContainer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ColCanvasBg
            };

            _pnlViewWorkspace = new Panel { Dock = DockStyle.Fill, BackColor = ColCanvasBg, Visible = false };
            _pnlViewChat = new Panel { Dock = DockStyle.Fill, BackColor = ColCanvasBg, Visible = false };
            _pnlViewSettings = new Panel { Dock = DockStyle.Fill, BackColor = ColCanvasBg, Visible = false };
            _pnlViewLogs = new Panel { Dock = DockStyle.Fill, BackColor = ColCanvasBg, Visible = false };

            SetupChatTab();
            SetupSchemaTab();
            SetupSolutionConfigView();
            SetupLogsTab();

            _pnlViewContainer.Controls.Add(_pnlViewWorkspace);
            _pnlViewContainer.Controls.Add(_pnlViewChat);
            _pnlViewContainer.Controls.Add(_pnlViewSettings);
            _pnlViewContainer.Controls.Add(_pnlViewLogs);

            // Docking order: Fill first, then Left, Bottom, Top
            this.Controls.Add(_pnlViewContainer);
            this.Controls.Add(_pnlNavRail);
            this.Controls.Add(pnlStatusBar);
            this.Controls.Add(_toolStrip);

            SwitchMainView("chat");

            this.Load += TextToSolutionControl_Load;
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private Panel CreateNavItem(string key, string label)
        {
            var row = new Panel
            {
                Dock = DockStyle.Top,
                Height = 42,
                BackColor = ColNavBg,
                Cursor = Cursors.Hand
            };

            var accent = new Panel
            {
                Dock = DockStyle.Left,
                Width = 4,
                BackColor = ColNavBg
            };

            var btn = new Button
            {
                Text = label,
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 8, 0),
                Font = new Font("Segoe UI", 9.25F, FontStyle.Regular),
                ForeColor = Color.FromArgb(203, 213, 225),
                BackColor = ColNavBg,
                Cursor = Cursors.Hand,
                TabStop = false
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = ColNavHover;
            btn.FlatAppearance.MouseDownBackColor = ColNavActive;
            btn.Click += (s, e) => SwitchMainView(key);

            row.Controls.Add(btn);
            row.Controls.Add(accent);

            _navButtons[key] = btn;
            _navAccentBars[key] = accent;
            return row;
        }

        private void SwitchMainView(string viewKey)
        {
            if (string.IsNullOrWhiteSpace(viewKey)) return;
            _activeViewKey = viewKey.Trim().ToLowerInvariant();

            if (_pnlViewWorkspace != null) _pnlViewWorkspace.Visible = (_activeViewKey == "workspace");
            if (_pnlViewChat != null) _pnlViewChat.Visible = (_activeViewKey == "chat");
            if (_pnlViewSettings != null) _pnlViewSettings.Visible = (_activeViewKey == "settings");
            if (_pnlViewLogs != null) _pnlViewLogs.Visible = (_activeViewKey == "logs");

            if (_navButtons != null)
            {
                foreach (var kv in _navButtons)
                {
                    bool active = string.Equals(kv.Key, _activeViewKey, StringComparison.OrdinalIgnoreCase);
                    kv.Value.BackColor = active ? ColNavActive : ColNavBg;
                    kv.Value.ForeColor = active ? Color.White : Color.FromArgb(203, 213, 225);
                    kv.Value.Font = new Font("Segoe UI", 9.25F, active ? FontStyle.Bold : FontStyle.Regular);
                    if (_navAccentBars != null && _navAccentBars.ContainsKey(kv.Key))
                    {
                        _navAccentBars[kv.Key].BackColor = active ? ColPrimary : ColNavBg;
                    }
                }
            }
        }

        private Panel CreateCard(string headerTitle, Control rightHeaderControl, out Panel bodyHost)
        {
            var card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(1)
            };
            card.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
            };

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 36,
                BackColor = ColHeaderBg,
                Padding = new Padding(12, 0, 10, 0)
            };
            header.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
            };

            var lbl = new Label
            {
                Text = headerTitle,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9.25F, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59)
            };

            if (rightHeaderControl != null)
            {
                rightHeaderControl.Dock = DockStyle.Right;
                header.Controls.Add(rightHeaderControl);
            }
            header.Controls.Add(lbl);

            bodyHost = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White
            };

            card.Controls.Add(bodyHost);
            card.Controls.Add(header);
            return card;
        }

        #region Setup Views

        private void SetupChatTab()
        {
            _pnlViewChat.Padding = new Padding(14);

            Panel cardBody;
            var card = CreateCard("✨ AI Solution Architect — Build a New Solution from Scratch", null, out cardBody);

            // Clean, professional Target Solution Identity bar (visible before generating!)
            var pnlTargetSol = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                BackColor = Color.FromArgb(248, 250, 252),
                Padding = new Padding(12, 8, 12, 8)
            };
            pnlTargetSol.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawLine(pen, 0, pnlTargetSol.Height - 1, pnlTargetSol.Width, pnlTargetSol.Height - 1);
            };

            var flowTargetSol = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = false
            };

            flowTargetSol.Controls.Add(new Label
            {
                Text = "Solution Name:",
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Margin = new Padding(0, 5, 6, 0)
            });

            _txtNewSolName = new TextBox
            {
                Width = 220,
                Font = new Font("Segoe UI", 9F),
                Margin = new Padding(0, 2, 16, 0),
                Text = ""
            };
            var ttTarget = new ToolTip();
            ttTarget.SetToolTip(_txtNewSolName, "Optional Display Name for your new solution (leave blank to let AI name it; you can also edit it before deploying).");
            flowTargetSol.Controls.Add(_txtNewSolName);

            flowTargetSol.Controls.Add(new Label
            {
                Text = "Publisher Prefix:",
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Margin = new Padding(0, 5, 6, 0)
            });

            _txtNewSolPrefix = new TextBox
            {
                Width = 82,
                MaxLength = 8,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = ColPrimary,
                Margin = new Padding(0, 2, 16, 0),
                Text = (_settings != null && !string.IsNullOrWhiteSpace(_settings.DefaultPublisherPrefix)) ? _settings.DefaultPublisherPrefix.Trim().ToLowerInvariant() : "ai"
            };
            ttTarget.SetToolTip(_txtNewSolPrefix, "Custom publisher prefix (2-8 lowercase letters, e.g. ai, acme, corp). Used for all generated custom tables and columns.");
            flowTargetSol.Controls.Add(_txtNewSolPrefix);

            flowTargetSol.Controls.Add(new Label
            {
                Text = "Version:",
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Margin = new Padding(0, 5, 6, 0)
            });

            _txtNewSolVersion = new TextBox
            {
                Width = 78,
                Font = new Font("Segoe UI", 9F),
                Margin = new Padding(0, 2, 12, 0),
                Text = "1.0.0.0"
            };
            flowTargetSol.Controls.Add(_txtNewSolVersion);

            flowTargetSol.Controls.Add(new Label
            {
                Text = "(Leave Solution Name blank to auto-name • editable before deploy)",
                AutoSize = true,
                Font = new Font("Segoe UI", 8F, FontStyle.Italic),
                ForeColor = ColMuted,
                Margin = new Padding(4, 6, 0, 0)
            });

            pnlTargetSol.Controls.Add(flowTargetSol);

            _rtbChat = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.White,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9.5F),
                Padding = new Padding(12)
            };

            var pnlChatPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 8), BackColor = Color.White };
            pnlChatPad.Controls.Add(_rtbChat);

            // Animated Generation Banner
            _pnlGenerating = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 62,
                BackColor = Color.FromArgb(235, 243, 252),
                Padding = new Padding(14, 6, 14, 6),
                Visible = false
            };

            _lblGeneratingTitle = new Label
            {
                Dock = DockStyle.Top,
                Height = 20,
                Text = "🤖 AI Architect is generating solution schema...",
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                ForeColor = ColPrimary
            };

            _lblGeneratingDetail = new Label
            {
                Dock = DockStyle.Top,
                Height = 18,
                Text = "Contacting AI model • Designing tables, columns, forms, scripts & sitemap...",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = ColMuted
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

            // Input Footer
            var pnlInput = new Panel { Dock = DockStyle.Bottom, Height = 132, Padding = new Padding(12, 8, 12, 10), BackColor = ColHeaderBg };
            pnlInput.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawLine(pen, 0, 0, pnlInput.Width, 0);
            };

            _txtPrompt = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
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

            var pnlInputActions = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(0, 8, 0, 0) };
            _lblChatStatus = new Label
            {
                Text = "Ready. Describe your solution requirements (Ctrl+Enter to generate).",
                ForeColor = ColMuted,
                AutoSize = true,
                Dock = DockStyle.Left,
                Padding = new Padding(0, 7, 0, 0)
            };

            _btnSend = new Button
            {
                Text = "✨ Generate Solution Schema",
                Dock = DockStyle.Right,
                Width = 220,
                BackColor = ColPrimary,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnSend.FlatAppearance.BorderSize = 0;
            _btnSend.Click += BtnSend_Click;

            _chkEnterpriseMode = new CheckBox
            {
                Text = "🏢 Enterprise Multi-Agent",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = ColPrimary,
                AutoSize = true,
                Checked = true,
                Dock = DockStyle.Right,
                Padding = new Padding(0, 6, 14, 0)
            };

            pnlInputActions.Controls.Add(_lblChatStatus);
            pnlInputActions.Controls.Add(_chkEnterpriseMode);
            pnlInputActions.Controls.Add(_btnSend);

            pnlInput.Controls.Add(_txtPrompt);
            pnlInput.Controls.Add(pnlInputActions);

            cardBody.Controls.Add(pnlChatPad);
            cardBody.Controls.Add(_pnlGenerating);
            cardBody.Controls.Add(pnlInput);
            cardBody.Controls.Add(pnlTargetSol);

            _pnlViewChat.Controls.Add(card);

            _generationTimer = new Timer { Interval = 1000 };
            _generationTimer.Tick += GenerationTimer_Tick;
        }

        private void SetupSchemaTab()
        {
            _pnlViewWorkspace.Padding = new Padding(12);

            // =====================================================================
            // TOP WORKSPACE BANNER: ACTIVE SOLUTION IDENTITY + REVIEW & DEPLOY CTA
            // =====================================================================
            var pnlWorkspaceBannerWrap = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                Padding = new Padding(0, 0, 0, 10),
                BackColor = ColCanvasBg
            };
            var pnlWorkspaceBanner = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.White,
                Padding = new Padding(14, 7, 12, 7)
            };
            pnlWorkspaceBanner.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawRectangle(pen, 0, 0, pnlWorkspaceBanner.Width - 1, pnlWorkspaceBanner.Height - 1);
            };

            var pnlBannerLeft = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            _lblWorkspaceSolTitle = new Label
            {
                Text = "No active solution",
                UseMnemonic = false,
                Dock = DockStyle.Top,
                Height = 20,
                Font = new Font("Segoe UI", 9.75F, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42)
            };
            _lblWorkspaceSolMeta = new Label
            {
                Text = "Generate a new solution in 'New Solution' or load an unmanaged solution from the top bar.",
                UseMnemonic = false,
                Dock = DockStyle.Bottom,
                Height = 16,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                ForeColor = ColMuted
            };
            pnlBannerLeft.Controls.Add(_lblWorkspaceSolMeta);
            pnlBannerLeft.Controls.Add(_lblWorkspaceSolTitle);

            var pnlBannerActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = new Padding(8, 2, 0, 0),
                BackColor = Color.White
            };

            _btnWorkspaceDeploy = new Button
            {
                Text = "🚀 Review & Deploy...",
                UseMnemonic = false,
                Width = 172,
                Height = 32,
                BackColor = ColSuccess,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false,
                Margin = new Padding(0)
            };
            _btnWorkspaceDeploy.FlatAppearance.BorderSize = 0;
            _btnWorkspaceDeploy.Click += (s, e) => RequestDeployment();

            _btnWorkspaceConfig = new Button
            {
                Text = "⚙️ Solution Config",
                UseMnemonic = false,
                Width = 132,
                Height = 32,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(30, 41, 59),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 8, 0)
            };
            _btnWorkspaceConfig.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            _btnWorkspaceConfig.Click += (s, e) => SwitchMainView("settings");

            pnlBannerActions.Controls.Add(_btnWorkspaceDeploy);
            pnlBannerActions.Controls.Add(_btnWorkspaceConfig);

            pnlWorkspaceBanner.Controls.Add(pnlBannerLeft);
            pnlWorkspaceBanner.Controls.Add(pnlBannerActions);
            pnlWorkspaceBannerWrap.Controls.Add(pnlWorkspaceBanner);

            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                BackColor = ColCanvasBg,
                SplitterWidth = 8,
                Panel1MinSize = 25,
                Panel2MinSize = 25
            };

            // =====================================================================
            // LEFT COLUMN: SOLUTION EXPLORER CARD
            // =====================================================================
            _lblExplorerSolution = new Label
            {
                Text = "",
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 8F, FontStyle.Regular),
                ForeColor = ColMuted,
                Padding = new Padding(0, 10, 0, 0)
            };

            Panel explorerBody;
            var explorerCard = CreateCard("📂 Solution Explorer", _lblExplorerSolution, out explorerBody);

            var pnlLegend = new Panel
            {
                Dock = DockStyle.Top,
                Height = 26,
                BackColor = Color.FromArgb(248, 250, 252),
                Padding = new Padding(10, 4, 8, 4)
            };
            pnlLegend.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawLine(pen, 0, pnlLegend.Height - 1, pnlLegend.Width, pnlLegend.Height - 1);
            };
            var lblLegend = new Label
            {
                Text = "🟢 Create   🟡 Update   🔴 Delete   ⚪ Same",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 7.75F, FontStyle.Bold),
                ForeColor = ColMuted
            };
            pnlLegend.Controls.Add(lblLegend);

            _treeSchema = new TreeView
            {
                Dock = DockStyle.Fill,
                CheckBoxes = true,
                Font = new Font("Segoe UI", 9.25F),
                ItemHeight = 22,
                BorderStyle = BorderStyle.None,
                ShowLines = true,
                FullRowSelect = true,
                BackColor = Color.White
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

            var pnlTreePad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 4, 6, 6), BackColor = Color.White };
            pnlTreePad.Controls.Add(_treeSchema);

            explorerBody.Controls.Add(pnlTreePad);
            explorerBody.Controls.Add(pnlLegend);
            split.Panel1.Controls.Add(explorerCard);

            // =====================================================================
            // RIGHT COLUMN: AI ASSISTANT (TOP) + LIVE INSPECTOR (BOTTOM)
            // =====================================================================
            var splitRight = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                BackColor = ColCanvasBg,
                SplitterWidth = 8,
                Panel1MinSize = 25,
                Panel2MinSize = 25
            };

            var pnlAssistant = SetupAssistantPanel();
            splitRight.Panel1.Controls.Add(pnlAssistant);

            Panel inspectorBody;
            var inspectorCard = CreateCard("🔍 Live Table Inspector", null, out inspectorBody);

            _tcPreviews = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 5),
                Font = new Font("Segoe UI", 8.75F, FontStyle.Regular)
            };
            var tpSummary = new TabPage("📋 Diff & Summary");
            var tpForm = new TabPage("📐 Form Layout");
            var tpJs = new TabPage("📜 JavaScript & Rules");

            _rtbSummary = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9.25F),
                BorderStyle = BorderStyle.None,
                Padding = new Padding(8)
            };
            var pnlSumPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = Color.White };
            pnlSumPad.Controls.Add(_rtbSummary);
            tpSummary.Controls.Add(pnlSumPad);

            _rtbFormPreview = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(250, 251, 252),
                ForeColor = Color.FromArgb(30, 41, 59),
                Font = new Font("Consolas", 9.25F),
                BorderStyle = BorderStyle.None,
                Text = "// Select a table in Solution Explorer to inspect its Main Form layout."
            };
            var pnlFormPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = Color.FromArgb(250, 251, 252) };
            pnlFormPad.Controls.Add(_rtbFormPreview);
            tpForm.Controls.Add(pnlFormPad);

            _rtbJsPreview = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(26, 30, 38),
                ForeColor = Color.FromArgb(226, 232, 240),
                Font = new Font("Consolas", 9.25F),
                BorderStyle = BorderStyle.None,
                Text = "// Select a table in Solution Explorer to inspect its JavaScript WebResource and Business Rules."
            };
            var pnlJsPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = Color.FromArgb(26, 30, 38) };
            pnlJsPad.Controls.Add(_rtbJsPreview);
            tpJs.Controls.Add(pnlJsPad);

            _tcPreviews.TabPages.AddRange(new TabPage[] { tpSummary, tpForm, tpJs });
            var pnlTabsPad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6), BackColor = Color.White };
            pnlTabsPad.Controls.Add(_tcPreviews);
            inspectorBody.Controls.Add(pnlTabsPad);

            splitRight.Panel2.Controls.Add(inspectorCard);
            split.Panel2.Controls.Add(splitRight);

            // Safely initialize split ratios once the workspace has real rendered dimensions
            bool splitInitialized = false;
            split.SizeChanged += (s, e) =>
            {
                if (splitInitialized || split.Width < 500) return;
                try
                {
                    int target = Math.Max(260, Math.Min(330, (int)(split.Width * 0.30)));
                    int maxDist = split.Width - split.Panel2MinSize - split.SplitterWidth;
                    if (target >= split.Panel1MinSize && target <= maxDist)
                    {
                        split.SplitterDistance = target;
                        splitInitialized = true;
                    }
                }
                catch { }
            };

            bool splitRightInitialized = false;
            splitRight.SizeChanged += (s, e) =>
            {
                if (splitRightInitialized || splitRight.Height < 360) return;
                try
                {
                    int target = Math.Max(310, Math.Min(430, (int)(splitRight.Height * 0.60)));
                    int maxDist = splitRight.Height - splitRight.Panel2MinSize - splitRight.SplitterWidth;
                    if (target >= splitRight.Panel1MinSize && target <= maxDist)
                    {
                        splitRight.SplitterDistance = target;
                        splitRightInitialized = true;
                    }
                }
                catch { }
            };

            _pnlViewWorkspace.Controls.Add(split);
            _pnlViewWorkspace.Controls.Add(pnlWorkspaceBannerWrap);
        }

        private void SetupSolutionConfigView()
        {
            _pnlViewSettings.Padding = new Padding(16);
            _pnlViewSettings.AutoScroll = true;

            var flowStack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = ColCanvasBg
            };
            flowStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // --- Card 1: Solution Metadata ---
            Panel metaBody;
            var metaCard = CreateCard("📦 Solution Metadata", null, out metaBody);
            metaCard.Dock = DockStyle.Top;
            metaCard.Height = 148;
            metaCard.Margin = new Padding(0, 0, 0, 12);

            var gridMeta = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 4,
                Padding = new Padding(14, 10, 14, 10),
                BackColor = Color.White
            };
            gridMeta.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            gridMeta.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

            _txtSolDisplayName = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 16, 8) };
            _txtSolUniqueName = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 8) };
            _txtSolPrefix = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 16, 2) };
            _txtSolVersion = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
            EventHandler syncMetaChanged = (s, e) =>
            {
                if (_isRenderingPlan) return;
                if (_currentPlan != null && _currentPlan.Solution != null)
                {
                    _currentPlan.Solution.DisplayName = _txtSolDisplayName.Text.Trim();
                    _currentPlan.Solution.UniqueName = _txtSolUniqueName.Text.Trim();
                    _currentPlan.Solution.PublisherPrefix = _txtSolPrefix.Text.Trim();
                    _currentPlan.Solution.Version = _txtSolVersion.Text.Trim();
                }
                UpdateConnectionStatus();
            };
            _txtSolDisplayName.TextChanged += syncMetaChanged;
            _txtSolUniqueName.TextChanged += syncMetaChanged;
            _txtSolPrefix.TextChanged += syncMetaChanged;
            _txtSolVersion.TextChanged += syncMetaChanged;

            gridMeta.Controls.Add(new Label { Text = "Display Name", AutoSize = true, Font = new Font("Segoe UI", 8.25F, FontStyle.Bold), ForeColor = ColMuted }, 0, 0);
            gridMeta.Controls.Add(new Label { Text = "Unique Name", AutoSize = true, Font = new Font("Segoe UI", 8.25F, FontStyle.Bold), ForeColor = ColMuted }, 1, 0);
            gridMeta.Controls.Add(_txtSolDisplayName, 0, 1);
            gridMeta.Controls.Add(_txtSolUniqueName, 1, 1);
            gridMeta.Controls.Add(new Label { Text = "Publisher Prefix", AutoSize = true, Font = new Font("Segoe UI", 8.25F, FontStyle.Bold), ForeColor = ColMuted }, 0, 2);
            gridMeta.Controls.Add(new Label { Text = "Version", AutoSize = true, Font = new Font("Segoe UI", 8.25F, FontStyle.Bold), ForeColor = ColMuted }, 1, 2);
            gridMeta.Controls.Add(_txtSolPrefix, 0, 3);
            gridMeta.Controls.Add(_txtSolVersion, 1, 3);
            metaBody.Controls.Add(gridMeta);

            // --- Card 2: Global Deployment Automation Options ---
            Panel optBody;
            var optCard = CreateCard("⚙️ Deployment Automation Options", null, out optBody);
            optCard.Dock = DockStyle.Top;
            optCard.Height = 165;
            optCard.Margin = new Padding(0, 0, 0, 12);

            var flowOpts = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(14, 10, 14, 10),
                BackColor = Color.White
            };

            _chkArrangeForm = new CheckBox { Text = "✨ Enterprise Forms — Arrange Main Form tabs, 2/3-column sections & subgrids", UseMnemonic = false, Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 8), Font = new Font("Segoe UI", 9F, FontStyle.Regular), ForeColor = Color.FromArgb(30, 41, 59) };
            _chkConfigureViews = new CheckBox { Text = "📊 Entity Views — Configure public view grid columns", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 8), Font = new Font("Segoe UI", 9F, FontStyle.Regular), ForeColor = Color.FromArgb(30, 41, 59) };
            _chkAddToSiteMap = new CheckBox { Text = "🗺️ App SiteMap Navigation — Inject dedicated navigation zone", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 8), Font = new Font("Segoe UI", 9F, FontStyle.Regular), ForeColor = Color.FromArgb(30, 41, 59) };
            _chkGenerateClientScript = new CheckBox { Text = "📜 Client Script Logic — Deploy JavaScript form web resources", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 4), Font = new Font("Segoe UI", 9F, FontStyle.Regular), ForeColor = Color.FromArgb(30, 41, 59) };

            flowOpts.Controls.AddRange(new Control[] { _chkArrangeForm, _chkConfigureViews, _chkAddToSiteMap, _chkGenerateClientScript });
            optBody.Controls.Add(flowOpts);

            // --- Card 3: Deployment & Maintenance Actions ---
            Panel actBody;
            var actCard = CreateCard("🚀 Solution Deployment & Cleanup", null, out actBody);
            actCard.Dock = DockStyle.Top;
            actCard.Height = 104;

            var pnlActRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(14, 14, 14, 10),
                BackColor = Color.White
            };

            _btnDeployFromSchema = new Button
            {
                Text = "🚀 Confirm & Deploy to Dataverse",
                UseMnemonic = false,
                Width = 260,
                Height = 36,
                BackColor = ColPrimary,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.25F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false,
                Margin = new Padding(0, 0, 12, 0)
            };
            _btnDeployFromSchema.FlatAppearance.BorderSize = 0;
            _btnDeployFromSchema.Click += (s, e) => RequestDeployment();

            _btnCleanFromSchema = new Button
            {
                Text = "🗑️ Clean / Wipe Solution Components",
                Width = 250,
                Height = 36,
                BackColor = Color.White,
                ForeColor = ColDanger,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnCleanFromSchema.FlatAppearance.BorderColor = ColDanger;
            _btnCleanFromSchema.Click += (s, e) => ExecuteMethod(StartSolutionCleanup);

            pnlActRow.Controls.Add(_btnDeployFromSchema);
            pnlActRow.Controls.Add(_btnCleanFromSchema);
            actBody.Controls.Add(pnlActRow);

            flowStack.Controls.Add(metaCard, 0, 0);
            flowStack.Controls.Add(optCard, 0, 1);
            flowStack.Controls.Add(actCard, 0, 2);

            _pnlViewSettings.Controls.Add(flowStack);
        }

        #region AI Assistant Panel & Visual Diff

        private Control SetupAssistantPanel()
        {
            // Target Table Dropdown Pill + New Chat button in the Assistant Card header
            _clbTargetTables = new CheckedListBox
            {
                CheckOnClick = true,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                Width = 320,
                Height = 180
            };
            _clbTargetTables.ItemCheck += ClbTargetTables_ItemCheck;

            var host = new ToolStripControlHost(_clbTargetTables)
            {
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                AutoSize = false,
                Width = 320,
                Height = 180
            };

            _popupTargetTable = new ToolStripDropDown
            {
                Margin = Padding.Empty,
                Padding = Padding.Empty,
                DropShadowEnabled = true
            };
            _popupTargetTable.Items.Add(host);

            var pnlTargetHost = new Panel { Width = 370, Padding = new Padding(0, 4, 0, 4), BackColor = ColHeaderBg };
            _btnTargetTableDropdown = new Button
            {
                Text = "🎯 Select Target Table...  ▼",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                ForeColor = ColPrimary,
                BackColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(6, 0, 6, 0),
                Cursor = Cursors.Hand
            };
            _btnTargetTableDropdown.FlatAppearance.BorderColor = ColCardBorder;
            _btnTargetTableDropdown.Click += (s, e) =>
            {
                if (_popupTargetTable.Visible) _popupTargetTable.Close();
                else _popupTargetTable.Show(_btnTargetTableDropdown, 0, _btnTargetTableDropdown.Height);
            };

            var pnlHeaderSpacer = new Panel { Dock = DockStyle.Right, Width = 6, BackColor = ColHeaderBg };

            _btnNewAssistantChat = new Button
            {
                Text = "🧹 New Chat",
                Dock = DockStyle.Right,
                Width = 92,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                ForeColor = ColMuted,
                BackColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _btnNewAssistantChat.FlatAppearance.BorderColor = ColCardBorder;
            _btnNewAssistantChat.Click += (s, e) => ClearAssistantConversationForCurrentTable();

            pnlTargetHost.Controls.Add(_btnTargetTableDropdown);
            pnlTargetHost.Controls.Add(pnlHeaderSpacer);
            pnlTargetHost.Controls.Add(_btnNewAssistantChat);

            Panel assistantBody;
            var assistantCard = CreateCard("💬 AI Assistant — Conversational Table Studio", pnlTargetHost, out assistantBody);

            // Compact Scopes Strip
            var pnlScopes = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 32,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.FromArgb(248, 250, 252),
                Padding = new Padding(10, 5, 10, 4)
            };
            pnlScopes.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawLine(pen, 0, pnlScopes.Height - 1, pnlScopes.Width, pnlScopes.Height - 1);
            };

            pnlScopes.Controls.Add(new Label
            {
                Text = "Scopes:",
                AutoSize = true,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                ForeColor = ColMuted,
                Margin = new Padding(0, 3, 8, 0)
            });

            _chkScopeMainForm = CreateScopeCheckBox("Main Form", true);
            _chkScopeViews = CreateScopeCheckBox("Views", false);
            _chkScopeOtherForms = CreateScopeCheckBox("Other Forms", false);
            _chkScopeMetadata = CreateScopeCheckBox("Metadata", false);
            _chkScopeFormulas = CreateScopeCheckBox("Formulas", false);
            _chkScopeJavaScript = CreateScopeCheckBox("JavaScript", false);

            pnlScopes.Controls.AddRange(new Control[]
            {
                _chkScopeMainForm,
                _chkScopeViews,
                _chkScopeOtherForms,
                _chkScopeMetadata,
                _chkScopeFormulas,
                _chkScopeJavaScript
            });

            // Multi-Turn Conversation Transcript (Fill)
            var pnlChatWrap = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 8, 10, 4),
                BackColor = Color.White
            };
            var pnlChatBorder = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(1),
                BackColor = ColCardBorder
            };
            _rtbAssistantChat = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(250, 251, 253),
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ScrollBars = RichTextBoxScrollBars.Vertical,
                DetectUrls = false
            };
            pnlChatBorder.Controls.Add(_rtbAssistantChat);
            pnlChatWrap.Controls.Add(pnlChatBorder);

            // Compact Message Input Box (Bottom, above Footer)
            var pnlPromptWrap = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 64,
                Padding = new Padding(10, 4, 10, 4),
                BackColor = Color.White
            };
            _txtAssistantPrompt = new TextBox
            {
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.25F, FontStyle.Regular),
                Text = "Message AI Assistant (e.g. 'now move it to the left', or ask a question)... [Enter to send, Shift+Enter for new line]"
            };
            _txtAssistantPrompt.GotFocus += (s, e) =>
            {
                if (_txtAssistantPrompt.Text.StartsWith("Message AI Assistant") ||
                    _txtAssistantPrompt.Text.StartsWith("Describe changes") ||
                    _txtAssistantPrompt.Text.StartsWith("Describe your desired"))
                {
                    _txtAssistantPrompt.Text = "";
                }
            };
            _txtAssistantPrompt.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && (!e.Shift || e.Control))
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    BtnApplyAssistant_Click(_btnApplyAssistant, EventArgs.Empty);
                }
            };
            pnlPromptWrap.Controls.Add(_txtAssistantPrompt);

            // Clean Action Footer
            var pnlFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                Padding = new Padding(10, 2, 10, 8),
                BackColor = Color.White
            };

            _cmsQuickPrompts = new ContextMenuStrip();
            AddQuickPromptItem("📐 3-Column Section Layout", "Create a 3-column section and place fields side by side: ");
            AddQuickPromptItem("➕ Add New Section", "Add a new section called ");
            AddQuickPromptItem("🔄 Move Field to Section", "Move field to section ");
            AddQuickPromptItem("⚡ Native Business Rule (IF / THEN)", "Create a native Business Rule where if field equals value, show/hide or lock field: ");
            AddQuickPromptItem("👁️ Add / Filter View Column", "In the public view, place column at position 2 and filter where ");
            AddQuickPromptItem("🧹 Unbind Form Event / Remove JS", "Unbind onload/onchange event handler and remove JS function: ");
            AddQuickPromptItem("❓ Explain Current Table Form & Rules", "Explain what sections, fields, business rules, and JS handlers currently exist on this table.");
            AddQuickPromptItem("❌ Remove Field from Form", "Remove field from form: ");

            var btnQuickPrompt = new Button
            {
                Text = "⚡ Quick Prompt ▾",
                Dock = DockStyle.Left,
                Width = 128,
                BackColor = Color.FromArgb(248, 250, 252),
                ForeColor = Color.FromArgb(51, 65, 85),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnQuickPrompt.FlatAppearance.BorderColor = ColCardBorder;
            btnQuickPrompt.Click += (s, e) => _cmsQuickPrompts.Show(btnQuickPrompt, 0, btnQuickPrompt.Height);

            _lblAssistantStatus = new Label
            {
                Text = "Ready — multi-turn context active.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 8, 0),
                Font = new Font("Segoe UI", 8.25F, FontStyle.Italic),
                ForeColor = ColMuted
            };

            _btnAssistantHistory = new Button
            {
                Text = "🕒 History",
                Dock = DockStyle.Right,
                Width = 96,
                BackColor = Color.White,
                ForeColor = ColPurple,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnAssistantHistory.FlatAppearance.BorderColor = ColPurple;
            _btnAssistantHistory.Click += (s, e) => OpenVersionHistoryDialog();

            var pnlBtnSpacer = new Panel { Dock = DockStyle.Right, Width = 8 };

            _btnApplyAssistant = new Button
            {
                Text = "💬 Send",
                Dock = DockStyle.Right,
                Width = 112,
                BackColor = ColPrimary,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnApplyAssistant.FlatAppearance.BorderSize = 0;
            _btnApplyAssistant.Click += BtnApplyAssistant_Click;

            pnlFooter.Controls.Add(_lblAssistantStatus);
            pnlFooter.Controls.Add(btnQuickPrompt);
            pnlFooter.Controls.Add(_btnAssistantHistory);
            pnlFooter.Controls.Add(pnlBtnSpacer);
            pnlFooter.Controls.Add(_btnApplyAssistant);

            assistantBody.Controls.Add(pnlChatWrap);
            assistantBody.Controls.Add(pnlPromptWrap);
            assistantBody.Controls.Add(pnlFooter);
            assistantBody.Controls.Add(pnlScopes);

            RenderAssistantConversationForTable(null);

            return assistantCard;
        }

        private CheckBox CreateScopeCheckBox(string text, bool isChecked)
        {
            var chk = new CheckBox
            {
                Text = text,
                Checked = isChecked,
                AutoSize = true,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                ForeColor = Color.FromArgb(51, 65, 85),
                Margin = new Padding(0, 2, 10, 0)
            };
            chk.CheckedChanged += (s, e) => UpdateScopeSummary();
            return chk;
        }

        private void AddQuickPromptItem(string title, string templateText)
        {
            var item = new ToolStripMenuItem(title);
            item.Click += (s, e) =>
            {
                if (_txtAssistantPrompt.Text.StartsWith("Message AI Assistant") ||
                    _txtAssistantPrompt.Text.StartsWith("Describe changes") ||
                    _txtAssistantPrompt.Text.StartsWith("Describe your desired"))
                {
                    _txtAssistantPrompt.Text = "";
                }
                _txtAssistantPrompt.AppendText(templateText);
                _txtAssistantPrompt.Focus();
                _txtAssistantPrompt.SelectionStart = _txtAssistantPrompt.Text.Length;
            };
            _cmsQuickPrompts.Items.Add(item);
        }

        private List<AssistantChatTurn> GetConversationForTable(TablePlan table)
        {
            string key = (table != null && !string.IsNullOrWhiteSpace(table.SchemaName))
                ? table.SchemaName
                : "__default__";
            List<AssistantChatTurn> turns;
            if (!_assistantConversations.TryGetValue(key, out turns))
            {
                turns = new List<AssistantChatTurn>();
                _assistantConversations[key] = turns;
            }
            return turns;
        }

        private void ClearAssistantConversationForCurrentTable()
        {
            var turns = GetConversationForTable(_focusedTable);
            turns.Clear();
            RenderAssistantConversationForTable(_focusedTable);
            if (_lblAssistantStatus != null)
            {
                _lblAssistantStatus.Text = "Started a fresh conversation for this table.";
                _lblAssistantStatus.ForeColor = ColMuted;
            }
            if (_txtAssistantPrompt != null) _txtAssistantPrompt.Focus();
        }

        private void AppendAssistantTurn(TablePlan table, string role, string message, string outcomeSummary = null)
        {
            if (string.IsNullOrWhiteSpace(message) && string.IsNullOrWhiteSpace(outcomeSummary)) return;
            var turns = GetConversationForTable(table);
            turns.Add(new AssistantChatTurn
            {
                Role = string.IsNullOrWhiteSpace(role) ? "assistant" : role,
                Message = message ?? string.Empty,
                OutcomeSummary = outcomeSummary ?? string.Empty,
                TimestampUtc = DateTime.UtcNow
            });

            if (turns.Count > 40)
            {
                turns.RemoveRange(0, turns.Count - 40);
            }

            if (_focusedTable == null || table == null ||
                string.Equals(_focusedTable.SchemaName, table.SchemaName, StringComparison.OrdinalIgnoreCase))
            {
                RenderAssistantConversationForTable(table ?? _focusedTable);
            }
        }

        private void RenderAssistantConversationForTable(TablePlan table)
        {
            if (_rtbAssistantChat == null) return;

            _rtbAssistantChat.SuspendLayout();
            try
            {
                _rtbAssistantChat.Clear();
                var turns = GetConversationForTable(table);

                if (turns.Count == 0)
                {
                    string tableLabel = (table != null)
                        ? string.Format("{0} ({1})", table.DisplayName, table.SchemaName)
                        : "Select a table from the dropdown above";

                    _rtbAssistantChat.SelectionFont = new Font("Segoe UI", 9F, FontStyle.Bold);
                    _rtbAssistantChat.SelectionColor = Color.FromArgb(51, 65, 85);
                    _rtbAssistantChat.AppendText(string.Format("💬 AI Assistant — {0}\n", tableLabel));

                    _rtbAssistantChat.SelectionFont = new Font("Segoe UI", 8.5F, FontStyle.Regular);
                    _rtbAssistantChat.SelectionColor = ColMuted;
                    _rtbAssistantChat.AppendText(
                        "Talk naturally back and forth. The assistant remembers your conversation for this table:\n" +
                        " • Ask questions about the form, fields, views, Business Rules, or JS.\n" +
                        " • Give follow-up corrections like \"now move it to the left\", \"make it 200 instead\", or cancel a preview and say \"no, put it in the other section\".\n" +
                        " • Press Enter to send, Shift+Enter for a new line, or click 🧹 New Chat to start fresh.\n");
                    return;
                }

                for (int i = 0; i < turns.Count; i++)
                {
                    var turn = turns[i];
                    string localTime = turn.TimestampUtc.ToLocalTime().ToString("HH:mm");
                    bool isUser = string.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase);
                    bool isSystem = string.Equals(turn.Role, "system", StringComparison.OrdinalIgnoreCase);

                    if (i > 0)
                    {
                        _rtbAssistantChat.SelectionFont = new Font("Segoe UI", 4F, FontStyle.Regular);
                        _rtbAssistantChat.AppendText("\n");
                    }

                    _rtbAssistantChat.SelectionFont = new Font("Segoe UI", 8.5F, FontStyle.Bold);
                    if (isUser)
                    {
                        _rtbAssistantChat.SelectionColor = ColPrimary;
                        _rtbAssistantChat.AppendText(string.Format("🧑 You  [{0}]\n", localTime));
                    }
                    else if (isSystem)
                    {
                        _rtbAssistantChat.SelectionColor = ColDanger;
                        _rtbAssistantChat.AppendText(string.Format("⚠️ System  [{0}]\n", localTime));
                    }
                    else
                    {
                        _rtbAssistantChat.SelectionColor = ColPurple;
                        _rtbAssistantChat.AppendText(string.Format("🤖 AI Assistant  [{0}]\n", localTime));
                    }

                    if (!string.IsNullOrWhiteSpace(turn.Message))
                    {
                        _rtbAssistantChat.SelectionFont = new Font("Segoe UI", 9F, FontStyle.Regular);
                        _rtbAssistantChat.SelectionColor = Color.FromArgb(30, 41, 59);
                        _rtbAssistantChat.AppendText(turn.Message.Trim() + "\n");
                    }

                    if (!string.IsNullOrWhiteSpace(turn.OutcomeSummary))
                    {
                        Color outcomeColor = ColMuted;
                        string prefix = "ℹ️ ";
                        if (turn.OutcomeSummary.IndexOf("Deployed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            turn.OutcomeSummary.IndexOf("Applied", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            outcomeColor = ColSuccess;
                            prefix = "✅ ";
                        }
                        else if (turn.OutcomeSummary.IndexOf("Cancelled", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            outcomeColor = Color.FromArgb(180, 95, 0);
                            prefix = "⏸ ";
                        }
                        else if (turn.OutcomeSummary.IndexOf("Clarification", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            outcomeColor = Color.FromArgb(160, 100, 0);
                            prefix = "❓ ";
                        }
                        else if (turn.OutcomeSummary.IndexOf("Validation", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 turn.OutcomeSummary.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            outcomeColor = ColDanger;
                            prefix = "⚠️ ";
                        }

                        _rtbAssistantChat.SelectionFont = new Font("Segoe UI", 8.25F, FontStyle.Italic);
                        _rtbAssistantChat.SelectionColor = outcomeColor;
                        _rtbAssistantChat.AppendText("   " + prefix + turn.OutcomeSummary.Trim() + "\n");
                    }
                }

                _rtbAssistantChat.SelectionStart = _rtbAssistantChat.TextLength;
                _rtbAssistantChat.ScrollToCaret();
            }
            finally
            {
                _rtbAssistantChat.ResumeLayout();
            }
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
            if (_isSyncingTableSelection) return;
            if (e.NewValue == CheckState.Checked)
            {
                _isSyncingTableSelection = true;
                try
                {
                    // Uncheck other items so single table is targeted
                    for (int i = 0; i < _clbTargetTables.Items.Count; i++)
                    {
                        if (i != e.Index && _clbTargetTables.GetItemChecked(i))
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
                        RenderAssistantConversationForTable(selected);
                        // Sync Solution Explorer selection & Live Table Inspector previews
                        if (_treeSchema != null && _treeSchema.Nodes.Count > 0)
                        {
                            foreach (TreeNode tNode in _treeSchema.Nodes[0].Nodes)
                            {
                                var tp = tNode.Tag as TablePlan;
                                if (tp != null && string.Equals(tp.SchemaName, selected.SchemaName, StringComparison.OrdinalIgnoreCase))
                                {
                                    if (_treeSchema.SelectedNode != tNode)
                                    {
                                        _treeSchema.SelectedNode = tNode;
                                    }
                                    break;
                                }
                            }
                        }
                        if (_popupTargetTable != null && _popupTargetTable.Visible && this.IsHandleCreated)
                        {
                            this.BeginInvoke(new Action(() => { if (_popupTargetTable != null && !_popupTargetTable.IsDisposed) _popupTargetTable.Close(); }));
                        }
                    }
                }
                finally
                {
                    _isSyncingTableSelection = false;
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

            _isSyncingTableSelection = true;
            try
            {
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
            }
            finally
            {
                _isSyncingTableSelection = false;
            }
            UpdateScopeSummary();
            RenderAssistantConversationForTable(_focusedTable);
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
                if (_txtAssistantPrompt.Text.StartsWith("Message AI Assistant") || _txtAssistantPrompt.Text.StartsWith("Type changes")) _txtAssistantPrompt.Text = "";
                _txtAssistantPrompt.AppendText(appendText);
                _txtAssistantPrompt.Focus();
                _txtAssistantPrompt.SelectionStart = _txtAssistantPrompt.Text.Length;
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
            var tsmiFocus = new ToolStripMenuItem("💬 Focus in AI Assistant", null, (s, e) =>
            {
                if (_treeSchema.SelectedNode != null)
                {
                    UpdateFocusedTableFromNode(_treeSchema.SelectedNode);
                    _txtAssistantPrompt.Focus();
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
                    _isSyncingTableSelection = true;
                    try
                    {
                        for (int i = 0; i < _clbTargetTables.Items.Count; i++)
                        {
                            var tp = _clbTargetTables.Items[i] as TablePlan;
                            bool match = tp != null && string.Equals(tp.SchemaName, table.SchemaName, StringComparison.OrdinalIgnoreCase);
                            if (_clbTargetTables.GetItemChecked(i) != match)
                            {
                                _clbTargetTables.SetItemChecked(i, match);
                            }
                        }
                    }
                    finally
                    {
                        _isSyncingTableSelection = false;
                    }
                    _btnTargetTableDropdown.Text = string.Format("🎯 {0} ({1})  ▼", table.DisplayName, table.SchemaName);
                }
                UpdateScopeSummary();
                RenderAssistantConversationForTable(table);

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
                        jsPreviewSb.AppendLine(string.Format("// No custom script or business rule defined for table '{0}'.\n// Ask AI Assistant to generate native Business Rules or Client Scripts!", table.DisplayName));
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
            if (_currentPlan == null || _rtbSummary == null || _rtbSummary.IsDisposed) return;
            if (_currentPlan.Tables == null) _currentPlan.Tables = new List<TablePlan>();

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
                _rtbSummary.AppendText("All components match live Dataverse state (Unchanged).\nSelect a table and use the AI Assistant above to request additions, deletions, layout adjustments, or script modifications.\n");
            }

            if (!string.IsNullOrWhiteSpace(_currentPlan.Summary))
            {
                _rtbSummary.AppendText("\nArchitect Summary:\n" + _currentPlan.Summary + "\n");
            }
        }

        private async void BtnApplyAssistant_Click(object sender, EventArgs e)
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

            string prompt = (_txtAssistantPrompt != null) ? _txtAssistantPrompt.Text.Trim() : "";
            if (string.IsNullOrWhiteSpace(prompt) ||
                prompt.StartsWith("Message AI Assistant") ||
                prompt.StartsWith("Describe changes") ||
                prompt.StartsWith("Describe your desired modifications"))
            {
                MessageBox.Show("Please enter a message or instruction for AI Assistant.", "Message Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            EnsureSettingsLoaded();
            bool hasAssistantKey = string.Equals(_settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase)
                ? !string.IsNullOrWhiteSpace(_settings.ClaudeApiKey)
                : !string.IsNullOrWhiteSpace(_settings.GeminiApiKey);
            if (!hasAssistantKey)
            {
                string keyPrompt = string.Format("Your {0} API key is not configured yet.\nWould you like to open Settings now to enter it?", _settings.AiProvider);
                if (MessageBox.Show(this, keyPrompt, "API Key Required", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                {
                    OpenSettingsDialog();
                }
                return;
            }

            // Snapshot prior conversation history BEFORE appending this user turn so the prompt does not duplicate the current message
            var priorHistory = new List<AssistantChatTurn>(GetConversationForTable(targetTable));
            AppendAssistantTurn(targetTable, "user", prompt);
            _txtAssistantPrompt.Text = "";

            _btnApplyAssistant.Enabled = false;
            _lblAssistantStatus.Text = "AI Assistant is thinking...";
            _lblAssistantStatus.ForeColor = Color.FromArgb(0, 120, 212);

            try
            {
                // 1. Fetch fresh live state at planning time if connected to Dataverse
                if (this.Service != null)
                {
                    try
                    {
                        _lblAssistantStatus.Text = string.Format("Fetching fresh live form XML for '{0}' from Dataverse...", targetTable.DisplayName);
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

                // 2. Call AI service to generate conversational reply + desired state patch using full multi-turn context
                _lblAssistantStatus.Text = string.Format("Talking with {0} (context: {1} prior turn(s))...", _settings.AiProvider, priorHistory.Count);
                var desiredResponse = await _aiService.PlanMainFormModificationAsync(
                    targetTable,
                    _currentPlan,
                    prompt,
                    _settings,
                    status =>
                    {
                        if (this.IsDisposed || !this.IsHandleCreated || _lblAssistantStatus == null || _lblAssistantStatus.IsDisposed) return;
                        try
                        {
                            if (this.InvokeRequired) this.Invoke(new Action(() => { if (!_lblAssistantStatus.IsDisposed) _lblAssistantStatus.Text = status; }));
                            else _lblAssistantStatus.Text = status;
                        }
                        catch { }
                    },
                    uiScopes,
                    priorHistory);

                if (this.IsDisposed || !this.IsHandleCreated) return;

                string aiMessage = (desiredResponse != null && !string.IsNullOrWhiteSpace(desiredResponse.AssistantMessage))
                    ? desiredResponse.AssistantMessage.Trim()
                    : string.Empty;

                // 3. Validate desired response strictly
                var valResult = ModificationValidator.ValidateMainFormResponse(desiredResponse, targetTable, _currentPlan.Tables);
                if (valResult.HasErrors)
                {
                    string errList = "• " + string.Join("\n• ", valResult.Errors);
                    string chatReply = string.IsNullOrWhiteSpace(aiMessage)
                        ? ("I ran into a schema validation issue while planning that:\n" + errList + "\nYou can reply to clarify or ask me to retry.")
                        : (aiMessage + "\n\nValidation errors:\n" + errList);
                    AppendAssistantTurn(targetTable, "assistant", chatReply, "Validation failed — no changes applied. Reply to correct.");
                    _lblAssistantStatus.Text = "❌ Validation failed — see assistant chat.";
                    _lblAssistantStatus.ForeColor = Color.Red;
                    _txtAssistantPrompt.Focus();
                    return;
                }

                // Check if the AI returned clarifications (ambiguous request) -> reply directly inside the conversation
                if (valResult.Clarifications != null && valResult.Clarifications.Count > 0)
                {
                    string bullets = "• " + string.Join("\n• ", valResult.Clarifications);
                    string clarifyReply = string.IsNullOrWhiteSpace(aiMessage)
                        ? ("Before I apply changes to '" + targetTable.DisplayName + "', could you clarify:\n" + bullets)
                        : (aiMessage + "\n\n" + bullets);
                    AppendAssistantTurn(targetTable, "assistant", clarifyReply, "Clarification requested — reply below to continue.");
                    _lblAssistantStatus.Text = "❓ Assistant asked a question — reply in chat.";
                    _lblAssistantStatus.ForeColor = Color.FromArgb(125, 95, 0);
                    _txtAssistantPrompt.Focus();
                    return;
                }

                // 4. Compute strongly-typed ChangeSet using DiffEngine
                var changeSet = DiffEngine.ComputeMainFormDiff(targetTable, desiredResponse);
                targetTable.PlannedChangeSet = changeSet;

                if (changeSet.Count == 0)
                {
                    string qaReply = !string.IsNullOrWhiteSpace(aiMessage)
                        ? aiMessage
                        : "I checked the current table configuration and no Dataverse changes were needed.";
                    AppendAssistantTurn(targetTable, "assistant", qaReply, "Answered in chat (no Dataverse changes planned).");
                    _lblAssistantStatus.Text = "💬 Assistant replied in chat.";
                    _lblAssistantStatus.ForeColor = ColSuccess;
                    _txtAssistantPrompt.Focus();
                    return;
                }

                string proposedSummary = changeSet.Changes != null
                    ? string.Join("; ", changeSet.Changes.Select(c => c.Description))
                    : string.Format("{0} change(s)", changeSet.Count);
                string assistantPlanReply = !string.IsNullOrWhiteSpace(aiMessage)
                    ? aiMessage
                    : string.Format("I planned {0} change(s) for '{1}': {2}", changeSet.Count, targetTable.DisplayName, proposedSummary);

                // 5. Present DiffPreviewDialog for user review and confirmation
                using (var previewDlg = new DiffPreviewDialog(changeSet, desiredResponse.Clarifications))
                {
                    if (previewDlg.ShowDialog(this) == DialogResult.OK)
                    {
                        // Capture BEFORE state snapshot for Git-style Version History & Rollback
                        string histPrefix = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix))
                            ? _currentPlan.Solution.PublisherPrefix : "ai";
                        string histSolName = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
                            ? _currentPlan.Solution.UniqueName : "DefaultSolution";
                        string beforePlanJson = SolutionHistoryService.SerializeSolutionPlan(_currentPlan);
                        var beforeSnap = SolutionHistoryService.CaptureTableSnapshot(this.Service, targetTable, histPrefix);

                        // User confirmed the changes
                        if (this.Service != null)
                        {
                            _lblAssistantStatus.Text = "Deploying surgical live XML modifications to Dataverse...";
                            _lblAssistantStatus.ForeColor = Color.FromArgb(0, 120, 212);

                            var deployWarnings = new List<string>();
                            AppendLogEntry(new DeploymentLogEntry
                            {
                                Message = string.Format("Starting AI Assistant surgical deployment ({0} planned change(s)) for '{1}'...",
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
                                    if (this.IsDisposed || !this.IsHandleCreated || _lblAssistantStatus == null || _lblAssistantStatus.IsDisposed) return;
                                    try
                                    {
                                        if (this.InvokeRequired) this.Invoke(new Action(() => { if (!_lblAssistantStatus.IsDisposed) _lblAssistantStatus.Text = status; }));
                                        else _lblAssistantStatus.Text = status;
                                    }
                                    catch { }
                                });

                            if (this.IsDisposed || !this.IsHandleCreated) return;

                            if (deployWarnings.Count > 0)
                            {
                                _lblAssistantStatus.Text = string.Format("⚠ Deployed {0} change(s) to '{1}' with {2} warning(s) — check Deployment Logs.",
                                    changeSet.Count, targetTable.DisplayName, deployWarnings.Count);
                                _lblAssistantStatus.ForeColor = Color.FromArgb(180, 90, 0);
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
                                _lblAssistantStatus.Text = string.Format("✅ Successfully deployed {0} change(s) to '{1}' in Dataverse!", changeSet.Count, targetTable.DisplayName);
                                _lblAssistantStatus.ForeColor = Color.FromArgb(16, 124, 65);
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
                            _lblAssistantStatus.Text = string.Format("✅ Applied {0} change(s) to in-memory plan!", changeSet.Count);
                            _lblAssistantStatus.ForeColor = Color.FromArgb(16, 124, 65);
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
                            "AI Assistant Patch",
                            prompt,
                            commitBullets,
                            beforeSnap,
                            afterSnap,
                            beforePlanJson,
                            afterPlanJson
                        );

                        string deployedOutcome = string.Format("Deployed {0} change(s) [Commit #{1}]: {2}",
                            changeSet.Count, recordedCommit.CommitId, proposedSummary);
                        AppendAssistantTurn(targetTable, "assistant", assistantPlanReply, deployedOutcome);

                        RenderSchemaPlan(_currentPlan);

                        AppendChatMessage("AI Assistant", string.Format("Applied {0} planned change(s) to table '{1}' [Commit #{2}] based on instruction:\n\"{3}\"\n(Click '🕒 History' anytime to inspect Before/After diffs or rollback this commit.)",
                            changeSet.Count, targetTable.DisplayName, recordedCommit.CommitId, prompt));
                        _txtAssistantPrompt.Focus();
                    }
                    else
                    {
                        string cancelledOutcome = string.Format("Cancelled by user (NOT deployed). Proposed: {0} — Reply below to adjust or correct.", proposedSummary);
                        AppendAssistantTurn(targetTable, "assistant", assistantPlanReply, cancelledOutcome);
                        _lblAssistantStatus.Text = "⏸ Plan cancelled — reply to refine or adjust it.";
                        _lblAssistantStatus.ForeColor = Color.FromArgb(180, 95, 0);
                        _txtAssistantPrompt.Focus();
                    }
                }
            }
            catch (Exception ex)
            {
                if (this.IsDisposed || !this.IsHandleCreated) return;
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
                    AppendAssistantTurn(targetTable, "system", "Dataverse connection unreachable: " + ex.Message, "Error — check network/VPN or reconnect in XrmToolBox.");
                    _lblAssistantStatus.Text = "⚠️ Dataverse connection unreachable (check network / reconnect in XrmToolBox).";
                    _lblAssistantStatus.ForeColor = Color.FromArgb(209, 52, 56);
                    MessageBox.Show(
                        "Dataverse / CRM Server Connection Unreachable:\n\n" +
                        ex.Message + "\n\n" +
                        "💡 Troubleshooting:\n" +
                        "1. Verify your internet, VPN, or corporate network connection to your Dataverse / Dynamics 365 environment.\n" +
                        "2. Click 'Connect' in the top-left XrmToolBox toolbar to refresh your active session.",
                        "CRM Connection Lost / Unreachable",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                else
                {
                    AppendAssistantTurn(targetTable, "system", "AI Assistant error: " + ex.Message, "Error — you can retry or adjust your message.");
                    _lblAssistantStatus.Text = "Error applying AI changes: " + ex.Message;
                    _lblAssistantStatus.ForeColor = Color.Red;
                    MessageBox.Show("AI Assistant encountered an error:\n\n" + ex.Message, "AI Assistant Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                try
                {
                    if (!this.IsDisposed && !this.Disposing && this.IsHandleCreated &&
                        _btnApplyAssistant != null && !_btnApplyAssistant.IsDisposed && !_btnApplyAssistant.Disposing && _btnApplyAssistant.IsHandleCreated)
                    {
                        if (this.InvokeRequired)
                            this.BeginInvoke(new Action(() => { try { if (!_btnApplyAssistant.IsDisposed) _btnApplyAssistant.Enabled = true; } catch { } }));
                        else
                            _btnApplyAssistant.Enabled = true;
                    }
                }
                catch { }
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
            _pnlViewLogs.Padding = new Padding(14);

            var pnlLogButtons = new FlowLayoutPanel
            {
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 5, 0, 0),
                BackColor = ColHeaderBg
            };

            _btnCopyLogs = new Button
            {
                Text = "📋 Copy Logs",
                Width = 96,
                Height = 25,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(51, 65, 85),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 6, 0)
            };
            _btnCopyLogs.FlatAppearance.BorderColor = ColCardBorder;
            _btnCopyLogs.Click += (s, e) =>
            {
                try
                {
                    if (_rtbLogs != null && !string.IsNullOrEmpty(_rtbLogs.Text))
                        Clipboard.SetText(_rtbLogs.Text);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not copy logs to clipboard:\n" + ex.Message, "Clipboard Busy", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };

            _btnClearLogs = new Button
            {
                Text = "🧹 Clear",
                Width = 76,
                Height = 25,
                BackColor = Color.White,
                ForeColor = Color.FromArgb(51, 65, 85),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
                Cursor = Cursors.Hand,
                Margin = new Padding(0)
            };
            _btnClearLogs.FlatAppearance.BorderColor = ColCardBorder;
            _btnClearLogs.Click += (s, e) => _rtbLogs.Clear();

            pnlLogButtons.Controls.Add(_btnCopyLogs);
            pnlLogButtons.Controls.Add(_btnClearLogs);

            Panel logsBody;
            var logsCard = CreateCard("📜 Deployment Activity & Live Console Logs", pnlLogButtons, out logsBody);

            var pnlProgressWrap = new Panel
            {
                Dock = DockStyle.Top,
                Height = 58,
                Padding = new Padding(12, 8, 12, 10),
                BackColor = Color.White
            };
            pnlProgressWrap.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColCardBorder))
                    e.Graphics.DrawLine(pen, 0, pnlProgressWrap.Height - 1, pnlProgressWrap.Width, pnlProgressWrap.Height - 1);
            };

            _lblLogStatus = new Label
            {
                Text = "Deployment Status: Idle",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Dock = DockStyle.Top,
                Height = 20
            };
            _progressBar = new ProgressBar
            {
                Dock = DockStyle.Bottom,
                Height = 14,
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };
            pnlProgressWrap.Controls.Add(_lblLogStatus);
            pnlProgressWrap.Controls.Add(_progressBar);

            _rtbLogs = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(24, 28, 36),
                ForeColor = Color.FromArgb(236, 240, 246),
                Font = new Font("Consolas", 9.5F),
                BorderStyle = BorderStyle.None
            };
            var pnlConsolePad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), BackColor = Color.FromArgb(24, 28, 36) };
            pnlConsolePad.Controls.Add(_rtbLogs);

            logsBody.Controls.Add(pnlConsolePad);
            logsBody.Controls.Add(pnlProgressWrap);
            _pnlViewLogs.Controls.Add(logsCard);
        }

        #endregion

        #region Lifecycle & Connection

        private void TextToSolutionControl_Load(object sender, EventArgs e)
        {
            EnsureSettingsLoaded();
            EnsureWelcomeInitialized();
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

            if (_tslConnectionStatus != null)
            {
                if (this.ConnectionDetail != null)
                {
                    string orgLabel = !string.IsNullOrWhiteSpace(this.ConnectionDetail.OrganizationFriendlyName)
                        ? this.ConnectionDetail.OrganizationFriendlyName
                        : this.ConnectionDetail.Organization;
                    _tslConnectionStatus.Text = string.Format("● Connected: {0}", orgLabel);
                    _tslConnectionStatus.ForeColor = ColSuccess;
                    if (_tsbLoadSolution != null) _tsbLoadSolution.Enabled = (_tscSolutions != null && _tscSolutions.SelectedItem != null);
                }
                else
                {
                    _tslConnectionStatus.Text = "● Not connected";
                    _tslConnectionStatus.ForeColor = ColDanger;
                    if (_tsbLoadSolution != null) _tsbLoadSolution.Enabled = false;
                }
            }

            if (_currentPlan != null && _currentPlan.Solution != null)
            {
                string solUnique = !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName)
                    ? _currentPlan.Solution.UniqueName
                    : _currentPlan.Solution.DisplayName;
                string defaultPfx = (_settings != null && !string.IsNullOrWhiteSpace(_settings.DefaultPublisherPrefix)) ? _settings.DefaultPublisherPrefix : "ai";
                string pfx = !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix)
                    ? _currentPlan.Solution.PublisherPrefix
                    : defaultPfx;
                int tblCount = _currentPlan.Tables != null ? _currentPlan.Tables.Count : 0;

                if (_lblSidebarSolution != null)
                {
                    _lblSidebarSolution.Text = string.Format("{0}\nv{1} • {2}_ ({3} tables)", solUnique, solVersion, pfx, tblCount);
                }
                if (_lblExplorerSolution != null)
                {
                    _lblExplorerSolution.Text = string.Format("{0}  v{1}", solUnique, solVersion);
                }
                if (_lblWorkspaceSolTitle != null)
                {
                    string disp = !string.IsNullOrWhiteSpace(_currentPlan.Solution.DisplayName) ? _currentPlan.Solution.DisplayName : solUnique;
                    _lblWorkspaceSolTitle.Text = string.Format("📦 {0} ({1})", disp, solUnique);
                }
                if (_lblWorkspaceSolMeta != null)
                {
                    int colCount = _currentPlan.Tables != null ? _currentPlan.Tables.Where(t => t != null && t.Attributes != null).Sum(t => t.Attributes.Count) : 0;
                    string modeBadge = _isLiveSolutionLoaded ? "Live Unmanaged Solution" : "Draft — Not Yet Deployed";
                    _lblWorkspaceSolMeta.Text = string.Format("{0}   •   Publisher Prefix: {1}_   •   v{2}   •   {3} table(s), {4} column(s)",
                        modeBadge, pfx, solVersion, tblCount, colCount);
                }
                if (_btnWorkspaceDeploy != null)
                {
                    _btnWorkspaceDeploy.Enabled = true;
                    _btnWorkspaceDeploy.Text = _isLiveSolutionLoaded ? "🚀 Review & Deploy Delta..." : "🚀 Review & Deploy...";
                }
            }
            else
            {
                if (_lblSidebarSolution != null) _lblSidebarSolution.Text = "None loaded";
                if (_lblExplorerSolution != null) _lblExplorerSolution.Text = "";
                if (_lblWorkspaceSolTitle != null) _lblWorkspaceSolTitle.Text = "No active solution";
                if (_lblWorkspaceSolMeta != null) _lblWorkspaceSolMeta.Text = "Generate a new solution in 'New Solution' or load an unmanaged solution from the top bar.";
                if (_btnWorkspaceDeploy != null)
                {
                    _btnWorkspaceDeploy.Enabled = false;
                    _btnWorkspaceDeploy.Text = "🚀 Review & Deploy...";
                }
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

            SwitchMainView("logs");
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
                            ? loadedPlan.Solution.PublisherPrefix : "ai";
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
                        SwitchMainView("workspace");

                        _tsbDeploy.Enabled = true;
                        _btnDeployFromSchema.Enabled = true;
                        if (_btnWorkspaceDeploy != null) _btnWorkspaceDeploy.Enabled = true;
                        _btnDeployFromSchema.Text = "🚀 Review & Deploy Delta Changes";
                        _tsbDeploy.Text = "🚀 Deploy Delta";

                        AppendChatMessage("System", string.Format("✅ Successfully loaded live solution '{0}' ({1} tables, {2} client scripts) from Dataverse!\nSelect any table in the Solution Explorer and use the 💬 AI Assistant panel to request additions, layout changes, or script updates.",
                            plan.Solution.DisplayName, plan.Tables.Count, plan.Tables.Sum(t => t.ClientScripts != null ? t.ClientScripts.Count : 0)));
                    }
                }
            });
        }

        #endregion

        #region AI Chat Generation

        private void GenerationTimer_Tick(object sender, EventArgs e)
        {
            if (this.IsDisposed || this.Disposing || !this.IsHandleCreated) return;
            EnsureSettingsLoaded();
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

            try
            {
                if (_lblGeneratingTitle != null && !_lblGeneratingTitle.IsDisposed && _lblGeneratingTitle.IsHandleCreated) _lblGeneratingTitle.Text = string.Format("🤖 AI is Generating Solution Schema... ({0}s elapsed)", _secondsElapsed);
                if (_lblGeneratingDetail != null && !_lblGeneratingDetail.IsDisposed && _lblGeneratingDetail.IsHandleCreated) _lblGeneratingDetail.Text = statusText;
                if (_btnSend != null && !_btnSend.IsDisposed && _btnSend.IsHandleCreated) _btnSend.Text = string.Format("⏳ Generating ({0}s)...", _secondsElapsed);
                if (_lblChatStatus != null && !_lblChatStatus.IsDisposed && _lblChatStatus.IsHandleCreated) _lblChatStatus.Text = string.Format("⏳ {0} ({1}s)", statusText, _secondsElapsed);

                if (_pnlGenerating != null && !_pnlGenerating.IsDisposed && _pnlGenerating.IsHandleCreated) _pnlGenerating.Refresh();
                if (_btnSend != null && !_btnSend.IsDisposed && _btnSend.IsHandleCreated) _btnSend.Refresh();
                if (_lblChatStatus != null && !_lblChatStatus.IsDisposed && _lblChatStatus.IsHandleCreated) _lblChatStatus.Refresh();
            }
            catch { }
        }

        private async void BtnSend_Click(object sender, EventArgs e)
        {
            if (_isGenerating) return;
            EnsureSettingsLoaded();

            string prompt = (_txtPrompt != null && _txtPrompt.Text != null) ? _txtPrompt.Text.Trim() : "";
            if (string.IsNullOrWhiteSpace(prompt) || prompt.StartsWith("Describe the solution"))
            {
                MessageBox.Show(this, "Please enter a description for the solution you want to build.", "Prompt Required", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Check API Key for active provider
            bool hasKey = string.Equals(_settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase)
                ? !string.IsNullOrWhiteSpace(_settings.ClaudeApiKey)
                : !string.IsNullOrWhiteSpace(_settings.GeminiApiKey);
            if (!hasKey)
            {
                string msg = string.Format("Your {0} API key is not configured yet.\nWould you like to open Settings now to enter it?", _settings.AiProvider);
                var dialogResult = MessageBox.Show(this, msg, "API Key Required", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dialogResult == DialogResult.Yes)
                {
                    OpenSettingsDialog();
                }
                return;
            }

            // Resolve target Solution Name, Publisher Prefix, and Version from the New Solution Target Bar
            string desiredSolName = (_txtNewSolName != null && _txtNewSolName.Text != null) ? _txtNewSolName.Text.Trim() : string.Empty;
            string desiredPrefix = DeploySolutionDialog.CleanPrefix(_txtNewSolPrefix != null ? _txtNewSolPrefix.Text : string.Empty);
            if (string.IsNullOrWhiteSpace(desiredPrefix) || desiredPrefix.Length < 2 || !char.IsLetter(desiredPrefix[0]))
            {
                desiredPrefix = DeploySolutionDialog.CleanPrefix(_settings.DefaultPublisherPrefix);
                if (string.IsNullOrWhiteSpace(desiredPrefix) || desiredPrefix.Length < 2) desiredPrefix = "ai";
            }
            if (_txtNewSolPrefix != null) _txtNewSolPrefix.Text = desiredPrefix;

            string desiredVersion = (_txtNewSolVersion != null && !string.IsNullOrWhiteSpace(_txtNewSolVersion.Text))
                ? _txtNewSolVersion.Text.Trim()
                : "1.0.0.0";

            var effectiveSettings = new PluginSettings
            {
                AiProvider = _settings.AiProvider,
                GeminiApiKey = _settings.GeminiApiKey,
                GeminiModel = _settings.GeminiModel,
                GeminiThinkingLevel = _settings.GeminiThinkingLevel,
                ClaudeApiKey = _settings.ClaudeApiKey,
                ClaudeModel = _settings.ClaudeModel,
                DefaultPublisherPrefix = desiredPrefix,
                DefaultPublisherName = _settings.DefaultPublisherName
            };

            string effectivePrompt = prompt;
            if (!string.IsNullOrWhiteSpace(desiredSolName))
            {
                effectivePrompt = string.Format(
                    "TARGET SOLUTION METADATA:\n- Solution Display Name: {0}\n- Solution Unique Name: {1}\n- Publisher Prefix: {2}\n- Version: {3}\n\nREQUIREMENTS:\n{4}",
                    desiredSolName,
                    DeploySolutionDialog.SanitizeUniqueName(desiredSolName),
                    desiredPrefix,
                    desiredVersion,
                    prompt);
            }
            else
            {
                effectivePrompt = string.Format(
                    "TARGET PUBLISHER PREFIX: {0} (use '{0}_' for all custom tables and custom columns).\n\nREQUIREMENTS:\n{1}",
                    desiredPrefix,
                    prompt);
            }

            // Set Generating State
            _isGenerating = true;
            _secondsElapsed = 0;
            this.Cursor = Cursors.WaitCursor;

            string activeModel = string.Equals(_settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase)
                ? _settings.ClaudeModel
                : _settings.GeminiModel;

            // Instant visual feedback: Amber button, visible progress banner, dynamic title
            _btnSend.Text = "⏳ Generating (0s)...";
            _btnSend.BackColor = Color.FromArgb(202, 80, 16); // Amber
            _btnSend.ForeColor = Color.White;

            _lblGeneratingTitle.Text = "🤖 AI Architect is Generating Solution Schema... (0s)";
            _lblGeneratingDetail.Text = string.Format("Contacting {0} ({1}) • Prefix '{2}_' • Designing tables, columns, forms & scripts...", _settings.AiProvider, activeModel, desiredPrefix);
            _pnlGenerating.Visible = true;
            _pnlGenerating.BringToFront();

            _lblChatStatus.Text = string.Format("⏳ Calling {0} ({1})...", _settings.AiProvider, activeModel);
            _lblChatStatus.ForeColor = Color.FromArgb(202, 80, 16);

            AppendChatMessage("You", prompt);
            AppendChatMessage("System", string.Format("⏳ Contacting {0} ({1}) with publisher prefix '{2}_'...\nAI is generating your Dataverse Solution schema, typed columns, forms, scripts, and navigation.\nPlease wait a moment...", _settings.AiProvider, activeModel, desiredPrefix));

            // Force immediate repaint on UI thread
            _pnlGenerating.Refresh();
            _btnSend.Refresh();
            _lblChatStatus.Refresh();
            Application.DoEvents();

            // Start live timer
            if (_generationTimer != null) _generationTimer.Start();

            try
            {
                SolutionPlan plan;
                if (_chkEnterpriseMode != null && _chkEnterpriseMode.Checked)
                {
                    plan = await _aiService.GenerateEnterpriseSolutionAsync(effectivePrompt, effectiveSettings, (agentStatus, curr, tot) =>
                    {
                        if (this.IsDisposed || this.Disposing || !this.IsHandleCreated) return;
                        Action updateProgress = () =>
                        {
                            try
                            {
                                if (this.IsDisposed || this.Disposing || !this.IsHandleCreated) return;
                                if (_lblGeneratingTitle != null && !_lblGeneratingTitle.IsDisposed && _lblGeneratingTitle.IsHandleCreated) _lblGeneratingTitle.Text = string.Format("🤖 [Enterprise Mode] {0}", agentStatus);
                                if (_lblGeneratingDetail != null && !_lblGeneratingDetail.IsDisposed && _lblGeneratingDetail.IsHandleCreated) _lblGeneratingDetail.Text = agentStatus;
                                if (_lblChatStatus != null && !_lblChatStatus.IsDisposed && _lblChatStatus.IsHandleCreated) _lblChatStatus.Text = string.Format("⏳ {0}", agentStatus);
                                if (_pnlGenerating != null && !_pnlGenerating.IsDisposed && _pnlGenerating.IsHandleCreated) _pnlGenerating.Refresh();
                                if (_btnSend != null && !_btnSend.IsDisposed && _btnSend.IsHandleCreated) _btnSend.Refresh();
                                if (_lblChatStatus != null && !_lblChatStatus.IsDisposed && _lblChatStatus.IsHandleCreated) _lblChatStatus.Refresh();
                            }
                            catch { }
                        };
                        try
                        {
                            if (this.InvokeRequired) this.BeginInvoke(updateProgress);
                            else updateProgress();
                        }
                        catch { }
                    });
                }
                else
                {
                    plan = await _aiService.GenerateSolutionAsync(effectivePrompt, effectiveSettings);
                }

                if (this.IsDisposed || !this.IsHandleCreated) return;

                if (plan == null)
                {
                    throw new InvalidOperationException("The AI returned an empty solution plan. Please try again with a more detailed prompt.");
                }
                if (plan.Solution == null)
                {
                    plan.Solution = new SolutionMetadataPlan
                    {
                        DisplayName = !string.IsNullOrWhiteSpace(desiredSolName) ? desiredSolName : "Generated Solution",
                        UniqueName = !string.IsNullOrWhiteSpace(desiredSolName) ? DeploySolutionDialog.SanitizeUniqueName(desiredSolName) : "GeneratedSolution",
                        PublisherPrefix = desiredPrefix,
                        Version = desiredVersion
                    };
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(desiredSolName))
                    {
                        plan.Solution.DisplayName = desiredSolName;
                        plan.Solution.UniqueName = DeploySolutionDialog.SanitizeUniqueName(desiredSolName);
                    }
                    if (!string.IsNullOrWhiteSpace(desiredVersion))
                    {
                        plan.Solution.Version = desiredVersion;
                    }
                    string aiPrefix = DeploySolutionDialog.CleanPrefix(plan.Solution.PublisherPrefix);
                    if (!string.Equals(aiPrefix, desiredPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        SchemaJsonParser.ReapplyPublisherPrefix(plan, aiPrefix, desiredPrefix);
                    }
                    plan.Solution.PublisherPrefix = desiredPrefix;
                }
                if (plan.Tables == null) plan.Tables = new List<TablePlan>();

                _isLiveSolutionLoaded = false;
                _currentPlan = plan;

                string aiMessage = string.Format(
                    "Solution schema generated successfully!\n\n" +
                    "• Solution: {0} ({1})\n" +
                    "• Publisher Prefix: {2}_   |   Version: {3}\n" +
                    "• Tables ({4}): {5}\n\n" +
                    "{6}\n\n" +
                    "👉 Switched to 'Workspace'. Review your tables and click 'Review & Deploy...' to confirm name, prefix, and publish.",
                    plan.Solution.DisplayName,
                    plan.Solution.UniqueName,
                    plan.Solution.PublisherPrefix,
                    plan.Solution.Version,
                    plan.Tables.Count,
                    string.Join(", ", plan.Tables.Where(t => t != null).Select(t => t.DisplayName)),
                    plan.Summary ?? string.Empty);

                AppendChatMessage("AI Architect", aiMessage);

                RenderSchemaPlan(plan);
                if (_tsbDeploy != null)
                {
                    _tsbDeploy.Enabled = true;
                    _tsbDeploy.Text = "🚀 Deploy";
                }
                if (_btnDeployFromSchema != null)
                {
                    _btnDeployFromSchema.Enabled = true;
                    _btnDeployFromSchema.Text = "🚀 Review & Deploy to Dataverse";
                }
                if (_btnWorkspaceDeploy != null) _btnWorkspaceDeploy.Enabled = true;
                if (_tsbExportJson != null) _tsbExportJson.Enabled = true;

                SwitchMainView("workspace");
                _lblChatStatus.Text = "Schema generated! Review Solution Name, Prefix, and tables, then click Review & Deploy.";
            }
            catch (Exception ex)
            {
                if (this.IsDisposed || !this.IsHandleCreated) return;
                AppendChatMessage("Error", "Failed to generate solution schema:\n" + ex.Message);
                if (_lblChatStatus != null && !_lblChatStatus.IsDisposed) _lblChatStatus.Text = "Error generating schema. Check API key or prompt.";
                MessageBox.Show(this, "Error generating solution schema:\n\n" + ex.Message, "AI Generation Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                try
                {
                    if (_generationTimer != null) _generationTimer.Stop();
                    if (!this.IsDisposed && !this.Disposing && this.IsHandleCreated)
                    {
                        Action resetUi = () =>
                        {
                            try
                            {
                                if (this.IsDisposed || this.Disposing || !this.IsHandleCreated) return;
                                if (_pnlGenerating != null && !_pnlGenerating.IsDisposed && !_pnlGenerating.Disposing && _pnlGenerating.IsHandleCreated) _pnlGenerating.Visible = false;
                                if (_btnSend != null && !_btnSend.IsDisposed && !_btnSend.Disposing && _btnSend.IsHandleCreated)
                                {
                                    _btnSend.Text = "✨ Generate Solution Schema";
                                    _btnSend.BackColor = ColPrimary;
                                    _btnSend.ForeColor = Color.White;
                                    _btnSend.Cursor = Cursors.Hand;
                                }
                                if (_lblChatStatus != null && !_lblChatStatus.IsDisposed && !_lblChatStatus.Disposing && _lblChatStatus.IsHandleCreated) _lblChatStatus.ForeColor = ColMuted;
                                this.Cursor = Cursors.Default;
                            }
                            catch { }
                        };
                        if (this.InvokeRequired) this.BeginInvoke(resetUi);
                        else resetUi();
                    }
                }
                catch { }
                _isGenerating = false;
            }
        }

        private void AppendChatMessage(string sender, string message)
        {
            if (_rtbChat == null || _rtbChat.IsDisposed) return;
            if (_rtbChat.InvokeRequired)
            {
                try { _rtbChat.BeginInvoke(new Action<string, string>(AppendChatMessage), sender, message); }
                catch { }
                return;
            }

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
            _rtbChat.AppendText((message ?? string.Empty) + "\n\n");
            _rtbChat.ScrollToCaret();
        }

        #endregion

        #region Schema Rendering

        private void RenderSchemaPlan(SolutionPlan plan)
        {
            if (plan == null) return;
            _currentPlan = plan;
            if (plan.Solution == null)
            {
                plan.Solution = new SolutionMetadataPlan
                {
                    DisplayName = "Untitled Solution",
                    UniqueName = "UntitledSolution",
                    PublisherPrefix = (_settings != null && !string.IsNullOrWhiteSpace(_settings.DefaultPublisherPrefix)) ? _settings.DefaultPublisherPrefix : "ai",
                    Version = "1.0.0.0"
                };
            }
            if (plan.Tables == null) plan.Tables = new List<TablePlan>();

            PopulateTargetTableDropdown();

            _isRenderingPlan = true;
            try
            {
                _txtSolDisplayName.Text = plan.Solution.DisplayName;
                _txtSolUniqueName.Text = plan.Solution.UniqueName;
                _txtSolPrefix.Text = plan.Solution.PublisherPrefix;
                _txtSolVersion.Text = plan.Solution.Version;
            }
            finally
            {
                _isRenderingPlan = false;
            }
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

        private void RequestDeployment()
        {
            if (_currentPlan == null)
            {
                MessageBox.Show(this, "Please generate or import a solution schema first.", "No Schema", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            ExecuteMethod(StartDeployment);
        }

        private void StartDeployment()
        {
            if (_currentPlan == null)
            {
                MessageBox.Show(this, "Please generate or import a solution schema first.", "No Schema", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (this.Service == null)
            {
                MessageBox.Show(this, "You are not connected to a Dataverse environment.\nPlease connect via the XrmToolBox connection manager first.", "Not Connected", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_currentPlan.Solution == null)
            {
                _currentPlan.Solution = new SolutionMetadataPlan();
            }

            // Sync current Solution Config fields into plan first
            _currentPlan.Solution.DisplayName = _txtSolDisplayName.Text.Trim();
            _currentPlan.Solution.UniqueName = _txtSolUniqueName.Text.Trim();
            _currentPlan.Solution.PublisherPrefix = _txtSolPrefix.Text.Trim();
            _currentPlan.Solution.Version = _txtSolVersion.Text.Trim();

            _currentPlan.Solution.ArrangeFormLayout = _chkArrangeForm.Checked;
            _currentPlan.Solution.ConfigureViews = (_chkConfigureViews != null && _chkConfigureViews.Checked);
            _currentPlan.Solution.AddToSiteMap = _chkAddToSiteMap.Checked;
            _currentPlan.Solution.GenerateClientScript = _chkGenerateClientScript.Checked;

            string envName = (this.ConnectionDetail != null && !string.IsNullOrWhiteSpace(this.ConnectionDetail.OrganizationFriendlyName))
                ? this.ConnectionDetail.OrganizationFriendlyName
                : (this.ConnectionDetail != null ? this.ConnectionDetail.Organization : "Connected Org");

            // Always show the Pre-Deployment Review & Identity Dialog so user clearly confirms Name, Prefix, Version & Options!
            string prevPrefix = _currentPlan.Solution.PublisherPrefix;
            using (var deployDlg = new DeploySolutionDialog(_currentPlan, envName, _isLiveSolutionLoaded))
            {
                if (deployDlg.ShowDialog(this) != DialogResult.OK) return;

                _currentPlan.Solution.DisplayName = deployDlg.SolutionDisplayName;
                _currentPlan.Solution.UniqueName = deployDlg.SolutionUniqueName;
                _currentPlan.Solution.Version = deployDlg.SolutionVersion;
                _currentPlan.Solution.ArrangeFormLayout = deployDlg.ArrangeFormLayout;
                _currentPlan.Solution.ConfigureViews = deployDlg.ConfigureViews;
                _currentPlan.Solution.AddToSiteMap = deployDlg.AddToSiteMap;
                _currentPlan.Solution.GenerateClientScript = deployDlg.GenerateClientScript;

                if (!_isLiveSolutionLoaded &&
                    !string.Equals(prevPrefix, deployDlg.PublisherPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    SchemaJsonParser.ReapplyPublisherPrefix(_currentPlan, prevPrefix, deployDlg.PublisherPrefix);
                }
                else
                {
                    _currentPlan.Solution.PublisherPrefix = deployDlg.PublisherPrefix;
                }

                // Sync back to Solution Config UI & Workspace banner
                RenderSchemaPlan(_currentPlan);
            }

            SwitchMainView("logs");
            _lblLogStatus.Text = "Deployment in progress...";
            _progressBar.Value = 0;
            _rtbLogs.Clear();

            _tsbDeploy.Enabled = false;
            _btnDeployFromSchema.Enabled = false;
            if (_btnWorkspaceDeploy != null) _btnWorkspaceDeploy.Enabled = false;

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
                        ? _currentPlan.Solution.PublisherPrefix : "ai";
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
                    if (_btnWorkspaceDeploy != null) _btnWorkspaceDeploy.Enabled = true;

                    if (args.Error != null)
                    {
                        _lblLogStatus.Text = "Deployment failed!";
                        string errText = args.Error.Message ?? "Unknown deployment error.";
                        string friendlyTip = string.Empty;
                        if (errText.IndexOf("CheckPrivilege failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            errText.IndexOf("prvCreateEntity", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            errText.IndexOf("CrmSecurityException", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            friendlyTip = "💡 Missing Dataverse Security Privilege: Your account needs the 'System Customizer' or 'System Administrator' security role in this environment to create or customize tables and solutions.\n\n";
                            AppendLogEntry(new DeploymentLogEntry { Level = LogLevel.Warning, Message = friendlyTip.Trim() });
                        }
                        AppendLogEntry(new DeploymentLogEntry { Level = LogLevel.Error, Message = "CRITICAL ERROR: " + errText });
                        MessageBox.Show(this, friendlyTip + "Deployment encountered an error:\n\n" + errText, "Deployment Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else
                    {
                        _lblLogStatus.Text = "Deployment completed successfully!";
                        _progressBar.Value = 100;
                        if (_currentPlan != null)
                        {
                            RenderSchemaPlan(_currentPlan);
                        }
                        MessageBox.Show(this, "Dataverse Solution, Tables, Form Layouts, Client Scripts, and SiteMap navigation have been deployed and published successfully!", "Deployment Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

            string initialSol = "MyCustomSolution";
            if (_txtSolUniqueName != null && !string.IsNullOrWhiteSpace(_txtSolUniqueName.Text))
            {
                initialSol = _txtSolUniqueName.Text.Trim();
            }
            else if (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
            {
                initialSol = _currentPlan.Solution.UniqueName;
            }

            EnsureSettingsLoaded();
            string initialPfx = !string.IsNullOrWhiteSpace(_settings.DefaultPublisherPrefix) ? _settings.DefaultPublisherPrefix : "ai";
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

                SwitchMainView("logs");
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

        private void OpenVersionHistoryDialog(string preselectCommitId = null)
        {
            if (_currentPlan == null)
            {
                MessageBox.Show(
                    "Please load an existing solution from Dataverse, generate a schema, or import a version snapshot first so Version History knows which solution to inspect.",
                    "No Solution Loaded",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new SolutionHistoryDialog(
                this.Service,
                _currentPlan,
                _focusedTable,
                (msg, lvl) => AppendLogEntry(new DeploymentLogEntry { Message = msg, Level = lvl }),
                preselectCommitId))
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
                    if (_lblAssistantStatus != null)
                    {
                        _lblAssistantStatus.Text = "⏪ Deployed / restored version from Solution Version History!";
                        _lblAssistantStatus.ForeColor = Color.FromArgb(16, 124, 65);
                    }
                    AppendChatMessage("Version Control", "⏪ Successfully deployed/restored version from History and synchronized live Dataverse Form XML, Views, WebResources & Business Rules.");
                }
            }
        }

        private void OpenSettingsDialog()
        {
            EnsureSettingsLoaded();
            using (var dlg = new SettingsDialog(_settings))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _settings = dlg.CurrentSettings ?? new PluginSettings();
                    _settingsLoadedFromStore = true;
                    try
                    {
                        SettingsManager.Instance.Save(typeof(TextToSolutionControl), _settings);
                    }
                    catch { }
                    string activeModel = string.Equals(_settings.AiProvider, "Claude", StringComparison.OrdinalIgnoreCase)
                        ? _settings.ClaudeModel
                        : _settings.GeminiModel;
                    if (_txtNewSolPrefix != null && !string.IsNullOrWhiteSpace(_settings.DefaultPublisherPrefix))
                        _txtNewSolPrefix.Text = _settings.DefaultPublisherPrefix.Trim().ToLowerInvariant();
                    if (_lblChatStatus != null)
                        _lblChatStatus.Text = string.Format("Configured AI: {0} ({1})", _settings.AiProvider, activeModel);
                }
            }
        }

        private void TsbExportJson_Click(object sender, EventArgs e)
        {
            if (_currentPlan == null) return;

            string rawName = (_currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
                ? _currentPlan.Solution.UniqueName
                : "Solution";
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                rawName = rawName.Replace(invalid, '_');
            }

            using (var sfd = new SaveFileDialog { Filter = "JSON Files (*.json)|*.json", FileName = string.Format("{0}_schema.json", rawName) })
            {
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        string json = SchemaJsonParser.Serialize(_currentPlan);
                        File.WriteAllText(sfd.FileName, json);
                        MessageBox.Show(this, "Schema exported successfully!", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "Failed to export schema:\n\n" + ex.Message, "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void TsbImportJson_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog
            {
                Title = "Import Version Snapshot (*.dvsnap.json) or Solution Schema (*.json)",
                Filter = "Version Snapshots & Schemas (*.dvsnap.json;*.json)|*.dvsnap.json;*.json|All Files (*.*)|*.*"
            })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    string json = File.ReadAllText(ofd.FileName, System.Text.Encoding.UTF8);

                    // 1. Check if this file is an exported Version Snapshot Package (*.dvsnap.json)
                    ExportedVersionPackage pkg;
                    if (SolutionHistoryService.TryReadExportedVersionPackage(json, out pkg) && pkg != null)
                    {
                        // If no solution is currently loaded in Workspace, bootstrap _currentPlan from the package
                        if (_currentPlan == null && !string.IsNullOrWhiteSpace(pkg.FullSolutionPlanJson))
                        {
                            try
                            {
                                var parsedPlan = Newtonsoft.Json.JsonConvert.DeserializeObject<SolutionPlan>(pkg.FullSolutionPlanJson);
                                if (parsedPlan != null)
                                {
                                    _currentPlan = parsedPlan;
                                    RenderSchemaPlan(_currentPlan);
                                    _tsbDeploy.Enabled = true;
                                    _btnDeployFromSchema.Enabled = true;
                                    _tsbExportJson.Enabled = true;
                                    SwitchMainView("workspace");
                                }
                            }
                            catch { }
                        }

                        if (_currentPlan == null)
                        {
                            _currentPlan = new SolutionPlan
                            {
                                Solution = new SolutionMetadataPlan
                                {
                                    UniqueName = !string.IsNullOrWhiteSpace(pkg.SolutionUniqueName) ? pkg.SolutionUniqueName : "ImportedSolution",
                                    DisplayName = !string.IsNullOrWhiteSpace(pkg.SolutionDisplayName) ? pkg.SolutionDisplayName : "Imported Solution",
                                    PublisherPrefix = !string.IsNullOrWhiteSpace(pkg.PublisherPrefix) ? pkg.PublisherPrefix : "ai",
                                    Version = "1.0.0.0"
                                },
                                Tables = new List<TablePlan>()
                            };
                            if (pkg.Snapshot != null && !string.IsNullOrWhiteSpace(pkg.Snapshot.TableLogicalName))
                            {
                                var tbl = new TablePlan
                                {
                                    SchemaName = pkg.Snapshot.TableLogicalName,
                                    DisplayName = !string.IsNullOrWhiteSpace(pkg.Snapshot.TableDisplayName) ? pkg.Snapshot.TableDisplayName : pkg.Snapshot.TableLogicalName
                                };
                                SolutionHistoryService.ApplySnapshotToInMemoryTable(tbl, pkg.Snapshot);
                                _currentPlan.Tables.Add(tbl);
                            }
                            RenderSchemaPlan(_currentPlan);
                            _tsbDeploy.Enabled = true;
                            _btnDeployFromSchema.Enabled = true;
                            _tsbExportJson.Enabled = true;
                            SwitchMainView("workspace");
                        }

                        string solUnique = (_currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
                            ? _currentPlan.Solution.UniqueName : pkg.SolutionUniqueName;
                        string solDisp = (_currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.DisplayName))
                            ? _currentPlan.Solution.DisplayName : pkg.SolutionDisplayName;
                        string pfx = (_currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix))
                            ? _currentPlan.Solution.PublisherPrefix : pkg.PublisherPrefix;

                        var importedCommit = SolutionHistoryService.ImportVersionFromFile(
                            ofd.FileName,
                            solUnique,
                            solDisp,
                            this.Service,
                            _currentPlan,
                            pfx);

                        // Open Version History focused directly on the imported version so the user can inspect diffs & click 'Deploy This Version'
                        OpenVersionHistoryDialog(importedCommit.CommitId);
                        return;
                    }

                    // 2. Otherwise parse as a standard SolutionPlan Schema JSON
                    var plan = SchemaJsonParser.Parse(json);
                    if (plan == null || (plan.Solution == null && (plan.Tables == null || plan.Tables.Count == 0)))
                    {
                        throw new InvalidOperationException("The selected JSON file does not contain a valid Text-to-Solution schema or version snapshot.");
                    }
                    _isLiveSolutionLoaded = false;
                    _currentPlan = plan;
                    RenderSchemaPlan(plan);
                    _tsbDeploy.Enabled = true;
                    _btnDeployFromSchema.Enabled = true;
                    if (_btnWorkspaceDeploy != null) _btnWorkspaceDeploy.Enabled = true;
                    _tsbExportJson.Enabled = true;
                    SwitchMainView("workspace");
                    MessageBox.Show(this, "Solution schema imported successfully!", "Import Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Failed to import file:\n\n" + ex.Message, "Import Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void TsbClearChat_Click(object sender, EventArgs e)
        {
            _rtbChat.Clear();
            _txtPrompt.Clear();
            _assistantConversations.Clear();
            RenderAssistantConversationForTable(_focusedTable);
            AppendChatMessage("System", "Chat cleared. Ready for a new solution requirement!");
        }

        #endregion
    }
}
