using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.Xrm.Sdk;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Services;
using Label = System.Windows.Forms.Label;

namespace DataverseAI.TextToSolution.Forms
{
    public class SolutionHistoryDialog : Form
    {
        private readonly IOrganizationService _service;
        private SolutionPlan _currentPlan;
        private readonly TablePlan _focusedTable;
        private readonly Action<string, LogLevel> _logAction;
        private readonly string _preselectCommitId;

        private ComboBox _cmbTableFilter;
        private ListView _lvCommits;
        private Label _lblCommitHeader;
        private Label _lblStatus;

        // Diff & Side-by-Side Viewers
        private RichTextBox _rtbUnifiedDiff;
        private RichTextBox _rtbBeforeSummary;
        private RichTextBox _rtbAfterSummary;
        private RichTextBox _rtbBeforeFormXml;
        private RichTextBox _rtbAfterFormXml;
        private RichTextBox _rtbBeforeViews;
        private RichTextBox _rtbAfterViews;
        private RichTextBox _rtbBeforeScripts;
        private RichTextBox _rtbAfterScripts;

        private Button _btnDeployVersion;
        private Button _btnUndoChange;
        private Button _btnExportVersion;
        private Button _btnImportVersion;
        private Button _btnCreateCheckpoint;

        private List<SolutionHistoryCommit> _displayedCommits = new List<SolutionHistoryCommit>();

        public SolutionPlan RestoredPlan { get; private set; }
        public bool WasStateRestored { get; private set; }

        private static readonly Color ColCanvasBg = Color.FromArgb(243, 244, 246);
        private static readonly Color ColBorder = Color.FromArgb(221, 226, 233);
        private static readonly Color ColPrimary = Color.FromArgb(0, 120, 212);
        private static readonly Color ColSuccess = Color.FromArgb(16, 124, 65);
        private static readonly Color ColWarning = Color.FromArgb(196, 81, 0);
        private static readonly Color ColPurple = Color.FromArgb(107, 70, 193);
        private static readonly Color ColMuted = Color.FromArgb(96, 104, 117);

        public SolutionHistoryDialog(
            IOrganizationService service,
            SolutionPlan currentPlan,
            TablePlan focusedTable,
            Action<string, LogLevel> logAction,
            string preselectCommitId = null)
        {
            _service = service;
            _currentPlan = currentPlan;
            _focusedTable = focusedTable;
            _logAction = logAction;
            _preselectCommitId = preselectCommitId;

            InitializeComponent();
            PopulateTableFilter();
            LoadCommitsList(_preselectCommitId);
        }

