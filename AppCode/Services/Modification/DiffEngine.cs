using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;

namespace DataverseAI.TextToSolution.AppCode.Services.Modification
{
    public static class DiffEngine
    {
        public static ChangeSet ComputeMainFormDiff(TablePlan liveTable, MainFormDesiredStateResponse desiredState)
        {
            var changeSet = new ChangeSet
            {
                TableLogicalName = liveTable != null ? (liveTable.SchemaName ?? string.Empty) : string.Empty
            };

            if (desiredState == null) return changeSet;

            var liveLayout = (liveTable != null && liveTable.FormLayout != null) ? liveTable.FormLayout : new FormLayoutPlan();
            if (liveLayout.Tabs == null) liveLayout.Tabs = new List<FormTabPlan>();

            // 1. Process Removed Attributes (Explicit removals)
            if (desiredState.RemovedAttributes != null && desiredState.RemovedAttributes.Count > 0)
            {
                foreach (var removedField in desiredState.RemovedAttributes)
                {
                    if (string.IsNullOrWhiteSpace(removedField)) continue;
                    string rfClean = removedField.Trim();

                    // Check if field is present on form or in table attributes
                    bool existsInTable = liveTable != null && liveTable.Attributes != null &&
                        liveTable.Attributes.Any(a => string.Equals(a.SchemaName, rfClean, StringComparison.OrdinalIgnoreCase) ||
                                                      string.Equals(a.DisplayName, rfClean, StringComparison.OrdinalIgnoreCase));

                    bool existsOnForm = liveLayout.Tabs.Any(t => t.Sections != null &&
                        t.Sections.Any(s => s.Rows != null && s.Rows.Any(r => r.Any(f => string.Equals(f, rfClean, StringComparison.OrdinalIgnoreCase)))));

                    if (existsInTable || existsOnForm)
                    {
                        changeSet.Changes.Add(new PlannedChange
                        {
                            Type = ChangeType.RemoveField,
                            Scope = ModificationScope.MainForm,
                            TargetElement = rfClean,
                            Description = string.Format("Remove field '{0}' from form layout", rfClean),
                            IsDeletion = true
                        });
                    }
                }
            }

            // 2. Process New Attributes (Creation)
            if (desiredState.NewAttributes != null && desiredState.NewAttributes.Count > 0)
            {
                foreach (var newAttr in desiredState.NewAttributes)
                {
                    if (newAttr == null || string.IsNullOrWhiteSpace(newAttr.LogicalName)) continue;
                    string attrName = newAttr.LogicalName.Trim();

                    bool alreadyExists = liveTable != null && liveTable.Attributes != null &&
                        liveTable.Attributes.Any(a => string.Equals(a.SchemaName, attrName, StringComparison.OrdinalIgnoreCase));

                    if (!alreadyExists)
                    {
                        changeSet.Changes.Add(new PlannedChange
                        {
                            Type = ChangeType.CreateAttribute,
                            Scope = ModificationScope.Metadata,
                            TargetElement = attrName,
                            Description = string.Format("Create new {0} column '{1}' ({2})", 
                                !string.IsNullOrWhiteSpace(newAttr.DataType) ? newAttr.DataType : "Text",
                                !string.IsNullOrWhiteSpace(newAttr.DisplayName) ? newAttr.DisplayName : attrName,
                                attrName),
                            IsDeletion = false,
                            Metadata = newAttr
                        });
                    }
                }
            }

            // 3. Process Main Form Layout (Tabs & Sections)
            if (desiredState.MainForm != null && desiredState.MainForm.Tabs != null)
            {
                foreach (var desiredTab in desiredState.MainForm.Tabs)
                {
                    if (desiredTab == null) continue;

                    string tabId = !string.IsNullOrWhiteSpace(desiredTab.Name) ? desiredTab.Name.Trim() : "tab_general";
                    string tabDisplay = !string.IsNullOrWhiteSpace(desiredTab.DisplayName) ? desiredTab.DisplayName.Trim() : tabId;

                    var liveTab = FindMatchingTab(liveLayout, tabId, tabDisplay);
                    if (liveTab != null)
                    {
                        desiredTab.Name = liveTab.Name;
                        tabId = liveTab.Name;
                        tabDisplay = liveTab.DisplayName;
                    }
                    else
                    {
                        changeSet.Changes.Add(new PlannedChange
                        {
                            Type = ChangeType.CreateTab,
                            Scope = ModificationScope.MainForm,
                            TargetElement = tabId,
                            Description = string.Format("Add new form tab '{0}' ({1})", tabDisplay, tabId),
                            IsDeletion = false,
                            Metadata = desiredTab
                        });
                    }

                    if (desiredTab.Sections != null)
                    {
                        foreach (var desiredSec in desiredTab.Sections)
                        {
                            if (desiredSec == null) continue;

                            string secId = !string.IsNullOrWhiteSpace(desiredSec.Name) ? desiredSec.Name.Trim() : "section_general";
                            string secDisplay = !string.IsNullOrWhiteSpace(desiredSec.DisplayName) ? desiredSec.DisplayName.Trim() : secId;
                            int desiredCols = desiredSec.Columns > 0 ? desiredSec.Columns : 1;
                            if (desiredCols > 4) desiredCols = 4;

                            var liveSec = liveTab != null ? FindMatchingSection(liveTab, secId, secDisplay) : null;
                            if (liveSec == null)
                            {
                                // Also search across all tabs in case the section is currently in another tab
                                liveSec = FindMatchingSectionAcrossTabs(liveLayout, secId, secDisplay);
                            }

                            if (liveSec == null)
                            {
                                // New Section
                                changeSet.Changes.Add(new PlannedChange
                                {
                                    Type = ChangeType.CreateSection,
                                    Scope = ModificationScope.MainForm,
                                    TargetElement = secId,
                                    TargetSection = secId,
                                    Description = string.Format("Add new section '{0}' with {1} column(s) in tab '{2}'", 
                                        secDisplay, desiredCols, tabDisplay),
                                    IsDeletion = false,
                                    Metadata = desiredSec
                                });

                                // Add rows for this new section
                                if (desiredSec.Rows != null)
                                {
                                    for (int rIdx = 0; rIdx < desiredSec.Rows.Count; rIdx++)
                                    {
                                        var row = desiredSec.Rows[rIdx];
                                        if (row == null || row.Count == 0) continue;

                                        string desc = row.Count > 1
                                            ? string.Format("Place {0} fields side-by-side in row {1} of section '{2}': [{3}]",
                                                row.Count, rIdx + 1, secDisplay, string.Join(", ", row))
                                            : string.Format("Place field '{0}' in row {1} of section '{2}'",
                                                row[0], rIdx + 1, secDisplay);

                                        changeSet.Changes.Add(new PlannedChange
                                        {
                                            Type = row.Count > 1 ? ChangeType.PlaceRow : ChangeType.MoveField,
                                            Scope = ModificationScope.MainForm,
                                            TargetElement = string.Join(", ", row),
                                            TargetSection = secId,
                                            Description = desc,
                                            IsDeletion = false,
                                            Metadata = row
                                        });
                                    }
                                }

                                // Add subgrids for new section
                                if (desiredSec.Subgrids != null)
                                {
                                    foreach (var sg in desiredSec.Subgrids)
                                    {
                                        if (sg == null) continue;
                                        changeSet.Changes.Add(new PlannedChange
                                        {
                                            Type = ChangeType.CreateSubgrid,
                                            Scope = ModificationScope.MainForm,
                                            TargetElement = sg.Name,
                                            TargetSection = secId,
                                            Description = string.Format("Add subgrid '{0}' in section '{1}' for entity '{2}' (relationship: {3})",
                                                !string.IsNullOrWhiteSpace(sg.Label) ? sg.Label : sg.Name,
                                                desiredSec.Name,
                                                sg.TargetEntity,
                                                sg.RelationshipName),
                                            IsDeletion = false,
                                            Metadata = sg
                                        });
                                    }
                                }
                            }
                            else
                            {
                                // Existing Section: synchronize to live section's actual internal name and display name
                                desiredSec.Name = liveSec.Name;
                                secId = liveSec.Name;
                                secDisplay = liveSec.DisplayName;

                                if (desiredCols != liveSec.Columns)
                                {
                                    changeSet.Changes.Add(new PlannedChange
                                    {
                                        Type = ChangeType.UpdateSectionColumns,
                                        Scope = ModificationScope.MainForm,
                                        TargetElement = liveSec.Name,
                                        TargetSection = liveSec.Name,
                                        Description = string.Format("Update section '{0}' column layout from {1} to {2}",
                                            liveSec.DisplayName, liveSec.Columns, desiredCols),
                                        IsDeletion = false,
                                        Metadata = desiredCols
                                    });
                                }

                                // Compare rows
                                if (desiredSec.Rows != null)
                                {
                                    for (int rIdx = 0; rIdx < desiredSec.Rows.Count; rIdx++)
                                    {
                                        var desiredRow = desiredSec.Rows[rIdx];
                                        if (desiredRow == null || desiredRow.Count == 0) continue;

                                        // Check if live section already has this exact row at this index
                                        bool isExactMatch = false;
                                        if (liveSec.Rows != null && rIdx < liveSec.Rows.Count)
                                        {
                                            var liveRow = liveSec.Rows[rIdx];
                                            if (liveRow != null && liveRow.Count == desiredRow.Count)
                                            {
                                                isExactMatch = true;
                                                for (int c = 0; c < desiredRow.Count; c++)
                                                {
                                                    if (!string.Equals(liveRow[c].Trim(), desiredRow[c].Trim(), StringComparison.OrdinalIgnoreCase))
                                                    {
                                                        isExactMatch = false;
                                                        break;
                                                    }
                                                }
                                            }
                                        }

                                        if (!isExactMatch)
                                        {
                                            string desc = desiredRow.Count > 1
                                                ? string.Format("Place {0} fields side-by-side in row {1} of section '{2}': [{3}]",
                                                    desiredRow.Count, rIdx + 1, liveSec.DisplayName, string.Join(", ", desiredRow))
                                                : string.Format("Move field '{0}' to row {1} in section '{2}'",
                                                    desiredRow[0], rIdx + 1, liveSec.DisplayName);

                                            changeSet.Changes.Add(new PlannedChange
                                            {
                                                Type = desiredRow.Count > 1 ? ChangeType.PlaceRow : ChangeType.MoveField,
                                                Scope = ModificationScope.MainForm,
                                                TargetElement = string.Join(", ", desiredRow),
                                                TargetSection = liveSec.Name,
                                                Description = desc,
                                                IsDeletion = false,
                                                Metadata = desiredRow
                                            });
                                        }
                                    }
                                }

                                // Compare subgrids
                                if (desiredSec.Subgrids != null)
                                {
                                    foreach (var sg in desiredSec.Subgrids)
                                    {
                                        if (sg == null) continue;
                                        string sgName = (sg.Name ?? "").Trim();
                                        string tgt = (sg.TargetEntity ?? "").Trim();

                                        bool subgridExists = liveSec.Subgrids != null && liveSec.Subgrids.Any(s =>
                                            (!string.IsNullOrEmpty(sgName) && string.Equals(s.Name, sgName, StringComparison.OrdinalIgnoreCase)) ||
                                            (!string.IsNullOrEmpty(tgt) && string.Equals(s.TargetEntity, tgt, StringComparison.OrdinalIgnoreCase)));

                                        if (!subgridExists)
                                        {
                                            changeSet.Changes.Add(new PlannedChange
                                            {
                                                Type = ChangeType.CreateSubgrid,
                                                Scope = ModificationScope.MainForm,
                                                TargetElement = sg.Name,
                                                TargetSection = liveSec.Name,
                                                Description = string.Format("Add subgrid '{0}' in section '{1}' for entity '{2}' (relationship: {3})",
                                                    !string.IsNullOrWhiteSpace(sg.Label) ? sg.Label : sg.Name,
                                                    liveSec.Name,
                                                    sg.TargetEntity,
                                                    sg.RelationshipName),
                                                IsDeletion = false,
                                                Metadata = sg
                                            });
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            return changeSet;
        }

        public static string NormalizeForMatching(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            string normalized = input.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (char c in normalized)
            {
                var category = CharUnicodeInfo.GetUnicodeCategory(c);
                if (category != UnicodeCategory.NonSpacingMark)
                {
                    if (char.IsLetterOrDigit(c))
                        sb.Append(char.ToLowerInvariant(c));
                }
            }
            return sb.ToString();
        }

        private static FormTabPlan FindMatchingTab(FormLayoutPlan layout, string name, string displayName)
        {
            if (layout == null || layout.Tabs == null || layout.Tabs.Count == 0) return null;

            string cleanName = (name ?? string.Empty).Trim();
            string cleanDisplay = (displayName ?? string.Empty).Trim();
            string normName = NormalizeForMatching(cleanName);
            string normDisplay = NormalizeForMatching(cleanDisplay);

            // 1. Exact match by Name
            if (!string.IsNullOrEmpty(cleanName))
            {
                var match = layout.Tabs.FirstOrDefault(t => string.Equals(t.Name, cleanName, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }

            // 2. Exact match by DisplayName
            if (!string.IsNullOrEmpty(cleanDisplay))
            {
                var match = layout.Tabs.FirstOrDefault(t => string.Equals(t.DisplayName, cleanDisplay, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }

            // 3. Normalized match (diacritics/case/punctuation stripped)
            foreach (var t in layout.Tabs)
            {
                string tNormName = NormalizeForMatching(t.Name);
                string tNormDisplay = NormalizeForMatching(t.DisplayName);

                if (!string.IsNullOrEmpty(normName) && (tNormName == normName || tNormDisplay == normName))
                    return t;
                if (!string.IsNullOrEmpty(normDisplay) && (tNormName == normDisplay || tNormDisplay == normDisplay))
                    return t;
            }

            // 4. Substring containment match (e.g. "tab_general" vs "general")
            foreach (var t in layout.Tabs)
            {
                string tNormName = NormalizeForMatching(t.Name);
                string tNormDisplay = NormalizeForMatching(t.DisplayName);

                if (!string.IsNullOrEmpty(normName) && normName.Length >= 4 &&
                    (tNormName.Contains(normName) || normName.Contains(tNormName)))
                    return t;

                if (!string.IsNullOrEmpty(normDisplay) && normDisplay.Length >= 4 &&
                    (tNormDisplay.Contains(normDisplay) || normDisplay.Contains(tNormDisplay)))
                    return t;
            }

            // 5. Single tab fallback: if there is only 1 tab in the entire layout, and desired tab has common default name
            if (layout.Tabs.Count == 1)
            {
                if (string.IsNullOrEmpty(normName) || normName == "general" || normName == "main" || normName == "tabgeneral" ||
                    string.IsNullOrEmpty(normDisplay) || normDisplay == "general" || normDisplay == "main")
                {
                    return layout.Tabs[0];
                }
            }

            return null;
        }

        private static FormSectionPlan FindMatchingSection(FormTabPlan tab, string name, string displayName)
        {
            if (tab == null || tab.Sections == null || tab.Sections.Count == 0) return null;

            string cleanName = (name ?? string.Empty).Trim();
            string cleanDisplay = (displayName ?? string.Empty).Trim();
            string normName = NormalizeForMatching(cleanName);
            string normDisplay = NormalizeForMatching(cleanDisplay);

            // 1. Exact match by Name
            if (!string.IsNullOrEmpty(cleanName))
            {
                var match = tab.Sections.FirstOrDefault(s => string.Equals(s.Name, cleanName, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }

            // 2. Exact match by DisplayName
            if (!string.IsNullOrEmpty(cleanDisplay))
            {
                var match = tab.Sections.FirstOrDefault(s => string.Equals(s.DisplayName, cleanDisplay, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }

            // 3. Normalized match (diacritics/case/punctuation stripped)
            foreach (var s in tab.Sections)
            {
                string sNormName = NormalizeForMatching(s.Name);
                string sNormDisplay = NormalizeForMatching(s.DisplayName);

                if (!string.IsNullOrEmpty(normName) && (sNormName == normName || sNormDisplay == normName))
                    return s;
                if (!string.IsNullOrEmpty(normDisplay) && (sNormName == normDisplay || sNormDisplay == normDisplay))
                    return s;
            }

            // 4. Substring containment match (e.g. "sec_gestion" vs "gestion")
            foreach (var s in tab.Sections)
            {
                string sNormName = NormalizeForMatching(s.Name);
                string sNormDisplay = NormalizeForMatching(s.DisplayName);

                if (!string.IsNullOrEmpty(normName) && normName.Length >= 4 &&
                    (sNormName.Contains(normName) || normName.Contains(sNormName)))
                    return s;

                if (!string.IsNullOrEmpty(normDisplay) && normDisplay.Length >= 4 &&
                    (sNormDisplay.Contains(normDisplay) || normDisplay.Contains(sNormDisplay)))
                    return s;
            }

            return null;
        }

        private static FormSectionPlan FindMatchingSectionAcrossTabs(FormLayoutPlan layout, string name, string displayName)
        {
            if (layout == null || layout.Tabs == null) return null;
            foreach (var tab in layout.Tabs)
            {
                var sec = FindMatchingSection(tab, name, displayName);
                if (sec != null) return sec;
            }
            return null;
        }
    }
}
