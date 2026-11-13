using System;
using System.Collections.Generic;
using System.Linq;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;

namespace DataverseAI.TextToSolution.AppCode.Services.Modification
{
    public static class ModificationValidator
    {
        public static ValidationResult ValidateMainFormResponse(
            MainFormDesiredStateResponse response,
            TablePlan table,
            List<TablePlan> allTables)
        {
            var result = new ValidationResult();

            if (response == null)
            {
                result.Errors.Add("AI returned an empty or unparseable response.");
                return result;
            }

            // 1. Check for clarifications
            if (response.Clarifications != null && response.Clarifications.Count > 0)
            {
                foreach (var c in response.Clarifications)
                {
                    if (!string.IsNullOrWhiteSpace(c))
                        result.Clarifications.Add(c.Trim());
                }
            }

            if (response.MainForm == null)
            {
                result.Errors.Add("Response does not contain a 'mainForm' object.");
                return result;
            }

            // Build set of valid known attributes (live table attributes + newly declared attributes)
            var validAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (table != null)
            {
                if (table.Attributes != null)
                {
                    foreach (var a in table.Attributes)
                    {
                        if (!string.IsNullOrWhiteSpace(a.SchemaName))
                            validAttributes.Add(a.SchemaName.Trim());
                        if (!string.IsNullOrWhiteSpace(a.DisplayName))
                            validAttributes.Add(a.DisplayName.Trim());
                    }
                }

                if (!string.IsNullOrWhiteSpace(table.PrimaryAttributeName))
                    validAttributes.Add(table.PrimaryAttributeName.Trim());
                if (!string.IsNullOrWhiteSpace(table.PrimaryAttributeDisplayName))
                    validAttributes.Add(table.PrimaryAttributeDisplayName.Trim());

                // Also allow primary key GUID
                validAttributes.Add((table.SchemaName ?? "").Trim() + "id");
            }

            // Add declared new attributes
            if (response.NewAttributes != null)
            {
                foreach (var na in response.NewAttributes)
                {
                    if (na == null) continue;
                    if (!string.IsNullOrWhiteSpace(na.LogicalName))
                        validAttributes.Add(na.LogicalName.Trim());
                    if (!string.IsNullOrWhiteSpace(na.DisplayName))
                        validAttributes.Add(na.DisplayName.Trim());
                }
            }

            // Add updated attributes (new display names and logical names)
            if (response.UpdatedAttributes != null)
            {
                foreach (var ua in response.UpdatedAttributes)
                {
                    if (ua == null) continue;
                    if (!string.IsNullOrWhiteSpace(ua.LogicalName))
                        validAttributes.Add(ua.LogicalName.Trim());
                    if (!string.IsNullOrWhiteSpace(ua.DisplayName))
                        validAttributes.Add(ua.DisplayName.Trim());
                }
            }

            // Add attributes created, recreated, or renamed via AtomicOperations
            if (response.AtomicOperations != null)
            {
                foreach (var op in response.AtomicOperations)
                {
                    if (op == null || string.IsNullOrWhiteSpace(op.Op)) continue;
                    string opName = op.Op.Trim().ToLowerInvariant();
                    if (opName == "create_attribute" || opName == "recreate_attribute_change_type" ||
                        opName == "rename_attribute_label" || opName == "create_lookup_relationship")
                    {
                        if (!string.IsNullOrWhiteSpace(op.Target))
                            validAttributes.Add(op.Target.Trim());
                        if (!string.IsNullOrWhiteSpace(op.DisplayName))
                            validAttributes.Add(op.DisplayName.Trim());
                    }
                }
            }

            if (response.MainForm.Tabs == null || response.MainForm.Tabs.Count == 0)
            {
                bool hasOtherChanges =
                    (response.NewAttributes != null && response.NewAttributes.Count > 0) ||
                    (response.UpdatedAttributes != null && response.UpdatedAttributes.Count > 0) ||
                    (response.RemovedAttributes != null && response.RemovedAttributes.Count > 0) ||
                    (response.DeletedAttributes != null && response.DeletedAttributes.Count > 0) ||
                    (response.AtomicOperations != null && response.AtomicOperations.Count > 0);

                if (result.Clarifications.Count == 0 && !hasOtherChanges)
                {
                    result.Warnings.Add("The AI returned no form layout tabs or changes.");
                }
                return result;
            }

            // 2. Validate Tabs and Sections
            foreach (var tab in response.MainForm.Tabs)
            {
                if (tab == null) continue;

                if (tab.Sections != null)
                {
                    foreach (var sec in tab.Sections)
                    {
                        if (sec == null) continue;

                        int secCols = sec.Columns > 0 ? sec.Columns : 1;
                        if (secCols > 4) secCols = 4;

                        string secIdentifier = !string.IsNullOrWhiteSpace(sec.DisplayName) 
                            ? sec.DisplayName 
                            : (!string.IsNullOrWhiteSpace(sec.Name) ? sec.Name : "Unnamed Section");

                        // Validate Rows
                        if (sec.Rows != null)
                        {
                            for (int rIdx = 0; rIdx < sec.Rows.Count; rIdx++)
                            {
                                var row = sec.Rows[rIdx];
                                if (row == null) continue;

                                // Rule: Row width cannot exceed section columns
                                if (row.Count > secCols)
                                {
                                    result.Errors.Add(string.Format(
                                        "Section '{0}' defines {1} column(s), but row {2} specifies {3} fields ([{4}]). Row width cannot exceed section columns.",
                                        secIdentifier,
                                        secCols,
                                        rIdx + 1,
                                        row.Count,
                                        string.Join(", ", row)));
                                }

                                // Rule: Every referenced field must resolve to a known attribute or newAttribute
                                foreach (var field in row)
                                {
                                    if (string.IsNullOrWhiteSpace(field)) continue;
                                    string trimmed = field.Trim();

                                    if (!validAttributes.Contains(trimmed))
                                    {
                                        result.Errors.Add(string.Format(
                                            "Unknown field '{0}' in section '{1}' (row {2}). The attribute does not exist on table '{3}' and is not declared in 'newAttributes'.",
                                            trimmed,
                                            secIdentifier,
                                            rIdx + 1,
                                            table != null ? table.DisplayName : "Target"));
                                    }
                                }
                            }
                        }

                        // Validate Subgrids
                        if (sec.Subgrids != null)
                        {
                            foreach (var sg in sec.Subgrids)
                            {
                                if (sg == null) continue;
                                if (string.IsNullOrWhiteSpace(sg.TargetEntity) && string.IsNullOrWhiteSpace(sg.Name))
                                {
                                    result.Errors.Add(string.Format(
                                        "Subgrid in section '{0}' is missing 'targetEntity'.",
                                        secIdentifier));
                                }
                            }
                        }
                    }
                }
            }

            return result;
        }
    }
}
