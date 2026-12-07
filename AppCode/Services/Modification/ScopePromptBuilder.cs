using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;

namespace DataverseAI.TextToSolution.AppCode.Services.Modification
{
    public static class ScopePromptBuilder
    {
        public static string BuildMainFormPrompt(
            TablePlan targetTable,
            List<TablePlan> relatedTables,
            string publisherPrefix,
            string userInstruction,
            IEnumerable<string> selectedScopes = null,
            IEnumerable<AssistantChatTurn> conversationHistory = null)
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

            sb.AppendLine("=== CURRENT LIVE PUBLIC VIEW (LIST VIEW) COLUMNS ===");
            if (targetTable.ViewColumns != null && targetTable.ViewColumns.Count > 0)
            {
                for (int i = 0; i < targetTable.ViewColumns.Count; i++)
                {
                    string vCol = targetTable.ViewColumns[i];
                    var matchedAttr = DataverseAtomicArsenal.FindAttribute(targetTable, vCol);
                    string colLabel = matchedAttr != null && !string.IsNullOrWhiteSpace(matchedAttr.DisplayName)
                        ? matchedAttr.DisplayName
                        : vCol;
                    sb.AppendLine(string.Format("  Column {0} (position={0}): {1} (Display: \"{2}\")", i + 1, vCol, colLabel));
                }
            }
            else
            {
                sb.AppendLine("  (Default active public view columns)");
            }
            sb.AppendLine();

            sb.AppendLine("=== CURRENT ACTIVE BUSINESS RULES & PROCESS LOGIC ===");
            var nativeRules = (targetTable.BusinessRules != null && targetTable.BusinessRules.Count > 0)
                ? targetTable.BusinessRules
                : new List<BusinessRulePlan>();
            var scriptExtractedRules = DataverseAtomicArsenal.ExtractBusinessRulesFromScripts(targetTable);

            if (nativeRules.Count > 0)
            {
                foreach (var br in nativeRules)
                {
                    if (br == null) continue;
                    string srcTag = br.IsNativeWorkflow ? "Native Workflow category=2" : "Rule Plan";
                    sb.AppendLine(string.Format("  - Rule ID: \"{0}\" | Name: \"{1}\" | Source: [{2}] | Logic: {3}",
                        br.RuleId, br.Name, srcTag, br.Description));
                    if (!string.IsNullOrWhiteSpace(br.RawMetaJson))
                    {
                        sb.AppendLine(string.Format("    Structured Definition: {0}", br.RawMetaJson));
                    }
                }
            }
            if (scriptExtractedRules != null && scriptExtractedRules.Count > 0)
            {
                foreach (var sbr in scriptExtractedRules)
                {
                    if (sbr == null) continue;
                    bool alreadyListed = nativeRules.Any(r => r != null && string.Equals(r.RuleId, sbr.RuleId, StringComparison.OrdinalIgnoreCase));
                    sb.AppendLine(string.Format("  - JS Script Rule ID: \"{0}\" | Name: \"{1}\" | Source: [JS WebResource Script{2}] | Logic: {3}",
                        sbr.RuleId, sbr.Name, alreadyListed ? " (duplicate JS function still present in WebResource!)" : "", sbr.Description));
                }
            }
            if (nativeRules.Count == 0 && (scriptExtractedRules == null || scriptExtractedRules.Count == 0))
            {
                sb.AppendLine("  (No custom business rules defined yet on this table)");
            }
            sb.AppendLine();

            sb.AppendLine("=== CURRENT CLIENT JAVASCRIPT LIBRARIES & FORM EVENT HANDLERS (OnLoad / OnChange / OnSave) ===");
            AppendClientScriptAndEventContext(sb, targetTable);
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

            if (conversationHistory != null)
            {
                var recentTurns = conversationHistory
                    .Where(t => t != null && (!string.IsNullOrWhiteSpace(t.Message) || !string.IsNullOrWhiteSpace(t.OutcomeSummary)))
                    .ToList();
                if (recentTurns.Count > 16)
                {
                    recentTurns = recentTurns.Skip(recentTurns.Count - 16).ToList();
                }

                if (recentTurns.Count > 0)
                {
                    sb.AppendLine("=== CONVERSATION HISTORY FOR THIS TABLE (MULTI-TURN CONTEXT) ===");
                    sb.AppendLine("Use this full conversation history to resolve follow-ups, pronouns ('it', 'that', 'to the left', 'change 150 to 200 instead'), corrections to cancelled proposals, and iterative layout refinements:");
                    for (int idx = 0; idx < recentTurns.Count; idx++)
                    {
                        var turn = recentTurns[idx];
                        string roleLabel = string.Equals(turn.Role, "user", StringComparison.OrdinalIgnoreCase)
                            ? "User"
                            : (string.Equals(turn.Role, "assistant", StringComparison.OrdinalIgnoreCase) ? "Assistant" : "System");
                        sb.AppendLine(string.Format("  [{0}] {1}: {2}", idx + 1, roleLabel, (turn.Message ?? "").Replace("\r\n", " ").Replace("\n", " ").Trim()));
                        if (!string.IsNullOrWhiteSpace(turn.OutcomeSummary))
                        {
                            sb.AppendLine(string.Format("      -> Outcome: {0}", turn.OutcomeSummary.Replace("\r\n", " ").Replace("\n", " ").Trim()));
                        }
                    }
                    sb.AppendLine();
                }
            }