        private void InitializeComponent()
        {
            string solName = (_currentPlan != null && _currentPlan.Solution != null)
                ? string.Format("{0} ({1})", _currentPlan.Solution.DisplayName, _currentPlan.Solution.UniqueName)
                : "Current Solution";

            this.Text = "🕒 Solution Version Control — Deploy, Rollback, Export & Import — " + solName;
            this.Size = new Size(1280, 820);
            this.MinimumSize = new Size(980, 620);
            this.StartPosition = FormStartPosition.CenterParent;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            this.BackColor = ColCanvasBg;

            // =====================================================================
            // 1. TOP HEADER BAR (Title + Table Filter + Import Version + Save Checkpoint)
            // =====================================================================
            var pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 56,
                BackColor = Color.White,
                Padding = new Padding(14, 10, 14, 10)
            };
            pnlHeader.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColBorder))
                    e.Graphics.DrawLine(pen, 0, pnlHeader.Height - 1, pnlHeader.Width, pnlHeader.Height - 1);
            };

            var lblTitle = new Label
            {
                Text = "🕒 Version History & Snapshots",
                UseMnemonic = false,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42),
                Dock = DockStyle.Left,
                Width = 250,
                TextAlign = ContentAlignment.MiddleLeft
            };

            var pnlFilterWrap = new FlowLayoutPanel
            {
                Dock = DockStyle.Left,
                Width = 340,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(4, 4, 0, 0),
                BackColor = Color.White
            };
            pnlFilterWrap.Controls.Add(new Label
            {
                Text = "Table:",
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                ForeColor = ColMuted,
                AutoSize = true,
                Margin = new Padding(0, 5, 6, 0)
            });
            _cmbTableFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 240,
                Font = new Font("Segoe UI", 9F)
            };
            _cmbTableFilter.SelectedIndexChanged += (s, e) => LoadCommitsList();
            pnlFilterWrap.Controls.Add(_cmbTableFilter);

            var pnlTopButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 2, 0, 0),
                BackColor = Color.White
            };

            _btnImportVersion = new Button
            {
                Text = "📥 Import Version...",
                Width = 158,
                Height = 32,
                BackColor = ColPurple,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 8, 0)
            };
            _btnImportVersion.FlatAppearance.BorderSize = 0;
            _btnImportVersion.Click += BtnImportVersion_Click;

            _btnCreateCheckpoint = new Button
            {
                Text = "📸 Save Checkpoint Now",
                Width = 178,
                Height = 32,
                BackColor = ColSuccess,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0)
            };
            _btnCreateCheckpoint.FlatAppearance.BorderSize = 0;
            _btnCreateCheckpoint.Click += BtnCreateCheckpoint_Click;

            pnlTopButtons.Controls.Add(_btnImportVersion);
            pnlTopButtons.Controls.Add(_btnCreateCheckpoint);

            pnlHeader.Controls.Add(pnlFilterWrap);
            pnlHeader.Controls.Add(lblTitle);
            pnlHeader.Controls.Add(pnlTopButtons);

            // =====================================================================
            // 2. BOTTOM ACTION BAR (Export Version | Undo Change | Deploy This Version | Close)
            // =====================================================================
            var pnlFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 58,
                BackColor = Color.White,
                Padding = new Padding(14, 10, 14, 10)
            };
            pnlFooter.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColBorder))
                    e.Graphics.DrawLine(pen, 0, 0, pnlFooter.Width, 0);
            };

            _lblStatus = new Label
            {
                Text = "Select any version to inspect diffs, export it to a file, or deploy/roll it back live to Dataverse.",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Italic),
                ForeColor = ColMuted
            };

            var pnlFooterButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.White,
                Padding = new Padding(8, 0, 0, 0)
            };

            _btnExportVersion = new Button
            {
                Text = "📤 Export Version...",
                Width = 152,
                Height = 36,
                BackColor = Color.White,
                ForeColor = ColPrimary,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false,
                Margin = new Padding(0, 0, 8, 0)
            };
            _btnExportVersion.FlatAppearance.BorderColor = ColPrimary;
            _btnExportVersion.Click += BtnExportVersion_Click;

            _btnUndoChange = new Button
            {
                Text = "⏪ Undo This Change",
                Width = 166,
                Height = 36,
                BackColor = ColWarning,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false,
                Margin = new Padding(0, 0, 8, 0)
            };
            _btnUndoChange.FlatAppearance.BorderSize = 0;
            _btnUndoChange.Click += (s, e) => ExecuteRollback(true);

            _btnDeployVersion = new Button
            {
                Text = "🚀 Deploy This Version",
                Width = 180,
                Height = 36,
                BackColor = ColPrimary,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false,
                Margin = new Padding(0, 0, 8, 0)
            };
            _btnDeployVersion.FlatAppearance.BorderSize = 0;
            _btnDeployVersion.Click += (s, e) => ExecuteRollback(false);

            var btnClose = new Button
            {
                Text = "Close",
                Width = 84,
                Height = 36,
                BackColor = Color.FromArgb(226, 232, 240),
                ForeColor = Color.FromArgb(30, 41, 59),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Regular),
                DialogResult = DialogResult.Cancel,
                Margin = new Padding(0)
            };
            btnClose.FlatAppearance.BorderSize = 0;

            pnlFooterButtons.Controls.Add(_btnExportVersion);
            pnlFooterButtons.Controls.Add(_btnUndoChange);
            pnlFooterButtons.Controls.Add(_btnDeployVersion);
            pnlFooterButtons.Controls.Add(btnClose);

            pnlFooter.Controls.Add(_lblStatus);
            pnlFooter.Controls.Add(pnlFooterButtons);

            // =====================================================================
            // 3. MAIN SPLIT (Left: Version Timeline | Right: Diff & XML Inspector)
            // =====================================================================
            var pnlBody = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12), BackColor = ColCanvasBg };

            var splitMain = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                BackColor = ColCanvasBg,
                SplitterWidth = 8,
                Panel1MinSize = 25,
                Panel2MinSize = 25
            };

            // Left Card: Commit History Timeline
            var pnlTimelineCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1) };
            pnlTimelineCard.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColBorder))
                    e.Graphics.DrawRectangle(pen, 0, 0, pnlTimelineCard.Width - 1, pnlTimelineCard.Height - 1);
            };
            var lblTimelineHdr = new Label
            {
                Text = "📜 Saved Versions & Commit Timeline (Newest First)",
                UseMnemonic = false,
                Dock = DockStyle.Top,
                Height = 34,
                BackColor = Color.FromArgb(249, 250, 251),
                ForeColor = Color.FromArgb(30, 41, 59),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 0, 0)
            };

            _lvCommits = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false,
                HideSelection = false,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Regular)
            };
            _lvCommits.Columns.Add("ID", 68);
            _lvCommits.Columns.Add("Saved At", 118);
            _lvCommits.Columns.Add("Type", 112);
            _lvCommits.Columns.Add("Table", 105);
            _lvCommits.Columns.Add("Version / Prompt Summary", 240);
            _lvCommits.SelectedIndexChanged += LvCommits_SelectedIndexChanged;

            pnlTimelineCard.Controls.Add(_lvCommits);
            pnlTimelineCard.Controls.Add(lblTimelineHdr);
            splitMain.Panel1.Controls.Add(pnlTimelineCard);

            // Right Card: Commit Header + 5 Inspector Tabs
            var pnlRightCard = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(1) };
            pnlRightCard.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColBorder))
                    e.Graphics.DrawRectangle(pen, 0, 0, pnlRightCard.Width - 1, pnlRightCard.Height - 1);
            };

            _lblCommitHeader = new Label
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = Color.FromArgb(248, 250, 252),
                ForeColor = Color.FromArgb(15, 23, 42),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Padding = new Padding(12, 6, 12, 6),
                Text = "Select any version on the left to inspect its diff, export it, or deploy it live to Dataverse."
            };

            var tcDiff = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Regular),
                Padding = new Point(10, 4)
            };

            var tabUnified = new TabPage("🔀 Git Diff (- Before / + Version)");
            _rtbUnifiedDiff = CreateReadOnlyCodeBox();
            tabUnified.Controls.Add(_rtbUnifiedDiff);

            var tabSideBySide = new TabPage("📐 Architecture Summary");
            tabSideBySide.Controls.Add(CreateSideBySidePanel(out _rtbBeforeSummary, out _rtbAfterSummary));

            var tabFormXml = new TabPage("📄 Form XML");
            tabFormXml.Controls.Add(CreateSideBySidePanel(out _rtbBeforeFormXml, out _rtbAfterFormXml));

            var tabViews = new TabPage("👁️ Views XML");
            tabViews.Controls.Add(CreateSideBySidePanel(out _rtbBeforeViews, out _rtbAfterViews));

            var tabScripts = new TabPage("⚡ Business Rules & JS");
            tabScripts.Controls.Add(CreateSideBySidePanel(out _rtbBeforeScripts, out _rtbAfterScripts));

            tcDiff.TabPages.AddRange(new[] { tabUnified, tabSideBySide, tabFormXml, tabViews, tabScripts });

            var pnlTabsWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6), BackColor = Color.White };
            pnlTabsWrap.Controls.Add(tcDiff);

            pnlRightCard.Controls.Add(pnlTabsWrap);
            pnlRightCard.Controls.Add(_lblCommitHeader);
            splitMain.Panel2.Controls.Add(pnlRightCard);

            bool splitInit = false;
            splitMain.SizeChanged += (s, e) =>
            {
                if (splitInit || splitMain.Width < 500) return;
                try
                {
                    int target = Math.Max(360, Math.Min(460, (int)(splitMain.Width * 0.36)));
                    int maxDist = splitMain.Width - splitMain.Panel2MinSize - splitMain.SplitterWidth;
                    if (target >= splitMain.Panel1MinSize && target <= maxDist)
                    {
                        splitMain.SplitterDistance = target;
                        splitInit = true;
                    }
                }
                catch { }
            };

            pnlBody.Controls.Add(splitMain);

            this.Controls.Add(pnlBody);
            this.Controls.Add(pnlFooter);
            this.Controls.Add(pnlHeader);
        }

        private static RichTextBox CreateReadOnlyCodeBox()
        {
            return new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                WordWrap = false,
                BackColor = Color.White,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9.25F, FontStyle.Regular),
                ScrollBars = RichTextBoxScrollBars.Both
            };
        }

        private static Control CreateSideBySidePanel(out RichTextBox rtbBefore, out RichTextBox rtbAfter)
        {
            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 6,
                Panel1MinSize = 25,
                Panel2MinSize = 25
            };

            var gbBefore = new GroupBox
            {
                Text = "⏪ BEFORE (Previous / Current Live State)",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                ForeColor = Color.FromArgb(180, 40, 40)
            };
            rtbBefore = CreateReadOnlyCodeBox();
            gbBefore.Controls.Add(rtbBefore);

            var gbAfter = new GroupBox
            {
                Text = "🎯 VERSION STATE (Deployed when clicking 'Deploy This Version')",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
                ForeColor = ColSuccess
            };
            rtbAfter = CreateReadOnlyCodeBox();
            gbAfter.Controls.Add(rtbAfter);

            split.Panel1.Controls.Add(gbBefore);
            split.Panel2.Controls.Add(gbAfter);

            bool sInit = false;
            split.SizeChanged += (s, e) =>
            {
                if (sInit || split.Width < 300) return;
                try
                {
                    int half = split.Width / 2;
                    int maxDist = split.Width - split.Panel2MinSize - split.SplitterWidth;
                    if (half >= split.Panel1MinSize && half <= maxDist)
                    {
                        split.SplitterDistance = half;
                        sInit = true;
                    }
                }
                catch { }
            };

            return split;
        }

        private void PopulateTableFilter()
        {
            _cmbTableFilter.Items.Clear();
            _cmbTableFilter.Items.Add("* (All Tables)");

            int selectIdx = 0;
            if (_currentPlan != null && _currentPlan.Tables != null)
            {
                for (int i = 0; i < _currentPlan.Tables.Count; i++)
                {
                    var t = _currentPlan.Tables[i];
                    if (t == null || string.IsNullOrWhiteSpace(t.SchemaName)) continue;
                    string itemText = string.Format("{0} ({1})", t.DisplayName, t.SchemaName);
                    _cmbTableFilter.Items.Add(itemText);
                    if (string.IsNullOrWhiteSpace(_preselectCommitId) &&
                        _focusedTable != null &&
                        string.Equals(t.SchemaName, _focusedTable.SchemaName, StringComparison.OrdinalIgnoreCase))
                    {
                        selectIdx = _cmbTableFilter.Items.Count - 1;
                    }
                }
            }
            _cmbTableFilter.SelectedIndex = selectIdx;
        }

        private string GetSelectedTableFilterLogical()
        {
            if (_cmbTableFilter.SelectedIndex <= 0 || _cmbTableFilter.SelectedItem == null)
                return null;

            string txt = _cmbTableFilter.SelectedItem.ToString();
            int openParen = txt.LastIndexOf('(');
            int closeParen = txt.LastIndexOf(')');
            if (openParen >= 0 && closeParen > openParen)
            {
                return txt.Substring(openParen + 1, closeParen - openParen - 1).Trim();
            }
            return null;
        }

        private string GetSolutionUniqueKey()
        {
            return (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
                ? _currentPlan.Solution.UniqueName
                : "DefaultSolution";
        }

        private void LoadCommitsList(string selectCommitId = null)
        {
            string solKey = GetSolutionUniqueKey();
            string tableFilter = GetSelectedTableFilterLogical();
            _displayedCommits = SolutionHistoryService.GetCommits(solKey, tableFilter);

            _lvCommits.Items.Clear();
            ListViewItem itemToSelect = null;

            foreach (var c in _displayedCommits)
            {
                string localTime = c.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                string tableStr = !string.IsNullOrWhiteSpace(c.TargetTableDisplayName) ? c.TargetTableDisplayName : c.TargetTableLogicalName;
                if (c.AfterAllTables != null && c.AfterAllTables.Count > 1)
                {
                    tableStr = string.Format("All ({0} tables)", c.AfterAllTables.Count);
                }

                var item = new ListViewItem(new[]
                {
                    c.CommitId,
                    localTime,
                    c.OperationType,
                    tableStr,
                    c.UserPrompt
                });
                item.Tag = c;

                if (c.OperationType != null && c.OperationType.IndexOf("Imported", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    item.ForeColor = ColPurple;
                    item.Font = new Font(_lvCommits.Font, FontStyle.Bold);
                }
                else if (c.OperationType != null && c.OperationType.IndexOf("Rollback", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    item.ForeColor = ColWarning;
                    item.Font = new Font(_lvCommits.Font, FontStyle.Bold);
                }
                else if (c.OperationType != null && (c.OperationType.IndexOf("Baseline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                     c.OperationType.IndexOf("Checkpoint", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    item.ForeColor = ColSuccess;
                }
                else
                {
                    item.ForeColor = Color.FromArgb(0, 90, 158);
                }

                _lvCommits.Items.Add(item);

                if (!string.IsNullOrWhiteSpace(selectCommitId) &&
                    string.Equals(c.CommitId, selectCommitId, StringComparison.OrdinalIgnoreCase))
                {
                    itemToSelect = item;
                }
            }

            if (itemToSelect != null)
            {
                itemToSelect.Selected = true;
                itemToSelect.EnsureVisible();
            }
            else if (_lvCommits.Items.Count > 0)
            {
                _lvCommits.Items[0].Selected = true;
            }
            else
            {
                ClearInspector();
            }
        }

        private void ClearInspector()
        {
            _lblCommitHeader.Text = "No versions recorded yet. Click '📸 Save Checkpoint Now' or '📥 Import Version...' above.";
            _rtbUnifiedDiff.Clear();
            _rtbBeforeSummary.Clear();
            _rtbAfterSummary.Clear();
            _rtbBeforeFormXml.Clear();
            _rtbAfterFormXml.Clear();
            _rtbBeforeViews.Clear();
            _rtbAfterViews.Clear();
            _rtbBeforeScripts.Clear();
            _rtbAfterScripts.Clear();
            _btnDeployVersion.Enabled = false;
            _btnUndoChange.Enabled = false;
            _btnExportVersion.Enabled = false;
        }

        private void LvCommits_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_lvCommits.SelectedItems.Count == 0)
            {
                ClearInspector();
                return;
            }

            var commit = _lvCommits.SelectedItems[0].Tag as SolutionHistoryCommit;
            if (commit == null) return;

            bool hasAfter = commit.AfterState != null || (commit.AfterAllTables != null && commit.AfterAllTables.Count > 0);
            bool hasBefore = commit.BeforeState != null || (commit.BeforeAllTables != null && commit.BeforeAllTables.Count > 0);

            _btnDeployVersion.Enabled = hasAfter;
            _btnUndoChange.Enabled = hasBefore;
            _btnExportVersion.Enabled = hasAfter || hasBefore;

            string scopeTag = (commit.AfterAllTables != null && commit.AfterAllTables.Count > 1)
                ? string.Format("Full Solution ({0} tables)", commit.AfterAllTables.Count)
                : (!string.IsNullOrWhiteSpace(commit.TargetTableDisplayName) ? commit.TargetTableDisplayName : commit.TargetTableLogicalName);

            _lblCommitHeader.Text = string.Format("Version [{0}] — {1} • {2} ({3})\nSummary: \"{4}\"",
                commit.CommitId,
                commit.OperationType,
                scopeTag,
                commit.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                commit.UserPrompt);

            string beforeSum = commit.BeforeState != null ? (commit.BeforeState.FormattedFormLayoutSummary ?? "") : "";
            string afterSum = commit.AfterState != null ? (commit.AfterState.FormattedFormLayoutSummary ?? "") : "";

            _rtbBeforeSummary.Text = beforeSum;
            _rtbAfterSummary.Text = afterSum;

            _rtbBeforeFormXml.Text = commit.BeforeState != null ? (commit.BeforeState.RawFormXml ?? "") : "";
            _rtbAfterFormXml.Text = commit.AfterState != null ? (commit.AfterState.RawFormXml ?? "") : "";

            _rtbBeforeViews.Text = FormatViewsSnapshotText(commit.BeforeState);
            _rtbAfterViews.Text = FormatViewsSnapshotText(commit.AfterState);

            _rtbBeforeScripts.Text = FormatScriptsSnapshotText(commit.BeforeState);
            _rtbAfterScripts.Text = FormatScriptsSnapshotText(commit.AfterState);

            RenderUnifiedGitDiff(commit, beforeSum, afterSum);
        }

        private void RenderUnifiedGitDiff(SolutionHistoryCommit commit, string beforeSum, string afterSum)
        {
            _rtbUnifiedDiff.SuspendLayout();
            _rtbUnifiedDiff.Clear();

            AppendColoredLine(_rtbUnifiedDiff, string.Format("version {0} ({1})", commit.CommitId, commit.OperationType), Color.FromArgb(180, 83, 9), FontStyle.Bold);
            AppendColoredLine(_rtbUnifiedDiff, string.Format("Date:   {0}", commit.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")), Color.FromArgb(71, 85, 105), FontStyle.Regular);
            AppendColoredLine(_rtbUnifiedDiff, string.Format("Scope:  {0} ({1})", commit.TargetTableDisplayName, commit.TargetTableLogicalName), Color.FromArgb(71, 85, 105), FontStyle.Regular);
            AppendColoredLine(_rtbUnifiedDiff, string.Format("Note:   {0}\n", commit.UserPrompt), Color.FromArgb(15, 23, 42), FontStyle.Bold);

            if (commit.ChangeDescriptions != null && commit.ChangeDescriptions.Count > 0)
            {
                AppendColoredLine(_rtbUnifiedDiff, "Included Changes / Snapshot Contents:", Color.FromArgb(0, 90, 158), FontStyle.Bold);
                foreach (var chg in commit.ChangeDescriptions)
                {
                    AppendColoredLine(_rtbUnifiedDiff, "  • " + chg, Color.FromArgb(30, 41, 59), FontStyle.Regular);
                }
                AppendColoredLine(_rtbUnifiedDiff, "", Color.Black, FontStyle.Regular);
            }

            AppendColoredLine(_rtbUnifiedDiff, "--- a/" + (commit.TargetTableLogicalName ?? "table") + " (BEFORE / CURRENT)", Color.FromArgb(185, 28, 28), FontStyle.Bold);
            AppendColoredLine(_rtbUnifiedDiff, "+++ b/" + (commit.TargetTableLogicalName ?? "table") + " (VERSION STATE)", Color.FromArgb(21, 128, 61), FontStyle.Bold);
            AppendColoredLine(_rtbUnifiedDiff, new string('-', 76), Color.Gray, FontStyle.Regular);

            var diffLines = SolutionHistoryService.ComputeLineDiff(beforeSum, afterSum);
            foreach (var dl in diffLines)
            {
                if (dl.Type == DiffLineType.Removed)
                {
                    AppendColoredLine(_rtbUnifiedDiff, string.Format("- {0}", dl.Text), Color.FromArgb(185, 28, 28), FontStyle.Regular, Color.FromArgb(254, 242, 242));
                }
                else if (dl.Type == DiffLineType.Added)
                {
                    AppendColoredLine(_rtbUnifiedDiff, string.Format("+ {0}", dl.Text), Color.FromArgb(21, 128, 61), FontStyle.Regular, Color.FromArgb(240, 253, 244));
                }
                else
                {
                    AppendColoredLine(_rtbUnifiedDiff, string.Format("  {0}", dl.Text), Color.FromArgb(71, 85, 105), FontStyle.Regular);
                }
            }

            _rtbUnifiedDiff.SelectionStart = 0;
            _rtbUnifiedDiff.ScrollToCaret();
            _rtbUnifiedDiff.ResumeLayout();
        }

        private static void AppendColoredLine(RichTextBox rtb, string text, Color foreColor, FontStyle style, Color? backColor = null)
        {
            int start = rtb.TextLength;
            rtb.AppendText(text + "\n");
            rtb.Select(start, text.Length);
            rtb.SelectionColor = foreColor;
            rtb.SelectionFont = new Font(rtb.Font, style);
            if (backColor.HasValue)
            {
                rtb.SelectionBackColor = backColor.Value;
            }
            rtb.Select(rtb.TextLength, 0);
        }

        private static string FormatViewsSnapshotText(TableStateSnapshot snap)
        {
            if (snap == null) return string.Empty;
            var sb = new StringBuilder();
            if (snap.ViewColumns != null && snap.ViewColumns.Count > 0)
            {
                sb.AppendLine("Active Public View Columns: " + string.Join(" | ", snap.ViewColumns));
                sb.AppendLine(new string('=', 65));
            }
            if (snap.Views != null && snap.Views.Count > 0)
            {
                foreach (var v in snap.Views)
                {
                    sb.AppendLine(string.Format("\n=== View: {0} (Id={1}, QueryType={2}, IsDefault={3}) ===",
                        v.Name, v.SavedQueryId, v.QueryType, v.IsDefault));
                    sb.AppendLine("Columns: [" + string.Join(", ", v.Columns ?? new List<string>()) + "]");
                    sb.AppendLine("\n--- layoutxml ---");
                    sb.AppendLine(v.LayoutXml ?? "");
                    sb.AppendLine("\n--- fetchxml ---");
                    sb.AppendLine(v.FetchXml ?? "");
                }
            }
            return sb.ToString();
        }

        private static string FormatScriptsSnapshotText(TableStateSnapshot snap)
        {
            if (snap == null) return string.Empty;
            var sb = new StringBuilder();
            if (snap.BusinessRules != null && snap.BusinessRules.Count > 0)
            {
                sb.AppendLine("=== Active Business Rules ===");
                foreach (var br in snap.BusinessRules)
                {
                    sb.AppendLine(string.Format("• [{0}] {1}: {2}", br.RuleId, br.Name, br.Description));
                }
                sb.AppendLine(new string('=', 65));
            }
            if (snap.WebResources != null && snap.WebResources.Count > 0)
            {
                foreach (var wr in snap.WebResources)
                {
                    sb.AppendLine(string.Format("\n=== WebResource: {0} ({1}) ===", wr.Name, wr.DisplayName));
                    sb.AppendLine(wr.Content ?? "");
                }
            }
            return sb.ToString();
        }

        private void BtnCreateCheckpoint_Click(object sender, EventArgs e)
        {
            if (_currentPlan == null || _currentPlan.Tables == null || _currentPlan.Tables.Count == 0)
            {
                MessageBox.Show("No solution/tables loaded to checkpoint.", "No Solution", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string tableFilter = GetSelectedTableFilterLogical();
            bool captureAll = string.IsNullOrWhiteSpace(tableFilter) && _currentPlan.Tables.Count > 1;
            var targetTable = !string.IsNullOrWhiteSpace(tableFilter)
                ? (_currentPlan.Tables.FirstOrDefault(t => string.Equals(t.SchemaName, tableFilter, StringComparison.OrdinalIgnoreCase)) ?? _focusedTable ?? _currentPlan.Tables[0])
                : (_focusedTable ?? _currentPlan.Tables[0]);

            if (targetTable == null)
            {
                MessageBox.Show("No valid table available to checkpoint.", "No Table", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                this.Cursor = Cursors.WaitCursor;
                string pfx = (_currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix))
                    ? _currentPlan.Solution.PublisherPrefix
                    : "ai";
                string solUnique = GetSolutionUniqueKey();
                string solDisp = (_currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.DisplayName))
                    ? _currentPlan.Solution.DisplayName : solUnique;
                string planJson = SolutionHistoryService.SerializeSolutionPlan(_currentPlan);

                SolutionHistoryCommit commit;
                if (captureAll)
                {
                    _lblStatus.Text = string.Format("Capturing FULL solution checkpoint ({0} tables)...", _currentPlan.Tables.Count);
                    _lblStatus.Refresh();
                    var allSnaps = SolutionHistoryService.CaptureFullSolutionSnapshots(_service, _currentPlan, status =>
                    {
                        _lblStatus.Text = status;
                        _lblStatus.Refresh();
                    });
                    var primarySnap = allSnaps.FirstOrDefault(s => string.Equals(s.TableLogicalName, targetTable.SchemaName, StringComparison.OrdinalIgnoreCase))
                                   ?? allSnaps.FirstOrDefault()
                                   ?? new TableStateSnapshot();

                    commit = SolutionHistoryService.RecordCommit(
                        solUnique,
                        solDisp,
                        "*",
                        string.Format("All Tables ({0})", allSnaps.Count),
                        "Full Checkpoint",
                        string.Format("Full solution backup ({0} tables) at {1}", allSnaps.Count, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")),
                        new[] { string.Format("Captured full live backup (Form XML, Views, WebResources, Business Rules & Attributes) across {0} tables.", allSnaps.Count) },
                        primarySnap,
                        primarySnap,
                        planJson,
                        planJson,
                        allSnaps,
                        allSnaps);
                }
                else
                {
                    _lblStatus.Text = string.Format("Capturing live Dataverse checkpoint for '{0}'...", targetTable.DisplayName);
                    _lblStatus.Refresh();
                    var snap = SolutionHistoryService.CaptureTableSnapshot(_service, targetTable, pfx);

                    commit = SolutionHistoryService.RecordCommit(
                        solUnique,
                        solDisp,
                        targetTable.SchemaName,
                        targetTable.DisplayName,
                        "Manual Checkpoint",
                        string.Format("Checkpoint of '{0}' at {1}", targetTable.DisplayName, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")),
                        new[] { "Captured full Form XML, Views, WebResources, Business Rules, and Attribute Metadata checkpoint" },
                        snap,
                        snap,
                        planJson,
                        planJson);
                }

                LoadCommitsList(commit.CommitId);
                _lblStatus.Text = string.Format("✅ Saved checkpoint [{0}]. You can export or deploy it anytime.", commit.CommitId);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error creating checkpoint:\n\n" + ex.Message, "Checkpoint Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
        }

        private void BtnExportVersion_Click(object sender, EventArgs e)
        {
            if (_lvCommits.SelectedItems.Count == 0) return;
            var commit = _lvCommits.SelectedItems[0].Tag as SolutionHistoryCommit;
            if (commit == null) return;

            string safeSol = string.IsNullOrWhiteSpace(commit.SolutionUniqueName) ? "Solution" : commit.SolutionUniqueName;
            string safeTbl = string.IsNullOrWhiteSpace(commit.TargetTableLogicalName) || commit.TargetTableLogicalName == "*"
                ? "FullSolution"
                : commit.TargetTableLogicalName;
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                safeSol = safeSol.Replace(invalid, '_');
                safeTbl = safeTbl.Replace(invalid, '_');
            }
            string defaultName = string.Format("{0}_{1}_{2}.dvsnap.json", safeSol, safeTbl, commit.CommitId ?? "snap");

            using (var sfd = new SaveFileDialog
            {
                Title = "Export Version Snapshot Package",
                Filter = "Dataverse Version Snapshot (*.dvsnap.json)|*.dvsnap.json|JSON Files (*.json)|*.json",
                FileName = defaultName
            })
            {
                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    string pfx = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix))
                        ? _currentPlan.Solution.PublisherPrefix : "ai";

                    var pkg = SolutionHistoryService.ExportCommitToFile(commit, true, sfd.FileName, pfx);
                    _lblStatus.Text = string.Format("✅ Exported version [{0}] to {1}", commit.CommitId, Path.GetFileName(sfd.FileName));
                    MessageBox.Show(
                        string.Format("Version [{0}] exported successfully!\n\nFile: {1}\nContents: Form XML, {2} View(s), {3} WebResource(s), {4} Business Rule(s){5}\n\nYou can re-import this file anytime via '📥 Import' in the top bar or inside Version History and click '🚀 Deploy This Version'.",
                            commit.CommitId,
                            sfd.FileName,
                            pkg.Snapshot != null && pkg.Snapshot.Views != null ? pkg.Snapshot.Views.Count : 0,
                            pkg.Snapshot != null && pkg.Snapshot.WebResources != null ? pkg.Snapshot.WebResources.Count : 0,
                            pkg.Snapshot != null && pkg.Snapshot.BusinessRules != null ? pkg.Snapshot.BusinessRules.Count : 0,
                            (pkg.AllTableSnapshots != null && pkg.AllTableSnapshots.Count > 1) ? string.Format(", {0} Tables Full Backup", pkg.AllTableSnapshots.Count) : ""),
                        "Version Exported",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Error exporting version snapshot:\n\n" + ex.Message, "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void BtnImportVersion_Click(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog
            {
                Title = "Import Exported Version Snapshot (*.dvsnap.json)",
                Filter = "Dataverse Version Snapshots (*.dvsnap.json;*.json)|*.dvsnap.json;*.json|All Files (*.*)|*.*"
            })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    this.Cursor = Cursors.WaitCursor;
                    _lblStatus.Text = "Importing version snapshot and computing diff against current live state...";
                    _lblStatus.Refresh();

                    string solUnique = GetSolutionUniqueKey();
                    string solDisp = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.DisplayName))
                        ? _currentPlan.Solution.DisplayName : solUnique;
                    string pfx = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.PublisherPrefix))
                        ? _currentPlan.Solution.PublisherPrefix : "ai";

                    var imported = SolutionHistoryService.ImportVersionFromFile(
                        ofd.FileName,
                        solUnique,
                        solDisp,
                        _service,
                        _currentPlan,
                        pfx);

                    // Switch filter to All Tables if the imported snapshot belongs to a different table than the current filter
                    string currentFilter = GetSelectedTableFilterLogical();
                    if (!string.IsNullOrWhiteSpace(currentFilter) &&
                        !string.IsNullOrWhiteSpace(imported.TargetTableLogicalName) &&
                        !string.Equals(currentFilter, imported.TargetTableLogicalName, StringComparison.OrdinalIgnoreCase))
                    {
                        _cmbTableFilter.SelectedIndex = 0;
                    }

                    LoadCommitsList(imported.CommitId);
                    _lblStatus.Text = string.Format("✅ Imported version [{0}]! Review the diff above and click '🚀 Deploy This Version' to apply it live.", imported.CommitId);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Could not import version snapshot:\n\n" + ex.Message, "Import Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    this.Cursor = Cursors.Default;
                }
            }
        }

        private void ExecuteRollback(bool restoreBeforeState)
        {
            if (_lvCommits.SelectedItems.Count == 0) return;
            var commit = _lvCommits.SelectedItems[0].Tag as SolutionHistoryCommit;
            if (commit == null) return;

            bool isMultiTable = restoreBeforeState
                ? (commit.BeforeAllTables != null && commit.BeforeAllTables.Count > 1)
                : (commit.AfterAllTables != null && commit.AfterAllTables.Count > 1);

            string targetScopeText = isMultiTable
                ? string.Format("ALL {0} tables in this full-solution backup", restoreBeforeState ? commit.BeforeAllTables.Count : commit.AfterAllTables.Count)
                : string.Format("'{0}'", !string.IsNullOrWhiteSpace(commit.TargetTableDisplayName) ? commit.TargetTableDisplayName : commit.TargetTableLogicalName);

            string actionDesc = restoreBeforeState
                ? string.Format("UNDO commit [{0}] and restore {1} to its exact state BEFORE that change", commit.CommitId, targetScopeText)
                : string.Format("DEPLOY version [{0}] to {1}", commit.CommitId, targetScopeText);

            string serverNotice = _service != null
                ? "This will immediately restore & publish the exact Form XML, Public Views (layoutxml & fetchxml), JavaScript WebResources, Native Business Rules (with ProcessTriggers), and Attribute Labels/Requirements in LIVE Dataverse!\n\nA backup of your current live state is automatically recorded in History first so this action is 100% reversible."
                : "This will restore the exact Form Layout, Views, Business Rules, and Attributes in memory (not connected to live Dataverse).";

            var confirm = MessageBox.Show(
                string.Format("Are you sure you want to {0}?\n\nVersion Note: \"{1}\"\n\n{2}",
                    actionDesc,
                    commit.UserPrompt,
                    serverNotice),
                restoreBeforeState ? "Confirm Undo / Rollback" : "Confirm Deploy Version",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirm != DialogResult.Yes) return;

            try
            {
                this.Cursor = Cursors.WaitCursor;
                _btnDeployVersion.Enabled = false;
                _btnUndoChange.Enabled = false;
                _btnExportVersion.Enabled = false;

                var restoredPlan = SolutionHistoryService.RestoreCommitState(
                    _service,
                    _currentPlan,
                    _focusedTable,
                    commit,
                    restoreBeforeState,
                    _logAction,
                    status =>
                    {
                        _lblStatus.Text = status;
                        _lblStatus.Refresh();
                    });

                if (restoredPlan != null)
                {
                    _currentPlan = restoredPlan;
                    this.RestoredPlan = restoredPlan;
                    this.WasStateRestored = true;
                }

                LoadCommitsList();
                _lblStatus.Text = string.Format("✅ Successfully deployed version [{0}] and published to Dataverse!", commit.CommitId);
                MessageBox.Show(
                    string.Format("Successfully {0}!\n\nAll Form XML, Views, JavaScript WebResources, Native Business Rules, and Attribute Metadata have been restored and published live.",
                        restoreBeforeState ? ("undid commit [" + commit.CommitId + "]") : ("deployed version [" + commit.CommitId + "]")),
                    "Version Deployed Successfully",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "❌ Error deploying version: " + ex.Message;
                MessageBox.Show("Error deploying/restoring version:\n\n" + ex.Message, "Rollback / Deploy Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                this.Cursor = Cursors.Default;
                if (_lvCommits.SelectedItems.Count > 0)
                {
                    var selCommit = _lvCommits.SelectedItems[0].Tag as SolutionHistoryCommit;
                    bool selHasAfter = selCommit != null && (selCommit.AfterState != null || (selCommit.AfterAllTables != null && selCommit.AfterAllTables.Count > 0));
                    bool selHasBefore = selCommit != null && (selCommit.BeforeState != null || (selCommit.BeforeAllTables != null && selCommit.BeforeAllTables.Count > 0));
                    _btnDeployVersion.Enabled = selHasAfter;
                    _btnUndoChange.Enabled = selHasBefore;
                    _btnExportVersion.Enabled = selHasAfter || selHasBefore;
                }
            }
        }
    }
}
