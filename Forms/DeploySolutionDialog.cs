using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using DataverseAI.TextToSolution.AppCode.Models;

namespace DataverseAI.TextToSolution.Forms
{
    public class DeploySolutionDialog : Form
    {
        private readonly SolutionPlan _plan;
        private readonly bool _isExistingLiveSolution;
        private readonly string _environmentName;
        private bool _uniqueNameManuallyEdited;

        private TextBox _txtDisplayName;
        private TextBox _txtUniqueName;
        private TextBox _txtPrefix;
        private TextBox _txtVersion;
        private Label _lblPrefixPreview;

        private CheckBox _chkArrangeForm;
        private CheckBox _chkConfigureViews;
        private CheckBox _chkAddToSiteMap;
        private CheckBox _chkGenerateClientScript;

        private Button _btnDeploy;
        private Button _btnCancel;

        public string SolutionDisplayName { get; private set; }
        public string SolutionUniqueName { get; private set; }
        public string PublisherPrefix { get; private set; }
        public string SolutionVersion { get; private set; }
        public bool ArrangeFormLayout { get; private set; }
        public bool ConfigureViews { get; private set; }
        public bool AddToSiteMap { get; private set; }
        public bool GenerateClientScript { get; private set; }

        private static readonly Color ColPrimary = Color.FromArgb(0, 120, 212);
        private static readonly Color ColSuccess = Color.FromArgb(16, 124, 65);
        private static readonly Color ColBorder = Color.FromArgb(221, 226, 233);
        private static readonly Color ColMuted = Color.FromArgb(96, 104, 117);

        public DeploySolutionDialog(SolutionPlan plan, string environmentName, bool isExistingLiveSolution)
        {
            _plan = plan ?? new SolutionPlan();
            if (_plan.Solution == null) _plan.Solution = new SolutionMetadataPlan();
            _environmentName = string.IsNullOrWhiteSpace(environmentName) ? "Connected Environment" : environmentName;
            _isExistingLiveSolution = isExistingLiveSolution;

            InitializeComponent();
            LoadFromPlan();
        }