            sb.AppendLine("=== USER MODIFICATION INSTRUCTION (CURRENT TURN) ===");
            sb.AppendLine(string.Format("\"{0}\"", userInstruction != null ? userInstruction.Trim() : ""));
            if (selectedScopes != null)
            {
                var scopeList = selectedScopes.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                if (scopeList.Count > 0)
                {
                    sb.AppendLine(string.Format("Active UI Scopes Selected by User: [{0}]", string.Join(", ", scopeList)));
                }
            }
            sb.AppendLine();

            sb.AppendLine("=== CONVERSATIONAL MODE & 'assistantMessage' ===");
            sb.AppendLine("- ALWAYS populate 'assistantMessage' with a clear, friendly, concise reply in the user's language:");
            sb.AppendLine("  * If you are making changes: briefly explain what you planned or corrected (e.g., 'Moved Note de gestion to the left of Capacité mini in section Gestion.').");
            sb.AppendLine("  * If the user is ONLY asking a question, discussing, or explaining context without requesting a modification yet (e.g., 'what rules do I have?', 'explain this section', 'what happens if...'): answer their question clearly in 'assistantMessage' and return empty 'mainForm.tabs' ([]) and empty 'atomicOperations' ([]).");
            sb.AppendLine("  * If the user is correcting a previous turn (even one that was cancelled): read the CONVERSATION HISTORY above carefully and apply their exact adjustment.");
            sb.AppendLine("  * For horizontal column ordering inside a 2-column or 3-column section row: index 0 is LEFT, index 1 is MIDDLE/RIGHT, index 2 is RIGHT. When the user says 'move it to the left', put that field BEFORE the sibling field in the same row array!");
            sb.AppendLine();

