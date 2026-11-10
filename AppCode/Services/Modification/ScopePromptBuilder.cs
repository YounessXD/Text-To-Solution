using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DataverseAI.TextToSolution.AppCode.Models;

namespace DataverseAI.TextToSolution.AppCode.Services.Modification
{
    public static class ScopePromptBuilder
    {
        public static string BuildMainFormPrompt(
            TablePlan targetTable,
            List<TablePlan> relatedTables,
            string publisherPrefix,
            string userInstruction)
        {
            if (targetTable == null) throw new ArgumentNullException("targetTable");

            string prefix = !string.IsNullOrWhiteSpace(publisherPrefix) ? publisherPrefix.Trim().ToLowerInvariant() : "ai";
            var sb = new StringBuilder();

            sb.AppendLine("You are the Dataverse Form Architect. Your task is to produce a Declarative Layout Patch for the Main Form of a Microsoft Dataverse table based on the user's natural language instruction.");
            sb.AppendLine();
            sb.AppendLine("=== TARGET TABLE METADATA ===");
            sb.AppendLine(string.Format("Table Display Name: {0}", targetTable.DisplayName));
            sb.AppendLine(string.Format("Table Logical Name: {0}", targetTable.SchemaName));
            sb.AppendLine(string.Format("Primary Attribute: {0} ({1})", targetTable.PrimaryAttributeDisplayName, targetTable.PrimaryAttributeName));
            sb.AppendLine(string.Format("Publisher Customization Prefix: {0}", prefix));
            sb.AppendLine();

            sb.AppendLine("=== AVAILABLE LIVE ATTRIBUTES (EXISTING ON TABLE) ===");
            if (targetTable.Attributes != null && targetTable.Attributes.Count > 0)
            {
                foreach (var attr in targetTable.Attributes)
                {
                    string opts = (attr.ChoiceOptions != null && attr.ChoiceOptions.Count > 0)
                        ? " [Options: " + string.Join(", ", attr.ChoiceOptions) + "]"
                        : "";
                    sb.AppendLine(string.Format("  - {0} | LogicalName: {1} | Type: {2} | Required: {3}{4}",
                        attr.DisplayName, attr.SchemaName, attr.DataType, attr.IsRequired, opts));
                }
            }
            else
            {
                sb.AppendLine("  (No custom attributes currently defined; primary attribute available)");
            }
            sb.AppendLine();

            sb.AppendLine("=== CURRENT LIVE FORM LAYOUT (TABS, SECTIONS, & ROWS) ===");
            if (targetTable.FormLayout != null && targetTable.FormLayout.Tabs != null && targetTable.FormLayout.Tabs.Count > 0)
            {
                foreach (var tab in targetTable.FormLayout.Tabs)
                {
                    sb.AppendLine(string.Format("Tab: \"{0}\" (Name: {1})", tab.DisplayName, tab.Name));
                    if (tab.Sections != null)
                    {
                        foreach (var sec in tab.Sections)
                        {
                            sb.AppendLine(string.Format("  Section: \"{0}\" (Name: {1}) [Columns: {2}]", sec.DisplayName, sec.Name, sec.Columns));
                            if (sec.Rows != null && sec.Rows.Count > 0)
                            {
                                sb.AppendLine("    Rows:");
                                for (int r = 0; r < sec.Rows.Count; r++)
                                {
                                    sb.AppendLine(string.Format("      Row {0}: [{1}]", r + 1, string.Join(", ", sec.Rows[r])));
                                }
                            }
                            else
                            {
                                sb.AppendLine("    Rows: (empty)");
                            }

                            if (sec.Subgrids != null && sec.Subgrids.Count > 0)
                            {
                                foreach (var sg in sec.Subgrids)
                                {
                                    sb.AppendLine(string.Format("    Subgrid: name=\"{0}\", label=\"{1}\", targetEntity=\"{2}\", relationshipName=\"{3}\"",
                                        sg.Name, sg.Label, sg.TargetEntity, sg.RelationshipName));
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                sb.AppendLine("  (Standard default 1-tab form)");
            }
            sb.AppendLine();

            if (relatedTables != null && relatedTables.Count > 0)
            {
                sb.AppendLine("=== AVAILABLE CHILD TABLES FOR SUBGRIDS ===");
                string curSchema = (targetTable.SchemaName ?? "").ToLowerInvariant().Trim();
                int childCount = 0;

                foreach (var relTable in relatedTables)
                {
                    if (relTable == null || relTable.Relationships == null) continue;
                    foreach (var rel in relTable.Relationships)
                    {
                        if (string.Equals(rel.ParentTable, curSchema, StringComparison.OrdinalIgnoreCase))
                        {
                            childCount++;
                            sb.AppendLine(string.Format("  - Child Table: \"{0}\" (Logical: {1}) | Subgrid targetEntity: \"{1}\" | relationshipName: \"{2}\"",
                                relTable.DisplayName, relTable.SchemaName, rel.RelationshipSchemaName));
                        }
                    }
                }
                if (childCount == 0)
                {
                    sb.AppendLine("  (No direct child 1:N relationships defined)");
                }
                sb.AppendLine();
            }

            sb.AppendLine("=== USER MODIFICATION INSTRUCTION ===");
            sb.AppendLine(string.Format("\"{0}\"", userInstruction != null ? userInstruction.Trim() : ""));
            sb.AppendLine();

            sb.AppendLine("=== ARCHITECTURAL CONTRACT RULES (DECLARATIVE LAYOUT PATCH) ===");
            sb.AppendLine("1. DECLARATIVE LAYOUT PATCH:");
            sb.AppendLine("   - You only need to specify the sections and field rows that you are adding or changing.");
            sb.AppendLine("   - Any untouched sections and fields currently on the form are preserved automatically by the system.");
            sb.AppendLine("2. PRESERVING EXISTING TABS & SECTIONS (CRITICAL):");
            sb.AppendLine("   - When placing or moving fields into an existing tab or section, you MUST use its EXACT internal 'name' from the CURRENT LIVE FORM LAYOUT above.");
            sb.AppendLine("   - NEVER invent new tab or section names (like 'general' or 'gestion') if the tab or section already exists. Look up its exact internal 'name' (e.g. 'tab_general', 'sec_main', or GUID) and use that exact name.");
            sb.AppendLine("   - Only declare a new tab or section if the user explicitly asks to CREATE a new one.");
            sb.AppendLine("3. ROW & COLUMN PLACEMENT:");
            sb.AppendLine("   - A section has a 'columns' count between 1 and 4.");
            sb.AppendLine("   - 'rows' is a list of rows, where each row is a list of attribute logical names.");
            sb.AppendLine("   - To place multiple fields side-by-side in one row, put their logical names in the same row array (e.g. [\"attr_1\", \"attr_2\"]) and ensure the section has sufficient columns.");
            sb.AppendLine("   - CRITICAL CONSTRAINT: The number of fields in any row MUST NOT exceed the section's 'columns' count (row.length <= section.columns).");
            sb.AppendLine("4. ATTRIBUTE REFERENCING & LOOKUPS:");
            sb.AppendLine("   - Every attribute listed in 'rows' must either be an existing attribute from the live table or be declared in 'newAttributes'.");
            sb.AppendLine("   - For lookup fields, ALWAYS use the logical attribute schema name (e.g. 'dxc_comptegestionnaireid'), NEVER the OData navigation property with leading underscore or trailing '_value'.");
            sb.AppendLine("   - If the user asks for a field that does not exist, declare it in 'newAttributes' with logicalName (prefixed with " + prefix + "_), displayName, and dataType.");
            sb.AppendLine("5. REMOVALS:");
            sb.AppendLine("   - If the user explicitly asks to remove or delete a field from the form, list its logical name in 'removedAttributes'.");
            sb.AppendLine("   - Do NOT put fields in 'removedAttributes' unless the user explicitly requested deletion.");
            sb.AppendLine("6. CLARIFICATIONS:");
            sb.AppendLine("   - If the instruction is contradictory, ambiguous, or impossible to resolve, add clarifying questions to 'clarifications'.");
            sb.AppendLine("7. OUTPUT FORMAT:");
            sb.AppendLine("   - Return ONLY a valid JSON object matching the JSON schema below. No markdown backticks, no explanatory prose.");
            sb.AppendLine();

            sb.AppendLine("=== JSON SCHEMA SPECIFICATION ===");
            sb.AppendLine(GetMainFormJsonSchema());

            return sb.ToString();
        }

        public static string GetMainFormJsonSchema()
        {
            return @"{
  ""type"": ""object"",
  ""properties"": {
    ""mainForm"": {
      ""type"": ""object"",
      ""properties"": {
        ""tabs"": {
          ""type"": ""array"",
          ""items"": {
            ""type"": ""object"",
            ""properties"": {
              ""name"": { ""type"": ""string"" },
              ""displayName"": { ""type"": ""string"" },
              ""sections"": {
                ""type"": ""array"",
                ""items"": {
                  ""type"": ""object"",
                  ""properties"": {
                    ""name"": { ""type"": ""string"" },
                    ""displayName"": { ""type"": ""string"" },
                    ""columns"": { ""type"": ""integer"", ""minimum"": 1, ""maximum"": 4 },
                    ""rows"": {
                      ""type"": ""array"",
                      ""items"": {
                        ""type"": ""array"",
                        ""items"": { ""type"": ""string"" }
                      }
                    },
                    ""subgrids"": {
                      ""type"": ""array"",
                      ""items"": {
                        ""type"": ""object"",
                        ""properties"": {
                          ""name"": { ""type"": ""string"" },
                          ""label"": { ""type"": ""string"" },
                          ""targetEntity"": { ""type"": ""string"" },
                          ""relationshipName"": { ""type"": ""string"" }
                        },
                        ""required"": [""name"", ""label"", ""targetEntity""]
                      }
                    }
                  },
                  ""required"": [""name"", ""columns"", ""rows""]
                }
              }
            },
            ""required"": [""name"", ""sections""]
          }
        }
      },
      ""required"": [""tabs""]
    },
    ""newAttributes"": {
      ""type"": ""array"",
      ""items"": {
        ""type"": ""object"",
        ""properties"": {
          ""logicalName"": { ""type"": ""string"" },
          ""displayName"": { ""type"": ""string"" },
          ""dataType"": { ""type"": ""string"", ""enum"": [""Text"", ""Money"", ""WholeNumber"", ""Decimal"", ""DateTime"", ""Choice"", ""Boolean"", ""Lookup"", ""MultilineText""] },
          ""isRequired"": { ""type"": ""boolean"" },
          ""choiceOptions"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
          ""lookupTargetEntity"": { ""type"": ""string"" }
        },
        ""required"": [""logicalName"", ""displayName"", ""dataType""]
      }
    },
    ""removedAttributes"": {
      ""type"": ""array"",
      ""items"": { ""type"": ""string"" }
    },
    ""clarifications"": {
      ""type"": ""array"",
      ""items"": { ""type"": ""string"" }
    }
  },
  ""required"": [""mainForm"", ""newAttributes"", ""removedAttributes"", ""clarifications""]
}";
        }
    }
}
