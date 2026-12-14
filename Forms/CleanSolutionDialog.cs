using System;
using System.Drawing;
using System.Windows.Forms;

namespace DataverseAI.TextToSolution.Forms
{
    public class CleanSolutionDialog : Form
    {
        private TextBox _txtSolutionUniqueName;
        private TextBox _txtPrefix;
        private Button _btnClean;
        private Button _btnCancel;

        public string SolutionUniqueName { get; private set; }
        public string PublisherPrefix { get; private set; }

        public CleanSolutionDialog(string initialSolutionUniqueName, string initialPublisherPrefix)
        {
            SolutionUniqueName = !string.IsNullOrWhiteSpace(initialSolutionUniqueName) ? initialSolutionUniqueName : "MyCustomSolution";
            PublisherPrefix = !string.IsNullOrWhiteSpace(initialPublisherPrefix) ? initialPublisherPrefix : "ai";
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            this.Text = "🗑️ Clean / Wipe Solution & Components";
            this.Size = new Size(580, 520);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            this.BackColor = Color.White;

            var mainPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                ColumnCount = 1,
                RowCount = 4,
                AutoScroll = true
            };
            mainPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 75F));
            mainPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 90F));
            mainPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            mainPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 45F));

            // 1. Header Alert Panel
            var pnlHeader = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(253, 243, 242), // Light danger red
                Padding = new Padding(10),
                Margin = new Padding(0, 0, 0, 10)
            };
            var lblTitle = new Label
            {
                Text = "⚠️ Wipe Solution and Generated Components",
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                ForeColor = Color.FromArgb(180, 0, 0),
                Dock = DockStyle.Top,
                Height = 22
            };
            var lblDesc = new Label
            {
                Text = "This will completely wipe an unmanaged solution and its generated components from Dataverse in the required 6-step dependency order without dependency errors.",
                Font = new Font("Segoe UI", 8.75F),
                ForeColor = Color.FromArgb(100, 30, 30),
                Dock = DockStyle.Fill
            };
            pnlHeader.Controls.Add(lblDesc);
            pnlHeader.Controls.Add(lblTitle);

            // 2. Input Fields Panel
            var gbInputs = new GroupBox
            {
                Text = " Target Solution & Prefix ",
                Dock = DockStyle.Fill,
                Padding = new Padding(10),
                Margin = new Padding(0, 0, 0, 10)
            };
            var layoutInputs = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            layoutInputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65F));
            layoutInputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));

            _txtSolutionUniqueName = new TextBox { Text = SolutionUniqueName, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5F) };
            _txtPrefix = new TextBox { Text = PublisherPrefix, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9.5F) };

            layoutInputs.Controls.Add(new Label { Text = "Solution Unique Name (e.g. MyCustomSolution):", AutoSize = true }, 0, 0);
            layoutInputs.Controls.Add(new Label { Text = "Publisher Prefix (e.g. ai):", AutoSize = true }, 1, 0);
            layoutInputs.Controls.Add(_txtSolutionUniqueName, 0, 1);
            layoutInputs.Controls.Add(_txtPrefix, 1, 1);
            gbInputs.Controls.Add(layoutInputs);

            // 3. 6-Step Sequence Summary Box
            var gbSteps = new GroupBox
            {
                Text = " 6-Step Deletion Execution Order ",
                Dock = DockStyle.Fill,
                Padding = new Padding(10),
                Margin = new Padding(0, 0, 0, 10)
            };
            var rtbSteps = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(250, 250, 250),
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 9F)
            };
            rtbSteps.Text =
                "1. Clean SiteMap (sitemap):\n" +
                "   Remove all <SubArea> referencing prefix entities and clean empty Groups/Areas.\n\n" +
                "2. Clean Standard Tables (account, contact, lead, appointment, systemuser, territory):\n" +
                "   • Strip <Library> and <event> handlers from Main Forms to unlock WebResources.\n" +
                "   • Delete custom 1:N and N:N relationships involving prefix.\n" +
                "   • Delete custom prefix_* attributes.\n\n" +
                "3. Sever Custom Table Relationships:\n" +
                "   Delete all custom 1:N and N:N relationships between prefix_* tables.\n\n" +
                "4. Delete All Custom Tables:\n" +
                "   Call DeleteEntityRequest on all prefix_* custom tables (auto-deletes views & forms).\n\n" +
                "5. Delete Custom WebResources:\n" +
                "   Delete all prefix_*.js JavaScript web resources.\n\n" +
                "6. Delete Unmanaged Solution Container:\n" +
                "   Delete unmanaged solution record and publish all XML.";
            gbSteps.Controls.Add(rtbSteps);

            // 4. Buttons Panel
            var pnlButtons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(0, 4, 0, 0)
            };
            _btnCancel = new Button
            {
                Text = "Cancel",
                Width = 90,
                Height = 34,
                BackColor = Color.WhiteSmoke,
                DialogResult = DialogResult.Cancel,
                Cursor = Cursors.Hand
            };
            _btnClean = new Button
            {
                Text = "🗑️ Wipe Solution & Components",
                UseMnemonic = false,
                Width = 240,
                Height = 34,
                BackColor = Color.FromArgb(216, 59, 1), // Red / danger
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(10, 0, 0, 0)
            };
            _btnClean.Click += BtnClean_Click;

            pnlButtons.Controls.AddRange(new Control[] { _btnClean, _btnCancel });

            mainPanel.Controls.Add(pnlHeader, 0, 0);
            mainPanel.Controls.Add(gbInputs, 0, 1);
            mainPanel.Controls.Add(gbSteps, 0, 2);
            mainPanel.Controls.Add(pnlButtons, 0, 3);

            this.Controls.Add(mainPanel);
            this.AcceptButton = _btnClean;
            this.CancelButton = _btnCancel;
        }

        private void BtnClean_Click(object sender, EventArgs e)
        {
            string sol = _txtSolutionUniqueName.Text.Trim();
            string pfx = _txtPrefix.Text.Trim();

            if (string.IsNullOrWhiteSpace(sol))
            {
                MessageBox.Show("Please specify the Solution Unique Name to clean.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtSolutionUniqueName.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(pfx))
            {
                MessageBox.Show("Please specify the Publisher Prefix (e.g. ai).", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _txtPrefix.Focus();
                return;
            }

            var confirm = MessageBox.Show(
                string.Format("Are you ABSOLUTELY sure you want to permanently delete solution '{0}' and all its '{1}_*' components from Dataverse?\n\nThis action cannot be undone!", sol, pfx),
                "Permanent Deletion Confirmation",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Stop);

            if (confirm != DialogResult.Yes) return;

            SolutionUniqueName = sol;
            PublisherPrefix = pfx;
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