        private void InitializeComponent()
        {
            this.Text = "🚀 Review & Deploy Solution to Dataverse";
            this.Size = new Size(640, 620);
            this.MinimumSize = new Size(560, 520);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.BackColor = Color.FromArgb(245, 247, 250);

            // 1. Top Target Environment Header
            var pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = Color.White,
                Padding = new Padding(16, 12, 16, 10)
            };
            pnlHeader.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColBorder))
                    e.Graphics.DrawLine(pen, 0, pnlHeader.Height - 1, pnlHeader.Width, pnlHeader.Height - 1);
            };

            var lblTitle = new Label
            {
                Text = _isExistingLiveSolution ? "Review Delta Changes & Publish to Dataverse" : "Review Solution Identity & Deploy to Dataverse",
                UseMnemonic = false,
                Dock = DockStyle.Top,
                Height = 24,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42)
            };
            var lblEnv = new Label
            {
                Text = string.Format("Target Environment: {0}   •   Confirm solution name, prefix, and options before publishing.", _environmentName),
                UseMnemonic = false,
                Dock = DockStyle.Bottom,
                Height = 18,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
                ForeColor = ColMuted
            };
            pnlHeader.Controls.Add(lblEnv);
            pnlHeader.Controls.Add(lblTitle);

            // 2. Pinned Bottom Footer Action Bar
            var pnlFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 58,
                BackColor = Color.White,
                Padding = new Padding(16, 11, 16, 11)
            };
            pnlFooter.Paint += (s, e) =>
            {
                using (var pen = new Pen(ColBorder))
                    e.Graphics.DrawLine(pen, 0, 0, pnlFooter.Width, 0);
            };

            var flowBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent
            };

            _btnCancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Size = new Size(92, 34),
                BackColor = Color.White,
                ForeColor = Color.FromArgb(30, 41, 59),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);

            _btnDeploy = new Button
            {
                Text = "🚀 Deploy & Publish to Dataverse",
                UseMnemonic = false,
                Size = new Size(245, 34),
                BackColor = ColSuccess,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.25F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 10, 0)
            };
            _btnDeploy.FlatAppearance.BorderSize = 0;
            _btnDeploy.Click += BtnDeploy_Click;

            flowBtns.Controls.Add(_btnCancel);
            flowBtns.Controls.Add(_btnDeploy);
            pnlFooter.Controls.Add(flowBtns);

            // 3. Scrollable Content Area
            var mainPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(16, 14, 16, 10),
                BackColor = Color.FromArgb(245, 247, 250)
            };
            mainPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // Card A: Solution Identity (Name, Unique Name, Prefix, Version)
            var grpIdentity = new GroupBox
            {
                Text = " Solution Identity (Name && Publisher Prefix) ",
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42),
                Padding = new Padding(12, 10, 12, 12),
                Margin = new Padding(0, 0, 0, 12)
            };

            var gridId = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 2,
                RowCount = 5,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                BackColor = Color.White
            };
            gridId.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145F));
            gridId.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            gridId.Controls.Add(new Label { Text = "Display Name:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 0);
            _txtDisplayName = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 6) };
            _txtDisplayName.TextChanged += TxtDisplayName_TextChanged;
            gridId.Controls.Add(_txtDisplayName, 1, 0);

            gridId.Controls.Add(new Label { Text = "Unique Name:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 1);
            _txtUniqueName = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 6) };
            _txtUniqueName.KeyPress += (s, e) => { _uniqueNameManuallyEdited = true; };
            gridId.Controls.Add(_txtUniqueName, 1, 1);

            gridId.Controls.Add(new Label { Text = "Publisher Prefix:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 2);
            var pnlPrefixRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
            pnlPrefixRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            pnlPrefixRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _txtPrefix = new TextBox { Dock = DockStyle.Fill, MaxLength = 8 };
            _txtPrefix.TextChanged += (s, e) => UpdatePrefixPreview();
            _lblPrefixPreview = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = ColPrimary,
                Font = new Font("Segoe UI", 8.25F, FontStyle.Bold),
                Padding = new Padding(8, 0, 0, 0)
            };
            pnlPrefixRow.Controls.Add(_txtPrefix, 0, 0);
            pnlPrefixRow.Controls.Add(_lblPrefixPreview, 1, 0);
            gridId.Controls.Add(pnlPrefixRow, 1, 2);

            gridId.Controls.Add(new Label { Text = "Version:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 4) }, 0, 3);
            _txtVersion = new TextBox { Width = 140, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 0, 4) };
            gridId.Controls.Add(_txtVersion, 1, 3);

            var lblPrefixNote = new Label
            {
                Text = _isExistingLiveSolution
                    ? "Prefix is locked to match the existing loaded solution in Dataverse."
                    : "Tip: Changing the prefix here automatically updates all custom table and column schema names before deployment.",
                ForeColor = ColMuted,
                Font = new Font("Segoe UI", 8F, FontStyle.Italic),
                AutoSize = true,
                MaximumSize = new Size(410, 0),
                Margin = new Padding(0, 4, 0, 0)
            };
            gridId.Controls.Add(lblPrefixNote, 1, 4);

            grpIdentity.Controls.Add(gridId);
            mainPanel.Controls.Add(grpIdentity);

            // Card B: Deployment Summary
            var grpSummary = new GroupBox
            {
                Text = " Components Included in This Deployment ",
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42),
                Padding = new Padding(12, 8, 12, 10),
                Margin = new Padding(0, 0, 0, 12)
            };

            var selectedTables = _plan.Tables != null ? _plan.Tables.Where(t => t != null && t.IsSelected).ToList() : new System.Collections.Generic.List<TablePlan>();
            int colCount = selectedTables.Sum(t => t.Attributes != null ? t.Attributes.Count(a => a != null && a.IsSelected) : 0);
            int relCount = selectedTables.Sum(t => t.Relationships != null ? t.Relationships.Count(r => r != null && r.IsSelected) : 0);
            int delCount = selectedTables.Count(t => t.Action == ComponentAction.Delete)
                         + selectedTables.Sum(t => t.Attributes != null ? t.Attributes.Count(a => a != null && a.Action == ComponentAction.Delete) : 0);

            string tableList = selectedTables.Count > 0
                ? string.Join(", ", selectedTables.Take(8).Select(t => t.DisplayName ?? t.SchemaName)) + (selectedTables.Count > 8 ? string.Format(" (+{0} more)", selectedTables.Count - 8) : "")
                : "(None selected)";

            var lblSummaryText = new Label
            {
                Text = string.Format(
                    "Selected Tables ({0}): {1}\nColumns: {2}   •   Relationships: {3}   •   Deletions: {4}",
                    selectedTables.Count, tableList, colCount, relCount, delCount),
                UseMnemonic = false,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Regular),
                ForeColor = delCount > 0 ? Color.FromArgb(196, 43, 28) : Color.FromArgb(30, 41, 59),
                AutoSize = true,
                MaximumSize = new Size(550, 0),
                Dock = DockStyle.Top
            };
            grpSummary.Controls.Add(lblSummaryText);
            mainPanel.Controls.Add(grpSummary);

            // Card C: Deployment Options
            var grpOpts = new GroupBox
            {
                Text = " Deployment Automation Options ",
                Dock = DockStyle.Top,
                AutoSize = true,
                BackColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42),
                Padding = new Padding(12, 8, 12, 10)
            };

            var flowOpts = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Font = new Font("Segoe UI", 8.75F, FontStyle.Regular),
                BackColor = Color.White
            };

            _chkArrangeForm = new CheckBox { Text = "Arrange Main Forms into structured sections & subgrids", UseMnemonic = false, AutoSize = true, Margin = new Padding(0, 2, 0, 5) };
            _chkConfigureViews = new CheckBox { Text = "Configure public Entity Views with business grid columns", UseMnemonic = false, AutoSize = true, Margin = new Padding(0, 2, 0, 5) };
            _chkAddToSiteMap = new CheckBox { Text = "Add solution tables to App SiteMap navigation", UseMnemonic = false, AutoSize = true, Margin = new Padding(0, 2, 0, 5) };
            _chkGenerateClientScript = new CheckBox { Text = "Deploy JavaScript form WebResources & event handlers", UseMnemonic = false, AutoSize = true, Margin = new Padding(0, 2, 0, 2) };

            flowOpts.Controls.AddRange(new Control[] { _chkArrangeForm, _chkConfigureViews, _chkAddToSiteMap, _chkGenerateClientScript });
            grpOpts.Controls.Add(flowOpts);
            mainPanel.Controls.Add(grpOpts);

            this.AcceptButton = _btnDeploy;
            this.CancelButton = _btnCancel;
            this.Controls.Add(mainPanel);
            this.Controls.Add(pnlHeader);
            this.Controls.Add(pnlFooter);
        }

        private void LoadFromPlan()
        {
            _txtDisplayName.Text = string.IsNullOrWhiteSpace(_plan.Solution.DisplayName) ? "My Custom Solution" : _plan.Solution.DisplayName;
            _txtUniqueName.Text = string.IsNullOrWhiteSpace(_plan.Solution.UniqueName) ? SanitizeUniqueName(_txtDisplayName.Text) : _plan.Solution.UniqueName;
            _txtPrefix.Text = string.IsNullOrWhiteSpace(_plan.Solution.PublisherPrefix) ? "ai" : _plan.Solution.PublisherPrefix.Trim().ToLowerInvariant();
            _txtPrefix.ReadOnly = _isExistingLiveSolution;
            if (_isExistingLiveSolution) _txtPrefix.BackColor = Color.FromArgb(243, 244, 246);
            _txtVersion.Text = string.IsNullOrWhiteSpace(_plan.Solution.Version) ? "1.0.0.0" : _plan.Solution.Version;

            _chkArrangeForm.Checked = _plan.Solution.ArrangeFormLayout;
            _chkConfigureViews.Checked = _plan.Solution.ConfigureViews;
            _chkAddToSiteMap.Checked = _plan.Solution.AddToSiteMap;
            _chkGenerateClientScript.Checked = _plan.Solution.GenerateClientScript;

            _uniqueNameManuallyEdited = _isExistingLiveSolution;
            UpdatePrefixPreview();
        }

        private void TxtDisplayName_TextChanged(object sender, EventArgs e)
        {
            if (!_uniqueNameManuallyEdited && !_isExistingLiveSolution && _txtUniqueName != null)
            {
                _txtUniqueName.Text = SanitizeUniqueName(_txtDisplayName.Text);
            }
        }

        private void UpdatePrefixPreview()
        {
            string pfx = CleanPrefix(_txtPrefix != null ? _txtPrefix.Text : "");
            if (_lblPrefixPreview != null)
            {
                _lblPrefixPreview.Text = string.IsNullOrEmpty(pfx)
                    ? "Enter 2–8 letters (e.g. ai, acme)"
                    : string.Format("Schema prefix: {0}_*", pfx);
                _lblPrefixPreview.ForeColor = string.IsNullOrEmpty(pfx) ? Color.FromArgb(196, 43, 28) : ColPrimary;
            }
        }

        public static string SanitizeUniqueName(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName)) return "MyCustomSolution";
            string cleaned = Regex.Replace(displayName.Trim(), @"[^a-zA-Z0-9_]", "");
            if (string.IsNullOrEmpty(cleaned) || char.IsDigit(cleaned[0])) cleaned = "Sol" + cleaned;
            return cleaned;
        }

        public static string CleanPrefix(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = Regex.Replace(raw.Trim().ToLowerInvariant(), @"[^a-z0-9]", "");
            if (s.Length > 8) s = s.Substring(0, 8);
            return s;
        }

        private void BtnDeploy_Click(object sender, EventArgs e)
        {
            string disp = (_txtDisplayName.Text ?? "").Trim();
            string uniq = (_txtUniqueName.Text ?? "").Trim();
            string pfx = CleanPrefix(_txtPrefix.Text);
            string ver = (_txtVersion.Text ?? "").Trim();

            if (string.IsNullOrWhiteSpace(disp))
            {
                MessageBox.Show(this, "Please enter a Solution Display Name.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtDisplayName.Focus();
                return;
            }
            if (string.IsNullOrWhiteSpace(uniq) || !Regex.IsMatch(uniq, @"^[a-zA-Z][a-zA-Z0-9_]*$"))
            {
                MessageBox.Show(this, "Solution Unique Name must start with a letter and contain only letters, numbers, or underscores (no spaces).", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtUniqueName.Focus();
                return;
            }
            if (string.IsNullOrWhiteSpace(pfx) || pfx.Length < 2 || !char.IsLetter(pfx[0]))
            {
                MessageBox.Show(this, "Publisher Prefix must be 2–8 lowercase alphanumeric characters starting with a letter (e.g. ai, acme, corp).", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtPrefix.Focus();
                return;
            }
            if (string.IsNullOrWhiteSpace(ver)) ver = "1.0.0.0";

            SolutionDisplayName = disp;
            SolutionUniqueName = uniq;
            PublisherPrefix = pfx;
            SolutionVersion = ver;
            ArrangeFormLayout = _chkArrangeForm.Checked;
            ConfigureViews = _chkConfigureViews.Checked;
            AddToSiteMap = _chkAddToSiteMap.Checked;
            GenerateClientScript = _chkGenerateClientScript.Checked;

            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }
}
