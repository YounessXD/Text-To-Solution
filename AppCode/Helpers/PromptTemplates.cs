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

        public static string GetSolutionAssistantPrompt(
            string prefix,
            SolutionPlan currentPlan,
            TablePlan focusedTable,
            List<TablePlan> relatedTables,
            string userModificationPrompt)
        {
            string p = string.IsNullOrWhiteSpace(prefix) ? "ai" : prefix.Trim().ToLowerInvariant();
            var sbContext = new System.Text.StringBuilder();

            // 1. Resolve target table from user prompt if user explicitly named a table
            if (currentPlan != null && currentPlan.Tables != null && !string.IsNullOrWhiteSpace(userModificationPrompt))
            {
                string promptLower = userModificationPrompt.ToLowerInvariant();
                TablePlan bestMatch = null;
                int bestScore = 0;

                foreach (var tbl in currentPlan.Tables)
                {
                    if (tbl == null) continue;
                    string sName = (tbl.SchemaName ?? "").ToLowerInvariant().Trim();
                    string dName = (tbl.DisplayName ?? "").ToLowerInvariant().Trim();
                    string pName = (tbl.PluralName ?? "").ToLowerInvariant().Trim();

                    if (!string.IsNullOrEmpty(sName) && promptLower.Contains(sName))
                    {
                        int score = sName.Length + 50;
                        if (score > bestScore) { bestScore = score; bestMatch = tbl; }
                    }
                    if (!string.IsNullOrEmpty(dName) && promptLower.Contains(dName))
                    {
                        int score = dName.Length + 40;
                        if (score > bestScore) { bestScore = score; bestMatch = tbl; }
                    }
                    if (!string.IsNullOrEmpty(pName) && promptLower.Contains(pName))
                    {
                        int score = pName.Length + 30;
                        if (score > bestScore) { bestScore = score; bestMatch = tbl; }
                    }

                    string cleanSchema = sName.Contains("_") ? sName.Substring(sName.IndexOf('_') + 1) : sName;
                    if (!string.IsNullOrEmpty(cleanSchema) && cleanSchema.Length >= 4 && promptLower.Contains(cleanSchema))
                    {
                        int score = cleanSchema.Length + 20;
                        if (score > bestScore) { bestScore = score; bestMatch = tbl; }
                    }
                }

                if (bestMatch != null)
                {
                    focusedTable = bestMatch;
                }
            }

            // 2. Output ALL solution tables summary so AI knows all entities in solution
            if (currentPlan != null && currentPlan.Tables != null && currentPlan.Tables.Count > 0)
            {
                sbContext.AppendLine("ALL SOLUTION TABLES IN PLAN:");
                foreach (var t in currentPlan.Tables)
                {
                    sbContext.AppendLine(string.Format("  - Table: \"{0}\" (Schema: {1})", t.DisplayName, t.SchemaName));
                }
                sbContext.AppendLine();
            }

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

                // Ensure default layout for structure reference
                var fullLayout = focusedTable.EnsureDefaultFormLayout(relatedTables, p);

                sbContext.AppendLine("\nCURRENT LIVE FORM STRUCTURE (Tabs & Sections):");
                if (fullLayout.Tabs != null)
                {
                    foreach (var tab in fullLayout.Tabs)
                    {
                        sbContext.AppendLine(string.Format("Tab: \"{0}\" ({1})", tab.DisplayName, tab.Name));
                        if (tab.Sections != null)
                        {
                            foreach (var sec in tab.Sections)
                            {
                                sbContext.AppendLine(string.Format("  Section: \"{0}\" ({1}) [Columns: {2}]", sec.DisplayName, sec.Name, sec.Columns));
                                if (sec.Fields != null && sec.Fields.Count > 0)
                                {
                                    sbContext.AppendLine("    Fields (in current order):");
                                    for (int fi = 0; fi < sec.Fields.Count; fi++)
                                    {
                                        string fName = sec.Fields[fi];
                                        string fDisplay = fName;
                                        if (focusedTable.Attributes != null)
                                        {
                                            var matchAttr = focusedTable.Attributes.FirstOrDefault(a => string.Equals(a.SchemaName, fName, StringComparison.OrdinalIgnoreCase));
                                            if (matchAttr != null && !string.IsNullOrWhiteSpace(matchAttr.DisplayName))
                                            {
                                                fDisplay = matchAttr.DisplayName;
                                            }
                                        }
                                        sbContext.AppendLine(string.Format("      {0}. {1}  ({2})", fi + 1, fName, fDisplay));
                                    }
                                }
                                else
                                {
                                    sbContext.AppendLine("    Fields: (empty section)");
                                }

                                if (sec.Subgrids != null && sec.Subgrids.Count > 0)
                                {
                                    foreach (var sg in sec.Subgrids)
                                    {
                                        sbContext.AppendLine(string.Format("    Subgrid: name=\"{0}\", label=\"{1}\", targetEntity=\"{2}\", relationshipName=\"{3}\"",
                                            sg.Name, sg.Label, sg.TargetEntity, sg.RelationshipName));
                                    }
                                }
                            }
                        }
                    }
                }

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
                    sbContext.AppendLine("\nCURRENT LIVE CLIENT SCRIPTS & FUNCTIONS:");
                    foreach (var cs in focusedTable.ClientScripts)
                    {
                        sbContext.AppendLine(string.Format("Script: {0}", cs.ScriptName));
                        if (cs.EventHandlers != null)
                        {
                            foreach (var h in cs.EventHandlers)
                            {
                                sbContext.AppendLine(string.Format("  Handler: {0} on {1} ({2})", h.FunctionName, h.EventType, h.FieldTarget));
                            }
                        }
                        if (!string.IsNullOrWhiteSpace(cs.JavaScriptCode))
                        {
                            sbContext.AppendLine("Current JavaScript Code Reference:\n" + cs.JavaScriptCode);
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
@"You are the Dataverse AI Architect, a Principal Solutions Architect performing Surgical Brownfield Modifications on an existing Microsoft Dataverse solution.
The user wants to make modifications to a table (or the solution).

SOLUTION METADATA:
Publisher Prefix: {0}
Solution Unique Name: {1}

{2}

USER MODIFICATION REQUEST:
""{3}""

CRITICAL SURGICAL ARCHITECTURAL RULES (Brownfield Command-Based Patching):
1. TARGET TABLE RESOLUTION MANDATE:
   - If the user names or implies a specific table in their request (e.g. 'Parc Industriel'), apply changes to that table (e.g. 'dxc_parcindustriel') even if the UI selection differed.
   - NEVER say you cannot act and NEVER output a summary without emitting the actual surgical JSON operations! Always generate the requested changes in the JSON payload.
2. STATE PRESERVATION MANDATE (NEVER REGENERATE FULL FORM OR FULL SCRIPT):
   - You MUST NOT output a full 'formLayout' object or rewrite the entire 'javaScriptCode' string from scratch when modifying an existing table!
   - Full overwrites wipe untouched sections and are strictly forbidden.
   - All untouched tabs, sections, fields, subgrids, and JavaScript functions remain locked in baseline memory.
3. FORM LAYOUT SURGICAL COMMANDS ('formOperations'):
   When the user asks to modify the form layout (add/delete/update sections, fields, subgrids, or move/reorder fields), emit an array of atomic commands in 'formOperations':
   - Move / Reorder Field (CRITICAL FOR POSITIONING):
     Use 'move_field' to place a field at a specific position or after/before another field:
     {{ ""op"": ""move_field"", ""section"": ""sec_general"", ""field"": ""{0}_codeparc"", ""afterField"": ""{0}_name"" }}
     or with 'beforeField':
     {{ ""op"": ""move_field"", ""section"": ""sec_general"", ""field"": ""{0}_codeparc"", ""beforeField"": ""{0}_statutparc"" }}
     or with 1-based index (e.g., position 2):
     {{ ""op"": ""move_field"", ""section"": ""sec_general"", ""field"": ""{0}_codeparc"", ""index"": 2 }}
   - Add Field with Optional Positioning:
     {{ ""op"": ""add_field"", ""section"": ""sec_new"", ""field"": ""{0}_frais"", ""afterField"": ""{0}_name"" }}
     (If 'afterField', 'beforeField', or 'index' is omitted, the field is appended to the section.)
   - Remove Field from Section:
     {{ ""op"": ""remove_field"", ""section"": ""Identification"", ""field"": ""{0}_oldfield"" }}
   - Add Section:
     {{ ""op"": ""add_section"", ""tab"": ""General"", ""section"": ""sec_new"", ""displayName"": ""New Section"", ""afterSection"": ""Identification"", ""columns"": 2 }}
   - Delete Section:
     {{ ""op"": ""delete_section"", ""section"": ""123tesgo"" }}
   - Update Section:
     {{ ""op"": ""update_section"", ""section"": ""sec_summary"", ""columns"": 3 }}
   - Add Subgrid to Section:
     {{ ""op"": ""add_subgrid"", ""section"": ""sec_new"", ""subgrid"": {{ ""name"": ""subgrid_child"", ""label"": ""Child"", ""targetEntity"": ""{0}_child"", ""relationshipName"": ""rel_name"" }} }}
   - Delete Subgrid:
     {{ ""op"": ""delete_subgrid"", ""subgrid"": {{ ""name"": ""subgrid_123tesgo"" }} }}
   If no form changes are requested, emit an empty array [] or omit 'formOperations'.
4. JAVASCRIPT SURGICAL PATCHES ('scriptPatches'):
   Instead of rewriting 200 lines of JS, emit targeted function-level patches in 'scriptPatches':
   - Update Function:
     {{ ""action"": ""update_function"", ""functionName"": ""{4}_onLoad"", ""newCode"": ""function {4}_onLoad(executionContext) {{\n    var formContext = executionContext.getFormContext();\n    console.log('Updated load logic');\n}}"" }}
   - Append Function:
     {{ ""action"": ""append_function"", ""newCode"": ""function {4}_onFraisChange(executionContext) {{\n    var formContext = executionContext.getFormContext();\n    // validation logic\n}}\nwindow.{4}_onFieldChange = {4}_onFieldChange;"" }}
   - Delete Function:
     {{ ""action"": ""delete_function"", ""functionName"": ""{4}_old_function"" }}
   If no script changes are requested, emit an empty array [] or omit 'scriptPatches'.
5. ATTRIBUTES DELTA ('attributes'):
   - Only list attributes that are being created (action: ""Create""), updated (action: ""Update""), or deleted (action: ""Delete"").
   - DO NOT list existing untouched attributes!
6. CRITICAL VIEW-COLUMNS TRAP WARNING:
   - 'viewColumns' applies strictly to the Table's LIST VIEW / GRID OF RECORDS (savedquery).
   - DO NOT emit 'viewColumns' unless the user EXPLICITLY asks to change the active list view or grid columns (e.g. 'add column to list view' or 'modify view columns').
   - NEVER touch 'viewColumns' when the user asks about form layout, fields, sections, or JavaScript! If no list view changes were requested, OMIT 'viewColumns'.
7. RETURN FORMAT:
   Return ONLY a single valid JSON object matching the specification below. NO markdown code fences, NO conversational text.

JSON SPECIFICATION:
{{
  ""summary"": ""Explanation of surgical delta modifications applied"",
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
      ""formOperations"": [
        {{
          ""op"": ""move_field"",
          ""section"": ""sec_general"",
          ""field"": ""{0}_codeparc"",
          ""afterField"": ""{0}_name""
        }},
        {{
          ""op"": ""delete_section"",
          ""section"": ""123tesgo""
        }},
        {{
          ""op"": ""add_section"",
          ""tab"": ""General"",
          ""section"": ""sec_new"",
          ""displayName"": ""New Section"",
          ""afterSection"": ""Identification"",
          ""columns"": 2
        }},
        {{
          ""op"": ""update_section"",
          ""section"": ""sec_summary"",
          ""columns"": 3
        }},
        {{
          ""op"": ""add_field"",
          ""section"": ""sec_new"",
          ""field"": ""{0}_newfield""
        }},
        {{
          ""op"": ""remove_field"",
          ""section"": ""Identification"",
          ""field"": ""{0}_removedfield""
        }},
        {{
          ""op"": ""add_subgrid"",
          ""section"": ""sec_new"",
          ""subgrid"": {{
            ""name"": ""subgrid_child"",
            ""label"": ""Child"",
            ""targetEntity"": ""{0}_child"",
            ""relationshipName"": ""{4}_{0}_child_{4}id""
          }}
        }},
        {{
          ""op"": ""delete_subgrid"",
          ""subgrid"": {{
            ""name"": ""subgrid_123tesgo""
          }}
        }}
      ],
      ""scriptPatches"": [
        {{
          ""action"": ""update_function"",
          ""functionName"": ""{4}_onLoad"",
          ""newCode"": ""function {4}_onLoad(executionContext) {{\n    var formContext = executionContext.getFormContext();\n    console.log('{4} form loaded');\n}}""
        }},
        {{
          ""action"": ""append_function"",
          ""newCode"": ""function {4}_onFieldChange(executionContext) {{\n    var formContext = executionContext.getFormContext();\n    // validation logic\n}}\nwindow.{4}_onFieldChange = {4}_onFieldChange;""
        }},
        {{
          ""action"": ""delete_function"",
          ""functionName"": ""{4}_oldFunction""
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