            sb.AppendLine("=== ARCHITECTURAL CONTRACT & MULTI-ACTION ATOMIC ARSENAL ===");
            sb.AppendLine("You are equipped with a full 50-primitive C# Atomic Execution Engine across Form XML, Table/Column Metadata, Client JavaScript Rules, Views, HTML5 Dashboards, SiteMap, and Sample Data Seeding.");
            sb.AppendLine("You MUST compose multiple actions in a single response whenever the user's request requires multiple steps.");
            sb.AppendLine();
            sb.AppendLine("1. DECLARATIVE LAYOUT PATCH ('mainForm'):");
            sb.AppendLine("   - Specify the sections and field rows that you are adding or changing.");
            sb.AppendLine("   - Any untouched sections and fields currently on the form are preserved automatically.");
            sb.AppendLine("   - When placing or moving fields into an existing tab or section, ALWAYS use its EXACT internal 'name' from the CURRENT LIVE FORM LAYOUT above.");
            sb.AppendLine("   - CRITICAL CONSTRAINT: The number of fields in any row MUST NOT exceed the section's 'columns' count (row.length <= section.columns).");
            sb.AppendLine();
            sb.AppendLine("2. RENAMING ATTRIBUTES & UPDATING METADATA ('updatedAttributes' or 'atomicOperations'):");
            sb.AppendLine("   - You HAVE FULL CAPABILITY to rename existing attribute labels (updating both Table Metadata DisplayName across all Views/Nav and Form XML labels) while preserving all existing Choice options.");
            sb.AppendLine("   - To rename a field label (e.g. changing 'Capacité Max d\\'Entreprises' to 'Capacité mini' or 'طبيعة الملف' to 'شعبة الملف'), add an entry in 'updatedAttributes' with {\"logicalName\": \"<existing_schema_name>\", \"displayName\": \"<new_label>\"} OR add an atomic operation {\"op\": \"rename_attribute_label\", \"target\": \"<existing_schema_name>\", \"displayName\": \"<new_label>\"}.");
            sb.AppendLine("   - NEVER refuse or ask for clarification saying attribute labels cannot be renamed!");
            sb.AppendLine();
            sb.AppendLine("3. CHANGING AN EXISTING ATTRIBUTE'S DATA TYPE (DROP & RECREATE WITH SAME LOGICAL NAME):");
            sb.AppendLine("   - You HAVE FULL CAPABILITY to change the data type of an existing attribute while keeping the exact same technical/logical name (the engine automatically unbinds it from the form, drops the old column metadata, recreates it with the new dataType and options, and re-places it on the form).");
            sb.AppendLine("   - To change a field's type (e.g. changing 'Note de gestion' from Text to Choice with options [1, 2, 4]), use ANY of:");
            sb.AppendLine("     a) 'updatedAttributes': [{\"logicalName\": \"dxc_notedegestion\", \"displayName\": \"Note de gestion\", \"newDataType\": \"Choice\", \"choiceOptions\": [\"1\", \"2\", \"4\"]}]");
            sb.AppendLine("     b) 'atomicOperations': [{\"op\": \"recreate_attribute_change_type\", \"target\": \"dxc_notedegestion\", \"displayName\": \"Note de gestion\", \"dataType\": \"Choice\", \"options\": [\"1\", \"2\", \"4\"]}]");
            sb.AppendLine("     c) 'deletedAttributes': [\"dxc_notedegestion\"] combined with 'newAttributes': [{\"logicalName\": \"dxc_notedegestion\", \"displayName\": \"Note de gestion\", \"dataType\": \"Choice\", \"choiceOptions\": [\"1\", \"2\", \"4\"]}]");
            sb.AppendLine("   - NUMERIC CHOICE OPTIONS RULE: If the user provides numbers like [1, 2, 4] for Choice options, automatically convert them to string labels [\"1\", \"2\", \"4\"]. NEVER ask the user to provide text labels for numeric options!");
            sb.AppendLine();
            sb.AppendLine("4. DYNAMIC CLIENT RULES, VISIBILITY, OPTION FILTERING, DASHBOARDS & DATA ('atomicOperations'):");
            sb.AppendLine("   Use 'atomicOperations' to execute any combination of the following 50 atomic operations:");
            sb.AppendLine("   [Metadata & Schema]");
            sb.AppendLine("   - \"create_attribute\": { \"target\": \"logicalName\", \"displayName\": \"...\", \"dataType\": \"Text|Choice|Money|...\", \"options\": [...] }");
            sb.AppendLine("   - \"rename_attribute_label\": { \"target\": \"logicalName\", \"displayName\": \"New Label\" }");
            sb.AppendLine("   - \"update_attribute_requirement\": { \"target\": \"logicalName\", \"required\": true|false }");
            sb.AppendLine("   - \"update_string_max_length\": { \"target\": \"logicalName\", \"maxLength\": 500 }");
            sb.AppendLine("   - \"recreate_attribute_change_type\": { \"target\": \"logicalName\", \"displayName\": \"...\", \"dataType\": \"Choice\", \"options\": [\"1\",\"2\",\"4\"], \"section\": \"...\" }");
            sb.AppendLine("   - \"delete_attribute_metadata\": { \"target\": \"logicalName\" }");
            sb.AppendLine("   - \"add_choice_options\": { \"target\": \"logicalName\", \"options\": [\"OptA\", \"OptB\"] }");
            sb.AppendLine("   - \"remove_choice_options\": { \"target\": \"logicalName\", \"options\": [\"OptA\"] }");
            sb.AppendLine("   - \"rename_choice_option\": { \"target\": \"logicalName\", \"oldOptionLabel\": \"Old\", \"newOptionLabel\": \"New\" }");
            sb.AppendLine("   - \"create_table\": { \"target\": \"logicalName\", \"displayName\": \"...\" }");
            sb.AppendLine("   - \"rename_table\": { \"target\": \"logicalName\", \"displayName\": \"...\" }");
            sb.AppendLine("   - \"delete_table\": { \"target\": \"logicalName\" }");
            sb.AppendLine("   - \"create_lookup_relationship\": { \"target\": \"lookupLogicalName\", \"displayName\": \"...\", \"parentEntity\": \"account\" }");
            sb.AppendLine("   - \"delete_relationship\": { \"relationshipName\": \"...\" }");
            sb.AppendLine("   [Form XML Structure & Controls]");
            sb.AppendLine("   - \"add_tab\" / \"rename_tab\" / \"set_tab_visibility\" / \"delete_tab\": { \"tab\": \"tabName\", \"displayName\": \"...\", \"visible\": true|false }");
            sb.AppendLine("   - \"add_section\" / \"rename_section\" / \"set_section_columns\" / \"set_section_visibility\" / \"delete_section\": { \"section\": \"secName\", \"tab\": \"tabName\", \"displayName\": \"...\", \"columns\": 2, \"visible\": true|false }");
            sb.AppendLine("   - \"place_fields_in_row\" / \"move_field_to_section\" / \"remove_field_from_form\": { \"section\": \"secName\", \"fields\": [\"f1\", \"f2\"], \"target\": \"fieldLogicalName\" }");
            sb.AppendLine("   - \"rename_form_field_label\": { \"target\": \"fieldLogicalName\", \"displayName\": \"New Label\" }");
            sb.AppendLine("   - \"set_form_field_readonly\" / \"set_form_field_visibility\" / \"set_form_field_label_visibility\": { \"target\": \"fieldLogicalName\", \"disabled\": true|false, \"visible\": true|false, \"showLabel\": true|false }");
            sb.AppendLine("   - \"add_subgrid\" / \"remove_subgrid\": { \"target\": \"subgridName\", \"section\": \"secName\", \"parentEntity\": \"childTableLogicalName\", \"displayName\": \"...\" }");
            sb.AppendLine("   - \"add_header_field\" / \"remove_header_field\": { \"target\": \"fieldLogicalName\" }");
            sb.AppendLine("   - \"embed_webresource_on_form\": { \"target\": \"webresourceName\", \"section\": \"secName\", \"displayName\": \"...\" }");
            sb.AppendLine("   [Full Business Rules & Process Logic Engine (Create, Modify/Update, Delete — IF/THEN/ELSE)]");
            sb.AppendLine("   You can CREATE new Business Rules, MODIFY/UPDATE existing Business Rules (by passing the existing 'ruleId' from CURRENT ACTIVE BUSINESS RULES above), or DELETE Business Rules!");
            sb.AppendLine("   - \"upsert_business_rule\" (or \"create_business_rule\" / \"modify_business_rule\"):");
            sb.AppendLine("     {");
            sb.AppendLine("       \"ruleId\": \"br_custom_rule_id\", // Use existing ruleId to modify/update an existing rule, or a new id to create one");
            sb.AppendLine("       \"ruleName\": \"Human readable rule title\",");
            sb.AppendLine("       \"logicalGroup\": \"and|or\",");
            sb.AppendLine("       \"ruleConditions\": [");
            sb.AppendLine("         { \"field\": \"fieldLogicalOrLabel\", \"operator\": \"eq|ne|in|not-in|gt|ge|lt|le|contains|begins-with|not-null|null\", \"value\": \"...\", \"values\": [\"...\"] }");
            sb.AppendLine("       ],");
            sb.AppendLine("       \"thenActions\": [");
            sb.AppendLine("         // Supported actionType values:");
            sb.AppendLine("         // 'show_field', 'hide_field' (with clearValueWhenHidden: true/false)");
            sb.AppendLine("         // 'lock_field', 'unlock_field' (makes field read-only or editable)");
            sb.AppendLine("         // 'set_required', 'set_optional', 'set_recommended' (business required level)");
            sb.AppendLine("         // 'set_field_value', 'clear_field_value' (sets field value or 'today' or Choice option text)");
            sb.AppendLine("         // 'calculate_field' (with formula: e.g. \"{dxc_superficietotale} * {dxc_prixm2}\")");
            sb.AppendLine("         // 'show_section', 'hide_section', 'show_tab', 'hide_tab'");
            sb.AppendLine("         // 'remove_options', 'keep_only_options' (with options: [\"Opt1\", \"Opt2\"])");
            sb.AppendLine("         // 'show_error', 'clear_error' (blocks save with field error message in 'value')");
            sb.AppendLine("         // 'show_form_notification', 'clear_form_notification' (top banner with notificationLevel: 'ERROR|WARNING|INFO')");
            sb.AppendLine("         { \"actionType\": \"hide_field|show_field|lock_field|unlock_field|set_required|set_optional|set_field_value|clear_field_value|calculate_field|show_section|hide_section|show_tab|hide_tab|remove_options|keep_only_options|show_error\", \"target\": \"fieldOrSection\", \"targets\": [\"f1\", \"f2\"], \"value\": \"...\", \"formula\": \"...\", \"options\": [...], \"clearValueWhenHidden\": true }");
            sb.AppendLine("       ],");
            sb.AppendLine("       \"elseActions\": [ /* Optional custom ELSE actions; if omitted, the engine automatically reverses show<->hide, lock<->unlock, required<->optional, error<->clear! */ ]");
            sb.AppendLine("     }");
            sb.AppendLine("   - \"delete_business_rule\": { \"ruleId\": \"br_existing_rule_id\" } (Deletes the rule and unbinds all its form events)");
            sb.AppendLine("   - Shorthand single-purpose business rule primitives (also fully supported):");
            sb.AppendLine("     * \"add_field_visibility_rule\": { \"target\": \"fieldToToggle\", \"triggerField\": \"natureField\", \"triggerValues\": [\"مختلطة\", \"ذات طابع مالي\"], \"visible\": true, \"clearValueWhenHidden\": true }");
            sb.AppendLine("     * \"add_field_lock_rule\": { \"target\": \"fieldToLock\", \"fields\": [\"f1\", \"f2\"], \"triggerField\": \"statusField\", \"triggerValues\": [\"Validé\"], \"disabled\": true }");
            sb.AppendLine("     * \"add_field_requirement_rule\": { \"target\": \"fieldToRequire\", \"fields\": [\"f1\"], \"triggerField\": \"typeField\", \"triggerValues\": [\"Financier\"], \"required\": true }");
            sb.AppendLine("     * \"add_set_field_value_rule\": { \"target\": \"fieldToSet\", \"triggerField\": \"statusField\", \"triggerValues\": [\"Clôturé\"], \"valueToSet\": \"0\" }");
            sb.AppendLine("     * \"add_calculated_field_rule\": { \"target\": \"totalField\", \"formula\": \"{dxc_superficietotale} * {dxc_prixm2}\" }");
            sb.AppendLine("     * \"add_error_notification_rule\": { \"target\": \"fieldToValidate\", \"triggerField\": \"fieldToValidate\", \"filterOperator\": \"lt\", \"filterValue\": \"0\", \"errorMessage\": \"Value must be positive\" }");
            sb.AppendLine("     * \"add_section_or_tab_visibility_rule\": { \"fields\": [\"إجراءات التحقيق\", \"تبليغ المقررات القضائية\", \"ملف التنفيذ\"], \"triggerField\": \"phaseField\", \"triggerValues\": [\"النقض\"], \"visible\": false }");
            sb.AppendLine("     * \"add_dynamic_option_filter_rule\": { \"target\": \"choiceFieldToFilter\", \"triggerField\": \"phaseField\", \"triggerValues\": [\"النقض\"], \"options\": [\"التبليغ\", \"التبليغ والتنفيد\", \"إستئناف\", \"النقض\"] }");
            sb.AppendLine("     * \"add_field_validation_rule\": { \"target\": \"fieldLogicalName\", \"minValue\": 0, \"maxValue\": 100, \"regexPattern\": \"...\", \"errorMessage\": \"...\" }");
            sb.AppendLine("     * \"upsert_js_function\" / \"delete_js_function\": { \"functionName\": \"...\", \"jsCode\": \"function ...\" }");
            sb.AppendLine("     * \"bind_form_event\" / \"unbind_form_event\": { \"eventType\": \"onload|onchange|onsave\", \"target\": \"fieldLogicalName\", \"functionName\": \"...\" }");
            sb.AppendLine("   CRITICAL JAVASCRIPT vs NATIVE BUSINESS RULE DISAMBIGUATION:");
            sb.AppendLine("   - Look at BOTH sections above: 'CURRENT ACTIVE BUSINESS RULES' (Native Règles métier) AND 'CURRENT CLIENT JAVASCRIPT LIBRARIES & FORM EVENT HANDLERS' (JS code + OnLoad/OnChange/OnSave handlers).");
            sb.AppendLine("   - When the user asks to remove, edit, or clean up logic from **JavaScript / JS code / webresource / function / OnLoad / OnChange / OnSave**:");
            sb.AppendLine("     1) Inspect 'CURRENT CLIENT JAVASCRIPT LIBRARIES & FORM EVENT HANDLERS' above to find the exact JS function name(s) and handler binding(s).");
            sb.AppendLine("     2) To delete a JS function completely: emit \"delete_js_function\" ({ \"op\": \"delete_js_function\", \"functionName\": \"<exactFn>\" }) AND \"unbind_form_event\" ({ \"op\": \"unbind_form_event\", \"functionName\": \"<exactFn>\", \"eventType\": \"onload|onchange|onsave\" }) — or omit \"eventType\" to unbind ALL onload/onchange/onsave handlers for that function.");
            sb.AppendLine("     3) To remove only ONE piece of logic inside a larger JS function while keeping other logic: emit \"upsert_js_function\" with the cleaned \"jsCode\".");
            sb.AppendLine("     4) NEVER emit \"delete_business_rule\" when the user asked to remove JS code or form events — ONLY use \"delete_business_rule\" when deleting a Native Business Rule (Règle métier)!");
            sb.AppendLine("   [Public Views (List Views), Surgical Column Positioning & FetchXML Filtering Arsenal (25 View Primitives)]");
            sb.AppendLine("   CRITICAL VIEW RULE: When adding, moving, or positioning a column in the View List (e.g. \"make 'Capacité mini' the 2nd column\"), ALWAYS preserve all existing columns in the view! Use 'view_insert_or_move_column_at_position' (1-based columnPosition) or 'view_move_column_before'/'view_move_column_after'. NEVER wipe out the other columns!");
            sb.AppendLine("   - \"view_insert_or_move_column_at_position\": { \"target\": \"fieldLogicalName\", \"columnPosition\": 2, \"width\": 150 }  (1-based index: 1=first column, 2=second column, etc. Preserves all other view columns!)");
            sb.AppendLine("   - \"view_move_column_before\": { \"target\": \"fieldLogicalName\", \"referenceColumn\": \"otherFieldLogicalName\", \"width\": 150 }");
            sb.AppendLine("   - \"view_move_column_after\": { \"target\": \"fieldLogicalName\", \"referenceColumn\": \"otherFieldLogicalName\", \"width\": 150 }");
            sb.AppendLine("   - \"view_add_column\" (or \"add_view_column\"): { \"target\": \"fieldLogicalName\", \"columnPosition\": 2, \"width\": 150 }");
            sb.AppendLine("   - \"view_remove_column\" (or \"remove_view_column\"): { \"target\": \"fieldLogicalName\" }");
            sb.AppendLine("   - \"view_set_column_width\": { \"target\": \"fieldLogicalName\", \"width\": 200 }");
            sb.AppendLine("   - \"view_swap_columns\": { \"target\": \"col1LogicalName\", \"referenceColumn\": \"col2LogicalName\" }");
            sb.AppendLine("   - \"view_reorder_columns_preserving_rest\" (or \"reorder_view_columns\"): { \"fields\": [\"col1\", \"col2\"] } (Places listed columns in front in exact order while keeping all remaining existing view columns after them!)");
            sb.AppendLine("   - \"view_replace_all_columns_strict\": { \"fields\": [\"col1\", \"col2\", \"col3\"] } (ONLY use if the user explicitly asks to remove all other columns and show ONLY these columns)");
            sb.AppendLine("   - \"view_restore_default_business_columns\": {} (Restores all business columns of the table into the view)");
            sb.AppendLine("   - \"view_set_primary_sort\" (or \"set_view_sort_and_filter\"): { \"sortAttribute\": \"fieldLogicalName\", \"sortDescending\": false }");
            sb.AppendLine("   - \"view_add_secondary_sort\": { \"sortAttribute\": \"fieldLogicalName\", \"sortDescending\": true }");
            sb.AppendLine("   - \"view_clear_sorts\": {}");
            sb.AppendLine("   - \"view_add_filter_condition\": { \"target\": \"fieldLogicalName\", \"filterOperator\": \"eq|ne|gt|ge|lt|le|like|not-like|begins-with|ends-with|null|not-null\", \"filterValue\": \"...\" } (Choice labels are automatically resolved to integer option values!)");
            sb.AppendLine("   - \"view_add_text_filter\": { \"target\": \"fieldLogicalName\", \"filterOperator\": \"contains|begins-with|ends-with|eq\", \"filterValue\": \"search text\" }");
            sb.AppendLine("   - \"view_add_numeric_range_filter\": { \"target\": \"fieldLogicalName\", \"minValue\": 100, \"maxValue\": 5000 }");
            sb.AppendLine("   - \"view_add_date_range_filter\": { \"target\": \"dateFieldLogicalName\", \"startDate\": \"2026-01-01\", \"endDate\": \"2026-12-31\" } (Supports startDate only, endDate only, or both)");
            sb.AppendLine("   - \"view_add_relative_date_filter\": { \"target\": \"dateFieldLogicalName\", \"filterOperator\": \"today|yesterday|tomorrow|this-week|this-month|this-year|last-x-days|next-x-days\", \"filterValue\": \"7\" }");
            sb.AppendLine("   - \"view_add_in_values_filter\": { \"target\": \"fieldLogicalName\", \"triggerValues\": [\"Val1\", \"Val2\"] }");
            sb.AppendLine("   - \"view_add_null_check_filter\": { \"target\": \"fieldLogicalName\", \"filterOperator\": \"not-null|null\" }");
            sb.AppendLine("   - \"view_add_or_filter_group\": { \"logicalGroup\": \"or|and\", \"conditions\": [ { \"attribute\": \"f1\", \"operator\": \"eq\", \"value\": \"v1\" }, { \"attribute\": \"f2\", \"operator\": \"ge\", \"value\": \"100\" } ] }");
            sb.AppendLine("   - \"view_remove_filter_on_field\": { \"target\": \"fieldLogicalName\" }");
            sb.AppendLine("   - \"view_clear_all_custom_filters\": {}");
            sb.AppendLine("   - \"view_create_custom_public_view\": { \"viewName\": \"Custom View Name\", \"fields\": [\"col1\", \"col2\"], \"sortAttribute\": \"...\", \"isDefault\": false }");
            sb.AppendLine("   - \"view_rename_or_set_default\": { \"viewName\": \"New View Name\", \"isDefault\": true }");
            sb.AppendLine("   [HTML5 Dashboards, SiteMap & Data Seeding]");
            sb.AppendLine("   - \"create_html_dashboard_webresource\": { \"target\": \"dxc_deadline_dashboard.html\", \"displayName\": \"أجال الطعن\", \"section\": \"...\", \"fields\": [\"dxc_name\", \"...\"], \"sortAttribute\": \"...\" }");
            sb.AppendLine("   - \"add_sitemap_subarea\" / \"remove_sitemap_subarea\": { \"target\": \"entityOrWebResource\", \"displayName\": \"...\", \"areaTitle\": \"...\", \"groupTitle\": \"...\" }");
            sb.AppendLine("   - \"seed_sample_records\" / \"bulk_update_records\" / \"delete_sample_records\": { \"recordCount\": 10, \"records\": [...] }");
            sb.AppendLine();
            sb.AppendLine("5. REMOVALS:");
            sb.AppendLine("   - To remove a field from the form layout only, list its logical name in 'removedAttributes'.");
            sb.AppendLine("   - To permanently delete a column from the table metadata, list its logical name in 'deletedAttributes'.");
            sb.AppendLine("6. CLARIFICATIONS:");
            sb.AppendLine("   - Leave 'clarifications' as an empty array [] unless the user prompt is completely unintelligible. Always execute the requested changes using the arsenal above.");
            sb.AppendLine("7. OUTPUT FORMAT:");
            sb.AppendLine("   - Return ONLY a valid JSON object matching the JSON schema below. No markdown backticks, no explanatory prose.");
            sb.AppendLine();

