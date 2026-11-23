using System;
using System.Collections.Generic;
using System.Drawing;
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

        private Button _btnRestoreBefore;
        private Button _btnRestoreAfter;
        private Button _btnCreateCheckpoint;

        private List<SolutionHistoryCommit> _displayedCommits = new List<SolutionHistoryCommit>();

        public SolutionPlan RestoredPlan { get; private set; }
        public bool WasStateRestored { get; private set; }

        public SolutionHistoryDialog(
            IOrganizationService service,
            SolutionPlan currentPlan,
            TablePlan focusedTable,
            Action<string, LogLevel> logAction)
        {
            _service = service;
            _currentPlan = currentPlan;
            _focusedTable = focusedTable;
            _logAction = logAction;

            InitializeComponent();
            PopulateTableFilter();
            LoadCommitsList();
        }

        private void InitializeComponent()
        {
            string solName = (_currentPlan != null && _currentPlan.Solution != null)
                ? string.Format("{0} ({1})", _currentPlan.Solution.DisplayName, _currentPlan.Solution.UniqueName)
                : "Current Solution";

            this.Text = "🕒 Git-Style Version History, Before/After Diff & Live Rollback — " + solName;
            this.Size = new Size(1280, 820);
            this.MinimumSize = new Size(1020, 660);
            this.StartPosition = FormStartPosition.CenterParent;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            this.BackColor = Color.FromArgb(248, 249, 250);

            // 1. Top Header Bar
            var pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 54,
                BackColor = Color.White,
                Padding = new Padding(14, 10, 14, 10)
            };

            var lblTitle = new Label
            {
                Text = "🕒 Solution Version Control & Rollback Timeline",
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42),
                AutoSize = true,
                Location = new Point(14, 14)
            };

            var lblFilter = new Label
            {
                Text = "Filter by Table:",
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(71, 85, 105),
                AutoSize = true,
                Location = new Point(420, 17)
            };

            _cmbTableFilter = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 240,
                Location = new Point(520, 13),
                Font = new Font("Segoe UI", 9F)
            };
            _cmbTableFilter.SelectedIndexChanged += (s, e) => LoadCommitsList();

            _btnCreateCheckpoint = new Button
            {
                Text = "📸 Save Manual Checkpoint Now",
                Width = 225,
                Height = 32,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(this.ClientSize.Width - 245, 11),
                BackColor = Color.FromArgb(16, 124, 65),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnCreateCheckpoint.FlatAppearance.BorderSize = 0;
            _btnCreateCheckpoint.Click += BtnCreateCheckpoint_Click;

            pnlHeader.Controls.Add(lblTitle);
            pnlHeader.Controls.Add(lblFilter);
            pnlHeader.Controls.Add(_cmbTableFilter);
            pnlHeader.Controls.Add(_btnCreateCheckpoint);

            // 2. Bottom Action Bar (Restore BEFORE / Restore AFTER / Close)
            var pnlFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 58,
                BackColor = Color.White,
                Padding = new Padding(14, 10, 14, 10)
            };

            _lblStatus = new Label
            {
                Text = "Select any commit on the left to inspect its exact Before & After states or roll back live to Dataverse.",
                AutoSize = false,
                Width = 520,
                Height = 36,
                Location = new Point(14, 11),
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 9F, FontStyle.Italic),
                ForeColor = Color.FromArgb(71, 85, 105)
            };

            _btnRestoreBefore = new Button
            {
                Text = "⏪ Undo Commit (Restore 'BEFORE' State)",
                Width = 275,
                Height = 36,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Location = new Point(this.ClientSize.Width - 675, 11),
                BackColor = Color.FromArgb(196, 81, 0),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnRestoreBefore.FlatAppearance.BorderSize = 0;
            _btnRestoreBefore.Click += (s, e) => ExecuteRollback(true);

            _btnRestoreAfter = new Button
            {
                Text = "🎯 Checkout 'AFTER' State of Commit",
                Width = 265,
                Height = 36,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Location = new Point(this.ClientSize.Width - 390, 11),
                BackColor = Color.FromArgb(0, 120, 212),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Enabled = false
            };
            _btnRestoreAfter.FlatAppearance.BorderSize = 0;
            _btnRestoreAfter.Click += (s, e) => ExecuteRollback(false);

            var btnClose = new Button
            {
                Text = "Close",
                Width = 100,
                Height = 36,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Location = new Point(this.ClientSize.Width - 115, 11),
                BackColor = Color.FromArgb(226, 232, 240),
                ForeColor = Color.FromArgb(30, 41, 59),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                DialogResult = DialogResult.Cancel
            };
            btnClose.FlatAppearance.BorderSize = 0;

            pnlFooter.Controls.Add(_lblStatus);
            pnlFooter.Controls.Add(_btnRestoreBefore);
            pnlFooter.Controls.Add(_btnRestoreAfter);
            pnlFooter.Controls.Add(btnClose);

            // 3. Main SplitContainer (Left: Commits List | Right: Before/After Diff Tabs)
            var splitMain = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterDistance = 430,
                BackColor = Color.FromArgb(226, 232, 240),
                SplitterWidth = 5
            };

            // Left Pane: Commit Timeline
            var gbCommits = new GroupBox
            {
                Text = "📜 Commit History Timeline (Newest First)",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Padding = new Padding(8)
            };

            _lvCommits = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                MultiSelect = false,
                HideSelection = false,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular)
            };
            _lvCommits.Columns.Add("Commit", 72);
            _lvCommits.Columns.Add("Timestamp", 118);
            _lvCommits.Columns.Add("Operation", 115);
            _lvCommits.Columns.Add("Table", 110);
            _lvCommits.Columns.Add("Prompt / Summary", 260);
            _lvCommits.SelectedIndexChanged += LvCommits_SelectedIndexChanged;

            gbCommits.Controls.Add(_lvCommits);
            splitMain.Panel1.Controls.Add(gbCommits);

            // Right Pane: Commit Details + Multi-Tab Before/After Inspector
            var pnlRight = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4) };

            _lblCommitHeader = new Label
            {
                Dock = DockStyle.Top,
                Height = 52,
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = Color.FromArgb(15, 23, 42),
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Padding = new Padding(10, 6, 10, 6),
                Text = "Select a commit from the timeline to view its Before & After states."
            };

            var tcDiff = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular)
            };

            // Tab 1: Unified Git Diff
            var tabUnified = new TabPage("🔀 Git Unified Diff (- Before / + After)");
            _rtbUnifiedDiff = CreateReadOnlyCodeBox();
            tabUnified.Controls.Add(_rtbUnifiedDiff);

            // Tab 2: Side-by-Side Architecture (Form Layout, Views, Business Rules, Attributes)
            var tabSideBySide = new TabPage("📐 Side-by-Side Architecture (Before vs After)");
            tabSideBySide.Controls.Add(CreateSideBySidePanel(out _rtbBeforeSummary, out _rtbAfterSummary));

            // Tab 3: Raw Dataverse Form XML (Before vs After)
            var tabFormXml = new TabPage("📄 Raw Form XML (systemform.formxml)");
            tabFormXml.Controls.Add(CreateSideBySidePanel(out _rtbBeforeFormXml, out _rtbAfterFormXml));

            // Tab 4: Public Views LayoutXML & FetchXML (Before vs After)
            var tabViews = new TabPage("👁️ Views XML (layoutxml & fetchxml)");
            tabViews.Controls.Add(CreateSideBySidePanel(out _rtbBeforeViews, out _rtbAfterViews));

            // Tab 5: Business Rules & JavaScript WebResources (Before vs After)
            var tabScripts = new TabPage("⚡ Business Rules & JavaScript");
            tabScripts.Controls.Add(CreateSideBySidePanel(out _rtbBeforeScripts, out _rtbAfterScripts));

            tcDiff.TabPages.AddRange(new[] { tabUnified, tabSideBySide, tabFormXml, tabViews, tabScripts });

            pnlRight.Controls.Add(tcDiff);
            pnlRight.Controls.Add(_lblCommitHeader);
            splitMain.Panel2.Controls.Add(pnlRight);

            this.Controls.Add(splitMain);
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
                Font = new Font("Consolas", 9.5F, FontStyle.Regular),
                ScrollBars = RichTextBoxScrollBars.Both
            };
        }

        private static Control CreateSideBySidePanel(out RichTextBox rtbBefore, out RichTextBox rtbAfter)
        {
            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterDistance = 380,
                SplitterWidth = 5
            };

            var gbBefore = new GroupBox
            {
                Text = "⏪ BEFORE (State Prior to Commit)",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(180, 40, 40)
            };
            rtbBefore = CreateReadOnlyCodeBox();
            gbBefore.Controls.Add(rtbBefore);

            var gbAfter = new GroupBox
            {
                Text = "🎯 AFTER (State Resulting from Commit)",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(16, 124, 65)
            };
            rtbAfter = CreateReadOnlyCodeBox();
            gbAfter.Controls.Add(rtbAfter);

            split.Panel1.Controls.Add(gbBefore);
            split.Panel2.Controls.Add(gbAfter);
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
                    if (_focusedTable != null && string.Equals(t.SchemaName, _focusedTable.SchemaName, StringComparison.OrdinalIgnoreCase))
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

        private void LoadCommitsList()
        {
            string solKey = (_currentPlan != null && _currentPlan.Solution != null && !string.IsNullOrWhiteSpace(_currentPlan.Solution.UniqueName))
                ? _currentPlan.Solution.UniqueName
                : "DefaultSolution";

            string tableFilter = GetSelectedTableFilterLogical();
            _displayedCommits = SolutionHistoryService.GetCommits(solKey, tableFilter);

            _lvCommits.Items.Clear();
            foreach (var c in _displayedCommits)
            {
                string localTime = c.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                string tableStr = !string.IsNullOrWhiteSpace(c.TargetTableDisplayName) ? c.TargetTableDisplayName : c.TargetTableLogicalName;
                var item = new ListViewItem(new[]
                {
                    c.CommitId,
                    localTime,
                    c.OperationType,
                    tableStr,
                    c.UserPrompt
                });
                item.Tag = c;

                if (c.OperationType != null && c.OperationType.IndexOf("Rollback", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    item.ForeColor = Color.FromArgb(180, 70, 0);
                    item.Font = new Font(_lvCommits.Font, FontStyle.Bold);
                }
                else if (c.OperationType != null && (c.OperationType.IndexOf("Baseline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                     c.OperationType.IndexOf("Checkpoint", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    item.ForeColor = Color.FromArgb(16, 124, 65);
                }
                else
                {
                    item.ForeColor = Color.FromArgb(0, 90, 158);
                }

                _lvCommits.Items.Add(item);
            }

            if (_lvCommits.Items.Count > 0)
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
            _lblCommitHeader.Text = "No commits recorded yet for this selection. Click '📸 Save Manual Checkpoint Now' or run an AI Copilot modification.";
            _rtbUnifiedDiff.Clear();
            _rtbBeforeSummary.Clear();
            _rtbAfterSummary.Clear();
            _rtbBeforeFormXml.Clear();
            _rtbAfterFormXml.Clear();
            _rtbBeforeViews.Clear();
            _rtbAfterViews.Clear();
            _rtbBeforeScripts.Clear();
            _rtbAfterScripts.Clear();
            _btnRestoreBefore.Enabled = false;
            _btnRestoreAfter.Enabled = false;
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

            _btnRestoreBefore.Enabled = (commit.BeforeState != null);
            _btnRestoreAfter.Enabled = (commit.AfterState != null);

            _lblCommitHeader.Text = string.Format("Commit [{0}] — {1} on '{2}' ({3})\nPrompt: \"{4}\"",
                commit.CommitId,
                commit.OperationType,
                !string.IsNullOrWhiteSpace(commit.TargetTableDisplayName) ? commit.TargetTableDisplayName : commit.TargetTableLogicalName,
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

            AppendColoredLine(_rtbUnifiedDiff, string.Format("commit {0} ({1})", commit.CommitId, commit.OperationType), Color.FromArgb(180, 83, 9), FontStyle.Bold);
            AppendColoredLine(_rtbUnifiedDiff, string.Format("Date:   {0}", commit.TimestampUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")), Color.FromArgb(71, 85, 105), FontStyle.Regular);
            AppendColoredLine(_rtbUnifiedDiff, string.Format("Table:  {0} ({1})", commit.TargetTableDisplayName, commit.TargetTableLogicalName), Color.FromArgb(71, 85, 105), FontStyle.Regular);
            AppendColoredLine(_rtbUnifiedDiff, string.Format("Prompt: {0}\n", commit.UserPrompt), Color.FromArgb(15, 23, 42), FontStyle.Bold);

            if (commit.ChangeDescriptions != null && commit.ChangeDescriptions.Count > 0)
            {
                AppendColoredLine(_rtbUnifiedDiff, "Planned Changes Executed:", Color.FromArgb(0, 90, 158), FontStyle.Bold);
                foreach (var chg in commit.ChangeDescriptions)
                {
                    AppendColoredLine(_rtbUnifiedDiff, "  • " + chg, Color.FromArgb(30, 41, 59), FontStyle.Regular);
                }
                AppendColoredLine(_rtbUnifiedDiff, "", Color.Black, FontStyle.Regular);
            }

            AppendColoredLine(_rtbUnifiedDiff, "--- a/" + (commit.TargetTableLogicalName ?? "table") + " (BEFORE)", Color.FromArgb(185, 28, 28), FontStyle.Bold);
            AppendColoredLine(_rtbUnifiedDiff, "+++ b/" + (commit.TargetTableLogicalName ?? "table") + " (AFTER)", Color.FromArgb(21, 128, 61), FontStyle.Bold);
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
            if (_currentPlan == null) return;

            var targetTable = _focusedTable ?? (_currentPlan.Tables != null ? _currentPlan.Tables.FirstOrDefault() : null);
            if (targetTable == null)
            {
                MessageBox.Show("No table is available in the current solution to snapshot.", "No Table", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                this.Cursor = Cursors.WaitCursor;
                _lblStatus.Text = string.Format("Capturing live Dataverse checkpoint for '{0}'...", targetTable.DisplayName);
                _lblStatus.Refresh();

                string pfx = _currentPlan.Solution != null ? _currentPlan.Solution.PublisherPrefix : "dxc";
                var snap = SolutionHistoryService.CaptureTableSnapshot(_service, targetTable, pfx);
                string planJson = SolutionHistoryService.SerializeSolutionPlan(_currentPlan);

                var commit = SolutionHistoryService.RecordCommit(
                    _currentPlan.Solution != null ? _currentPlan.Solution.UniqueName : "DefaultSolution",
                    _currentPlan.Solution != null ? _currentPlan.Solution.DisplayName : "Default Solution",
                    targetTable.SchemaName,
                    targetTable.DisplayName,
                    "Manual Checkpoint",
                    string.Format("Manual checkpoint of '{0}' ({1})", targetTable.DisplayName, DateTime.Now.ToString("HH:mm:ss")),
                    new[] { "Captured full Form XML, Views, WebResources, Business Rules, and Attribute Metadata checkpoint" },
                    snap,
                    snap,
                    planJson,
                    planJson);

                LoadCommitsList();
                _lblStatus.Text = string.Format("✅ Saved manual checkpoint [{0}] for '{1}'.", commit.CommitId, targetTable.DisplayName);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error creating manual checkpoint:\n\n" + ex.Message, "Checkpoint Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
        }

        private void ExecuteRollback(bool restoreBeforeState)
        {
            if (_lvCommits.SelectedItems.Count == 0) return;
            var commit = _lvCommits.SelectedItems[0].Tag as SolutionHistoryCommit;
            if (commit == null) return;

            string stateLabel = restoreBeforeState ? "BEFORE (Pre-Change)" : "AFTER (Post-Change)";
            string serverNotice = _service != null
                ? "This will immediately restore the exact Form XML, Public Views (layoutxml & fetchxml), JavaScript WebResources, Business Rules, and Attribute Labels in LIVE Dataverse and publish them!"
                : "This will restore the exact Form Layout, Views, Business Rules, and Attributes in memory.";

            var confirm = MessageBox.Show(
                string.Format("Are you sure you want to roll back '{0}' to the {1} state of commit [{2}]?\n\nCommit Prompt: \"{3}\"\n\n{4}",
                    !string.IsNullOrWhiteSpace(commit.TargetTableDisplayName) ? commit.TargetTableDisplayName : commit.TargetTableLogicalName,
                    stateLabel,
                    commit.CommitId,
                    commit.UserPrompt,
                    serverNotice),
                "Confirm Rollback / State Restoration",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirm != DialogResult.Yes) return;

            try
            {
                this.Cursor = Cursors.WaitCursor;
                _btnRestoreBefore.Enabled = false;
                _btnRestoreAfter.Enabled = false;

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
                _lblStatus.Text = string.Format("✅ Successfully restored {0} state of commit [{1}]!", stateLabel, commit.CommitId);
                MessageBox.Show(
                    string.Format("Successfully restored '{0}' to the {1} state of commit [{2}]!\n\nAll Form XML, Views, Business Rules, and Labels have been restored and published.",
                        commit.TargetTableDisplayName,
                        stateLabel,
                        commit.CommitId),
                    "Rollback Complete",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "❌ Error during rollback: " + ex.Message;
                MessageBox.Show("Error restoring commit state:\n\n" + ex.Message, "Rollback Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                this.Cursor = Cursors.Default;
                _btnRestoreBefore.Enabled = true;
                _btnRestoreAfter.Enabled = true;
            }
        }
    }
}
