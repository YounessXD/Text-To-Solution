using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using DataverseAI.TextToSolution.AppCode.Models.Modification;

namespace DataverseAI.TextToSolution.Forms
{
    public class DiffPreviewDialog : Form
    {
        private readonly ChangeSet _changeSet;
        private readonly List<string> _clarifications;
        private ListView _lvChanges;
        private Button _btnConfirm;
        private Button _btnCancel;

        public DiffPreviewDialog(ChangeSet changeSet, List<string> clarifications = null)
        {
            _changeSet = changeSet ?? new ChangeSet();
            _clarifications = clarifications ?? new List<string>();
            InitializeComponent();
            PopulateChanges();
        }

        private void InitializeComponent()
        {
            this.Text = "🔍 AI Assistant — Review Planned Changes";
            this.Size = new Size(820, 580);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.Sizable;
            this.MinimizeBox = false;
            this.MaximizeBox = true;
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            this.BackColor = Color.White;

            // 1. Top Header Panel
            var pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 65,
                Padding = new Padding(16, 12, 16, 8),
                BackColor = Color.FromArgb(243, 246, 249)
            };

            var lblTitle = new Label
            {
                Text = string.Format("Target Table: {0} — {1} Planned Change(s)",
                    string.IsNullOrWhiteSpace(_changeSet.TableLogicalName) ? "(Unknown Table)" : _changeSet.TableLogicalName,
                    _changeSet.Count),
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 90, 158),
                Dock = DockStyle.Top,
                Height = 24
            };

            var lblSubtitle = new Label
            {
                Text = "Review the planned modifications before they are applied. Deletions and structural changes are highlighted below.",
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                ForeColor = Color.FromArgb(90, 90, 90),
                Dock = DockStyle.Bottom,
                Height = 20
            };

            pnlHeader.Controls.Add(lblSubtitle);
            pnlHeader.Controls.Add(lblTitle);

            // Container for Warnings / Clarifications
            var pnlNotices = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                Padding = new Padding(16, 4, 16, 4),
                BackColor = Color.White
            };

            if (_clarifications.Count > 0)
            {
                var lblClarify = new Label
                {
                    Text = "💡 AI Clarifications: " + string.Join(" | ", _clarifications),
                    Dock = DockStyle.Top,
                    Height = 28,
                    BackColor = Color.FromArgb(255, 244, 206),
                    ForeColor = Color.FromArgb(125, 95, 0),
                    Padding = new Padding(8, 4, 8, 4),
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Regular)
                };
                pnlNotices.Controls.Add(lblClarify);
            }

            if (_changeSet.HasDeletions)
            {
                var lblWarning = new Label
                {
                    Text = "⚠️ WARNING: Deletion operations detected! Components or fields listed in red will be permanently removed.",
                    Dock = DockStyle.Top,
                    Height = 28,
                    BackColor = Color.FromArgb(253, 231, 233),
                    ForeColor = Color.FromArgb(209, 52, 56),
                    Padding = new Padding(8, 4, 8, 4),
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Bold)
                };
                pnlNotices.Controls.Add(lblWarning);
            }

            // 2. Middle ListView for Changes
            _lvChanges = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                BorderStyle = BorderStyle.FixedSingle
            };

            _lvChanges.Columns.Add("Scope", 100, HorizontalAlignment.Left);
            _lvChanges.Columns.Add("Action", 120, HorizontalAlignment.Left);
            _lvChanges.Columns.Add("Target Element", 160, HorizontalAlignment.Left);
            _lvChanges.Columns.Add("Description", 400, HorizontalAlignment.Left);

            // 3. Bottom Button Panel
            var pnlBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                Padding = new Padding(16, 10, 16, 10),
                BackColor = Color.FromArgb(248, 249, 250)
            };

            _btnConfirm = new Button
            {
                Text = "🚀 Confirm & Deploy to Dataverse",
                UseMnemonic = false,
                DialogResult = DialogResult.OK,
                Width = 230,
                Dock = DockStyle.Right,
                BackColor = Color.FromArgb(16, 124, 65),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Cursor = Cursors.Hand,
                FlatStyle = FlatStyle.Flat
            };

            _btnCancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Width = 100,
                Dock = DockStyle.Right,
                Font = new Font("Segoe UI", 9F, FontStyle.Regular),
                Cursor = Cursors.Hand
            };

            var spacer = new Panel { Dock = DockStyle.Right, Width = 10 };
            pnlBottom.Controls.Add(_btnConfirm);
            pnlBottom.Controls.Add(spacer);
            pnlBottom.Controls.Add(_btnCancel);

            this.Controls.Add(_lvChanges);
            if (pnlNotices.Controls.Count > 0)
            {
                this.Controls.Add(pnlNotices);
            }
            this.Controls.Add(pnlHeader);
            this.Controls.Add(pnlBottom);
        }

        private void PopulateChanges()
        {
            _lvChanges.Items.Clear();

            if (_changeSet.Changes == null || _changeSet.Changes.Count == 0)
            {
                var emptyItem = new ListViewItem(new[] { "None", "No-Op", "-", "No changes detected. Form layout already matches desired state." });
                emptyItem.ForeColor = Color.Gray;
                _lvChanges.Items.Add(emptyItem);
                _btnConfirm.Enabled = false;
                return;
            }

            foreach (var chg in _changeSet.Changes)
            {
                if (chg == null) continue;
                string scopeStr = chg.Scope == ModificationScope.BusinessRules ? "Business Rule" : chg.Scope.ToString();
                string actionStr = chg.Type.ToString();
                string target = chg.TargetElement ?? "-";
                string desc = chg.Description ?? "";

                var item = new ListViewItem(new[] { scopeStr, actionStr, target, desc });

                if (chg.Type == ChangeType.RecreateAttribute)
                {
                    item.ForeColor = Color.FromArgb(196, 81, 0); // Deep Amber/Orange for Drop & Recreate Type Conversion
                    item.Font = new Font(_lvChanges.Font, FontStyle.Bold);
                }
                else if (chg.IsDeletion)
                {
                    item.ForeColor = Color.FromArgb(209, 52, 56); // Red
                    item.Font = new Font(_lvChanges.Font, FontStyle.Bold);
                }
                else if (chg.Scope == ModificationScope.BusinessRules)
                {
                    item.ForeColor = Color.FromArgb(111, 66, 193); // Purple for Native Dataverse Business Rules (Règle métier)
                    item.Font = new Font(_lvChanges.Font, FontStyle.Bold);
                }
                else if (chg.Type == ChangeType.CreateSection || chg.Type == ChangeType.CreateTab ||
                         chg.Type == ChangeType.CreateSubgrid || chg.Type == ChangeType.CreateAttribute ||
                         chg.Type == ChangeType.CreateTable || chg.Type == ChangeType.CreateLookupRelationship ||
                         chg.Type == ChangeType.CreateHtmlDashboard || chg.Type == ChangeType.SeedSampleRecords)
                {
                    item.ForeColor = Color.FromArgb(16, 124, 65); // Green
                }
                else
                {
                    item.ForeColor = Color.FromArgb(0, 90, 158); // Blue
                }

                _lvChanges.Items.Add(item);
            }
        }
    }
}