            sb.AppendLine("=== JSON SCHEMA SPECIFICATION ===");
            sb.AppendLine(GetMainFormJsonSchema());

            return sb.ToString();
        }

        private static void AppendClientScriptAndEventContext(StringBuilder sb, TablePlan targetTable)
        {
            if (targetTable == null)
            {
                sb.AppendLine("  (No client scripts or form event handlers loaded)");
                return;
            }

            bool hasAnyScript = targetTable.ClientScripts != null && targetTable.ClientScripts.Count > 0;
            var xmlHandlers = ExtractHandlersFromBaselineFormXml(targetTable.BaselineFormXml);

            if (!hasAnyScript && xmlHandlers.Count == 0)
            {
                sb.AppendLine("  (No client JavaScript webresources or form event handlers currently registered on this table)");
                return;
            }

            var seenHandlerKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (hasAnyScript)
            {
                foreach (var script in targetTable.ClientScripts)
                {
                    if (script == null) continue;
                    string sName = !string.IsNullOrWhiteSpace(script.ScriptName) ? script.ScriptName : "(unnamed script)";
                    string code = script.JavaScriptCode ?? string.Empty;

                    sb.AppendLine(string.Format("  Script WebResource: \"{0}\" (Length: {1} chars)", sName, code.Length));

                    var fnNames = ExtractJsFunctionNames(code);
                    sb.AppendLine(string.Format("  Defined JS Functions: [{0}]", fnNames.Count > 0 ? string.Join(", ", fnNames) : "none"));

                    if (script.EventHandlers != null && script.EventHandlers.Count > 0)
                    {
                        sb.AppendLine("  Bound Event Handlers on Form:");
                        foreach (var eh in script.EventHandlers)
                        {
                            if (eh == null) continue;
                            string key = string.Format("{0}|{1}|{2}", eh.EventType ?? "", eh.FunctionName ?? "", eh.FieldTarget ?? "");
                            seenHandlerKeys.Add(key);
                            string fieldDesc = !string.IsNullOrWhiteSpace(eh.FieldTarget) ? ("Field: " + eh.FieldTarget) : "Form-level";
                            sb.AppendLine(string.Format("    - Event: {0} | Function: \"{1}\" | {2} | PassContext: {3}",
                                eh.EventType ?? "onload", eh.FunctionName ?? "", fieldDesc, eh.PassExecutionContext));
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(code))
                    {
                        string clipped = code.Length > 6000 ? code.Substring(0, 6000) + "\n// ... (truncated)" : code;
                        sb.AppendLine("  JavaScript Code:");
                        sb.AppendLine("  ```javascript");
                        sb.AppendLine(clipped);
                        sb.AppendLine("  ```");
                    }
                }
            }

            var extraHandlers = xmlHandlers.Where(h => !seenHandlerKeys.Contains(h.Key)).ToList();
            if (extraHandlers.Count > 0)
            {
                sb.AppendLine("  Additional Form XML Event Handlers (OnLoad / OnChange / OnSave):");
                foreach (var h in extraHandlers)
                {
                    sb.AppendLine("    - " + h.Summary);
                }
            }
        }

        private class FormXmlHandlerInfo
        {
            public string Key { get; set; }
            public string Summary { get; set; }
        }

        private static List<FormXmlHandlerInfo> ExtractHandlersFromBaselineFormXml(string formXml)
        {
            var list = new List<FormXmlHandlerInfo>();
            if (string.IsNullOrWhiteSpace(formXml)) return list;

            try
            {
                var doc = System.Xml.Linq.XDocument.Parse(formXml);
                foreach (var evElem in doc.Descendants().Where(e => e.Name.LocalName.Equals("event", StringComparison.OrdinalIgnoreCase)))
                {
                    string evName = ((string)evElem.Attribute("name") ?? "").Trim();
                    string attr = ((string)evElem.Attribute("attribute") ?? "").Trim();
                    foreach (var hElem in evElem.Descendants().Where(e => e.Name.LocalName.Equals("Handler", StringComparison.OrdinalIgnoreCase)))
                    {
                        string fn = ((string)hElem.Attribute("functionName") ?? "").Trim();
                        string lib = ((string)hElem.Attribute("libraryName") ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(fn)) continue;

                        string key = string.Format("{0}|{1}|{2}", evName, fn, attr);
                        string fieldDesc = !string.IsNullOrWhiteSpace(attr) ? ("Field: " + attr) : "Form-level";
                        list.Add(new FormXmlHandlerInfo
                        {
                            Key = key,
                            Summary = string.Format("Event: {0} | Function: \"{1}\" | Library: \"{2}\" | {3}", evName, fn, lib, fieldDesc)
                        });
                    }
                }
            }
            catch { }

            return list;
        }

        private static List<string> ExtractJsFunctionNames(string jsCode)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(jsCode)) return names;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var patterns = new[]
            {
                @"\bfunction\s+([a-zA-Z_$][a-zA-Z0-9_$]*)\s*\(",
                @"\b(?:var|let|const)\s+([a-zA-Z_$][a-zA-Z0-9_$]*)\s*=\s*(?:async\s+)?function\b",
                @"\b(?:var|let|const)\s+([a-zA-Z_$][a-zA-Z0-9_$]*)\s*=\s*(?:\([^)]*\)|[a-zA-Z_$][\w$]*)\s*=>\s*\{",
                @"(?:^|[\r\n;])\s*(?:window\.)?([a-zA-Z_$][a-zA-Z0-9_$.]*)\s*=\s*(?:async\s+)?function\b"
            };

