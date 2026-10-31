using System;
using System.Linq;
using Newtonsoft.Json;
using DataverseAI.TextToSolution.AppCode.Models;

namespace DataverseAI.TextToSolution.AppCode.Helpers
{
    public static class SchemaJsonParser
    {
        public static string CleanJsonString(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

            string text = raw.Trim();

            // Strip ```json and ``` code blocks if present
            if (text.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(7);
            }
            else if (text.StartsWith("```"))
            {
                text = text.Substring(3);
            }

            if (text.EndsWith("```"))
            {
                text = text.Substring(0, text.Length - 3);
            }

            text = text.Trim();

            // Find outermost matching curly braces if there's leading or trailing commentary
            int firstOpen = text.IndexOf('{');
            int lastClose = text.LastIndexOf('}');
            if (firstOpen >= 0 && lastClose > firstOpen)
            {
                text = text.Substring(firstOpen, (lastClose - firstOpen) + 1);
            }

            return text;
        }

        public static SolutionPlan Parse(string rawJson)
        {
            string cleaned = CleanJsonString(rawJson);
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                throw new InvalidOperationException("No valid JSON payload found in AI response.");
            }

            return JsonConvert.DeserializeObject<SolutionPlan>(cleaned, new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore
            });
        }

        public static SolutionManifest ParseManifest(string rawJson)
        {
            string cleaned = CleanJsonString(rawJson);
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                throw new InvalidOperationException("No valid JSON payload found in CEO manifest response.");
            }

            return JsonConvert.DeserializeObject<SolutionManifest>(cleaned, new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore
            });
        }

        public static TablePlan ParseTable(string rawJson)
        {
            string cleaned = CleanJsonString(rawJson);
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                throw new InvalidOperationException("No valid JSON payload found in worker table response.");
            }

            var table = JsonConvert.DeserializeObject<TablePlan>(cleaned, new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore
            });

            if (table != null)
            {
                table.SchemaName = SanitizeSchemaName(table.SchemaName);
                table.PrimaryAttributeName = SanitizeSchemaName(table.PrimaryAttributeName);
                if (table.Attributes != null)
                {
                    table.Attributes.RemoveAll(a => a.SchemaName.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || 
                                                    a.SchemaName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
                    foreach (var attr in table.Attributes)
                    {
                        attr.SchemaName = SanitizeSchemaName(attr.SchemaName);
                    }
                }
                if (table.Relationships != null)
                {
                    foreach (var rel in table.Relationships)
                    {
                        rel.ParentTable = SanitizeSchemaName(rel.ParentTable);
                        rel.ChildTable = SanitizeSchemaName(rel.ChildTable);
                        rel.LookupAttributeSchemaName = SanitizeSchemaName(rel.LookupAttributeSchemaName);
                    }
                }
            }

            return table;
        }

        public static ClientScriptPlan ParseClientScript(string rawJson)
        {
            string cleaned = CleanJsonString(rawJson);
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                throw new InvalidOperationException("No valid JSON payload found in script response.");
            }

            var script = JsonConvert.DeserializeObject<ClientScriptPlan>(cleaned, new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore
            });

            SanitizeClientScript(script);
            return script;
        }

        public static void SanitizeClientScript(ClientScriptPlan script)
        {
            if (script == null || string.IsNullOrWhiteSpace(script.JavaScriptCode)) return;

            string code = script.JavaScriptCode;

            // Non-existent form-level notification APIs
            code = code.Replace(".ui.clearNotification(", ".ui.clearFormNotification(");
            code = code.Replace(".ui.setNotification(", ".ui.setFormNotification(");

            // Ensure every declared handler is reachable as a global function
            if (script.EventHandlers != null && script.EventHandlers.Count > 0)
            {
                var sb = new System.Text.StringBuilder();
                string table = (script.TargetTable ?? string.Empty).ToLowerInvariant();
                bool any = false;

                foreach (var h in script.EventHandlers)
                {
                    if (h == null || string.IsNullOrWhiteSpace(h.FunctionName)) continue;
                    string fn = h.FunctionName.Trim();
                    if (code.IndexOf("window." + fn + " =", StringComparison.Ordinal) >= 0 ||
                        code.IndexOf("window." + fn + "=", StringComparison.Ordinal) >= 0) continue;

                    var cands = new System.Collections.Generic.List<string> { fn };
                    if (table.Length > 0 && fn.StartsWith(table + "_", StringComparison.OrdinalIgnoreCase))
                    {
                        string suffix = fn.Substring(table.Length + 1);
                        cands.Add(suffix);
                        if (suffix.Length > 0) cands.Add(char.ToLowerInvariant(suffix[0]) + suffix.Substring(1));
                    }
                    cands.Add(fn.Substring(fn.LastIndexOf('_') + 1));

                    sb.AppendLine(string.Format("    __bind({0}, {1});", JsonConvert.SerializeObject(fn), JsonConvert.SerializeObject(cands)));
                    any = true;
                }

                if (any)
                {
                    code += "\n\n/* Auto-generated global bindings (Text-to-Solution safety net) */\n(function (g) {\n" +
                            "    function __bind(fn, cands) {\n" +
                            "        if (typeof g[fn] === 'function') return;\n" +
                            "        var roots = [g.DXC];\n" +
                            "        for (var k in g) { try { if (k.indexOf('DXC') === 0 || k.indexOf('dxc') === 0) roots.push(g[k]); } catch (e) { } }\n" +
                            "        for (var r = 0; r < roots.length; r++) {\n" +
                            "            var root = roots[r];\n" +
                            "            if (!root || typeof root !== 'object') continue;\n" +
                            "            var spaces = [root];\n" +
                            "            for (var n in root) { if (root[n] && typeof root[n] === 'object') spaces.push(root[n]); }\n" +
                            "            for (var s = 0; s < spaces.length; s++) {\n" +
                            "                for (var c = 0; c < cands.length; c++) {\n" +
                            "                    if (typeof spaces[s][cands[c]] === 'function') { g[fn] = spaces[s][cands[c]]; return; }\n" +
                            "                }\n" +
                            "            }\n" +
                            "        }\n" +
                            "    }\n" + sb.ToString() + "})(window);\n";
                }
            }

            script.JavaScriptCode = code;
        }

        public static string SanitizeSchemaName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Trim().ToLowerInvariant();

            // Replace accented characters with ASCII equivalents
            s = s.Replace("é", "e").Replace("è", "e").Replace("ê", "e").Replace("ë", "e")
                 .Replace("à", "a").Replace("â", "a").Replace("ä", "a")
                 .Replace("î", "i").Replace("ï", "i")
                 .Replace("ô", "o").Replace("ö", "o")
                 .Replace("ù", "u").Replace("û", "u").Replace("ü", "u")
                 .Replace("ç", "c");

            // Strip spaces and illegal characters
            s = System.Text.RegularExpressions.Regex.Replace(s, @"[^a-z0-9_]", "");
            return s;
        }

        public static void SanitizePlan(SolutionPlan plan)
        {
            if (plan == null || plan.Tables == null) return;

            string prefix = (plan.Solution != null && !string.IsNullOrWhiteSpace(plan.Solution.PublisherPrefix))
                ? plan.Solution.PublisherPrefix.Trim().ToLowerInvariant()
                : "dxc";

            // List of known plugins or script prefixes to strip if they sneak into attributes
            var illegalColumnPrefixes = new[] { "pwd_", "prd_", "plugin_", "script_" };

            foreach (var table in plan.Tables)
            {
                table.SchemaName = SanitizeSchemaName(table.SchemaName);
                table.PrimaryAttributeName = SanitizeSchemaName(table.PrimaryAttributeName);

                // Fix Glitch #4: Primary key on standard tables must never be 'Lookup'
                if (string.Equals(table.SchemaName, "account", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(table.SchemaName, "contact", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(table.SchemaName, "lead", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(table.SchemaName, "appointment", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(table.SchemaName, "systemuser", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(table.SchemaName, "territory", StringComparison.OrdinalIgnoreCase))
                {
                    string primaryKeyName = table.SchemaName + "id";
                    AttributePlan pkAttr = null;
                    if (table.Attributes != null)
                    {
                        pkAttr = table.Attributes.FirstOrDefault(a => string.Equals(a.SchemaName, primaryKeyName, StringComparison.OrdinalIgnoreCase));
                    }
                    if (pkAttr != null && string.Equals(pkAttr.DataType, "Lookup", StringComparison.OrdinalIgnoreCase))
                    {
                        pkAttr.DataType = "Uniqueidentifier";
                    }
                }

                if (table.Attributes != null)
                {
                    // Fix Glitch #3 & Point 4: Remove attributes ending with .js or .dll, or matching plugin/workflow names (pwd_*, prd_*, blockduplicate, etc.)
                    table.Attributes.RemoveAll(a => 
                        a.SchemaName.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || 
                        a.SchemaName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                        (a.SchemaName.StartsWith("pwd_", StringComparison.OrdinalIgnoreCase) && a.SchemaName.Contains("renseigner")) ||
                        (a.SchemaName.StartsWith("prd_", StringComparison.OrdinalIgnoreCase) && a.SchemaName.Contains("update")) ||
                        a.SchemaName.IndexOf("blockduplicate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        a.SchemaName.IndexOf("duplicatelead", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        a.SchemaName.IndexOf("plugin", StringComparison.OrdinalIgnoreCase) >= 0
                    );

                    // Pre-clean: Fix Point 2 (Empty ParentTable in Relationships)
                    if (table.Relationships != null)
                    {
                        foreach (var rel in table.Relationships)
                        {
                            rel.LookupAttributeSchemaName = SanitizeSchemaName(rel.LookupAttributeSchemaName);
                            rel.ChildTable = string.IsNullOrWhiteSpace(rel.ChildTable) ? table.SchemaName : SanitizeSchemaName(rel.ChildTable);

                            if (string.IsNullOrWhiteSpace(rel.ParentTable))
                            {
                                string lk = rel.LookupAttributeSchemaName.ToLowerInvariant();
                                if (lk.Contains("businessunit")) rel.ParentTable = "businessunit";
                                else if (lk.Contains("currency")) rel.ParentTable = "transactioncurrency";
                                else if (lk.Contains("regionamenageur")) rel.ParentTable = prefix + "_regionamenageur";
                                else if (lk.Contains("compte") || lk.Contains("account")) rel.ParentTable = "account";
                                else if (lk.Contains("contact")) rel.ParentTable = "contact";
                                else if (lk.Contains("lead") || lk.Contains("prospect")) rel.ParentTable = "lead";
                                else if (lk.Contains("opportunite")) rel.ParentTable = prefix + "_opportunite";
                                else if (lk.Contains("projet")) rel.ParentTable = prefix + "_fichedidentificationprojet";
                                else if (lk.Contains("amenageur")) rel.ParentTable = prefix + "_amenageur";
                                else if (lk.Contains("pays")) rel.ParentTable = prefix + "_pays";
                                else if (lk.Contains("secteur")) rel.ParentTable = prefix + "_secteur";
                                else if (lk.Contains("user") || lk.Contains("owner")) rel.ParentTable = "systemuser";
                                else
                                {
                                    // Try matching against existing table names by stripping 'id'
                                    string inferred = lk.EndsWith("id") && lk.Length > 2 ? lk.Substring(0, lk.Length - 2) : lk;
                                    var match = plan.Tables.FirstOrDefault(t => string.Equals(t.SchemaName, inferred, StringComparison.OrdinalIgnoreCase));
                                    if (match != null) rel.ParentTable = match.SchemaName;
                                }
                            }
                            rel.ParentTable = SanitizeSchemaName(rel.ParentTable);
                        }
                    }

                    foreach (var attr in table.Attributes)
                    {
                        attr.SchemaName = SanitizeSchemaName(attr.SchemaName);

                        // Fix Glitch #5 + Edge Case A + Point 3: Fuzzy-match LookupTargetTable from Relationships
                        if (string.Equals(attr.DataType, "Lookup", StringComparison.OrdinalIgnoreCase))
                        {
                            if (string.IsNullOrWhiteSpace(attr.LookupTargetTable) && table.Relationships != null)
                            {
                                // 1. Try exact or suffix match (attr.SchemaName, attr.SchemaName + "id", or trimmed "id")
                                string attrName = attr.SchemaName;
                                string trimmedAttr = attrName.EndsWith("id", StringComparison.OrdinalIgnoreCase) && attrName.Length > 2 
                                    ? attrName.Substring(0, attrName.Length - 2) 
                                    : attrName;

                                var matchingRel = table.Relationships.FirstOrDefault(r => 
                                    string.Equals(r.LookupAttributeSchemaName, attrName, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(r.LookupAttributeSchemaName, attrName + "id", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(r.LookupAttributeSchemaName, trimmedAttr, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(r.LookupAttributeSchemaName, trimmedAttr + "id", StringComparison.OrdinalIgnoreCase));

                                if (matchingRel != null && !string.IsNullOrWhiteSpace(matchingRel.ParentTable))
                                {
                                    attr.LookupTargetTable = SanitizeSchemaName(matchingRel.ParentTable);
                                }
                            }

                            // 2. Fallback heuristic: If STILL empty, check existing table names or infer from attribute name
                            if (string.IsNullOrWhiteSpace(attr.LookupTargetTable))
                            {
                                string cleanName = attr.SchemaName.ToLowerInvariant();
                                string trimmedName = cleanName.EndsWith("id") && cleanName.Length > 2 
                                    ? cleanName.Substring(0, cleanName.Length - 2) 
                                    : cleanName;

                                // Check if there's an exact table in plan.Tables matching attr name (e.g. dxc_criimplique)
                                var directTableMatch = plan.Tables.FirstOrDefault(t => 
                                    string.Equals(t.SchemaName, cleanName, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(t.SchemaName, trimmedName, StringComparison.OrdinalIgnoreCase));

                                if (directTableMatch != null)
                                {
                                    attr.LookupTargetTable = directTableMatch.SchemaName;
                                }
                                else if (cleanName.Contains("departement"))
                                {
                                    // Department lookup fallback -> territory or businessunit
                                    attr.LookupTargetTable = "territory";
                                }
                                else if (cleanName.Contains("pays"))
                                {
                                    attr.LookupTargetTable = prefix + "_pays";
                                }
                                else if (cleanName.Contains("secteur"))
                                {
                                    attr.LookupTargetTable = prefix + "_secteur";
                                }
                                else if (cleanName.Contains("compte"))
                                {
                                    attr.LookupTargetTable = "account";
                                }
                                else if (cleanName.Contains("contact"))
                                {
                                    attr.LookupTargetTable = "contact";
                                }
                                else if (cleanName.Contains("prospect"))
                                {
                                    attr.LookupTargetTable = "lead";
                                }
                                else if (cleanName.Contains("opportunite"))
                                {
                                    attr.LookupTargetTable = prefix + "_opportunite";
                                }
                                else if (cleanName.Contains("projet"))
                                {
                                    attr.LookupTargetTable = prefix + "_fichedidentificationprojet";
                                }
                                else if (cleanName.Contains("amenageur"))
                                {
                                    attr.LookupTargetTable = prefix + "_amenageur";
                                }
                                else if (cleanName.Contains("actionbusiness"))
                                {
                                    attr.LookupTargetTable = prefix + "_actionbusiness";
                                }
                                else if (cleanName.Contains("evenement"))
                                {
                                    attr.LookupTargetTable = prefix + "_evenement";
                                }
                                else if (cleanName.Contains("parcdexposition"))
                                {
                                    attr.LookupTargetTable = prefix + "_parcdexposition";
                                }
                                else if (cleanName.Contains("organisateur"))
                                {
                                    attr.LookupTargetTable = prefix + "_organisateur";
                                }
                                else if (cleanName.Contains("delegation"))
                                {
                                    attr.LookupTargetTable = prefix + "_delegation";
                                }
                                else if (cleanName.Contains("cni"))
                                {
                                    attr.LookupTargetTable = prefix + "_cni";
                                }
                                else if (cleanName.Contains("ctps"))
                                {
                                    attr.LookupTargetTable = prefix + "_ctps";
                                }
                                else if (cleanName.Contains("ccs"))
                                {
                                    attr.LookupTargetTable = prefix + "_ccs";
                                }
                                else if (cleanName.Contains("user") || cleanName.Contains("responsable") || cleanName.Contains("utilisateur"))
                                {
                                    attr.LookupTargetTable = "systemuser";
                                }
                            }

                            // 3. Ensure a matching relationship exists if LookupTargetTable is resolved
                            if (!string.IsNullOrWhiteSpace(attr.LookupTargetTable) && table.Relationships != null)
                            {
                                string targetParent = SanitizeSchemaName(attr.LookupTargetTable);
                                bool relExists = table.Relationships.Any(r => 
                                    string.Equals(r.ParentTable, targetParent, StringComparison.OrdinalIgnoreCase) &&
                                    (string.Equals(r.LookupAttributeSchemaName, attr.SchemaName, StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(r.LookupAttributeSchemaName, attr.SchemaName + "id", StringComparison.OrdinalIgnoreCase)));

                                if (!relExists)
                                {
                                    table.Relationships.Add(new RelationshipPlan
                                    {
                                        RelationshipType = "ManyToOne",
                                        ParentTable = targetParent,
                                        ChildTable = table.SchemaName,
                                        LookupAttributeSchemaName = attr.SchemaName,
                                        LookupAttributeDisplayName = attr.DisplayName ?? "Lookup",
                                        Description = string.Format("Auto-linked relation from {0} to {1}", table.SchemaName, targetParent),
                                        IsSelected = true
                                    });
                                }
                            }
                        }
                    }
                }

                // Point 1: Reverse-Sync Relationships into Attributes
                if (table.Relationships != null)
                {
                    if (table.Attributes == null) table.Attributes = new System.Collections.Generic.List<AttributePlan>();

                    // Standard CRM internal lookup attributes to skip adding as custom columns
                    var systemLookupAttrs = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        "ownerid", "owninguser", "owningteam", "owningbusinessunit", 
                        "businessunitid", "transactioncurrencyid", "parentcustomerid", 
                        "regardingobjectid", "createdby", "modifiedby"
                    };

                    foreach (var rel in table.Relationships)
                    {
                        rel.ParentTable = SanitizeSchemaName(rel.ParentTable);
                        rel.ChildTable = string.IsNullOrWhiteSpace(rel.ChildTable) ? table.SchemaName : SanitizeSchemaName(rel.ChildTable);
                        rel.LookupAttributeSchemaName = SanitizeSchemaName(rel.LookupAttributeSchemaName);

                        if (!string.IsNullOrWhiteSpace(rel.LookupAttributeSchemaName) && 
                            !string.IsNullOrWhiteSpace(rel.ParentTable) &&
                            !systemLookupAttrs.Contains(rel.LookupAttributeSchemaName))
                        {
                            bool attrExists = table.Attributes.Any(a => 
                                string.Equals(a.SchemaName, rel.LookupAttributeSchemaName, StringComparison.OrdinalIgnoreCase));

                            if (!attrExists)
                            {
                                table.Attributes.Add(new AttributePlan
                                {
                                    SchemaName = rel.LookupAttributeSchemaName,
                                    DisplayName = string.IsNullOrWhiteSpace(rel.LookupAttributeDisplayName) 
                                        ? rel.ParentTable 
                                        : rel.LookupAttributeDisplayName,
                                    DataType = "Lookup",
                                    LookupTargetTable = rel.ParentTable,
                                    IsRequired = false,
                                    Description = rel.Description ?? ("Lookup to " + rel.ParentTable),
                                    IsSelected = true
                                });
                            }
                        }
                    }
                }
            }

            // Edge Case B: Auto-create missing custom target tables so no dangling Lookups occur
            var existingTableNames = new System.Collections.Generic.HashSet<string>(
                plan.Tables.Select(t => t.SchemaName), 
                StringComparer.OrdinalIgnoreCase
            );

            // Standard CRM tables that exist out-of-the-box in Dataverse
            var standardTables = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "account", "contact", "lead", "appointment", "systemuser", "businessunit", "territory", "organization"
            };

            var referencedTables = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var table in plan.Tables)
            {
                if (table.Relationships != null)
                {
                    foreach (var rel in table.Relationships)
                    {
                        if (!string.IsNullOrWhiteSpace(rel.ParentTable))
                        {
                            referencedTables.Add(rel.ParentTable);
                        }
                    }
                }

                if (table.Attributes != null)
                {
                    foreach (var attr in table.Attributes)
                    {
                        if (string.Equals(attr.DataType, "Lookup", StringComparison.OrdinalIgnoreCase) && 
                            !string.IsNullOrWhiteSpace(attr.LookupTargetTable))
                        {
                            referencedTables.Add(attr.LookupTargetTable);
                        }
                    }
                }
            }

            foreach (var target in referencedTables)
            {
                string cleanTarget = SanitizeSchemaName(target);
                if (!existingTableNames.Contains(cleanTarget) && !standardTables.Contains(cleanTarget))
                {
                    // Generate a standard reference table entry
                    string niceName = cleanTarget.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase)
                        ? cleanTarget.Substring((prefix + "_").Length)
                        : cleanTarget;

                    string displayLabel = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(niceName.Replace("_", " "));

                    var refTable = new TablePlan
                    {
                        SchemaName = cleanTarget,
                        DisplayName = displayLabel,
                        PluralName = displayLabel + "s",
                        Description = string.Format("Table de référence pour {0}", displayLabel),
                        PrimaryAttributeName = cleanTarget.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase) 
                            ? (prefix + "_name") 
                            : "name",
                        PrimaryAttributeDisplayName = "Nom",
                        IsSelected = true
                    };

                    refTable.Attributes.Add(new AttributePlan
                    {
                        SchemaName = refTable.PrimaryAttributeName,
                        DisplayName = "Nom",
                        DataType = "Text",
                        IsRequired = true,
                        MaxLength = 100,
                        IsSelected = true
                    });

                    refTable.Attributes.Add(new AttributePlan
                    {
                        SchemaName = cleanTarget.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase) 
                            ? (prefix + "_code") 
                            : "code",
                        DisplayName = "Code",
                        DataType = "Text",
                        IsRequired = false,
                        MaxLength = 50,
                        IsSelected = true
                    });

                    refTable.Attributes.Add(new AttributePlan
                    {
                        SchemaName = cleanTarget.StartsWith(prefix + "_", StringComparison.OrdinalIgnoreCase) 
                            ? (prefix + "_description") 
                            : "description",
                        DisplayName = "Description",
                        DataType = "MultilineText",
                        IsRequired = false,
                        MaxLength = 2000,
                        IsSelected = true
                    });

                    plan.Tables.Add(refTable);
                    existingTableNames.Add(cleanTarget);
                }
            }
        }

        public static string Serialize(SolutionPlan plan)
        {
            return JsonConvert.SerializeObject(plan, Formatting.Indented);
        }
    }
}
