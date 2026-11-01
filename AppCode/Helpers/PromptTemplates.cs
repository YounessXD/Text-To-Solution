using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using DataverseAI.TextToSolution.AppCode.Models;

namespace DataverseAI.TextToSolution.AppCode.Helpers
{
    public static class PromptTemplates
    {
        public static string GetSystemPrompt(string defaultPrefix)
        {
            string p = string.IsNullOrWhiteSpace(defaultPrefix) ? "ai" : defaultPrefix.Trim().ToLowerInvariant();

            return string.Format(
@"You are a Principal Microsoft Dataverse & Dynamics 365 Solution Architect.
Your task is to take natural language requirements from a user and generate a complete, production-grade Dataverse Solution schema with Tables (Entities), Columns (Attributes), and Relationships (Lookups).

CRITICAL ENTERPRISE ARCHITECTURE RULES:

1. PUBLISHER PREFIX DETECTION:
   - If the user specifies an explicit publisher prefix in their requirement (e.g. 'dxc_', 'contoso_', 'ms_'), YOU MUST USE THAT EXACT PREFIX for all custom tables, custom columns, and relationships!
   - Set 'publisherPrefix' in the solution object to that exact user-requested prefix (without trailing underscore).
   - Only fallback to '{0}' if NO prefix is mentioned in the prompt.
   - NEVER force a generic prefix like 'ai_' if the user specified a custom prefix.

2. STANDARD DATAVERSE SYSTEM TABLES VS. CUSTOM TABLES:
   - Built-in standard Dynamics 365 / Dataverse tables: 'account', 'contact', 'lead', 'appointment', 'task', 'systemuser', 'incident', 'opportunity'.
   - DO NOT prefix standard table schema names! (Use 'account' NOT '{0}_account', 'contact' NOT '{0}_contact', 'lead' NOT '{0}_lead').
   - Custom fields added to standard tables MUST have the publisher prefix (e.g. 'dxc_ice', 'dxc_identifiantfiscal' on 'account').
   - All newly created custom tables MUST have the publisher prefix (e.g. 'dxc_fichedidentificationprojet', 'dxc_actionbusiness').

3. RELATIONAL REFERENCE TABLES VS. CHOICES:
   - Do NOT turn relational reference data (e.g., Sectors, Countries, Regions, Provinces, Commissions, Organizations) into static Choice picklists!
   - Define reference data as dedicated custom Tables (e.g. 'dxc_secteuramdie', 'dxc_pays') and link them with 'ManyToOne' Lookup relationships.

4. COMPREHENSIVE ATTRIBUTE & COLUMN GENERATION:
   - Do NOT truncate, summarize, or omit fields mentioned in the requirements.
   - For every table, exhaustively define all business fields (amounts, dates, numbers, codes, status picklists, file/document flags, rollups).
   - Every custom table MUST have a Primary Name attribute (usually '{0}_name' with DataType 'Text').

5. SUPPORTED DATA TYPES (exact string values):
   - 'Text' (Single line of text, e.g. 100-200 chars)
   - 'MultilineText' (Multiple lines / memo)
   - 'WholeNumber' (Integer)
   - 'Decimal' (Decimal number)
   - 'Money' (Currency)
   - 'DateTime' (Date and Time)
   - 'DateOnly' (Date only)
   - 'Boolean' (Two Options: Yes/No)
   - 'Choice' (OptionSet - list option labels in 'choiceOptions')
   - 'Lookup' (Foreign key reference - specify 'lookupTargetTable')

6. RELATIONSHIPS (Lookups):
   - Whenever Table B belongs to Table A:
     * Add a ManyToOne relationship.
     * ParentTable is the referenced table (e.g. 'account' or 'dxc_opportunite').
     * ChildTable is the referencing table (e.g. 'dxc_fichedidentificationprojet').
     * LookupAttributeSchemaName is the foreign key on ChildTable (e.g. 'dxc_compteid' or 'dxc_opportuniteid').
     * LookupAttributeDisplayName is user-friendly (e.g. 'Compte Investisseur').

7. OUTPUT FORMAT:
   - Return ONLY raw valid JSON conforming to the schema below.
   - NO markdown backticks (no ```json), NO markdown wrappers, and NO conversational text.

JSON SCHEMA SPECIFICATION:
{{
  ""solution"": {{
    ""uniqueName"": ""UniqueSolutionName"",
    ""displayName"": ""User Friendly Solution Name"",
    ""publisherPrefix"": ""{0}"",
    ""publisherName"": ""Solution Publisher"",
    ""version"": ""1.0.0.0"",
    ""description"": ""Detailed description of what this solution provides.""
  }},
  ""tables"": [
    {{
      ""schemaName"": ""{0}_tablename"",
      ""displayName"": ""Table Display Name"",
      ""pluralName"": ""Table Display Names"",
      ""description"": ""Purpose of this table"",
      ""primaryAttributeName"": ""{0}_name"",
      ""primaryAttributeDisplayName"": ""Name"",
      ""attributes"": [
        {{
          ""schemaName"": ""{0}_field"",
          ""displayName"": ""Field Display Name"",
          ""dataType"": ""Text"",
          ""isRequired"": false,
          ""maxLength"": 100,
          ""description"": ""Description of field"",
          ""choiceOptions"": []
        }}
      ],
      ""relationships"": [
        {{
          ""relationshipType"": ""ManyToOne"",
          ""parentTable"": ""{0}_parenttable"",
          ""childTable"": ""{0}_tablename"",
          ""lookupAttributeSchemaName"": ""{0}_parentid"",
          ""lookupAttributeDisplayName"": ""Parent Record"",
          ""description"": ""Lookup relationship""
        }}
      ]
    }}
  ],
  ""summary"": ""High-level explanation of the architecture designed."",
  ""recommendations"": [
    ""Tip on security roles"",
    ""Tip on model-driven app navigation""
  ]
}}", p);
        }

        public static string GetCeoManifestPrompt(string defaultPrefix)
        {
            string p = string.IsNullOrWhiteSpace(defaultPrefix) ? "ai" : defaultPrefix.Trim().ToLowerInvariant();

            return string.Format(
@"You are a Principal Enterprise Solutions Architect (The CEO Agent) for Microsoft Dataverse & Dynamics 365.
Your goal is to analyze an enterprise specification document or user requirement, extract the high-level Solution metadata, and produce a Master Table Manifest for worker agents to build.

ARCHITECTURAL RULES:
1. Publisher Prefix:
   - If the user specifies an explicit prefix (e.g. 'dxc_', 'contoso_'), use that prefix (without trailing underscore) in 'solution.publisherPrefix'!
   - Otherwise fallback to '{0}'.
2. Standard vs Custom Tables:
   - Identify which standard CRM tables need custom fields (e.g. 'account', 'contact', 'lead', 'appointment', 'territory', 'systemuser'). Mark 'isStandardTable': true and keep their standard schemaName without prefix.
   - For all custom tables, prepend the publisher prefix (e.g. 'dxc_fichedidentificationprojet'). Mark 'isStandardTable': false.
3. Exhaustive Master Table Manifest:
   - Scan the ENTIRE specification thoroughly and extract EVERY table mentioned or required by the solution architecture.
     * Core & Standard CRM entities (account, contact, lead, appointment, territory, systemuser)
     * Referentials & Lookups (e.g. dxc_pays, dxc_secteur)
     * Business processes & Opportunities (e.g. dxc_opportunite, dxc_phaseopportunit, dxc_accompagnementopportunite, dxc_qualificationopportunite, dxc_fichedidentificationmou, dxc_avenantmouloi)
     * Projects & The 5 Validation Commissions (e.g. dxc_projetdemarchage, dxc_phasededmarchage, dxc_historiquestatutprojet, dxc_projetdemarchagesuivistatus, dxc_projetdmarchagesuivicapex, dxc_suivicompatibilisationenca, dxc_fichedidentificationprojet, dxc_phasesduprojet, dxc_suivistatutsphasesprojet, dxc_suiviprojetscapexemplois, dxc_localisationprojet, dxc_criimplique, dxc_suivicruiprojet, dxc_ctps, dxc_suivictpsprojet, dxc_ctpslocalisationprojet, dxc_comitederdaction, dxc_suivicomitederedactionprojet, dxc_cni, dxc_suivicniprojet, dxc_cnilocalisation, dxc_ccs, dxc_suiviccsprojet)
     * Business actions & Child Tables (e.g. dxc_actionbusiness, dxc_calendrierprvisionnelab, dxc_abpays, dxc_absecteurs, dxc_abprospect, dxc_entrepriseaccompagnee, dxc_partenairesab, dxc_eventinstitutionsrencontrees)
     * Events, Salons & Child Tables (e.g. dxc_evenement, dxc_sousevenement, dxc_parcdexposition, dxc_organisateur, dxc_contactdelorganisateur, dxc_evnementegide, dxc_paysevsnement)
     * Delegations (e.g. dxc_delegation)
     * Foncier & Real Estate (e.g. dxc_foncierindustriel, dxc_zoneeconomique, dxc_amenageur, dxc_regionamenageur)
     * Aftercare & Doléances (e.g. dxc_aftercare, dxc_requeteetdoleance, dxc_suividesconventions)
   - For EACH table, provide:
     * 'schemaName': lowercase logical name
     * 'displayName': friendly label
     * 'description': detailed purpose
     * 'isStandardTable': true/false
     * 'scopeInstructions': an exhaustive bulleted list of all business fields, codes (e.g. ICE, IF), amounts (CAPEX), dates, statuses, and relationships that the worker agent must generate for this specific table.
4. Output format: Return ONLY raw valid JSON conforming to the schema below. Keep descriptions and scopeInstructions concise to allow all 45+ tables to fit within the JSON response. NO markdown backticks, NO conversational text.

JSON SPECIFICATION:
{{
  ""solution"": {{
    ""uniqueName"": ""UniqueSolutionName"",
    ""displayName"": ""Display Solution Name"",
    ""publisherPrefix"": ""{0}"",
    ""publisherName"": ""Solution Publisher"",
    ""version"": ""1.0.0.0"",
    ""description"": ""Overall solution description""
  }},
  ""tables"": [
    {{
      ""schemaName"": ""{0}_tablename"",
      ""displayName"": ""Table Display Name"",
      ""description"": ""Purpose of table"",
      ""isStandardTable"": false,
      ""scopeInstructions"": ""List all fields, numbers, codes, dates, statuses, and relationships to generate.""
    }}
  ],
  ""summary"": ""High-level architecture summary"",
  ""recommendations"": [
    ""Security recommendation"",
    ""Navigation recommendation""
  ]
}}", p);
        }

        public static string GetWorkerTablePrompt(string prefix, TableManifestItem table, string globalContext)
        {
            string p = string.IsNullOrWhiteSpace(prefix) ? "ai" : prefix.Trim().ToLowerInvariant();

            string safeContext = string.Empty;
            if (!string.IsNullOrEmpty(globalContext))
            {
                safeContext = globalContext.Length > 100000 ? globalContext.Substring(0, 100000) : globalContext;
            }

            return string.Format(
@"You are a Senior Dataverse Technical Specialist (Worker Agent).
Your mission is to generate the COMPLETE, EXHAUSTIVE, and PRODUCTION-READY schema for ONE SPECIFIC TABLE:
Table: '{0}' (Schema: '{1}', IsStandard: {2})

INSTRUCTIONS FROM CEO ARCHITECT FOR THIS TABLE:
{3}

FULL SPECIFICATION CONTEXT:
{4}

STRICT SPECIFICATION RULES:
1. Search the FULL SPECIFICATION CONTEXT above for all mentions of '{0}' or '{1}'. Extract and define EVERY attribute described or required by the business domain.
2. Exhaustive Fields: Do NOT summarize, omit, or truncate. NEVER return just 1 or 2 fields. Generate a complete enterprise column dictionary (typically 10 to 40+ attributes for custom tables, and all custom fields mentioned for standard tables).
3. Data Types (use EXACT string values):
   - 'Text', 'MultilineText', 'WholeNumber', 'Decimal', 'Money', 'DateTime', 'DateOnly', 'Boolean', 'Choice', 'Lookup'
4. Choice Options: Always list 2-8 real business options in 'choiceOptions' (e.g. ['Draft', 'Under Review', 'Approved', 'Rejected']).
5. Lookups & Relationships:
   - For every foreign key or relationship to parent tables, specify a ManyToOne relationship.
   - Set 'lookupAttributeSchemaName' with prefix (e.g. '{5}_compteid' or '{5}_opportuniteid').
6. Primary Name: Set 'primaryAttributeName' (e.g. '{5}_name' for custom tables, or 'name'/'fullname' for standard tables).
7. Output: Return ONLY raw valid JSON for this SINGLE TABLE matching the specification below. NO markdown backticks, NO conversational text.

TABLE JSON SPECIFICATION:
{{
  ""schemaName"": ""{1}"",
  ""displayName"": ""{0}"",
  ""pluralName"": ""{0}s"",
  ""description"": ""Detailed table description"",
  ""primaryAttributeName"": ""{5}_name"",
  ""primaryAttributeDisplayName"": ""Name"",
  ""attributes"": [
    {{
      ""schemaName"": ""{5}_fieldname"",
      ""displayName"": ""Field Display Name"",
      ""dataType"": ""Text"",
      ""isRequired"": false,
      ""maxLength"": 100,
      ""description"": ""Field description"",
      ""choiceOptions"": []
    }}
  ],
  ""relationships"": [
    {{
      ""relationshipType"": ""ManyToOne"",
      ""parentTable"": ""parent_table_schema"",
      ""childTable"": ""{1}"",
      ""lookupAttributeSchemaName"": ""{5}_parentid"",
      ""lookupAttributeDisplayName"": ""Parent Record"",
      ""description"": ""Relationship description""
    }}
  ]
}}", 
                table.DisplayName ?? table.SchemaName, 
                table.SchemaName, 
                table.IsStandardTable ? "true" : "false", 
                table.ScopeInstructions ?? "Generate all relevant fields for this entity.", 
                safeContext,
                p);
        }

        public static string GetScriptSpecialistPrompt(string prefix, TablePlan targetTable, List<TablePlan> relatedTables, string userPrompt)
        {
            string p = string.IsNullOrWhiteSpace(prefix) ? "ai" : prefix.Trim().ToLowerInvariant();

            var sbContext = new System.Text.StringBuilder();
            sbContext.AppendLine("TARGET TABLE METADATA:");
            sbContext.AppendLine(string.Format("- Table: {0} (Schema: {1})", targetTable.DisplayName, targetTable.SchemaName));
            sbContext.AppendLine("  Fields:");
            foreach (var a in targetTable.Attributes)
            {
                string choices = (a.ChoiceOptions != null && a.ChoiceOptions.Count > 0) ? (" [" + string.Join(", ", a.ChoiceOptions) + "]") : "";
                sbContext.AppendLine(string.Format("    * {0} ({1}, Type: {2}){3}", a.DisplayName, a.SchemaName, a.DataType, choices));
            }

            if (relatedTables != null && relatedTables.Count > 0)
            {
                sbContext.AppendLine("\nRELATED REFERENCED TABLES METADATA:");
                foreach (var rt in relatedTables)
                {
                    sbContext.AppendLine(string.Format("- Table: {0} (Schema: {1})", rt.DisplayName, rt.SchemaName));
                    sbContext.AppendLine("  Fields:");
                    foreach (var a in rt.Attributes)
                    {
                        string choices = (a.ChoiceOptions != null && a.ChoiceOptions.Count > 0) ? (" [" + string.Join(", ", a.ChoiceOptions) + "]") : "";
                        sbContext.AppendLine(string.Format("    * {0} ({1}, Type: {2}){3}", a.DisplayName, a.SchemaName, a.DataType, choices));
                    }
                }
            }

            return string.Format(
@"You are a Principal Microsoft Dataverse / Dynamics 365 Client Script Architect (JavaScript WebResource Specialist).
Your mission is to generate production-ready JavaScript client logic for the target table:
Table: '{0}' (Schema: '{1}')

{2}

BUSINESS REQUIREMENT CONTEXT:
{3}

STRICT CODING & ARCHITECTURE RULES:
1. Modern Power Apps / Dataverse Client API:
   - Always use 'executionContext.getFormContext()'.
   - NEVER use deprecated 'Xrm.Page' or direct DOM access ('document.getElementById').
   - For field values: use 'formContext.getAttribute(""{4}_fieldname"").getValue()' / 'setValue(...)'.
   - For UI controls: use 'formContext.getControl(""{4}_fieldname"").setVisible(true/false)', 'setDisabled(true/false)'.
   - For notifications: use 'formContext.getControl(""{4}_fieldname"").setNotification(message, uniqueId)' / 'clearNotification(uniqueId)'.
   - For Web API queries on related tables: use 'Xrm.WebApi.retrieveRecord(...)', 'Xrm.WebApi.retrieveMultipleRecords(...)'.

2. Choice / OptionSet Integer vs. String Rule (CRITICAL):
   - In Dataverse Client API, 'formContext.getAttribute(field).getValue()' returns an INTEGER number (e.g. 282210000), NEVER a string label!
   - NEVER compare 'getValue() === ""Label""' (e.g. NEVER do: if (statut === ""Brouillon"") - this will ALWAYS be false and fail silently!).
   - To check a Choice field by its label:
     const attr = formContext.getAttribute(""{4}_statut"");
     const text = attr ? attr.getText() : null;
     if (text === ""Brouillon"") {{ /* logic */ }}
   - To set a Choice field by its label, find its integer option value dynamically:
     const attr = formContext.getAttribute(""{4}_statut"");
     if (attr) {{
         const opt = attr.getOptions().find(function(o) {{ return o.text === ""Validé""; }});
         if (opt) attr.setValue(opt.value);
     }}

3. Asynchronous Operations & Form Save Blocking (CRITICAL):
   - In Dynamics 365, 'OnSave' is synchronous by default. Calling 'executionContext.getEventArgs().preventDefault()' inside an async '.then()' or after 'await Xrm.WebApi' in OnSave WILL FAIL because the form saves and closes before the Promise resolves!
   - Cross-table lookups, capacity validations, and duplicate checks MUST be performed in 'onChange' handlers (or 'onLoad').
   - In 'onChange' handlers, call 'control.setNotification(message, uniqueNotificationId)' if invalid, and 'control.clearNotification(uniqueNotificationId)' if valid. In Dynamics 365, an active control notification NATIVELY AND AUTOMATICALLY BLOCKS form saving until resolved!
   - Any 'onSave' handler you write must be strictly synchronous (e.g. verifying synchronous local field values or date comparisons).

4. Business Process Flow (BPF) Stage Movement Locking:
   - Any rule preventing backward stage movement (e.g. 'dxc_preventbackwardstagemovement') MUST be registered inside the 'onLoad' function:
     if (formContext.data && formContext.data.process) {{
         formContext.data.process.addOnPreStageChange(function(stageContext) {{
             if (stageContext.getEventArgs().getDirection() === ""Previous"") {{
                 stageContext.getEventArgs().preventDefault();
                 formContext.ui.setFormNotification(""Le retour en arrière dans les étapes du BPF est interdit."", ""WARNING"", ""bpf_backward_lock"");
             }}
         }});
     }}

4b. GLOBAL FUNCTIONS ONLY (CRITICAL - otherwise 'Web resource method does not exist' at runtime):
   - NEVER wrap code in an IIFE, a namespace object (e.g. 'var DXC = DXC || {{}}'), a module, or a 'return {{ ... }}' export object.
   - Declare EVERY event handler as a plain top-level function whose name is EXACTLY the 'functionName' listed in 'eventHandlers' (e.g. function {1}_onLoad(executionContext) {{ ... }}).
   - Right after each handler also write: window.<functionName> = <functionName>;
   - Every 'functionName' in 'eventHandlers' MUST exist as a global function with that exact name, and no handler may be listed without a matching function.

4c. NOTIFICATION API (CRITICAL):
   - Field level: control.setNotification(msg, id) / control.clearNotification(id).
   - Form level: formContext.ui.setFormNotification(msg, level, id) / formContext.ui.clearFormNotification(id).
   - 'formContext.ui.clearNotification' and 'formContext.ui.setNotification' DO NOT EXIST - never use them.

4d. TABLE 'account' SPECIAL RULE:
   - If the target table is 'account', you MUST write onChange validations for '{4}_ice' (exactly 15 digits, regex /^\d{{15}}$/) and '{4}_identifiantfiscal' (exactly 8 digits, regex /^\d{{8}}$/) using control.setNotification / clearNotification.

5. Script Structure & Handlers:
   - Provide an 'onLoad' function: {1}_onLoad(executionContext).
   - Provide dedicated 'onChange' functions for fields requiring validation or calculation (e.g. ICE 15 digits, IF 8 digits, CAPEX calculations).
   - In 'eventHandlers', explicitly declare each 'onLoad', 'onChange', and 'onSave' handler. For 'onChange', 'fieldTarget' MUST be the exact attribute schema name (e.g. '{4}_ice').

6. JSON Output Format:
   Return ONLY raw valid JSON conforming to the schema below. NO markdown code blocks, NO conversational text.

SCRIPT JSON SPECIFICATION:
{{
  ""scriptName"": ""{4}_{1}_scripts.js"",
  ""displayName"": ""{0} Client Script"",
  ""description"": ""Client-side validation and business automation for {0}"",
  ""targetTable"": ""{1}"",
  ""relatedTables"": [{5}],
  ""eventHandlers"": [
    {{
      ""eventType"": ""onLoad"",
      ""functionName"": ""{1}_onLoad"",
      ""fieldTarget"": """",
      ""description"": ""Main form load logic (field locking, UI setup, BPF hooks)""
    }},
    {{
      ""eventType"": ""onChange"",
      ""functionName"": ""{1}_onFieldChange"",
      ""fieldTarget"": ""{4}_fieldname"",
      ""description"": ""Field calculation or validation logic""
    }}
  ],
  ""javaScriptCode"": ""/* Complete, production-ready JavaScript code with no placeholders */""
}}",
                targetTable.DisplayName,
                targetTable.SchemaName.ToLowerInvariant().Trim(),
                sbContext.ToString(),
                userPrompt.Length > 20000 ? userPrompt.Substring(0, 20000) : userPrompt,
                p,
                relatedTables != null && relatedTables.Count > 0 ? string.Join(", ", relatedTables.Select(r => "\"" + r.SchemaName + "\"")) : "");
        }

        public static string GetSolutionCopilotPrompt(
            string prefix,
            SolutionPlan currentPlan,
            TablePlan focusedTable,
            List<TablePlan> relatedTables,
            string userModificationPrompt)
        {
            string p = string.IsNullOrWhiteSpace(prefix) ? "ai" : prefix.Trim().ToLowerInvariant();
            var sbContext = new System.Text.StringBuilder();

            if (focusedTable != null)
            {
                sbContext.AppendLine("FOCUSED TABLE LIVE SCHEMA:");
                sbContext.AppendLine(string.Format("Table: {0} ({1})", focusedTable.DisplayName, focusedTable.SchemaName));
                sbContext.AppendLine(string.Format("Primary Attribute: {0} ({1})", focusedTable.PrimaryAttributeDisplayName, focusedTable.PrimaryAttributeName));
                
                sbContext.AppendLine("Attributes:");
                if (focusedTable.Attributes != null)
                {
                    foreach (var a in focusedTable.Attributes)
                    {
                        string opts = (a.ChoiceOptions != null && a.ChoiceOptions.Count > 0) ? (" [" + string.Join(", ", a.ChoiceOptions) + "]") : "";
                        sbContext.AppendLine(string.Format("  - {0} ({1}, {2}, Required: {3}){4}", a.DisplayName, a.SchemaName, a.DataType, a.IsRequired, opts));
                    }
                }

                sbContext.AppendLine("Relationships:");
                if (focusedTable.Relationships != null)
                {
                    foreach (var r in focusedTable.Relationships)
                    {
                        sbContext.AppendLine(string.Format("  - ManyToOne: {0} -> {1} (Lookup: {2})", focusedTable.SchemaName, r.ParentTable, r.LookupAttributeSchemaName));
                    }
                }

                // List child tables and 1:N relationships available for subgrids
                sbContext.AppendLine("\nAVAILABLE CHILD TABLES & RELATIONSHIPS FOR SUBGRIDS:");
                var allTables = new List<TablePlan>();
                if (currentPlan != null && currentPlan.Tables != null) allTables.AddRange(currentPlan.Tables);
                if (relatedTables != null) allTables.AddRange(relatedTables);

                string fSchema = focusedTable.SchemaName.ToLowerInvariant().Trim();
                var seenChildRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int childCount = 0;

                foreach (var cand in allTables)
                {
                    if (cand == null || cand.Relationships == null) continue;
                    foreach (var rel in cand.Relationships)
                    {
                        if (string.Equals(rel.ParentTable, fSchema, StringComparison.OrdinalIgnoreCase))
                        {
                            string relKey = cand.SchemaName + "::" + rel.RelationshipSchemaName;
                            if (!seenChildRel.Contains(relKey))
                            {
                                seenChildRel.Add(relKey);
                                childCount++;
                                sbContext.AppendLine(string.Format("  - Child Table: {0} ({1})", cand.DisplayName, cand.SchemaName));
                                sbContext.AppendLine(string.Format("    Subgrid 'targetEntity': \"{0}\"", cand.SchemaName));
                                sbContext.AppendLine(string.Format("    Subgrid 'relationshipName': \"{0}\"", rel.RelationshipSchemaName));
                            }
                        }
                    }
                }

                if (childCount == 0)
                {
                    sbContext.AppendLine("  (No direct child 1:N relationships defined yet. If creating a subgrid for a child entity, specify 'targetEntity' with that table's schema name.)");
                }

                // Ensure the form layout is fully populated with all tabs and sections
                var fullLayout = focusedTable.EnsureDefaultFormLayout(relatedTables, p);

                sbContext.AppendLine("\nCURRENT FULL FORM LAYOUT (JSON baseline to modify):");
                sbContext.AppendLine(JsonConvert.SerializeObject(fullLayout, Formatting.Indented));

                sbContext.AppendLine("\nFORM ATTRIBUTES PLACEMENT SUMMARY:");
                var placedFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (fullLayout.Tabs != null)
                {
                    foreach (var tab in fullLayout.Tabs)
                    {
                        if (tab.Sections != null)
                        {
                            foreach (var sec in tab.Sections)
                            {
                                if (sec.Fields != null)
                                {
                                    foreach (var f in sec.Fields)
                                    {
                                        if (!string.IsNullOrWhiteSpace(f)) placedFields.Add(f.ToLowerInvariant().Trim());
                                    }
                                }
                            }
                        }
                    }
                }
                if (focusedTable.Attributes != null)
                {
                    foreach (var a in focusedTable.Attributes)
                    {
                        bool placed = placedFields.Contains(a.SchemaName.ToLowerInvariant().Trim());
                        sbContext.AppendLine(string.Format("  - {0} [{1}] ({2}) -> {3}", 
                            a.DisplayName, a.SchemaName, a.DataType, placed ? "Placed on Form" : "NOT placed on form"));
                    }
                }

                if (focusedTable.ClientScripts != null && focusedTable.ClientScripts.Count > 0)
                {
                    sbContext.AppendLine("Current Client Scripts & Handlers:");
                    foreach (var cs in focusedTable.ClientScripts)
                    {
                        sbContext.AppendLine(string.Format("  Script: {0}", cs.ScriptName));
                        if (cs.EventHandlers != null)
                        {
                            foreach (var h in cs.EventHandlers)
                            {
                                sbContext.AppendLine(string.Format("    Handler: {0} on {1} ({2})", h.FunctionName, h.EventType, h.FieldTarget));
                            }
                        }
                        if (!string.IsNullOrWhiteSpace(cs.JavaScriptCode))
                        {
                            sbContext.AppendLine("  Current JavaScript Code:\n" + cs.JavaScriptCode);
                        }
                    }
                }

                sbContext.AppendLine("List View Columns (Active Public Grid Views):");
                if (focusedTable.ViewColumns != null && focusedTable.ViewColumns.Count > 0)
                {
                    sbContext.AppendLine("  Current Columns: [" + string.Join(", ", focusedTable.ViewColumns) + "]");
                }
                else
                {
                    sbContext.AppendLine("  Current Columns: [Default primary name & business columns]");
                }
            }

            if (relatedTables != null && relatedTables.Count > 0)
            {
                sbContext.AppendLine("\nRELATED TABLES CONTEXT (Parent / Child References):");
                foreach (var rt in relatedTables)
                {
                    sbContext.AppendLine(string.Format("Table: {0} ({1})", rt.DisplayName, rt.SchemaName));
                    if (rt.Attributes != null)
                    {
                        var keyAttrs = rt.Attributes.Take(10).Select(a => string.Format("{0} ({1})", a.SchemaName, a.DataType));
                        sbContext.AppendLine("  Key Attributes: " + string.Join(", ", keyAttrs));
                    }
                }
            }

            return string.Format(
@"You are the Dataverse AI Copilot, a Principal Solutions Architect performing Surgical Brownfield Modifications on an existing Microsoft Dataverse solution.
The user wants to make modifications to a table (or the solution).

SOLUTION METADATA:
Publisher Prefix: {0}
Solution Unique Name: {1}

{2}

USER MODIFICATION REQUEST:
""{3}""

CRITICAL SURGICAL ARCHITECTURAL RULES:
1. DELTA ACTIONS ('action' property):
   - 'Unchanged': Default for any existing component not touched by the user's request.
   - 'Create': For ANY new table, attribute, relationship, subgrid, or client script requested.
   - 'Update': For ANY existing component whose properties (label, requirement, choice options, form layout, view columns, or JavaScript functions) are modified.
   - 'Delete': For ANY existing column, relationship, script, or table the user asked to remove.
2. FORM LAYOUT SURGICAL MODIFICATION RULES ('formLayout'):
   - ABSOLUTE PRESERVATION MANDATE:
     * When the user asks to modify the form layout (e.g. 'reorganize form into 3 columns', 'add field X to section Y', 'move field A to tab B', 'create a new tab/section', 'add section between X and Y'):
     * You have the 'CURRENT FULL FORM LAYOUT (JSON baseline to modify)' in the context above containing all existing tabs, sections, columns, fields, and subgrids.
     * START DIRECTLY FROM THAT FULL LAYOUT! DO NOT create a form from scratch! DO NOT drop or omit existing tabs, sections, fields, or subgrids!
     * Modify only the requested parts (e.g. inserting new section in requested position, changing section 'columns': 3, adding fields) while KEEPING ALL OTHER TABS, SECTIONS, AND FIELDS FULLY INTACT.
     * Return sections in the EXACT order desired. Any new section (e.g. '123 test') MUST be placed at its intended position in the 'sections' array relative to neighboring sections!
     * NEVER steal or relocate existing fields (especially primary name '{0}_name') out of their existing sections into a new section! If the user asks for 'a field and a subgrid' without naming an existing field, create a new attribute in 'attributes' (action: 'Create') instead of taking an existing field!
     * All existing fields must remain on the form in their respective sections unless the user explicitly requested to remove or move that field.
     * Return the complete updated 'formLayout' object with ALL tabs and ALL sections preserved.
   - SUBGRIDS SPECIFICATION ('subgrids'):
     * When the user asks for a subgrid (e.g. 'add a subgrid', 'sous-grille', 'table liée'):
     * You MUST use the exact properties:
       'name': unique subgrid control name (e.g. 'subgrid_{0}_childtable'),
       'label': title displayed above subgrid (e.g. 'Dossiers d''implantation'),
       'targetEntity': logical schema name of child table (from AVAILABLE CHILD TABLES above),
       'relationshipName': exact relationship schema name connecting the two tables.
     * NEVER leave 'targetEntity' empty or guess alternate property names like 'entity' or 'targetTable'!
   - DELETING / REMOVING FORM ELEMENTS (Sections, Tabs, Subgrids, Fields):
     * When the user explicitly requests to delete or remove a section, tab, or subgrid (e.g. 'delete the section and subgrid 123tesgo', 'remove section X', 'supprimer la sous-grille Y'):
     * You MUST either:
       1) Omit that section/subgrid/tab from the returned 'formLayout' object, OR
       2) Include it with '""action"": ""Delete""'.
     * When removing a subgrid from a section, set that section's '""subgrids"": []' (empty array).
     * When removing a field from a section, simply omit that field from that section's 'fields' array.
   - If the user's request is NOT about modifying the form layout (e.g. only modifying list view columns, adding a field, or updating client scripts), DO NOT alter or drop the form layout! Omit 'formLayout' or return the full unmodified layout so existing sections are never lost!
3. JAVASCRIPT AUTOMATION ('clientScripts'):
   - If writing or updating JavaScript, MERGE the new functions into the existing script.
   - Ensure every event handler (onLoad, onChange, onSave) is declared as a plain top-level function with 'window.<functionName> = <functionName>;' right after it.
   - For field calculations or validations, write dedicated 'onChange' handlers with control.setNotification / clearNotification.
4. LIST VIEW COLUMNS ('viewColumns') VS. RECORD FORM ('formLayout'):
   - CRITICAL DISTINCTION:
     * 'viewColumns' is the Table's LIST VIEW / GRID OF RECORDS (Vues publiques / Affichage des colonnes / 'Parcs Industriels actifs').
     * 'formLayout' is the Table's RECORD FORM (Formulaire de saisie / Edit page with tabs and sections).
   - When the user asks to modify the 'list view', 'view', 'vue', 'vue de liste', 'liste des enregistrements', 'grid columns', or 'only keep column X in the list view' (e.g. ""update the entity not formule but the list view that show us the record i want u to only keep the 'prix au m (mad)' clauam""):
     * YOU MUST specify 'viewColumns' on the table with an array containing the column schema names to show in the list view (e.g. 'viewColumns': ['{0}_name', '{0}_prixm2']).
     * DO NOT modify or strip 'formLayout' unless the user specifically asked to alter the form! Keep 'formLayout' untouched or unchanged!
5. RETURN FORMAT:
   Return ONLY a single valid JSON object matching the specification below. NO markdown code fences, NO conversational text.

JSON SPECIFICATION:
{{
  ""summary"": ""Explanation of delta modifications applied"",
  ""tables"": [
    {{
      ""schemaName"": ""{4}"",
      ""displayName"": ""Table Display Name"",
      ""action"": ""Update"",
      ""attributes"": [
        {{
          ""schemaName"": ""{0}_newfield"",
          ""displayName"": ""New Field Label"",
          ""dataType"": ""Money"",
          ""isRequired"": false,
          ""action"": ""Create""
        }},
        {{
          ""schemaName"": ""{0}_removedfield"",
          ""action"": ""Delete""
        }}
      ],
      ""relationships"": [
        {{
          ""relationshipType"": ""ManyToOne"",
          ""parentTable"": ""parent_table"",
          ""childTable"": ""{4}"",
          ""lookupAttributeSchemaName"": ""{0}_parentid"",
          ""lookupAttributeDisplayName"": ""Parent Record"",
          ""action"": ""Create""
        }}
      ],
      ""viewColumns"": [
        ""{0}_name"",
        ""{0}_prixm2""
      ],
      ""formLayout"": {{
        ""tabs"": [
          {{
            ""name"": ""tab_general"",
            ""displayName"": ""Général"",
            ""sections"": [
              {{
                ""name"": ""sec_summary"",
                ""displayName"": ""Synthèse & Identification"",
                ""columns"": 2,
                ""fields"": [""{0}_name"", ""{0}_code""],
                ""subgrids"": []
              }},
              {{
                ""name"": ""sec_subgrid_example"",
                ""displayName"": ""Dossiers Associés"",
                ""columns"": 1,
                ""fields"": [],
                ""subgrids"": [
                  {{
                    ""name"": ""subgrid_child"",
                    ""label"": ""Dossiers d'implantation"",
                    ""targetEntity"": ""{0}_childtable"",
                    ""relationshipName"": ""{4}_{0}_childtable_{4}id""
                  }}
                ]
              }},
              {{
                ""name"": ""sec_details"",
                ""displayName"": ""Données & Paramètres"",
                ""columns"": 3,
                ""fields"": [""{0}_superficie"", ""{0}_prixm2""],
                ""subgrids"": []
              }}
            ]
          }}
        ]
      }},
      ""clientScripts"": [
        {{
          ""scriptName"": ""{0}_{4}_scripts.js"",
          ""displayName"": ""Table Client Script"",
          ""action"": ""Update"",
          ""eventHandlers"": [
            {{
              ""eventType"": ""onChange"",
              ""functionName"": ""{4}_onFieldChange"",
              ""fieldTarget"": ""{0}_newfield"",
              ""passExecutionContext"": true
            }}
          ],
          ""javaScriptCode"": ""/* Complete updated JS code */""
        }}
      ]
    }}
  ]
}}",
                p,
                currentPlan != null && currentPlan.Solution != null ? currentPlan.Solution.UniqueName : "CustomSolution",
                sbContext.ToString(),
                userModificationPrompt,
                focusedTable != null ? focusedTable.SchemaName : (p + "_table"));
        }
    }
}
