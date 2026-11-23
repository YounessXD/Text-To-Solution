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

            // 1. Process Removed Attributes (Explicit removals from form layout)
            if (desiredState.RemovedAttributes != null && desiredState.RemovedAttributes.Count > 0)
            {
                foreach (var removedField in desiredState.RemovedAttributes)
                {
                    if (string.IsNullOrWhiteSpace(removedField)) continue;
                    string rfClean = removedField.Trim();
                    var matchedAttr = DataverseAtomicArsenal.FindAttribute(liveTable, rfClean);
                    if (matchedAttr != null) rfClean = matchedAttr.SchemaName;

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

            // Track attributes marked for permanent metadata deletion
            var deletedMetaSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (desiredState.DeletedAttributes != null)
            {
                foreach (var da in desiredState.DeletedAttributes)
                {
                    if (string.IsNullOrWhiteSpace(da)) continue;
                    var matched = DataverseAtomicArsenal.FindAttribute(liveTable, da.Trim());
                    deletedMetaSet.Add(matched != null ? matched.SchemaName : da.Trim());
                }
            }

            // 2. Process New Attributes (Creation OR Drop-and-Recreate for Type Conversion)
            var recreatedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (desiredState.NewAttributes != null && desiredState.NewAttributes.Count > 0)
            {
                foreach (var newAttr in desiredState.NewAttributes)
                {
                    if (newAttr == null || string.IsNullOrWhiteSpace(newAttr.LogicalName)) continue;
                    string attrName = newAttr.LogicalName.Trim();

                    var existingAttr = DataverseAtomicArsenal.FindAttribute(liveTable, attrName);
                    if (existingAttr == null && !string.IsNullOrWhiteSpace(newAttr.DisplayName))
                    {
                        existingAttr = DataverseAtomicArsenal.FindAttribute(liveTable, newAttr.DisplayName);
                    }

                    if (existingAttr == null)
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
                    else
                    {
                        string existingLogical = existingAttr.SchemaName;
                        newAttr.LogicalName = existingLogical;
                        bool typeChanged = !string.IsNullOrWhiteSpace(newAttr.DataType) &&
                            !string.Equals(newAttr.DataType.Trim(), existingAttr.DataType ?? "Text", StringComparison.OrdinalIgnoreCase);
                        bool explicitlyDeleted = deletedMetaSet.Contains(existingLogical);

                        if (typeChanged || explicitlyDeleted)
                        {
                            recreatedSet.Add(existingLogical);
                            string optsDesc = (newAttr.ChoiceOptions != null && newAttr.ChoiceOptions.Count > 0)
                                ? " [Options: " + string.Join(", ", newAttr.ChoiceOptions) + "]"
                                : "";
                            changeSet.Changes.Add(new PlannedChange
                            {
                                Type = ChangeType.RecreateAttribute,
                                Scope = ModificationScope.Metadata,
                                TargetElement = existingLogical,
                                Description = string.Format("Drop and recreate column '{0}' ({1}): change type from {2} to {3}{4}",
                                    !string.IsNullOrWhiteSpace(newAttr.DisplayName) ? newAttr.DisplayName : existingAttr.DisplayName,
                                    existingLogical,
                                    existingAttr.DataType ?? "Text",
                                    newAttr.DataType ?? "Text",
                                    optsDesc),
                                IsDeletion = true,
                                Metadata = newAttr
                            });
                        }
                        else if (!string.IsNullOrWhiteSpace(newAttr.DisplayName) &&
                                 !string.Equals(newAttr.DisplayName.Trim(), existingAttr.DisplayName, StringComparison.OrdinalIgnoreCase))
                        {
                            var ua = new UpdatedAttributeContract
                            {
                                LogicalName = existingLogical,
                                DisplayName = newAttr.DisplayName.Trim(),
                                IsRequired = newAttr.IsRequired
                            };
                            changeSet.Changes.Add(new PlannedChange
                            {
                                Type = ChangeType.UpdateAttribute,
                                Scope = ModificationScope.Metadata,
                                TargetElement = existingLogical,
                                Description = string.Format("Rename column '{0}' ({1}) label to '{2}' across Form, Views, and Navigation",
                                    existingAttr.DisplayName, existingLogical, ua.DisplayName),
                                IsDeletion = false,
                                Metadata = ua
                            });
                        }
                    }
                }
            }

            // Emit pure metadata deletions (attributes in DeletedAttributes that were not recreated)
            foreach (var delAttr in deletedMetaSet)
            {
                if (recreatedSet.Contains(delAttr)) continue;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveAttribute,
                    Scope = ModificationScope.Metadata,
                    TargetElement = delAttr,
                    Description = string.Format("Permanently delete column '{0}' from table metadata and form", delAttr),
                    IsDeletion = true
                });
            }

            // 2b. Process Updated Attributes (Renames, Requirement updates, Choice option additions/removals, or Type conversion)
            if (desiredState.UpdatedAttributes != null && desiredState.UpdatedAttributes.Count > 0)
            {
                foreach (var ua in desiredState.UpdatedAttributes)
                {
                    if (ua == null || (string.IsNullOrWhiteSpace(ua.LogicalName) && string.IsNullOrWhiteSpace(ua.DisplayName))) continue;
                    string lookupKey = !string.IsNullOrWhiteSpace(ua.LogicalName) ? ua.LogicalName.Trim() : ua.DisplayName.Trim();
                    var existingAttr = DataverseAtomicArsenal.FindAttribute(liveTable, lookupKey);
                    string logical = existingAttr != null ? existingAttr.SchemaName : lookupKey;
                    ua.LogicalName = logical;

                    if (recreatedSet.Contains(logical)) continue;

                    bool typeChangeRequested = !string.IsNullOrWhiteSpace(ua.NewDataType) &&
                        (existingAttr == null || !string.Equals(ua.NewDataType.Trim(), existingAttr.DataType ?? "Text", StringComparison.OrdinalIgnoreCase));

                    if (typeChangeRequested)
                    {
                        var recreatedAttr = new NewAttributeContract
                        {
                            LogicalName = logical,
                            DisplayName = !string.IsNullOrWhiteSpace(ua.DisplayName) ? ua.DisplayName.Trim() : (existingAttr != null ? existingAttr.DisplayName : logical),
                            DataType = ua.NewDataType.Trim(),
                            IsRequired = ua.IsRequired.HasValue ? ua.IsRequired.Value : (existingAttr != null && existingAttr.IsRequired),
                            ChoiceOptions = (ua.ChoiceOptions != null && ua.ChoiceOptions.Count > 0) ? ua.ChoiceOptions : (ua.AddedOptions ?? new List<string>())
                        };
                        recreatedSet.Add(logical);
                        string optsDesc = (recreatedAttr.ChoiceOptions != null && recreatedAttr.ChoiceOptions.Count > 0)
                            ? " [Options: " + string.Join(", ", recreatedAttr.ChoiceOptions) + "]"
                            : "";
                        changeSet.Changes.Add(new PlannedChange
                        {
                            Type = ChangeType.RecreateAttribute,
                            Scope = ModificationScope.Metadata,
                            TargetElement = logical,
                            Description = string.Format("Drop and recreate column '{0}' ({1}): change type from {2} to {3}{4}",
                                recreatedAttr.DisplayName,
                                logical,
                                existingAttr != null ? (existingAttr.DataType ?? "Text") : "Text",
                                recreatedAttr.DataType,
                                optsDesc),
                            IsDeletion = true,
                            Metadata = recreatedAttr
                        });
                        continue;
                    }

                    bool hasLabelOrMetaUpdate = !string.IsNullOrWhiteSpace(ua.DisplayName) ||
                                                !string.IsNullOrWhiteSpace(ua.Description) ||
                                                ua.IsRequired.HasValue ||
                                                ua.MaxLength.HasValue;

                    if (hasLabelOrMetaUpdate)
                    {
                        string oldLabel = existingAttr != null ? existingAttr.DisplayName : logical;
                        string newLabel = !string.IsNullOrWhiteSpace(ua.DisplayName) ? ua.DisplayName.Trim() : oldLabel;
                        changeSet.Changes.Add(new PlannedChange
                        {
                            Type = ChangeType.UpdateAttribute,
                            Scope = ModificationScope.Metadata,
                            TargetElement = logical,
                            Description = !string.IsNullOrWhiteSpace(ua.DisplayName)
                                ? string.Format("Rename column '{0}' ({1}) label to '{2}' across Form, Views, and Navigation (preserving options)", oldLabel, logical, newLabel)
                                : string.Format("Update metadata properties on column '{0}' ({1})", oldLabel, logical),
                            IsDeletion = false,
                            Metadata = ua
                        });
                    }

                    var optsToAdd = (ua.AddedOptions != null && ua.AddedOptions.Count > 0) ? ua.AddedOptions : ua.ChoiceOptions;
                    if (optsToAdd != null && optsToAdd.Count > 0)
                    {
                        changeSet.Changes.Add(new PlannedChange
                        {
                            Type = ChangeType.AddChoiceOptions,
                            Scope = ModificationScope.Metadata,
                            TargetElement = logical,
                            Description = string.Format("Add Choice option(s) [{0}] to column '{1}'", string.Join(", ", optsToAdd), logical),
                            IsDeletion = false,
                            Metadata = optsToAdd
                        });
                    }

                    if (ua.RemovedOptions != null && ua.RemovedOptions.Count > 0)
                    {
                        changeSet.Changes.Add(new PlannedChange
                        {
                            Type = ChangeType.RemoveChoiceOptions,
                            Scope = ModificationScope.Metadata,
                            TargetElement = logical,
                            Description = string.Format("Remove Choice option(s) [{0}] from column '{1}'", string.Join(", ", ua.RemovedOptions), logical),
                            IsDeletion = true,
                            Metadata = ua.RemovedOptions
                        });
                    }
                }
            }

            // 2c. Process AtomicOperations (50-Primitive Composable Arsenal)
            if (desiredState.AtomicOperations != null && desiredState.AtomicOperations.Count > 0)
            {
                foreach (var op in desiredState.AtomicOperations)
                {
                    if (op == null || string.IsNullOrWhiteSpace(op.Op)) continue;
                    AppendAtomicOperationChange(changeSet, liveTable, op, recreatedSet);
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

        private static void AppendAtomicOperationChange(
            ChangeSet changeSet,
            TablePlan liveTable,
            AtomicOperationContract op,
            HashSet<string> recreatedSet)
        {
            string action = (op.Op ?? string.Empty).Trim().ToLowerInvariant();
            string rawTarget = !string.IsNullOrWhiteSpace(op.Target) ? op.Target.Trim() : (!string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : op.Tab.Trim());
            var matchedAttr = DataverseAtomicArsenal.FindAttribute(liveTable, rawTarget);
            string resolvedAttr = matchedAttr != null ? matchedAttr.SchemaName : rawTarget;

            // --- DOMAIN 1: METADATA & COLUMNS ---
            if (action == "create_attribute")
            {
                var na = new NewAttributeContract
                {
                    LogicalName = resolvedAttr,
                    DisplayName = !string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName.Trim() : resolvedAttr,
                    DataType = !string.IsNullOrWhiteSpace(op.DataType) ? op.DataType.Trim() : "Text",
                    IsRequired = op.Required.HasValue && op.Required.Value,
                    ChoiceOptions = op.Options ?? new List<string>(),
                    LookupTargetEntity = op.ParentEntity
                };
                if (!changeSet.Changes.Any(c => c.Type == ChangeType.CreateAttribute && string.Equals(c.TargetElement, resolvedAttr, StringComparison.OrdinalIgnoreCase)))
                {
                    changeSet.Changes.Add(new PlannedChange
                    {
                        Type = ChangeType.CreateAttribute,
                        Scope = ModificationScope.Metadata,
                        TargetElement = resolvedAttr,
                        Description = string.Format("Create new {0} column '{1}' ({2})", na.DataType, na.DisplayName, resolvedAttr),
                        IsDeletion = false,
                        Metadata = na
                    });
                }
            }
            else if (action == "rename_attribute_label" || action == "update_attribute" ||
                     action == "update_attribute_requirement" || action == "update_string_max_length")
            {
                var ua = new UpdatedAttributeContract
                {
                    LogicalName = resolvedAttr,
                    DisplayName = op.DisplayName,
                    Description = op.Description,
                    IsRequired = op.Required,
                    MaxLength = op.MaxLength
                };
                if (!changeSet.Changes.Any(c => c.Type == ChangeType.UpdateAttribute && string.Equals(c.TargetElement, resolvedAttr, StringComparison.OrdinalIgnoreCase)))
                {
                    changeSet.Changes.Add(new PlannedChange
                    {
                        Type = ChangeType.UpdateAttribute,
                        Scope = ModificationScope.Metadata,
                        TargetElement = resolvedAttr,
                        Description = !string.IsNullOrWhiteSpace(op.DisplayName)
                            ? string.Format("Rename column '{0}' label to '{1}' across Form, Views, and Navigation (preserving options)", resolvedAttr, op.DisplayName)
                            : string.Format("Update metadata properties on column '{0}'", resolvedAttr),
                        IsDeletion = false,
                        Metadata = ua
                    });
                }
            }
            else if (action == "recreate_attribute_change_type" || action == "change_attribute_type")
            {
                if (!recreatedSet.Contains(resolvedAttr))
                {
                    recreatedSet.Add(resolvedAttr);
                    var na = new NewAttributeContract
                    {
                        LogicalName = resolvedAttr,
                        DisplayName = !string.IsNullOrWhiteSpace(op.DisplayName)
                            ? op.DisplayName.Trim()
                            : (matchedAttr != null ? matchedAttr.DisplayName : resolvedAttr),
                        DataType = !string.IsNullOrWhiteSpace(op.DataType) ? op.DataType.Trim() : "Choice",
                        IsRequired = op.Required.HasValue ? op.Required.Value : (matchedAttr != null && matchedAttr.IsRequired),
                        ChoiceOptions = op.Options ?? new List<string>(),
                        LookupTargetEntity = op.ParentEntity
                    };
                    string optsDesc = (na.ChoiceOptions != null && na.ChoiceOptions.Count > 0)
                        ? " [Options: " + string.Join(", ", na.ChoiceOptions) + "]"
                        : "";
                    changeSet.Changes.Add(new PlannedChange
                    {
                        Type = ChangeType.RecreateAttribute,
                        Scope = ModificationScope.Metadata,
                        TargetElement = resolvedAttr,
                        TargetSection = op.Section,
                        Description = string.Format("Drop and recreate column '{0}' ({1}): change type from {2} to {3}{4}",
                            na.DisplayName,
                            resolvedAttr,
                            matchedAttr != null ? (matchedAttr.DataType ?? "Text") : "Text",
                            na.DataType,
                            optsDesc),
                        IsDeletion = true,
                        Metadata = na
                    });
                }
            }
            else if (action == "delete_attribute_metadata" || action == "delete_attribute")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveAttribute,
                    Scope = ModificationScope.Metadata,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Permanently delete column '{0}' from table metadata and form", resolvedAttr),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "add_choice_options")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddChoiceOptions,
                    Scope = ModificationScope.Metadata,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add Choice option(s) [{0}] to column '{1}'", string.Join(", ", op.Options ?? new List<string>()), resolvedAttr),
                    IsDeletion = false,
                    Metadata = op.Options ?? new List<string>()
                });
            }
            else if (action == "remove_choice_options")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveChoiceOptions,
                    Scope = ModificationScope.Metadata,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Remove Choice option(s) [{0}] from column '{1}'", string.Join(", ", op.Options ?? new List<string>()), resolvedAttr),
                    IsDeletion = true,
                    Metadata = op.Options ?? new List<string>()
                });
            }
            else if (action == "rename_choice_option")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RenameChoiceOption,
                    Scope = ModificationScope.Metadata,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Rename Choice option '{0}' to '{1}' on column '{2}'", op.OldOptionLabel, op.NewOptionLabel, resolvedAttr),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "create_table")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.CreateTable,
                    Scope = ModificationScope.Metadata,
                    TargetElement = rawTarget,
                    Description = string.Format("Create new Dataverse table '{0}' ({1})", op.DisplayName ?? rawTarget, rawTarget),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "rename_table")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RenameTable,
                    Scope = ModificationScope.Metadata,
                    TargetElement = rawTarget,
                    Description = string.Format("Rename table '{0}' display name to '{1}'", rawTarget, op.DisplayName),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "delete_table")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.DeleteTable,
                    Scope = ModificationScope.Metadata,
                    TargetElement = rawTarget,
                    Description = string.Format("Permanently delete custom table '{0}'", rawTarget),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "create_lookup_relationship")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.CreateLookupRelationship,
                    Scope = ModificationScope.Metadata,
                    TargetElement = rawTarget,
                    Description = string.Format("Create 1:N Lookup '{0}' pointing to parent table '{1}'", rawTarget, op.ParentEntity),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "delete_relationship")
            {
                string rel = !string.IsNullOrWhiteSpace(op.RelationshipName) ? op.RelationshipName : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.DeleteRelationship,
                    Scope = ModificationScope.Metadata,
                    TargetElement = rel,
                    Description = string.Format("Delete relationship '{0}'", rel),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            // --- DOMAIN 2: FORM XML STRUCTURE & CONTROLS ---
            else if (action == "add_tab")
            {
                string tName = !string.IsNullOrWhiteSpace(op.Tab) ? op.Tab : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.CreateTab,
                    Scope = ModificationScope.MainForm,
                    TargetElement = tName,
                    Description = string.Format("Add new form tab '{0}' ({1})", op.DisplayName ?? tName, tName),
                    IsDeletion = false,
                    Metadata = new FormTabContract { Name = tName, DisplayName = op.DisplayName ?? tName }
                });
            }
            else if (action == "rename_tab")
            {
                string tName = !string.IsNullOrWhiteSpace(op.Tab) ? op.Tab : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RenameTab,
                    Scope = ModificationScope.MainForm,
                    TargetElement = tName,
                    Description = string.Format("Rename form tab '{0}' to '{1}'", tName, op.DisplayName),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "set_tab_visibility")
            {
                string tName = !string.IsNullOrWhiteSpace(op.Tab) ? op.Tab : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.SetTabVisibility,
                    Scope = ModificationScope.MainForm,
                    TargetElement = tName,
                    Description = string.Format("Set tab '{0}' default visibility to {1}", tName, op.Visible ?? true),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "delete_tab" || action == "remove_tab")
            {
                string tName = !string.IsNullOrWhiteSpace(op.Tab) ? op.Tab : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveTab,
                    Scope = ModificationScope.MainForm,
                    TargetElement = tName,
                    Description = string.Format("Remove tab '{0}' from form", tName),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "add_section")
            {
                string sName = !string.IsNullOrWhiteSpace(op.Section) ? op.Section : rawTarget;
                int cols = (op.Columns.HasValue && op.Columns.Value > 0) ? op.Columns.Value : 1;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.CreateSection,
                    Scope = ModificationScope.MainForm,
                    TargetElement = sName,
                    TargetSection = sName,
                    Description = string.Format("Add new section '{0}' ({1} column(s))", op.DisplayName ?? sName, cols),
                    IsDeletion = false,
                    Metadata = new FormSectionContract { Name = sName, DisplayName = op.DisplayName ?? sName, Columns = cols }
                });
            }
            else if (action == "rename_section")
            {
                string sName = !string.IsNullOrWhiteSpace(op.Section) ? op.Section : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RenameSection,
                    Scope = ModificationScope.MainForm,
                    TargetElement = sName,
                    TargetSection = sName,
                    Description = string.Format("Rename section '{0}' to '{1}'", sName, op.DisplayName),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "set_section_columns")
            {
                string sName = !string.IsNullOrWhiteSpace(op.Section) ? op.Section : rawTarget;
                int cols = (op.Columns.HasValue && op.Columns.Value > 0) ? op.Columns.Value : 2;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.UpdateSectionColumns,
                    Scope = ModificationScope.MainForm,
                    TargetElement = sName,
                    TargetSection = sName,
                    Description = string.Format("Update section '{0}' column layout to {1}", sName, cols),
                    IsDeletion = false,
                    Metadata = cols
                });
            }
            else if (action == "set_section_visibility")
            {
                string sName = !string.IsNullOrWhiteSpace(op.Section) ? op.Section : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.SetSectionVisibility,
                    Scope = ModificationScope.MainForm,
                    TargetElement = sName,
                    TargetSection = sName,
                    Description = string.Format("Set section '{0}' default visibility to {1}", sName, op.Visible ?? true),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "delete_section" || action == "remove_section")
            {
                string sName = !string.IsNullOrWhiteSpace(op.Section) ? op.Section : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveSection,
                    Scope = ModificationScope.MainForm,
                    TargetElement = sName,
                    TargetSection = sName,
                    Description = string.Format("Remove section '{0}' from form", sName),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "place_fields_in_row" || action == "move_field_to_section")
            {
                var rowFields = (op.Fields != null && op.Fields.Count > 0)
                    ? op.Fields.Select(f => DataverseAtomicArsenal.ResolveFieldLogicalName(liveTable, f)).ToList()
                    : new List<string> { resolvedAttr };
                string sec = op.Section;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = rowFields.Count > 1 ? ChangeType.PlaceRow : ChangeType.MoveField,
                    Scope = ModificationScope.MainForm,
                    TargetElement = string.Join(", ", rowFields),
                    TargetSection = sec,
                    Description = string.Format("Place field(s) [{0}] in section '{1}'", string.Join(", ", rowFields), sec),
                    IsDeletion = false,
                    Metadata = rowFields
                });
            }
            else if (action == "remove_field_from_form" || action == "remove_field")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveField,
                    Scope = ModificationScope.MainForm,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Remove field '{0}' from form layout", resolvedAttr),
                    IsDeletion = true
                });
            }
            else if (action == "rename_form_field_label")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RenameFormFieldLabel,
                    Scope = ModificationScope.MainForm,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Rename form label for '{0}' to '{1}'", resolvedAttr, op.DisplayName),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "set_form_field_readonly" || action == "set_form_field_visibility" || action == "set_form_field_label_visibility")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.SetFormFieldState,
                    Scope = ModificationScope.MainForm,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Update form control state on '{0}' (ReadOnly={1}, Visible={2}, ShowLabel={3})",
                        resolvedAttr, op.Disabled, op.Visible, op.ShowLabel),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_subgrid")
            {
                var sg = new FormSubgridContract
                {
                    Name = !string.IsNullOrWhiteSpace(op.Target) ? op.Target : ("subgrid_" + op.ParentEntity),
                    Label = !string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName : op.Target,
                    TargetEntity = !string.IsNullOrWhiteSpace(op.ParentEntity) ? op.ParentEntity : op.Target,
                    RelationshipName = op.RelationshipName
                };
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.CreateSubgrid,
                    Scope = ModificationScope.MainForm,
                    TargetElement = sg.Name,
                    TargetSection = op.Section,
                    Description = string.Format("Add subgrid '{0}' in section '{1}' for entity '{2}'", sg.Label, op.Section, sg.TargetEntity),
                    IsDeletion = false,
                    Metadata = sg
                });
            }
            else if (action == "remove_subgrid" || action == "delete_subgrid")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveSubgrid,
                    Scope = ModificationScope.MainForm,
                    TargetElement = rawTarget,
                    Description = string.Format("Remove subgrid '{0}' from form", rawTarget),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "add_header_field")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddHeaderField,
                    Scope = ModificationScope.MainForm,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add field '{0}' to form header KPI bar", resolvedAttr),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "remove_header_field")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveHeaderField,
                    Scope = ModificationScope.MainForm,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Remove field '{0}' from form header", resolvedAttr),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "embed_webresource_on_form")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.EmbedWebResourceOnForm,
                    Scope = ModificationScope.MainForm,
                    TargetElement = rawTarget,
                    TargetSection = op.Section,
                    Description = string.Format("Embed WebResource '{0}' in form section '{1}'", rawTarget, op.Section),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            // --- DOMAIN 3: NATIVE BUSINESS RULES (RÈGLES MÉTIER, workflow category=2) & CLIENT SCRIPTS ---
            else if (action == "upsert_business_rule" ||
                     action == "create_business_rule" ||
                     action == "modify_business_rule" ||
                     action == "update_business_rule")
            {
                string fnName;
                List<string> trigFields;
                BusinessRulePlan brPlan;
                DataverseAtomicArsenal.SynthesizeBusinessRuleJs(liveTable, op, out fnName, out trigFields, out brPlan);

                bool isExistingRule = liveTable != null && liveTable.BusinessRules != null &&
                    liveTable.BusinessRules.Any(r =>
                        string.Equals(r.RuleId, fnName, StringComparison.OrdinalIgnoreCase) ||
                        (brPlan != null && string.Equals(r.Name, brPlan.Name, StringComparison.OrdinalIgnoreCase)));

                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.UpsertBusinessRule,
                    Scope = ModificationScope.BusinessRules,
                    TargetElement = brPlan != null && !string.IsNullOrWhiteSpace(brPlan.Name) ? brPlan.Name : fnName,
                    Description = string.Format("{0} Native Business Rule (Règle métier) '{1}' ({2}): {3}",
                        isExistingRule ? "Update/Modify" : "Create",
                        brPlan != null ? brPlan.Name : fnName,
                        fnName,
                        brPlan != null ? brPlan.Description : "IF/THEN/ELSE Business Process Rule"),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "delete_business_rule" || action == "remove_business_rule")
            {
                string rId = !string.IsNullOrWhiteSpace(op.RuleId)
                    ? op.RuleId.Trim()
                    : (!string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName.Trim() : rawTarget);
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.DeleteBusinessRule,
                    Scope = ModificationScope.BusinessRules,
                    TargetElement = rId,
                    Description = string.Format("Delete Native Business Rule (Règle métier) '{0}'", rId),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "add_field_lock_rule" || action == "lock_unlock_field_rule" || action == "set_field_lock_rule")
            {
                bool lockIt = !op.Disabled.HasValue || op.Disabled.Value;
                string targetsDesc = (op.Fields != null && op.Fields.Count > 0) ? string.Join(", ", op.Fields) : resolvedAttr;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddFieldLockRule,
                    Scope = ModificationScope.BusinessRules,
                    TargetElement = targetsDesc,
                    Description = string.Format("Add Native Business Rule ({0}) on [{1}] when '{2}' in [{3}] (auto-reverses otherwise)",
                        lockIt ? "Lock / Read-Only" : "Unlock / Editable",
                        targetsDesc,
                        op.TriggerField,
                        string.Join(", ", op.TriggerValues ?? new List<string>())),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_field_requirement_rule" || action == "require_field_rule" || action == "set_field_requirement_rule")
            {
                bool reqIt = !op.Required.HasValue || op.Required.Value;
                string targetsDesc = (op.Fields != null && op.Fields.Count > 0) ? string.Join(", ", op.Fields) : resolvedAttr;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddFieldRequirementRule,
                    Scope = ModificationScope.BusinessRules,
                    TargetElement = targetsDesc,
                    Description = string.Format("Add Native Business Rule ({0}) on [{1}] when '{2}' in [{3}] (auto-reverses otherwise)",
                        reqIt ? "Business Required" : "Optional",
                        targetsDesc,
                        op.TriggerField,
                        string.Join(", ", op.TriggerValues ?? new List<string>())),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_set_field_value_rule" || action == "set_field_value_rule")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddSetFieldValueRule,
                    Scope = ModificationScope.BusinessRules,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add Native Business Rule (Set Value) on '{0}' -> '{1}' when '{2}' in [{3}]",
                        resolvedAttr,
                        op.ValueToSet ?? op.FilterValue ?? "",
                        op.TriggerField,
                        string.Join(", ", op.TriggerValues ?? new List<string>())),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_calculated_field_rule" || action == "formula_calculation_rule" || action == "calculate_field_rule")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddCalculatedFieldRule,
                    Scope = ModificationScope.BusinessRules,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add Native Business Rule (Calculated Formula) on '{0}' = {1}",
                        resolvedAttr,
                        op.Formula ?? op.ValueToSet ?? ""),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_error_notification_rule" || action == "field_error_rule" || action == "form_banner_notification_rule")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddErrorNotificationRule,
                    Scope = ModificationScope.BusinessRules,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add Native Business Rule (Error Message) on '{0}': \"{1}\"",
                        resolvedAttr,
                        op.ErrorMessage ?? op.ValueToSet ?? "Validation error"),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_field_visibility_rule")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddFieldVisibilityRule,
                    Scope = ModificationScope.BusinessRules,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add Native Business Rule (Visibility) on '{0}' when '{1}' in [{2}] (ClearWhenHidden={3})",
                        resolvedAttr, op.TriggerField, string.Join(", ", op.TriggerValues ?? new List<string>()), op.ClearValueWhenHidden ?? true),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_section_or_tab_visibility_rule" || action == "add_section_visibility_rule" || action == "add_tab_visibility_rule")
            {
                string targetsDesc = (op.Fields != null && op.Fields.Count > 0) ? string.Join(", ", op.Fields) : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddSectionVisibilityRule,
                    Scope = ModificationScope.JavaScript,
                    TargetElement = targetsDesc,
                    Description = string.Format("Add dynamic section/tab visibility rule on [{0}] when '{1}' in [{2}] (Visible={3})",
                        targetsDesc, op.TriggerField, string.Join(", ", op.TriggerValues ?? new List<string>()), op.Visible ?? false),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_dynamic_option_filter_rule")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddDynamicOptionFilterRule,
                    Scope = ModificationScope.JavaScript,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add dynamic Choice option filter on '{0}' removing [{1}] when '{2}' in [{3}]",
                        resolvedAttr, string.Join(", ", op.Options ?? new List<string>()), op.TriggerField, string.Join(", ", op.TriggerValues ?? new List<string>())),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_field_validation_rule")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddFieldValidationRule,
                    Scope = ModificationScope.JavaScript,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add client validation rule on '{0}': {1}", resolvedAttr, op.ErrorMessage ?? "Range/Format check"),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "upsert_js_function" || action == "update_js_function" || action == "edit_js_function")
            {
                string fn = !string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.UpdateScriptFunction,
                    Scope = ModificationScope.JavaScript,
                    TargetElement = fn,
                    Description = string.Format("Upsert JavaScript function '{0}' in table script library", fn),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "delete_js_function" || action == "remove_js_function" ||
                     action == "delete_script_function" || action == "remove_script_function")
            {
                string fn = !string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName : rawTarget;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveScriptFunction,
                    Scope = ModificationScope.JavaScript,
                    TargetElement = fn,
                    Description = string.Format("Remove JavaScript function '{0}' from table script library", fn),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "bind_form_event")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.BindFormEvent,
                    Scope = ModificationScope.MainForm,
                    TargetElement = op.FunctionName ?? rawTarget,
                    Description = string.Format("Bind '{0}' event handler '{1}' on form", op.EventType ?? "onload", op.FunctionName ?? rawTarget),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "unbind_form_event" || action == "remove_form_event" ||
                     action == "unbind_event" || action == "detach_form_event")
            {
                string fn = !string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName.Trim() : (!string.IsNullOrWhiteSpace(rawTarget) ? rawTarget : "*");
                string evDesc = !string.IsNullOrWhiteSpace(op.EventType) ? op.EventType.Trim() : "all events";
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.UnbindFormEvent,
                    Scope = ModificationScope.MainForm,
                    TargetElement = fn,
                    Description = string.Format("Unbind {0} event handler '{1}' from form", evDesc, fn),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            // --- DOMAIN 4: VIEWS, DASHBOARDS, SITEMAP & DATA SEEDING ---
            else if (action == "view_insert_or_move_column_at_position" || action == "move_view_column_position")
            {
                int pos = (op.ColumnPosition.HasValue && op.ColumnPosition.Value > 0) ? op.ColumnPosition.Value : 2;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.MoveViewColumnPosition,
                    Scope = ModificationScope.Views,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Move/insert column '{0}' to position #{1} in public views (preserving all other view columns)", resolvedAttr, pos),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "view_move_column_before" || action == "view_move_column_after")
            {
                string refCol = DataverseAtomicArsenal.ResolveFieldLogicalName(liveTable, op.ReferenceColumn);
                bool before = action == "view_move_column_before";
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.MoveViewColumnPosition,
                    Scope = ModificationScope.Views,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Move/insert column '{0}' {1} '{2}' in public views (preserving all other view columns)",
                        resolvedAttr, before ? "before" : "after", refCol),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_view_column" || action == "view_add_column")
            {
                string posSuffix = (op.ColumnPosition.HasValue && op.ColumnPosition.Value > 0)
                    ? string.Format(" at position #{0}", op.ColumnPosition.Value)
                    : "";
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddViewColumn,
                    Scope = ModificationScope.Views,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Add column '{0}'{1} to public views (preserving existing columns)", resolvedAttr, posSuffix),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "remove_view_column" || action == "view_remove_column")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveViewColumn,
                    Scope = ModificationScope.Views,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Remove column '{0}' from public views", resolvedAttr),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "view_set_column_width")
            {
                int w = (op.Width.HasValue && op.Width.Value > 0) ? op.Width.Value : 150;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.SetViewColumnWidth,
                    Scope = ModificationScope.Views,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Set column '{0}' width to {1}px in public views", resolvedAttr, w),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "view_swap_columns")
            {
                string refCol = DataverseAtomicArsenal.ResolveFieldLogicalName(liveTable, op.ReferenceColumn);
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.SwapViewColumns,
                    Scope = ModificationScope.Views,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Swap columns '{0}' and '{1}' in public views", resolvedAttr, refCol),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "reorder_view_columns" || action == "update_view_columns" || action == "view_reorder_columns_preserving_rest" || action == "view_replace_all_columns_strict")
            {
                var resolvedCols = (op.Fields ?? new List<string>())
                    .Select(f => DataverseAtomicArsenal.ResolveFieldLogicalName(liveTable, f))
                    .Where(f => !string.IsNullOrWhiteSpace(f))
                    .ToList();
                bool strict = action == "view_replace_all_columns_strict";
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.UpdateViewColumns,
                    Scope = ModificationScope.Views,
                    TargetElement = string.Join(", ", resolvedCols),
                    Description = strict
                        ? string.Format("Replace public view columns strictly with: [{0}]", string.Join(", ", resolvedCols))
                        : string.Format("Order public view columns [{0}] while preserving all remaining view columns", string.Join(", ", resolvedCols)),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "view_restore_default_business_columns")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RestoreDefaultViewColumns,
                    Scope = ModificationScope.Views,
                    TargetElement = liveTable != null ? liveTable.SchemaName : rawTarget,
                    Description = string.Format("Restore all business columns in public views for '{0}'", liveTable != null ? liveTable.DisplayName : rawTarget),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "set_view_sort_and_filter" || action == "view_set_primary_sort" || action == "view_add_secondary_sort" || action == "view_clear_sorts")
            {
                string sortCol = DataverseAtomicArsenal.ResolveFieldLogicalName(liveTable, op.SortAttribute ?? rawTarget);
                string descText = action == "view_clear_sorts"
                    ? "Clear custom sort orders on public views"
                    : string.Format("{0} on '{1}' ({2})",
                        action == "view_add_secondary_sort" ? "Add secondary view sort" : "Set primary view sort",
                        sortCol,
                        (op.SortDescending ?? false) ? "Descending" : "Ascending");
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.SetViewSortAndFilter,
                    Scope = ModificationScope.Views,
                    TargetElement = sortCol,
                    Description = descText,
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "view_add_filter_condition" ||
                     action == "view_add_text_filter" ||
                     action == "view_add_numeric_range_filter" ||
                     action == "view_add_date_range_filter" ||
                     action == "view_add_relative_date_filter" ||
                     action == "view_add_in_values_filter" ||
                     action == "view_add_null_check_filter" ||
                     action == "view_add_or_filter_group")
            {
                string filterDesc;
                if (action == "view_add_date_range_filter")
                {
                    filterDesc = string.Format("Filter public view on date '{0}' (Start={1}, End={2})",
                        resolvedAttr,
                        !string.IsNullOrWhiteSpace(op.StartDate) ? op.StartDate : "any",
                        !string.IsNullOrWhiteSpace(op.EndDate) ? op.EndDate : "any");
                }
                else if (action == "view_add_numeric_range_filter")
                {
                    filterDesc = string.Format("Filter public view on '{0}' between {1} and {2}",
                        resolvedAttr,
                        op.MinValue.HasValue ? op.MinValue.Value.ToString() : "-∞",
                        op.MaxValue.HasValue ? op.MaxValue.Value.ToString() : "+∞");
                }
                else if (action == "view_add_or_filter_group")
                {
                    int cCount = op.Conditions != null ? op.Conditions.Count : 0;
                    filterDesc = string.Format("Add '{0}' filter group with {1} condition(s) to public view",
                        (op.LogicalGroup ?? "or").ToUpperInvariant(), cCount);
                }
                else if (action == "view_add_in_values_filter")
                {
                    var vals = (op.TriggerValues != null && op.TriggerValues.Count > 0) ? op.TriggerValues : (op.Options ?? new List<string>());
                    filterDesc = string.Format("Filter public view where '{0}' is in [{1}]", resolvedAttr, string.Join(", ", vals));
                }
                else
                {
                    filterDesc = string.Format("Add FetchXML filter on '{0}' ({1} {2}) to public view",
                        resolvedAttr,
                        op.FilterOperator ?? op.OperatorType ?? "eq",
                        op.FilterValue ?? "");
                }

                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddViewFilterCondition,
                    Scope = ModificationScope.Views,
                    TargetElement = resolvedAttr,
                    Description = filterDesc.Trim(),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "view_remove_filter_on_field")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveViewFilterCondition,
                    Scope = ModificationScope.Views,
                    TargetElement = resolvedAttr,
                    Description = string.Format("Remove FetchXML filter condition(s) on '{0}' from public view", resolvedAttr),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "view_clear_all_custom_filters")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.ClearViewFilters,
                    Scope = ModificationScope.Views,
                    TargetElement = liveTable != null ? liveTable.SchemaName : rawTarget,
                    Description = "Clear all custom FetchXML filter conditions from public view (preserving active statecode filter)",
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "view_create_custom_public_view")
            {
                string vName = !string.IsNullOrWhiteSpace(op.ViewName) ? op.ViewName : (!string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName : "Custom View");
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.CreatePublicView,
                    Scope = ModificationScope.Views,
                    TargetElement = vName,
                    Description = string.Format("Create new public view '{0}' (Default={1})", vName, op.IsDefault ?? false),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "view_rename_or_set_default")
            {
                string vName = !string.IsNullOrWhiteSpace(op.ViewName) ? op.ViewName : (!string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName : rawTarget);
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RenameOrSetDefaultView,
                    Scope = ModificationScope.Views,
                    TargetElement = vName,
                    Description = string.Format("Update public view name='{0}', isDefault={1}", vName, op.IsDefault ?? true),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "create_html_dashboard_webresource" || action == "create_html_dashboard")
            {
                string wrName = !string.IsNullOrWhiteSpace(op.Target) ? op.Target : "dxc_deadline_dashboard.html";
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.CreateHtmlDashboard,
                    Scope = ModificationScope.MainForm,
                    TargetElement = wrName,
                    TargetSection = op.Section,
                    Description = string.Format("Build & deploy HTML5 Dashboard WebResource '{0}' ({1})", wrName, op.DisplayName ?? "Global Dashboard"),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "add_sitemap_subarea")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.AddSiteMapSubArea,
                    Scope = ModificationScope.MainForm,
                    TargetElement = rawTarget,
                    Description = string.Format("Add SiteMap navigation entry '{0}' ({1})", op.DisplayName ?? rawTarget, rawTarget),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "remove_sitemap_subarea")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.RemoveSiteMapSubArea,
                    Scope = ModificationScope.MainForm,
                    TargetElement = rawTarget,
                    Description = string.Format("Remove SiteMap navigation entry '{0}'", rawTarget),
                    IsDeletion = true,
                    Metadata = op
                });
            }
            else if (action == "seed_sample_records")
            {
                int cnt = (op.RecordCount.HasValue && op.RecordCount.Value > 0) ? op.RecordCount.Value : 10;
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.SeedSampleRecords,
                    Scope = ModificationScope.Metadata,
                    TargetElement = liveTable != null ? liveTable.SchemaName : rawTarget,
                    Description = string.Format("Seed {0} sample test record(s) into '{1}'", cnt, liveTable != null ? liveTable.DisplayName : rawTarget),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "bulk_update_records")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.BulkUpdateRecords,
                    Scope = ModificationScope.Metadata,
                    TargetElement = liveTable != null ? liveTable.SchemaName : rawTarget,
                    Description = string.Format("Bulk update records on '{0}'", liveTable != null ? liveTable.DisplayName : rawTarget),
                    IsDeletion = false,
                    Metadata = op
                });
            }
            else if (action == "delete_sample_records")
            {
                changeSet.Changes.Add(new PlannedChange
                {
                    Type = ChangeType.DeleteSampleRecords,
                    Scope = ModificationScope.Metadata,
                    TargetElement = liveTable != null ? liveTable.SchemaName : rawTarget,
                    Description = string.Format("Delete sample records from '{0}'", liveTable != null ? liveTable.DisplayName : rawTarget),
                    IsDeletion = true,
                    Metadata = op
                });
            }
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