            foreach (var pat in patterns)
            {
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(jsCode, pat))
                {
                    if (m.Success && m.Groups.Count > 1)
                    {
                        string fn = m.Groups[1].Value.Trim();
                        if (!string.IsNullOrWhiteSpace(fn) && seen.Add(fn))
                            names.Add(fn);
                    }
                }
            }

            return names;
        }

        public static string GetMainFormJsonSchema()
        {
            return @"{
  ""type"": ""object"",
  ""properties"": {
    ""assistantMessage"": { ""type"": ""string"" },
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
    ""updatedAttributes"": {
      ""type"": ""array"",
      ""items"": {
        ""type"": ""object"",
        ""properties"": {
          ""logicalName"": { ""type"": ""string"" },
          ""displayName"": { ""type"": ""string"" },
          ""description"": { ""type"": ""string"" },
          ""newDataType"": { ""type"": ""string"" },
          ""isRequired"": { ""type"": ""boolean"" },
          ""maxLength"": { ""type"": ""integer"" },
          ""choiceOptions"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
          ""addedOptions"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
          ""removedOptions"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } }
        },
        ""required"": [""logicalName""]
      }
    },
    ""removedAttributes"": {
      ""type"": ""array"",
      ""items"": { ""type"": ""string"" }
    },
    ""deletedAttributes"": {
      ""type"": ""array"",
      ""items"": { ""type"": ""string"" }
    },
    ""atomicOperations"": {
      ""type"": ""array"",
      ""items"": {
        ""type"": ""object"",
        ""properties"": {
          ""op"": { ""type"": ""string"" },
          ""target"": { ""type"": ""string"" },
          ""section"": { ""type"": ""string"" },
          ""tab"": { ""type"": ""string"" },
          ""displayName"": { ""type"": ""string"" },
          ""description"": { ""type"": ""string"" },
          ""dataType"": { ""type"": ""string"" },
          ""columns"": { ""type"": ""integer"" },
          ""visible"": { ""type"": ""boolean"" },
          ""disabled"": { ""type"": ""boolean"" },
          ""required"": { ""type"": ""boolean"" },
          ""showLabel"": { ""type"": ""boolean"" },
          ""maxLength"": { ""type"": ""integer"" },
          ""options"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
          ""oldOptionLabel"": { ""type"": ""string"" },
          ""newOptionLabel"": { ""type"": ""string"" },
          ""fields"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
          ""triggerField"": { ""type"": ""string"" },
          ""triggerValues"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
          ""operatorType"": { ""type"": ""string"" },
          ""clearValueWhenHidden"": { ""type"": ""boolean"" },
          ""functionName"": { ""type"": ""string"" },
          ""jsCode"": { ""type"": ""string"" },
          ""eventType"": { ""type"": ""string"" },
          ""passExecutionContext"": { ""type"": ""boolean"" },
          ""regexPattern"": { ""type"": ""string"" },
          ""minValue"": { ""type"": ""number"" },
          ""maxValue"": { ""type"": ""number"" },
          ""errorMessage"": { ""type"": ""string"" },
          ""htmlContent"": { ""type"": ""string"" },
          ""parentEntity"": { ""type"": ""string"" },
          ""relationshipName"": { ""type"": ""string"" },
          ""width"": { ""type"": ""integer"" },
          ""columnPosition"": { ""type"": ""integer"" },
          ""referenceColumn"": { ""type"": ""string"" },
          ""sortAttribute"": { ""type"": ""string"" },
          ""sortDescending"": { ""type"": ""boolean"" },
          ""filterXml"": { ""type"": ""string"" },
          ""filterOperator"": { ""type"": ""string"" },
          ""filterValue"": { ""type"": ""string"" },
          ""startDate"": { ""type"": ""string"" },
          ""endDate"": { ""type"": ""string"" },
          ""logicalGroup"": { ""type"": ""string"" },
          ""viewName"": { ""type"": ""string"" },
          ""isDefault"": { ""type"": ""boolean"" },
          ""ruleId"": { ""type"": ""string"" },
          ""ruleName"": { ""type"": ""string"" },
          ""formula"": { ""type"": ""string"" },
          ""valueToSet"": { ""type"": ""string"" },
          ""ruleConditions"": {
            ""type"": ""array"",
            ""items"": {
              ""type"": ""object"",
              ""properties"": {
                ""field"": { ""type"": ""string"" },
                ""operator"": { ""type"": ""string"" },
                ""value"": { ""type"": ""string"" },
                ""values"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } }
              }
            }
          },
          ""thenActions"": {
            ""type"": ""array"",
            ""items"": {
              ""type"": ""object"",
              ""properties"": {
                ""actionType"": { ""type"": ""string"" },
                ""target"": { ""type"": ""string"" },
                ""targets"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
                ""value"": { ""type"": ""string"" },
                ""formula"": { ""type"": ""string"" },
                ""options"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
                ""clearValueWhenHidden"": { ""type"": ""boolean"" },
                ""notificationLevel"": { ""type"": ""string"" }
              }
            }
          },
          ""elseActions"": {
            ""type"": ""array"",
            ""items"": {
              ""type"": ""object"",
              ""properties"": {
                ""actionType"": { ""type"": ""string"" },
                ""target"": { ""type"": ""string"" },
                ""targets"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
                ""value"": { ""type"": ""string"" },
                ""formula"": { ""type"": ""string"" },
                ""options"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
                ""clearValueWhenHidden"": { ""type"": ""boolean"" },
                ""notificationLevel"": { ""type"": ""string"" }
              }
            }
          },
          ""conditions"": {
            ""type"": ""array"",
            ""items"": {
              ""type"": ""object"",
              ""properties"": {
                ""attribute"": { ""type"": ""string"" },
                ""operator"": { ""type"": ""string"" },
                ""value"": { ""type"": ""string"" },
                ""values"": { ""type"": ""array"", ""items"": { ""type"": ""string"" } },
                ""minValue"": { ""type"": ""number"" },
                ""maxValue"": { ""type"": ""number"" },
                ""startDate"": { ""type"": ""string"" },
                ""endDate"": { ""type"": ""string"" }
              }
            }
          },
          ""areaTitle"": { ""type"": ""string"" },
          ""groupTitle"": { ""type"": ""string"" },
          ""recordCount"": { ""type"": ""integer"" }
        },
        ""required"": [""op""]
      }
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
