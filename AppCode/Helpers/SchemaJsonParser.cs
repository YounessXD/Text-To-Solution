using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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
                    table.Attributes.RemoveAll(a => a == null || string.IsNullOrWhiteSpace(a.SchemaName) ||
                                                    a.SchemaName.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || 
                                                    a.SchemaName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
                    foreach (var attr in table.Attributes)
                    {
                        attr.SchemaName = SanitizeSchemaName(attr.SchemaName);
                    }
                }
                if (table.Relationships != null)
                {
                    table.Relationships.RemoveAll(r => r == null);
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
                : "ai";

            plan.Tables.RemoveAll(t => t == null);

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
                        a == null || string.IsNullOrWhiteSpace(a.SchemaName) ||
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
                        table.Relationships.RemoveAll(r => r == null);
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

        /// <summary>
        /// Safely rewrites custom table, column, lookup, relationship, view, form layout, and script prefixes
        /// when the user edits the Publisher Prefix before first deployment of a newly generated solution.
        /// Standard Dataverse tables/attributes (without the old prefix) are left untouched.
        /// </summary>
        public static void ReapplyPublisherPrefix(SolutionPlan plan, string oldPrefix, string newPrefix)
        {
            if (plan == null) return;
            string cleanNew = Regex.Replace((newPrefix ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9]", "");
            if (cleanNew.Length < 2) return;
            if (cleanNew.Length > 8) cleanNew = cleanNew.Substring(0, 8);

            string cleanOld = Regex.Replace((oldPrefix ?? string.Empty).Trim().ToLowerInvariant(), @"[^a-z0-9]", "");
            if (plan.Solution != null)
            {
                plan.Solution.PublisherPrefix = cleanNew;
            }
            if (string.IsNullOrEmpty(cleanOld) || string.Equals(cleanOld, cleanNew, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string oldP = cleanOld + "_";
            string newP = cleanNew + "_";

            Func<string, string> swap = (val) =>
            {
                if (string.IsNullOrWhiteSpace(val)) return val;
                string trimmed = val.Trim();
                if (trimmed.StartsWith(oldP, StringComparison.OrdinalIgnoreCase))
                {
                    return newP + trimmed.Substring(oldP.Length);
                }
                return trimmed;
            };

            if (plan.Tables == null) return;
            foreach (var tbl in plan.Tables)
            {
                if (tbl == null) continue;
                tbl.SchemaName = swap(tbl.SchemaName);
                tbl.PrimaryAttributeName = swap(tbl.PrimaryAttributeName);

                if (tbl.Attributes != null)
                {
                    foreach (var attr in tbl.Attributes)
                    {
                        if (attr == null) continue;
                        attr.SchemaName = swap(attr.SchemaName);
                        attr.LookupTargetTable = swap(attr.LookupTargetTable);
                    }
                }

                if (tbl.Relationships != null)
                {
                    foreach (var rel in tbl.Relationships)
                    {
                        if (rel == null) continue;
                        rel.ParentTable = swap(rel.ParentTable);
                        rel.ChildTable = swap(rel.ChildTable);
                        rel.LookupAttributeSchemaName = swap(rel.LookupAttributeSchemaName);
                    }
                }

                if (tbl.ViewColumns != null)
                {
                    for (int i = 0; i < tbl.ViewColumns.Count; i++)
                    {
                        tbl.ViewColumns[i] = swap(tbl.ViewColumns[i]);
                    }
                }

                if (tbl.ClientScripts != null)
                {
                    foreach (var sc in tbl.ClientScripts)
                    {
                        if (sc == null) continue;
                        sc.ScriptName = swap(sc.ScriptName);
                        sc.TargetTable = swap(sc.TargetTable);
                        if (!string.IsNullOrEmpty(sc.JavaScriptCode))
                        {
                            sc.JavaScriptCode = Regex.Replace(sc.JavaScriptCode, @"\b" + Regex.Escape(oldP), newP, RegexOptions.IgnoreCase);
                        }
                        if (sc.EventHandlers != null)
                        {
                            foreach (var eh in sc.EventHandlers)
                            {
                                if (eh == null) continue;
                                eh.FunctionName = swap(eh.FunctionName);
                                eh.FieldTarget = swap(eh.FieldTarget);
                            }
                        }
                    }
                }

                if (tbl.FormLayout != null && tbl.FormLayout.Tabs != null)
                {
                    foreach (var tab in tbl.FormLayout.Tabs)
                    {
                        if (tab == null || tab.Sections == null) continue;
                        foreach (var sec in tab.Sections)
                        {
                            if (sec == null) continue;
                            if (sec.Rows != null)
                            {
                                foreach (var row in sec.Rows)
                                {
                                    if (row == null) continue;
                                    for (int i = 0; i < row.Count; i++) row[i] = swap(row[i]);
                                }
                            }
                            if (sec.Subgrids != null)
                            {
                                foreach (var sg in sec.Subgrids)
                                {
                                    if (sg == null) continue;
                                    sg.TargetEntity = swap(sg.TargetEntity);
                                    sg.RelationshipName = swap(sg.RelationshipName);
                                }
                            }
                        }
                    }
                }
            }
        }

        public static ComponentAction ParseAction(string action)
        {
            if (string.IsNullOrWhiteSpace(action)) return ComponentAction.Update;
            string a = action.Trim().ToLowerInvariant();
            if (a.Contains("delete") || a.Contains("remove") || a == "del") return ComponentAction.Delete;
            if (a.Contains("create") || a.Contains("add") || a == "new") return ComponentAction.Create;
            if (a.Contains("unchange") || a == "none" || a == "same") return ComponentAction.Unchanged;
            return ComponentAction.Update;
        }

        public static SolutionPlan ApplyAssistantDelta(string rawJson, SolutionPlan currentPlan)
        {
            if (currentPlan == null) currentPlan = new SolutionPlan();
            if (currentPlan.Tables == null) currentPlan.Tables = new List<TablePlan>();
            string cleaned = CleanJsonString(rawJson);
            if (string.IsNullOrWhiteSpace(cleaned)) return currentPlan;

            try
            {
                var jObj = Newtonsoft.Json.Linq.JObject.Parse(cleaned);

                string summary = (string)jObj["summary"];
                if (!string.IsNullOrEmpty(summary))
                {
                    currentPlan.Summary = summary;
                }

                var tablesArray = jObj["tables"] as Newtonsoft.Json.Linq.JArray;
                if (tablesArray != null)
                {
                    foreach (Newtonsoft.Json.Linq.JObject tObj in tablesArray)
                    {
                        string schemaName = (string)tObj["schemaName"];
                        if (string.IsNullOrWhiteSpace(schemaName)) continue;
                        schemaName = schemaName.ToLowerInvariant().Trim();

                        string actionStr = (string)tObj["action"] ?? "Update";
                        var tableAction = ParseAction(actionStr);

                        var existingTable = currentPlan.Tables.FirstOrDefault(t => 
                            string.Equals(t.SchemaName, schemaName, StringComparison.OrdinalIgnoreCase));

                        if (existingTable != null)
                        {
                            if (tableAction == ComponentAction.Delete)
                            {
                                existingTable.Action = ComponentAction.Delete;
                                continue;
                            }

                            existingTable.Action = ComponentAction.Update;
                            if (tObj["displayName"] != null) existingTable.DisplayName = (string)tObj["displayName"];
                            if (tObj["pluralName"] != null) existingTable.PluralName = (string)tObj["pluralName"];
                            if (tObj["description"] != null) existingTable.Description = (string)tObj["description"];

                            // ViewColumns (List View / Grid Columns)
                            var viewColsToken = tObj["viewColumns"] ?? tObj["view_columns"] ?? tObj["views"] ?? tObj["listColumns"];
                            var viewColsArr = viewColsToken as Newtonsoft.Json.Linq.JArray;
                            if (viewColsArr != null)
                            {
                                var parsedCols = new List<string>();
                                foreach (var c in viewColsArr)
                                {
                                    string colStr = (string)c;
                                    if (!string.IsNullOrWhiteSpace(colStr))
                                    {
                                        parsedCols.Add(colStr.Trim());
                                    }
                                }
                                if (parsedCols.Count > 0)
                                {
                                    existingTable.ViewColumns = parsedCols;
                                    existingTable.Action = ComponentAction.Update;
                                }
                            }

                            // Attributes
                            var attrsArr = tObj["attributes"] as Newtonsoft.Json.Linq.JArray;
                            if (attrsArr != null)
                            {
                                foreach (Newtonsoft.Json.Linq.JObject aObj in attrsArr)
                                {
                                    string aSchema = (string)aObj["schemaName"];
                                    if (string.IsNullOrWhiteSpace(aSchema)) continue;
                                    aSchema = aSchema.ToLowerInvariant().Trim();

                                    string aActionStr = (string)aObj["action"] ?? "Update";
                                    var aAction = ParseAction(aActionStr);

                                    var existingAttr = existingTable.Attributes.FirstOrDefault(a => 
                                        string.Equals(a.SchemaName, aSchema, StringComparison.OrdinalIgnoreCase));

                                    if (existingAttr != null)
                                    {
                                        existingAttr.Action = aAction;
                                        if (aAction == ComponentAction.Update)
                                        {
                                            if (aObj["displayName"] != null) existingAttr.DisplayName = (string)aObj["displayName"];
                                            if (aObj["dataType"] != null) existingAttr.DataType = (string)aObj["dataType"];
                                            if (aObj["isRequired"] != null) existingAttr.IsRequired = (bool)aObj["isRequired"];
                                            if (aObj["maxLength"] != null) existingAttr.MaxLength = (int?)aObj["maxLength"];
                                            if (aObj["description"] != null) existingAttr.Description = (string)aObj["description"];

                                            var choiceArr = aObj["choiceOptions"] as Newtonsoft.Json.Linq.JArray;
                                            if (choiceArr != null)
                                            {
                                                existingAttr.ChoiceOptions = choiceArr.Select(c => (string)c).Where(s => !string.IsNullOrEmpty(s)).ToList();
                                            }
                                        }
                                    }
                                    else
                                    {
                                        var newAttr = new AttributePlan
                                        {
                                            SchemaName = aSchema,
                                            DisplayName = (string)aObj["displayName"] ?? aSchema,
                                            DataType = (string)aObj["dataType"] ?? "Text",
                                            IsRequired = (bool?)aObj["isRequired"] ?? false,
                                            MaxLength = (int?)aObj["maxLength"],
                                            Description = (string)aObj["description"] ?? string.Empty,
                                            Action = ComponentAction.Create,
                                            IsSelected = true
                                        };

                                        var choiceArr = aObj["choiceOptions"] as Newtonsoft.Json.Linq.JArray;
                                        if (choiceArr != null)
                                        {
                                            newAttr.ChoiceOptions = choiceArr.Select(c => (string)c).Where(s => !string.IsNullOrEmpty(s)).ToList();
                                        }

                                        existingTable.Attributes.Add(newAttr);
                                    }
                                }
                            }

                            // Relationships
                            var relsArr = tObj["relationships"] as Newtonsoft.Json.Linq.JArray;
                            if (relsArr != null)
                            {
                                foreach (Newtonsoft.Json.Linq.JObject rObj in relsArr)
                                {
                                    string pTable = (string)rObj["parentTable"];
                                    string lAttr = (string)rObj["lookupAttributeSchemaName"];
                                    string rActionStr = (string)rObj["action"] ?? "Create";
                                    var rAction = ParseAction(rActionStr);

                                    var existingRel = existingTable.Relationships.FirstOrDefault(r => 
                                        (!string.IsNullOrEmpty(lAttr) && string.Equals(r.LookupAttributeSchemaName, lAttr, StringComparison.OrdinalIgnoreCase)) ||
                                        (!string.IsNullOrEmpty(pTable) && string.Equals(r.ParentTable, pTable, StringComparison.OrdinalIgnoreCase)));

                                    if (existingRel != null)
                                    {
                                        existingRel.Action = rAction;
                                    }
                                    else if (rAction != ComponentAction.Delete)
                                    {
                                        existingTable.Relationships.Add(new RelationshipPlan
                                        {
                                            ParentTable = pTable ?? string.Empty,
                                            ChildTable = schemaName,
                                            LookupAttributeSchemaName = lAttr ?? (schemaName + "_parentid"),
                                            LookupAttributeDisplayName = (string)rObj["lookupAttributeDisplayName"] ?? "Parent Record",
                                            Description = (string)rObj["description"] ?? string.Empty,
                                            Action = ComponentAction.Create,
                                            IsSelected = true
                                        });
                                    }
                                }
                            }

                            // Form Operations & Form Layout (State-Preserving Surgical Patching)
                            var formOpsToken = tObj["formOperations"] ?? tObj["form_operations"] ?? tObj["operations"];
                            var parsedFormOps = new List<FormOperation>();
                            var opsArr = formOpsToken as Newtonsoft.Json.Linq.JArray;
                            if (opsArr != null)
                            {
                                foreach (var item in opsArr)
                                {
                                    var opObj = item as Newtonsoft.Json.Linq.JObject;
                                    if (opObj == null) continue;

                                    var formOp = new FormOperation
                                    {
                                        Op = ((string)opObj["op"] ?? string.Empty).ToLowerInvariant().Trim(),
                                        Tab = (string)opObj["tab"] ?? "Général",
                                        Section = (string)opObj["section"] ?? string.Empty,
                                        DisplayName = (string)opObj["displayName"] ?? (string)opObj["label"] ?? string.Empty,
                                        AfterSection = (string)opObj["afterSection"] ?? (string)opObj["after_section"] ?? string.Empty,
                                        Columns = (int?)opObj["columns"] ?? 1,
                                        Field = ((string)opObj["field"] ?? string.Empty).ToLowerInvariant().Trim(),
                                        AfterField = ((string)opObj["afterField"] ?? (string)opObj["after_field"] ?? string.Empty).Trim(),
                                        BeforeField = ((string)opObj["beforeField"] ?? (string)opObj["before_field"] ?? string.Empty).Trim(),
                                        Index = (int?)opObj["index"] ?? (int?)opObj["position"]
                                    };

                                    var sgToken = opObj["subgrid"];
                                    if (sgToken != null)
                                    {
                                        if (sgToken.Type == Newtonsoft.Json.Linq.JTokenType.String)
                                        {
                                            string sgStr = (string)sgToken;
                                            formOp.SubgridName = sgStr;
                                            formOp.Subgrid = new SubgridPlan { Name = sgStr, Label = sgStr };
                                        }
                                        else if (sgToken.Type == Newtonsoft.Json.Linq.JTokenType.Object)
                                        {
                                            formOp.Subgrid = sgToken.ToObject<SubgridPlan>();
                                            if (formOp.Subgrid != null)
                                            {
                                                formOp.SubgridName = formOp.Subgrid.Name;
                                            }
                                        }
                                    }
                                    else if (formOp.Op.Contains("subgrid"))
                                    {
                                        formOp.SubgridName = formOp.Section;
                                        formOp.Subgrid = new SubgridPlan { Name = formOp.Section, Label = formOp.DisplayName };
                                    }

                                    parsedFormOps.Add(formOp);
                                }
                            }

                            if (parsedFormOps.Count > 0)
                            {
                                if (existingTable.FormOperations == null) existingTable.FormOperations = new List<FormOperation>();
                                existingTable.FormOperations.AddRange(parsedFormOps);
                                existingTable.Action = ComponentAction.Update;

                                if (existingTable.FormLayout != null)
                                {
                                    ApplyFormOperationsToLayout(existingTable.FormLayout, parsedFormOps, existingTable);
                                }
                            }
                            else if (tObj["formLayout"] != null && (existingTable.FormOperations == null || existingTable.FormOperations.Count == 0))
                            {
                                // Fallback only if no formOperations were supplied
                                try
                                {
                                    var layout = tObj["formLayout"].ToObject<FormLayoutPlan>();
                                    if (layout != null && layout.Tabs != null && layout.Tabs.Count > 0)
                                    {
                                        existingTable.FormLayout = MergeFormLayout(existingTable.FormLayout, layout, existingTable);
                                        existingTable.Action = ComponentAction.Update;
                                    }
                                }
                                catch { }
                            }

                            // Clean deleted fields from FormLayout
                            if (existingTable.FormLayout != null && existingTable.FormLayout.Tabs != null && existingTable.Attributes != null)
                            {
                                var deletedAttrs = new HashSet<string>(existingTable.Attributes
                                    .Where(a => a.Action == ComponentAction.Delete && !string.IsNullOrWhiteSpace(a.SchemaName))
                                    .Select(a => a.SchemaName.ToLowerInvariant().Trim()), StringComparer.OrdinalIgnoreCase);

                                if (deletedAttrs.Count > 0)
                                {
                                    foreach (var tab in existingTable.FormLayout.Tabs)
                                    {
                                        if (tab.Sections != null)
                                        {
                                            foreach (var sec in tab.Sections)
                                            {
                                                if (sec.Fields != null)
                                                {
                                                    sec.Fields.RemoveAll(f => deletedAttrs.Contains(f.ToLowerInvariant().Trim()));
                                                }
                                            }
                                        }
                                    }
                                }
                            }

                            // Script Patches & Client Scripts (State-Preserving Surgical Patching)
                            var scriptPatchesToken = tObj["scriptPatches"] ?? tObj["script_patches"] ?? tObj["patches"];
                            var parsedPatches = new List<ScriptPatch>();

                            var patchArr = scriptPatchesToken as Newtonsoft.Json.Linq.JArray;
                            if (patchArr != null)
                            {
                                foreach (var pItem in patchArr)
                                {
                                    var pObj = pItem as Newtonsoft.Json.Linq.JObject;
                                    if (pObj == null) continue;

                                    var patch = new ScriptPatch
                                    {
                                        Action = ((string)pObj["action"] ?? string.Empty).ToLowerInvariant().Trim(),
                                        FunctionName = ((string)pObj["functionName"] ?? (string)pObj["function_name"] ?? string.Empty).Trim(),
                                        NewCode = (string)pObj["newCode"] ?? (string)pObj["new_code"] ?? (string)pObj["code"] ?? string.Empty
                                    };

                                    if (!string.IsNullOrEmpty(patch.Action))
                                    {
                                        parsedPatches.Add(patch);
                                    }
                                }
                            }

                            var scriptsArr = tObj["clientScripts"] as Newtonsoft.Json.Linq.JArray;
                            if (scriptsArr != null)
                            {
                                foreach (Newtonsoft.Json.Linq.JObject sObj in scriptsArr)
                                {
                                    string sName = (string)sObj["scriptName"];
                                    string sActionStr = (string)sObj["action"] ?? "Update";
                                    var sAction = ParseAction(sActionStr);

                                    var innerPatches = sObj["scriptPatches"] as Newtonsoft.Json.Linq.JArray;
                                    if (innerPatches != null)
                                    {
                                        foreach (Newtonsoft.Json.Linq.JObject ipObj in innerPatches)
                                        {
                                            var ip = new ScriptPatch
                                            {
                                                Action = ((string)ipObj["action"] ?? string.Empty).ToLowerInvariant().Trim(),
                                                FunctionName = ((string)ipObj["functionName"] ?? string.Empty).Trim(),
                                                NewCode = (string)ipObj["newCode"] ?? string.Empty
                                            };
                                            if (!string.IsNullOrEmpty(ip.Action)) parsedPatches.Add(ip);
                                        }
                                    }

                                    var existingScript = existingTable.ClientScripts.FirstOrDefault(s => 
                                        (!string.IsNullOrEmpty(sName) && string.Equals(s.ScriptName, sName, StringComparison.OrdinalIgnoreCase)) ||
                                        string.Equals(s.TargetTable, schemaName, StringComparison.OrdinalIgnoreCase));

                                    if (existingScript != null)
                                    {
                                        existingScript.Action = sAction;
                                        if (parsedPatches.Count == 0 && sObj["javaScriptCode"] != null)
                                        {
                                            existingScript.JavaScriptCode = (string)sObj["javaScriptCode"];
                                        }

                                        var handlersArr = sObj["eventHandlers"] as Newtonsoft.Json.Linq.JArray;
                                        if (handlersArr != null)
                                        {
                                            existingScript.EventHandlers = handlersArr.ToObject<System.Collections.Generic.List<ScriptEventHandlerPlan>>();
                                        }
                                    }
                                    else if (sAction != ComponentAction.Delete)
                                    {
                                        var newScript = sObj.ToObject<ClientScriptPlan>();
                                        if (newScript != null)
                                        {
                                            newScript.TargetTable = schemaName;
                                            newScript.Action = ComponentAction.Create;
                                            existingTable.ClientScripts.Add(newScript);
                                        }
                                    }
                                }
                            }

                            if (parsedPatches.Count > 0)
                            {
                                if (existingTable.ScriptPatches == null) existingTable.ScriptPatches = new List<ScriptPatch>();
                                existingTable.ScriptPatches.AddRange(parsedPatches);
                                existingTable.Action = ComponentAction.Update;

                                var targetScript = existingTable.ClientScripts != null ? existingTable.ClientScripts.FirstOrDefault() : null;
                                if (targetScript == null)
                                {
                                    string pfx = currentPlan.Solution != null ? currentPlan.Solution.PublisherPrefix : "dxc";
                                    targetScript = new ClientScriptPlan
                                    {
                                        ScriptName = string.Format("{0}_{1}_scripts.js", pfx, existingTable.SchemaName),
                                        DisplayName = string.Format("{0} Form Scripts", existingTable.DisplayName),
                                        TargetTable = existingTable.SchemaName,
                                        Action = ComponentAction.Update
                                    };
                                    if (existingTable.ClientScripts == null) existingTable.ClientScripts = new List<ClientScriptPlan>();
                                    existingTable.ClientScripts.Add(targetScript);
                                }

                                if (targetScript.ScriptPatches == null) targetScript.ScriptPatches = new List<ScriptPatch>();
                                targetScript.ScriptPatches.AddRange(parsedPatches);
                                targetScript.Action = ComponentAction.Update;

                                string baseJs = !string.IsNullOrEmpty(targetScript.BaselineJavaScriptCode)
                                    ? targetScript.BaselineJavaScriptCode
                                    : targetScript.JavaScriptCode;

                                targetScript.JavaScriptCode = ApplyScriptPatches(baseJs, parsedPatches);
                                SanitizeClientScript(targetScript);
                            }
                        }
                        else
                        {
                            // Brand new table added via AI Assistant
                            try
                            {
                                var newTable = tObj.ToObject<TablePlan>();
                                if (newTable != null)
                                {
                                    newTable.Action = ComponentAction.Create;
                                    newTable.IsSelected = true;
                                    if (newTable.Attributes != null)
                                    {
                                        foreach (var a in newTable.Attributes) a.Action = ComponentAction.Create;
                                    }
                                    if (newTable.Relationships != null)
                                    {
                                        foreach (var r in newTable.Relationships) r.Action = ComponentAction.Create;
                                    }
                                    if (newTable.ClientScripts != null)
                                    {
                                        foreach (var s in newTable.ClientScripts) s.Action = ComponentAction.Create;
                                    }
                                    var vcToken = tObj["viewColumns"] ?? tObj["view_columns"] ?? tObj["views"] ?? tObj["listColumns"];
                                    var vcArr = vcToken as Newtonsoft.Json.Linq.JArray;
                                    if (vcArr != null)
                                    {
                                        newTable.ViewColumns = vcArr
                                            .Select(c => (string)c)
                                            .Where(s => !string.IsNullOrWhiteSpace(s))
                                            .Select(s => s.Trim())
                                            .ToList();
                                    }
                                    currentPlan.Tables.Add(newTable);
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to apply AI Assistant delta patch: " + ex.Message, ex);
            }

            return currentPlan;
        }

        public static FormLayoutPlan MergeFormLayout(FormLayoutPlan current, FormLayoutPlan incoming, TablePlan table)
        {
            if (incoming == null || incoming.Tabs == null || incoming.Tabs.Count == 0)
                return current ?? new FormLayoutPlan();

            if (current == null || current.Tabs == null || current.Tabs.Count == 0)
                return incoming;

            // Deleted attribute names to exclude
            var deletedAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (table != null && table.Attributes != null)
            {
                foreach (var a in table.Attributes)
                {
                    if (a.Action == ComponentAction.Delete && !string.IsNullOrWhiteSpace(a.SchemaName))
                        deletedAttrs.Add(a.SchemaName.ToLowerInvariant().Trim());
                }
            }

            string primaryName = string.Empty;
            string pkGuid = string.Empty;
            if (table != null)
            {
                if (!string.IsNullOrWhiteSpace(table.PrimaryAttributeName))
                    primaryName = table.PrimaryAttributeName.ToLowerInvariant().Trim();
                else if (!string.IsNullOrWhiteSpace(table.SchemaName))
                    primaryName = (table.SchemaName + "name").ToLowerInvariant().Trim();

                if (!string.IsNullOrWhiteSpace(table.SchemaName))
                    pkGuid = (table.SchemaName + "id").ToLowerInvariant().Trim();
            }

            Func<string, bool> isSystemOrPk = delegate(string fn)
            {
                if (string.IsNullOrWhiteSpace(fn)) return true;
                string lower = fn.ToLowerInvariant().Trim();
                if (!string.IsNullOrEmpty(pkGuid) && lower == pkGuid) return true;
                return lower == "createdon" || lower == "createdby" || lower == "createdonbehalfby" ||
                       lower == "modifiedon" || lower == "modifiedby" || lower == "modifiedonbehalfby" ||
                       lower == "transactioncurrencyid" || lower == "exchangerate" ||
                       lower == "statecode" || lower == "statuscode" ||
                       lower == "ownerid" || lower == "owningbusinessunit" || lower == "owninguser" || lower == "owningteam" ||
                       lower == "versionnumber" || lower == "importsequencenumber" || lower == "overriddencreatedon" ||
                       lower.EndsWith("_base");
            };

            var mergedTabs = new List<FormTabPlan>();

            // Map incoming tabs by name and display name for quick lookup
            var incomingTabMap = new Dictionary<string, FormTabPlan>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in incoming.Tabs)
            {
                if (string.Equals(t.Action, "Delete", StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrWhiteSpace(t.Name)) incomingTabMap[t.Name.Trim()] = t;
                if (!string.IsNullOrWhiteSpace(t.DisplayName)) incomingTabMap[t.DisplayName.Trim()] = t;
            }

            var processedIncomingTabs = new HashSet<FormTabPlan>();

            // 1. Process incoming tabs in the EXACT order returned by the AI
            foreach (var incTab in incoming.Tabs)
            {
                if (string.Equals(incTab.Action, "Delete", StringComparison.OrdinalIgnoreCase)) continue;
                processedIncomingTabs.Add(incTab);

                FormTabPlan matchedCurrentTab = null;
                if (current.Tabs != null)
                {
                    matchedCurrentTab = current.Tabs.FirstOrDefault(t =>
                        (!string.IsNullOrWhiteSpace(t.Name) && string.Equals(t.Name.Trim(), incTab.Name != null ? incTab.Name.Trim() : "", StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrWhiteSpace(t.DisplayName) && string.Equals(t.DisplayName.Trim(), incTab.DisplayName != null ? incTab.DisplayName.Trim() : "", StringComparison.OrdinalIgnoreCase)));
                }

                var mergedTab = new FormTabPlan
                {
                    Name = !string.IsNullOrWhiteSpace(incTab.Name) ? incTab.Name : (matchedCurrentTab != null ? matchedCurrentTab.Name : "tab_general"),
                    DisplayName = !string.IsNullOrWhiteSpace(incTab.DisplayName) ? incTab.DisplayName : (matchedCurrentTab != null ? matchedCurrentTab.DisplayName : "General"),
                    Expanded = incTab.Expanded,
                    Visible = incTab.Visible
                };

                var curSecMap = new Dictionary<string, FormSectionPlan>(StringComparer.OrdinalIgnoreCase);
                if (matchedCurrentTab != null && matchedCurrentTab.Sections != null)
                {
                    foreach (var s in matchedCurrentTab.Sections)
                    {
                        if (!string.IsNullOrWhiteSpace(s.Name)) curSecMap[s.Name.Trim()] = s;
                        if (!string.IsNullOrWhiteSpace(s.DisplayName)) curSecMap[s.DisplayName.Trim()] = s;
                    }
                }

                // TRUST incoming.Sections: Only include sections present in incoming layout!
                // If a section was omitted by the AI or has Action == Delete, it is DELETED!
                if (incTab.Sections != null)
                {
                    foreach (var incSec in incTab.Sections)
                    {
                        // Explicit section deletion check
                        if (string.Equals(incSec.Action, "Delete", StringComparison.OrdinalIgnoreCase))
                            continue;

                        FormSectionPlan matchedCurSec = null;
                        if (!string.IsNullOrWhiteSpace(incSec.Name) && curSecMap.ContainsKey(incSec.Name.Trim()))
                            matchedCurSec = curSecMap[incSec.Name.Trim()];
                        else if (!string.IsNullOrWhiteSpace(incSec.DisplayName) && curSecMap.ContainsKey(incSec.DisplayName.Trim()))
                            matchedCurSec = curSecMap[incSec.DisplayName.Trim()];

                        var mergedSec = new FormSectionPlan
                        {
                            Name = !string.IsNullOrWhiteSpace(incSec.Name) ? incSec.Name : (matchedCurSec != null ? matchedCurSec.Name : ("sec_" + Guid.NewGuid().ToString("N").Substring(0, 8))),
                            DisplayName = !string.IsNullOrWhiteSpace(incSec.DisplayName) ? incSec.DisplayName : (matchedCurSec != null ? matchedCurSec.DisplayName : "Section"),
                            Columns = incSec.Columns > 0 ? incSec.Columns : (matchedCurSec != null && matchedCurSec.Columns > 0 ? matchedCurSec.Columns : 1),
                            Visible = incSec.Visible,
                            ShowLabel = incSec.ShowLabel
                        };

                        var secFields = new List<string>();
                        if (incSec.Fields != null)
                        {
                            foreach (var f in incSec.Fields)
                            {
                                if (string.IsNullOrWhiteSpace(f)) continue;
                                string fn = f.ToLowerInvariant().Trim();
                                if (isSystemOrPk(fn)) continue;
                                if (!deletedAttrs.Contains(fn) && !secFields.Contains(fn))
                                    secFields.Add(fn);
                            }
                        }

                        // If this section originally contained primaryName, ensure primaryName is preserved
                        if (!string.IsNullOrEmpty(primaryName) && matchedCurSec != null && matchedCurSec.Fields != null)
                        {
                            bool hadPrimary = matchedCurSec.Fields.Any(f => string.Equals(f.Trim(), primaryName, StringComparison.OrdinalIgnoreCase));
                            if (hadPrimary && !secFields.Contains(primaryName))
                            {
                                secFields.Insert(0, primaryName);
                            }
                        }

                        // Subgrids: TRUST incoming subgrids!
                        // If incSec.Subgrids is empty [] (or deleted), it remains empty and does NOT resurrect old subgrids!
                        var subgrids = new List<SubgridPlan>();
                        if (incSec.Subgrids != null)
                        {
                            foreach (var sub in incSec.Subgrids)
                            {
                                if (sub == null) continue;
                                if (string.Equals(sub.Action, "Delete", StringComparison.OrdinalIgnoreCase)) continue;
                                subgrids.Add(sub);
                            }
                        }

                        mergedSec.Fields = secFields;
                        mergedSec.Subgrids = subgrids;
                        mergedTab.Sections.Add(mergedSec);
                    }
                }

                mergedTabs.Add(mergedTab);
            }

            // 2. Preserve any other tabs from current that were completely untouched by incoming layout
            if (current.Tabs != null)
            {
                foreach (var curTab in current.Tabs)
                {
                    if (!string.IsNullOrWhiteSpace(curTab.Name) && incomingTabMap.ContainsKey(curTab.Name.Trim()))
                        continue;
                    if (!string.IsNullOrWhiteSpace(curTab.DisplayName) && incomingTabMap.ContainsKey(curTab.DisplayName.Trim()))
                        continue;

                    // Clean lingering system fields from untouched tab
                    if (curTab.Sections != null)
                    {
                        foreach (var sec in curTab.Sections)
                        {
                            if (sec.Fields != null)
                            {
                                sec.Fields.RemoveAll(f => deletedAttrs.Contains(f.ToLowerInvariant().Trim()) || isSystemOrPk(f));
                            }
                        }
                    }
                    mergedTabs.Add(curTab);
                }
            }

            return new FormLayoutPlan { Tabs = mergedTabs };
        }

        private static void InsertFieldIntoList(List<string> fieldList, string fieldName, string afterField, string beforeField, int? index)
        {
            if (fieldList == null || string.IsNullOrWhiteSpace(fieldName)) return;
            string cleanField = fieldName.ToLowerInvariant().Trim();
            int insertAt = -1;

            if (!string.IsNullOrWhiteSpace(afterField))
            {
                int targetIdx = fieldList.FindIndex(f => string.Equals(f.Trim(), afterField.Trim(), StringComparison.OrdinalIgnoreCase));
                if (targetIdx >= 0)
                {
                    insertAt = targetIdx + 1;
                }
            }
            else if (!string.IsNullOrWhiteSpace(beforeField))
            {
                int targetIdx = fieldList.FindIndex(f => string.Equals(f.Trim(), beforeField.Trim(), StringComparison.OrdinalIgnoreCase));
                if (targetIdx >= 0)
                {
                    insertAt = targetIdx;
                }
            }
            else if (index.HasValue)
            {
                int idx = index.Value > 0 ? index.Value - 1 : 0;
                if (idx > fieldList.Count) idx = fieldList.Count;
                insertAt = idx;
            }

            if (insertAt >= 0 && insertAt <= fieldList.Count)
            {
                fieldList.Insert(insertAt, cleanField);
            }
            else
            {
                fieldList.Add(cleanField);
            }
        }

        public static void ApplyFormOperationsToLayout(FormLayoutPlan layout, List<FormOperation> operations, TablePlan table)
        {
            if (layout == null || operations == null || operations.Count == 0) return;
            if (layout.Tabs == null) layout.Tabs = new List<FormTabPlan>();

            foreach (var op in operations)
            {
                if (op == null || string.IsNullOrWhiteSpace(op.Op)) continue;
                string action = op.Op.ToLowerInvariant().Trim();

                // 1. ADD SECTION
                if (action == "add_section")
                {
                    string targetTabName = !string.IsNullOrWhiteSpace(op.Tab) ? op.Tab.Trim() : "Général";
                    var tab = layout.Tabs.FirstOrDefault(t => 
                        string.Equals(t.Name, targetTabName, StringComparison.OrdinalIgnoreCase) || 
                        string.Equals(t.DisplayName, targetTabName, StringComparison.OrdinalIgnoreCase));

                    if (tab == null)
                    {
                        if (layout.Tabs.Count > 0)
                        {
                            tab = layout.Tabs[0];
                        }
                        else
                        {
                            tab = new FormTabPlan { Name = "tab_general", DisplayName = targetTabName, Sections = new List<FormSectionPlan>() };
                            layout.Tabs.Add(tab);
                        }
                    }

                    if (tab.Sections == null) tab.Sections = new List<FormSectionPlan>();

                    // Avoid duplicate section
                    var existingSec = tab.Sections.FirstOrDefault(s => 
                        (!string.IsNullOrWhiteSpace(op.Section) && string.Equals(s.Name, op.Section, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrWhiteSpace(op.DisplayName) && string.Equals(s.DisplayName, op.DisplayName, StringComparison.OrdinalIgnoreCase)));

                    if (existingSec != null)
                    {
                        if (op.Columns > 0) existingSec.Columns = op.Columns;
                        if (!string.IsNullOrWhiteSpace(op.DisplayName)) existingSec.DisplayName = op.DisplayName;
                        if (!string.IsNullOrWhiteSpace(op.Field) && !existingSec.Fields.Contains(op.Field.ToLowerInvariant().Trim()))
                        {
                            existingSec.Fields.Add(op.Field.ToLowerInvariant().Trim());
                        }
                        if (op.Subgrid != null)
                        {
                            if (existingSec.Subgrids == null) existingSec.Subgrids = new List<SubgridPlan>();
                            if (!existingSec.Subgrids.Any(sg => string.Equals(sg.Name, op.Subgrid.Name, StringComparison.OrdinalIgnoreCase)))
                                existingSec.Subgrids.Add(op.Subgrid);
                        }
                        continue;
                    }

                    var newSec = new FormSectionPlan
                    {
                        Name = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : "sec_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                        DisplayName = !string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName.Trim() : op.Section,
                        Columns = op.Columns > 0 ? op.Columns : 1,
                        Fields = new List<string>(),
                        Subgrids = new List<SubgridPlan>()
                    };

                    if (!string.IsNullOrWhiteSpace(op.Field))
                    {
                        newSec.Fields.Add(op.Field.ToLowerInvariant().Trim());
                    }
                    if (op.Subgrid != null)
                    {
                        newSec.Subgrids.Add(op.Subgrid);
                    }

                    int insertIdx = -1;
                    if (!string.IsNullOrWhiteSpace(op.AfterSection))
                    {
                        insertIdx = tab.Sections.FindIndex(s => 
                            string.Equals(s.Name, op.AfterSection.Trim(), StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(s.DisplayName, op.AfterSection.Trim(), StringComparison.OrdinalIgnoreCase));
                    }

                    if (insertIdx >= 0)
                    {
                        tab.Sections.Insert(insertIdx + 1, newSec);
                    }
                    else
                    {
                        tab.Sections.Add(newSec);
                    }
                }
                // 2. DELETE SECTION
                else if (action == "delete_section" || action == "remove_section")
                {
                    string targetSec = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : op.DisplayName;
                    if (string.IsNullOrWhiteSpace(targetSec)) continue;

                    foreach (var tab in layout.Tabs)
                    {
                        if (tab.Sections != null)
                        {
                            tab.Sections.RemoveAll(s => 
                                string.Equals(s.Name, targetSec, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(s.DisplayName, targetSec, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                }
                // 3. UPDATE SECTION
                else if (action == "update_section")
                {
                    string targetSec = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : op.DisplayName;
                    if (string.IsNullOrWhiteSpace(targetSec)) continue;

                    foreach (var tab in layout.Tabs)
                    {
                        if (tab.Sections != null)
                        {
                            var s = tab.Sections.FirstOrDefault(sec => 
                                string.Equals(sec.Name, targetSec, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(sec.DisplayName, targetSec, StringComparison.OrdinalIgnoreCase));
                            if (s != null)
                            {
                                if (!string.IsNullOrWhiteSpace(op.DisplayName)) s.DisplayName = op.DisplayName.Trim();
                                if (op.Columns > 0) s.Columns = op.Columns;
                                break;
                            }
                        }
                    }
                }
                // 4. ADD FIELD
                else if (action == "add_field")
                {
                    if (string.IsNullOrWhiteSpace(op.Field)) continue;
                    string fieldName = op.Field.ToLowerInvariant().Trim();
                    string targetSec = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : string.Empty;

                    FormSectionPlan targetSection = null;
                    if (!string.IsNullOrEmpty(targetSec))
                    {
                        foreach (var tab in layout.Tabs)
                        {
                            if (tab.Sections != null)
                            {
                                targetSection = tab.Sections.FirstOrDefault(s => 
                                    string.Equals(s.Name, targetSec, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(s.DisplayName, targetSec, StringComparison.OrdinalIgnoreCase));
                                if (targetSection != null) break;
                            }
                        }
                    }

                    if (targetSection == null)
                    {
                        // Fallback to first section of first tab
                        if (layout.Tabs.Count > 0 && layout.Tabs[0].Sections != null && layout.Tabs[0].Sections.Count > 0)
                        {
                            targetSection = layout.Tabs[0].Sections[0];
                        }
                    }

                    if (targetSection != null)
                    {
                        if (targetSection.Fields == null) targetSection.Fields = new List<string>();
                        int existingIdx = targetSection.Fields.FindIndex(f => string.Equals(f.Trim(), fieldName, StringComparison.OrdinalIgnoreCase));
                        if (existingIdx >= 0)
                        {
                            // If field exists and position is requested, reposition it
                            if (!string.IsNullOrEmpty(op.AfterField) || !string.IsNullOrEmpty(op.BeforeField) || op.Index.HasValue)
                            {
                                targetSection.Fields.RemoveAt(existingIdx);
                                InsertFieldIntoList(targetSection.Fields, fieldName, op.AfterField, op.BeforeField, op.Index);
                            }
                        }
                        else
                        {
                            InsertFieldIntoList(targetSection.Fields, fieldName, op.AfterField, op.BeforeField, op.Index);
                        }
                    }
                }
                // 4b. MOVE / REORDER FIELD
                else if (action == "move_field" || action == "reorder_field")
                {
                    if (string.IsNullOrWhiteSpace(op.Field)) continue;
                    string fieldName = op.Field.ToLowerInvariant().Trim();
                    string targetSec = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : string.Empty;

                    // Remove field from wherever it currently is in layout
                    foreach (var tab in layout.Tabs)
                    {
                        if (tab.Sections != null)
                        {
                            foreach (var s in tab.Sections)
                            {
                                if (s.Fields != null)
                                {
                                    s.Fields.RemoveAll(f => string.Equals(f.Trim(), fieldName, StringComparison.OrdinalIgnoreCase));
                                }
                            }
                        }
                    }

                    FormSectionPlan targetSection = null;
                    if (!string.IsNullOrEmpty(targetSec))
                    {
                        foreach (var tab in layout.Tabs)
                        {
                            if (tab.Sections != null)
                            {
                                targetSection = tab.Sections.FirstOrDefault(s => 
                                    string.Equals(s.Name, targetSec, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(s.DisplayName, targetSec, StringComparison.OrdinalIgnoreCase));
                                if (targetSection != null) break;
                            }
                        }
                    }

                    if (targetSection == null)
                    {
                        if (layout.Tabs.Count > 0 && layout.Tabs[0].Sections != null && layout.Tabs[0].Sections.Count > 0)
                        {
                            targetSection = layout.Tabs[0].Sections[0];
                        }
                    }

                    if (targetSection != null)
                    {
                        if (targetSection.Fields == null) targetSection.Fields = new List<string>();
                        InsertFieldIntoList(targetSection.Fields, fieldName, op.AfterField, op.BeforeField, op.Index);
                    }
                }
                // 5. REMOVE FIELD
                else if (action == "remove_field" || action == "delete_field")
                {
                    if (string.IsNullOrWhiteSpace(op.Field)) continue;
                    string fieldName = op.Field.ToLowerInvariant().Trim();

                    foreach (var tab in layout.Tabs)
                    {
                        if (tab.Sections != null)
                        {
                            foreach (var s in tab.Sections)
                            {
                                if (s.Fields != null)
                                {
                                    s.Fields.RemoveAll(f => string.Equals(f.Trim(), fieldName, StringComparison.OrdinalIgnoreCase));
                                }
                            }
                        }
                    }
                }
                // 6. ADD SUBGRID
                else if (action == "add_subgrid")
                {
                    var subgrid = op.Subgrid;
                    if (subgrid == null && !string.IsNullOrWhiteSpace(op.SubgridName))
                    {
                        subgrid = new SubgridPlan { Name = op.SubgridName, Label = op.DisplayName ?? op.SubgridName };
                    }
                    if (subgrid == null) continue;

                    string targetSec = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : string.Empty;
                    FormSectionPlan targetSection = null;

                    if (!string.IsNullOrEmpty(targetSec))
                    {
                        foreach (var tab in layout.Tabs)
                        {
                            if (tab.Sections != null)
                            {
                                targetSection = tab.Sections.FirstOrDefault(s => 
                                    string.Equals(s.Name, targetSec, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(s.DisplayName, targetSec, StringComparison.OrdinalIgnoreCase));
                                if (targetSection != null) break;
                            }
                        }
                    }

                    if (targetSection == null)
                    {
                        if (layout.Tabs.Count > 0 && layout.Tabs[0].Sections != null && layout.Tabs[0].Sections.Count > 0)
                        {
                            targetSection = layout.Tabs[0].Sections[0];
                        }
                    }

                    if (targetSection != null)
                    {
                        if (targetSection.Subgrids == null) targetSection.Subgrids = new List<SubgridPlan>();
                        targetSection.Subgrids.RemoveAll(sg => string.Equals(sg.Name, subgrid.Name, StringComparison.OrdinalIgnoreCase));
                        targetSection.Subgrids.Add(subgrid);
                    }
                }
                // 7. DELETE SUBGRID
                else if (action == "delete_subgrid" || action == "remove_subgrid")
                {
                    string sgName = !string.IsNullOrWhiteSpace(op.SubgridName) ? op.SubgridName.Trim() : (op.Subgrid != null ? op.Subgrid.Name : op.Section);
                    if (string.IsNullOrWhiteSpace(sgName)) continue;

                    foreach (var tab in layout.Tabs)
                    {
                        if (tab.Sections != null)
                        {
                            foreach (var s in tab.Sections)
                            {
                                if (s.Subgrids != null)
                                {
                                    s.Subgrids.RemoveAll(sg => string.Equals(sg.Name, sgName, StringComparison.OrdinalIgnoreCase));
                                }
                            }
                        }
                    }
                }
            }
        }

        public static string ApplyScriptPatches(string rawJs, List<ScriptPatch> patches)
        {
            if (patches == null || patches.Count == 0) return rawJs ?? string.Empty;
            string code = rawJs ?? string.Empty;

            foreach (var patch in patches)
            {
                if (patch == null || string.IsNullOrWhiteSpace(patch.Action)) continue;
                string action = patch.Action.ToLowerInvariant().Trim();
                string fnName = (patch.FunctionName ?? string.Empty).Trim();
                string newCode = (patch.NewCode ?? string.Empty).Trim();

                if (action == "update_function")
                {
                    int startPos, endPos;
                    if (!string.IsNullOrEmpty(fnName) && FindFunctionBlock(code, fnName, out startPos, out endPos))
                    {
                        int extendedEnd = FindWindowBindingEnd(code, fnName, endPos);
                        code = code.Substring(0, startPos) + newCode + code.Substring(extendedEnd);
                    }
                    else if (!string.IsNullOrEmpty(newCode))
                    {
                        // Fallback: append if function not found
                        code = code.TrimEnd() + "\n\n" + newCode + "\n";
                    }
                }
                else if (action == "append_function" || action == "add_function")
                {
                    if (!string.IsNullOrEmpty(newCode))
                    {
                        code = code.TrimEnd() + "\n\n" + newCode + "\n";
                    }
                }
                else if (action == "delete_function" || action == "remove_function")
                {
                    int startPos, endPos;
                    if (!string.IsNullOrEmpty(fnName) && FindFunctionBlock(code, fnName, out startPos, out endPos))
                    {
                        int extendedEnd = FindWindowBindingEnd(code, fnName, endPos);
                        // Also consume trailing semicolon or comma if any
                        while (extendedEnd < code.Length && (code[extendedEnd] == ';' || code[extendedEnd] == ','))
                        {
                            extendedEnd++;
                        }
                        code = (code.Substring(0, startPos).TrimEnd() + "\r\n\r\n" + code.Substring(extendedEnd).TrimStart()).Trim();
                    }
                }
            }

            return code;
        }

        public static bool FindFunctionBlock(string code, string functionName, out int startPos, out int endPos)
        {
            startPos = -1;
            endPos = -1;
            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(functionName)) return false;

            string escaped = Regex.Escape(functionName);
            string[] patterns = new[]
            {
                @"\bfunction\s+" + escaped + @"\s*\([^)]*\)\s*\{",
                @"\b(?:var|let|const)\s+" + escaped + @"\s*=\s*(?:async\s+)?function\s*\([^)]*\)\s*\{",
                @"(?:^|[\r\n;])\s*(?:window\s*\.\s*)?" + escaped + @"\s*=\s*(?:async\s+)?function\s*\([^)]*\)\s*\{",
                @"\b" + escaped + @"\s*:\s*(?:async\s+)?function\s*\([^)]*\)\s*\{",
                @"(?:\b(?:var|let|const)\s+|(?:^|[\r\n;])\s*(?:window\s*\.\s*)?)" + escaped + @"\s*=\s*(?:async\s+)?(?:\([^)]*\)|[a-zA-Z_$][\w$]*)\s*=>\s*\{"
            };

            Match match = null;
            foreach (var p in patterns)
            {
                var m = Regex.Match(code, p);
                if (m.Success)
                {
                    match = m;
                    break;
                }
            }
            if (match == null || !match.Success) return false;

            startPos = match.Index;
            // Don't strip a preceding newline or semicolon matched as anchor
            while (startPos < match.Index + match.Length && (code[startPos] == '\r' || code[startPos] == '\n' || code[startPos] == ';' || char.IsWhiteSpace(code[startPos])))
            {
                startPos++;
            }
            int braceIndex = match.Index + match.Length - 1;

            int depth = 0;
            bool inString = false;
            char stringChar = '\0';
            bool inLineComment = false;
            bool inBlockComment = false;

            for (int i = braceIndex; i < code.Length; i++)
            {
                char c = code[i];
                char next = (i + 1 < code.Length) ? code[i + 1] : '\0';

                if (inLineComment)
                {
                    if (c == '\n') inLineComment = false;
                    continue;
                }
                if (inBlockComment)
                {
                    if (c == '*' && next == '/') { inBlockComment = false; i++; }
                    continue;
                }
                if (inString)
                {
                    if (c == '\\') { i++; continue; }
                    if (c == stringChar) inString = false;
                    continue;
                }

                if (c == '/' && next == '/') { inLineComment = true; i++; continue; }
                if (c == '/' && next == '*') { inBlockComment = true; i++; continue; }
                if (c == '"' || c == '\'' || c == '`') { inString = true; stringChar = c; continue; }

                if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        endPos = i + 1;
                        return true;
                    }
                }
            }

            return false;
        }

        public static int FindWindowBindingEnd(string code, string functionName, int functionEndPos)
        {
            if (string.IsNullOrEmpty(code) || functionEndPos >= code.Length) return functionEndPos;

            string sub = code.Substring(functionEndPos);
            string pattern = @"^\s*(?:window\s*\.\s*" + Regex.Escape(functionName) + @"\s*=\s*" + Regex.Escape(functionName) + @"\s*;?)";
            var match = Regex.Match(sub, pattern);
            if (match.Success)
            {
                return functionEndPos + match.Length;
            }
            return functionEndPos;
        }
    }
}
