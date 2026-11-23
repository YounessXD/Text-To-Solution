using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using DataverseAI.TextToSolution.AppCode.Models.Modification;

namespace DataverseAI.TextToSolution.AppCode.Models
{
    public class SolutionPlan
    {
        public SolutionPlan()
        {
            Solution = new SolutionMetadataPlan();
            Tables = new List<TablePlan>();
            Summary = string.Empty;
            Recommendations = new List<string>();
        }

        public SolutionMetadataPlan Solution { get; set; }
        public List<TablePlan> Tables { get; set; }
        public string Summary { get; set; }
        public List<string> Recommendations { get; set; }
    }

    public class SolutionMetadataPlan
    {
        public SolutionMetadataPlan()
        {
            UniqueName = "AISolution";
            DisplayName = "AI Generated Solution";
            PublisherPrefix = "ai";
            PublisherName = "AI Architect";
            Version = "1.0.0.2";
            Description = "Generated with Text-to-Solution AI for Dataverse.";
            ArrangeFormLayout = true;
            ConfigureViews = true;
            AddToSiteMap = true;
            GenerateClientScript = true;
            FormColumnsPerRow = 3;
        }

        public string UniqueName { get; set; }
        public string DisplayName { get; set; }
        public string PublisherPrefix { get; set; }
        public string PublisherName { get; set; }
        public string Version { get; set; }
        public string Description { get; set; }

        public bool ArrangeFormLayout { get; set; }
        public bool ConfigureViews { get; set; }
        public bool AddToSiteMap { get; set; }
        public bool GenerateClientScript { get; set; }
        public int FormColumnsPerRow { get; set; }
    }

    public enum ComponentAction
    {
        Unchanged = 0,
        Create = 1,
        Update = 2,
        Delete = 3
    }

    public class FormLayoutPlan
    {
        public FormLayoutPlan()
        {
            Tabs = new List<FormTabPlan>();
        }

        public List<FormTabPlan> Tabs { get; set; }
    }

    public class FormTabPlan
    {
        public FormTabPlan()
        {
            Name = "tab_general";
            DisplayName = "Général";
            Expanded = true;
            Visible = true;
            Sections = new List<FormSectionPlan>();
        }

        public string Name { get; set; }
        public string DisplayName { get; set; }
        public bool Expanded { get; set; }
        public bool Visible { get; set; }
        public List<FormSectionPlan> Sections { get; set; }

        [JsonProperty("action")]
        public string Action { get; set; }
    }

    public class FormSectionPlan
    {
        private SectionFieldsList _fields;

        public FormSectionPlan()
        {
            Name = "section_general";
            DisplayName = "Général";
            Columns = 1;
            Visible = true;
            ShowLabel = true;
            Rows = new List<List<string>>();
            Subgrids = new List<SubgridPlan>();
            _fields = new SectionFieldsList(this);
        }

        public string Name { get; set; }
        public string DisplayName { get; set; }
        public int Columns { get; set; } // 1, 2, or 3
        public bool Visible { get; set; }
        public bool ShowLabel { get; set; }

        // Single source of truth for section controls: rows of field logical names
        [JsonProperty("rows")]
        public List<List<string>> Rows { get; set; }

        public List<SubgridPlan> Subgrids { get; set; }

        [JsonProperty("action")]
        public string Action { get; set; }

        // Seamless List<string> proxy synchronized to Rows
        [JsonIgnore]
        public List<string> Fields
        {
            get
            {
                if (_fields == null) _fields = new SectionFieldsList(this);
                _fields.LoadFromRows();
                return _fields;
            }
            set
            {
                if (_fields == null) _fields = new SectionFieldsList(this);
                _fields.Clear();
                if (value != null) _fields.AddRange(value);
            }
        }

        // Backward-compatible JSON deserializer fallback if legacy JSON supplied flat "fields"
        [JsonProperty("fields")]
        public List<string> LegacyFields
        {
            get { return Fields.ToList(); }
            set
            {
                if (value != null)
                {
                    if (Rows == null) Rows = new List<List<string>>();
                    if (Rows.Count == 0)
                    {
                        int cols = Columns > 0 ? Columns : 1;
                        for (int i = 0; i < value.Count; i += cols)
                        {
                            Rows.Add(value.Skip(i).Take(cols).ToList());
                        }
                    }
                }
            }
        }
    }

    public class SectionFieldsList : List<string>
    {
        private readonly FormSectionPlan _section;
        private bool _syncing;

        public SectionFieldsList(FormSectionPlan section)
        {
            _section = section;
        }

        public void LoadFromRows()
        {
            if (_syncing || _section == null || _section.Rows == null) return;
            _syncing = true;
            try
            {
                base.Clear();
                foreach (var r in _section.Rows)
                {
                    if (r != null)
                    {
                        foreach (var f in r)
                        {
                            if (!string.IsNullOrWhiteSpace(f)) base.Add(f.Trim());
                        }
                    }
                }
            }
            finally
            {
                _syncing = false;
            }
        }

        public void SyncToRows()
        {
            if (_syncing || _section == null) return;
            _syncing = true;
            try
            {
                if (_section.Rows == null) _section.Rows = new List<List<string>>();
                _section.Rows.Clear();
                int cols = _section.Columns > 0 ? _section.Columns : 1;
                for (int i = 0; i < this.Count; i += cols)
                {
                    _section.Rows.Add(this.Skip(i).Take(cols).ToList());
                }
            }
            finally
            {
                _syncing = false;
            }
        }

        public new void Add(string item)
        {
            base.Add(item);
            SyncToRows();
        }

        public new void AddRange(IEnumerable<string> collection)
        {
            base.AddRange(collection);
            SyncToRows();
        }

        public new void Clear()
        {
            base.Clear();
            SyncToRows();
        }

        public new bool Remove(string item)
        {
            bool removed = base.Remove(item);
            if (removed) SyncToRows();
            return removed;
        }

        public new int RemoveAll(Predicate<string> match)
        {
            int removed = base.RemoveAll(match);
            if (removed > 0) SyncToRows();
            return removed;
        }

        public new void RemoveAt(int index)
        {
            base.RemoveAt(index);
            SyncToRows();
        }

        public new void Insert(int index, string item)
        {
            base.Insert(index, item);
            SyncToRows();
        }
    }

    public class SubgridPlan
    {
        public SubgridPlan()
        {
            Name = string.Empty;
            Label = string.Empty;
            TargetEntity = string.Empty;
            RelationshipName = string.Empty;
            RecordsView = "Related";
            DefaultViewId = string.Empty;
        }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("targetEntity")]
        public string TargetEntity { get; set; }

        [JsonProperty("relationshipName")]
        public string RelationshipName { get; set; }

        [JsonProperty("recordsView")]
        public string RecordsView { get; set; }

        [JsonProperty("defaultViewId")]
        public string DefaultViewId { get; set; }

        [JsonProperty("subgridId")]
        public string SubgridId
        {
            get { return !string.IsNullOrEmpty(Name) ? Name : string.Empty; }
            set { if (string.IsNullOrEmpty(Name)) Name = value; }
        }

        [JsonProperty("title")]
        public string Title
        {
            get { return !string.IsNullOrEmpty(Label) ? Label : string.Empty; }
            set { if (string.IsNullOrEmpty(Label)) Label = value; }
        }

        [JsonProperty("displayName")]
        public string DisplayNameAlias
        {
            get { return !string.IsNullOrEmpty(Label) ? Label : string.Empty; }
            set { if (string.IsNullOrEmpty(Label)) Label = value; }
        }

        [JsonProperty("entity")]
        public string EntityAlias
        {
            get { return TargetEntity; }
            set { if (string.IsNullOrEmpty(TargetEntity)) TargetEntity = value; }
        }

        [JsonProperty("table")]
        public string TableAlias
        {
            get { return TargetEntity; }
            set { if (string.IsNullOrEmpty(TargetEntity)) TargetEntity = value; }
        }

        [JsonProperty("targetTable")]
        public string TargetTableAlias
        {
            get { return TargetEntity; }
            set { if (string.IsNullOrEmpty(TargetEntity)) TargetEntity = value; }
        }

        [JsonProperty("childTable")]
        public string ChildTableAlias
        {
            get { return TargetEntity; }
            set { if (string.IsNullOrEmpty(TargetEntity)) TargetEntity = value; }
        }

        [JsonProperty("relationship")]
        public string RelationshipAlias
        {
            get { return RelationshipName; }
            set { if (string.IsNullOrEmpty(RelationshipName)) RelationshipName = value; }
        }

        [JsonProperty("relationshipSchemaName")]
        public string RelationshipSchemaNameAlias
        {
            get { return RelationshipName; }
            set { if (string.IsNullOrEmpty(RelationshipName)) RelationshipName = value; }
        }

        [JsonProperty("action")]
        public string Action { get; set; }
    }

    public class FormOperation
    {
        public FormOperation()
        {
            Op = string.Empty;
            Tab = string.Empty;
            Section = string.Empty;
            DisplayName = string.Empty;
            AfterSection = string.Empty;
            Columns = 1;
            Field = string.Empty;
            AfterField = string.Empty;
            BeforeField = string.Empty;
            Index = null;
        }

        [JsonProperty("op")]
        public string Op { get; set; } // "add_section", "delete_section", "update_section", "add_field", "remove_field", "move_field", "add_subgrid", "delete_subgrid"

        [JsonProperty("tab")]
        public string Tab { get; set; }

        [JsonProperty("section")]
        public string Section { get; set; }

        [JsonProperty("displayName")]
        public string DisplayName { get; set; }

        [JsonProperty("afterSection")]
        public string AfterSection { get; set; }

        [JsonProperty("columns")]
        public int Columns { get; set; }

        [JsonProperty("field")]
        public string Field { get; set; }

        [JsonProperty("afterField")]
        public string AfterField { get; set; }

        [JsonProperty("beforeField")]
        public string BeforeField { get; set; }

        [JsonProperty("index")]
        public int? Index { get; set; }

        [JsonProperty("subgrid")]
        public SubgridPlan Subgrid { get; set; }

        [JsonIgnore]
        public string SubgridName { get; set; }
    }

    public class ScriptPatch
    {
        public ScriptPatch()
        {
            Action = string.Empty;
            FunctionName = string.Empty;
            NewCode = string.Empty;
        }

        [JsonProperty("action")]
        public string Action { get; set; } // "update_function", "append_function", "delete_function"

        [JsonProperty("functionName")]
        public string FunctionName { get; set; }

        [JsonProperty("newCode")]
        public string NewCode { get; set; }
    }

    public class BusinessRulePlan
    {
        public BusinessRulePlan()
        {
            RuleId = string.Empty;
            Name = string.Empty;
            Description = string.Empty;
            LogicalOperator = "and";
            TriggerFields = new List<string>();
            ConditionsSummary = string.Empty;
            ThenActionsSummary = string.Empty;
            ElseActionsSummary = string.Empty;
            RawMetaJson = string.Empty;
            RawXaml = string.Empty;
            IsNativeWorkflow = false;
            Action = ComponentAction.Unchanged;
        }

        public string RuleId { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string LogicalOperator { get; set; }
        public List<string> TriggerFields { get; set; }
        public string ConditionsSummary { get; set; }
        public string ThenActionsSummary { get; set; }
        public string ElseActionsSummary { get; set; }
        public string RawMetaJson { get; set; }
        public string RawXaml { get; set; }
        public bool IsNativeWorkflow { get; set; }
        public Guid? WorkflowId { get; set; }
        public ComponentAction Action { get; set; }
    }

    public class TablePlan
    {
        public TablePlan()
        {
            SchemaName = string.Empty;
            DisplayName = string.Empty;
            PluralName = string.Empty;
            Description = string.Empty;
            PrimaryAttributeName = string.Empty;
            PrimaryAttributeDisplayName = "Name";
            Attributes = new List<AttributePlan>();
            Relationships = new List<RelationshipPlan>();
            ClientScripts = new List<ClientScriptPlan>();
            BusinessRules = new List<BusinessRulePlan>();
            ViewColumns = new List<string>();
            FormLayout = new FormLayoutPlan();
            FormOperations = new List<FormOperation>();
            ScriptPatches = new List<ScriptPatch>();
            Action = ComponentAction.Create;
            IsSelected = true;
        }

        public string SchemaName { get; set; }
        public string DisplayName { get; set; }
        public string PluralName { get; set; }
        public string Description { get; set; }
        public string PrimaryAttributeName { get; set; }
        public string PrimaryAttributeDisplayName { get; set; }
        public List<AttributePlan> Attributes { get; set; }
        public List<RelationshipPlan> Relationships { get; set; }
        public List<ClientScriptPlan> ClientScripts { get; set; }
        public List<BusinessRulePlan> BusinessRules { get; set; }
        public List<string> ViewColumns { get; set; }
        public FormLayoutPlan FormLayout { get; set; }
        public string BaselineFormXml { get; set; }
        public DateTime? BaselineFormModifiedOn { get; set; }
        public long? BaselineFormVersion { get; set; }
        public List<FormOperation> FormOperations { get; set; }
        public List<ScriptPatch> ScriptPatches { get; set; }
        public ComponentAction Action { get; set; }
        public bool IsSelected { get; set; }
        public ChangeSet PlannedChangeSet { get; set; }

        public override string ToString()
        {
            if (string.IsNullOrEmpty(SchemaName)) return DisplayName ?? string.Empty;
            if (string.IsNullOrEmpty(DisplayName)) return SchemaName;
            return string.Format("{0} ({1})", DisplayName, SchemaName);
        }

        public FormLayoutPlan EnsureDefaultFormLayout(IEnumerable<TablePlan> otherTables = null, string prefix = "dxc")
        {
            if (FormLayout == null) FormLayout = new FormLayoutPlan();
            if (FormLayout.Tabs != null && FormLayout.Tabs.Count > 0)
            {
                // FormLayout is already populated from live solution or custom configuration.
                // CRITICAL FIX: NEVER force-dump unplaced or system attributes onto the form!
                // Only place attributes that were newly created with Action == ComponentAction.Create.
                string primaryKey = (SchemaName + "id").ToLowerInvariant().Trim();
                var placedFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var tab in FormLayout.Tabs)
                {
                    if (tab.Sections != null)
                    {
                        foreach (var sec in tab.Sections)
                        {
                            if (sec.Fields != null)
                            {
                                // Clean any primary key GUID, base currency, or system attributes that might be lingering!
                                sec.Fields.RemoveAll(f => {
                                    if (string.IsNullOrWhiteSpace(f)) return true;
                                    string lower = f.ToLowerInvariant().Trim();
                                    return lower == primaryKey ||
                                           lower == "createdon" || lower == "createdby" || lower == "createdonbehalfby" ||
                                           lower == "modifiedon" || lower == "modifiedby" || lower == "modifiedonbehalfby" ||
                                           lower == "transactioncurrencyid" || lower == "exchangerate" ||
                                           lower == "statecode" || lower == "statuscode" ||
                                           lower == "ownerid" || lower == "owningbusinessunit" || lower == "owninguser" || lower == "owningteam" ||
                                           lower == "versionnumber" || lower == "importsequencenumber" || lower == "overriddencreatedon" ||
                                           lower.EndsWith("_base");
                                });

                                foreach (var f in sec.Fields)
                                {
                                    if (!string.IsNullOrWhiteSpace(f)) placedFields.Add(f.ToLowerInvariant().Trim());
                                }
                            }
                        }
                    }
                }

                if (Attributes != null && Attributes.Count > 0)
                {
                    var newAttrsToAdd = Attributes
                        .Where(a => a.IsSelected && a.Action == ComponentAction.Create && !string.IsNullOrWhiteSpace(a.SchemaName))
                        .Where(a => !placedFields.Contains(a.SchemaName.ToLowerInvariant().Trim()))
                        .ToList();

                    if (newAttrsToAdd.Count > 0)
                    {
                        FormSectionPlan targetSec = null;
                        foreach (var t in FormLayout.Tabs)
                        {
                            if (t.Sections != null)
                            {
                                targetSec = t.Sections.FirstOrDefault(s => s.Columns >= 2);
                                if (targetSec != null) break;
                            }
                        }
                        if (targetSec == null && FormLayout.Tabs[0].Sections != null && FormLayout.Tabs[0].Sections.Count > 0)
                        {
                            targetSec = FormLayout.Tabs[0].Sections[0];
                        }

                        if (targetSec != null)
                        {
                            foreach (var a in newAttrsToAdd)
                            {
                                string fn = a.SchemaName.ToLowerInvariant().Trim();
                                if (!targetSec.Fields.Contains(fn))
                                {
                                    targetSec.Fields.Add(fn);
                                    placedFields.Add(fn);
                                }
                            }
                        }
                    }
                }

                return FormLayout;
            }

            // Synthesize full default enterprise layout
            var layout = new FormLayoutPlan();
            string pfx = !string.IsNullOrEmpty(prefix) ? prefix.ToLowerInvariant().Trim() : "dxc";
            string primaryName = !string.IsNullOrWhiteSpace(PrimaryAttributeName) 
                ? PrimaryAttributeName.ToLowerInvariant().Trim() 
                : (SchemaName + "name").ToLowerInvariant().Trim();
            string pkGuid = (SchemaName + "id").ToLowerInvariant().Trim();

            var selectedAttrs = (Attributes != null)
                ? Attributes.Where(a => a.IsSelected && a.Action != ComponentAction.Delete).ToList()
                : new List<AttributePlan>();

            var memoAttrs = selectedAttrs.Where(a => string.Equals(a.DataType, "MultilineText", StringComparison.OrdinalIgnoreCase)).ToList();
            var regularAttrs = selectedAttrs.Where(a => !string.Equals(a.DataType, "MultilineText", StringComparison.OrdinalIgnoreCase)).ToList();

            var headerAttrs = new List<AttributePlan>();
            var detailsAttrs = new List<AttributePlan>();

            foreach (var attr in regularAttrs)
            {
                if (string.Equals(attr.SchemaName, primaryName, StringComparison.OrdinalIgnoreCase))
                    continue;

                string lower = attr.SchemaName.ToLowerInvariant().Trim();
                if (lower == pkGuid ||
                    lower == "createdon" || lower == "createdby" || lower == "createdonbehalfby" ||
                    lower == "modifiedon" || lower == "modifiedby" || lower == "modifiedonbehalfby" ||
                    lower == "transactioncurrencyid" || lower == "exchangerate" ||
                    lower == "statecode" || lower == "statuscode" ||
                    lower == "ownerid" || lower == "owningbusinessunit" || lower == "owninguser" || lower == "owningteam" ||
                    lower == "versionnumber" || lower == "importsequencenumber" || lower == "overriddencreatedon" ||
                    lower.EndsWith("_base"))
                {
                    continue;
                }
                if (headerAttrs.Count < 4 && (
                    string.Equals(attr.DataType, "Choice", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(attr.DataType, "Lookup", StringComparison.OrdinalIgnoreCase) ||
                    lower.Contains("statut") || lower.Contains("status") ||
                    lower.Contains("code") || lower.Contains("numero") ||
                    lower.Contains("date") || lower.Contains("phase")))
                {
                    headerAttrs.Add(attr);
                }
                else
                {
                    detailsAttrs.Add(attr);
                }
            }

            // Tab 1: Général
            var tabGeneral = new FormTabPlan
            {
                Name = "tab_general",
                DisplayName = "Général",
                Expanded = true,
                Visible = true
            };

            // Section 1.1: Synthèse & Identification (2 cols)
            var secSummary = new FormSectionPlan
            {
                Name = "sec_summary",
                DisplayName = "Synthèse & Identification",
                Columns = 2,
                Visible = true,
                ShowLabel = true
            };
            secSummary.Fields.Add(primaryName);
            foreach (var a in headerAttrs)
            {
                string fn = a.SchemaName.ToLowerInvariant().Trim();
                if (!secSummary.Fields.Contains(fn))
                    secSummary.Fields.Add(fn);
            }
            tabGeneral.Sections.Add(secSummary);

            // Section 1.2: Données & Paramètres (3 cols)
            if (detailsAttrs.Count > 0)
            {
                var secDetails = new FormSectionPlan
                {
                    Name = "sec_details",
                    DisplayName = "Données & Paramètres",
                    Columns = detailsAttrs.Count <= 2 ? 2 : 3,
                    Visible = true,
                    ShowLabel = true
                };
                foreach (var a in detailsAttrs)
                {
                    string fn = a.SchemaName.ToLowerInvariant().Trim();
                    if (!secDetails.Fields.Contains(fn))
                        secDetails.Fields.Add(fn);
                }
                tabGeneral.Sections.Add(secDetails);
            }

            // Section 1.3: Notes & Descriptions (1 col)
            if (memoAttrs.Count > 0)
            {
                var secNotes = new FormSectionPlan
                {
                    Name = "sec_notes",
                    DisplayName = "Notes & Descriptions",
                    Columns = 1,
                    Visible = true,
                    ShowLabel = true
                };
                foreach (var a in memoAttrs)
                {
                    string fn = a.SchemaName.ToLowerInvariant().Trim();
                    if (!secNotes.Fields.Contains(fn))
                        secNotes.Fields.Add(fn);
                }
                tabGeneral.Sections.Add(secNotes);
            }

            layout.Tabs.Add(tabGeneral);

            // Tab 2: Sous-Grilles & Commissions (if other tables reference this table)
            if (otherTables != null)
            {
                var subgrids = new List<SubgridPlan>();
                string currentTableSchema = SchemaName.ToLowerInvariant().Trim();

                foreach (var childTable in otherTables)
                {
                    if (childTable == null || string.Equals(childTable.SchemaName, currentTableSchema, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (childTable.Relationships != null)
                    {
                        var rel = childTable.Relationships.FirstOrDefault(r => 
                            string.Equals(r.ParentTable, currentTableSchema, StringComparison.OrdinalIgnoreCase));
                        if (rel != null)
                        {
                            string subgridTitle = !string.IsNullOrWhiteSpace(childTable.PluralName)
                                ? childTable.PluralName
                                : (childTable.DisplayName + "s");

                            subgrids.Add(new SubgridPlan
                            {
                                Name = "subgrid_" + childTable.SchemaName.ToLowerInvariant().Trim(),
                                Label = subgridTitle,
                                TargetEntity = childTable.SchemaName.ToLowerInvariant().Trim(),
                                RelationshipName = rel.RelationshipSchemaName
                            });
                        }
                    }
                }

                if (subgrids.Count > 0)
                {
                    var tabSubgrids = new FormTabPlan
                    {
                        Name = "tab_subgrids",
                        DisplayName = "Sous-Grilles & Commissions",
                        Expanded = true,
                        Visible = true
                    };
                    var secSubgrid = new FormSectionPlan
                    {
                        Name = "sec_subgrids_grid",
                        DisplayName = "Commissions & Dossiers Liés",
                        Columns = subgrids.Count > 1 ? 2 : 1,
                        Visible = true,
                        ShowLabel = true,
                        Subgrids = subgrids
                    };
                    tabSubgrids.Sections.Add(secSubgrid);
                    layout.Tabs.Add(tabSubgrids);
                }
            }

            FormLayout = layout;
            return layout;
        }
    }

    public class ClientScriptPlan
    {
        public ClientScriptPlan()
        {
            ScriptName = string.Empty;
            DisplayName = string.Empty;
            Description = string.Empty;
            TargetTable = string.Empty;
            EventHandlers = new List<ScriptEventHandlerPlan>();
            JavaScriptCode = string.Empty;
            BaselineJavaScriptCode = string.Empty;
            ScriptPatches = new List<ScriptPatch>();
            RelatedTables = new List<string>();
            Action = ComponentAction.Create;
        }

        public string ScriptName { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string TargetTable { get; set; }
        public List<ScriptEventHandlerPlan> EventHandlers { get; set; }
        public string JavaScriptCode { get; set; }
        public string BaselineJavaScriptCode { get; set; }
        public List<ScriptPatch> ScriptPatches { get; set; }
        public List<string> RelatedTables { get; set; }
        public ComponentAction Action { get; set; }
    }

    public class ScriptEventHandlerPlan
    {
        public ScriptEventHandlerPlan()
        {
            EventType = "onLoad";
            FunctionName = string.Empty;
            FieldTarget = string.Empty;
            Description = string.Empty;
            PassExecutionContext = true;
        }

        public string EventType { get; set; } // "onLoad", "onChange", "onSave"
        public string FunctionName { get; set; }
        public string FieldTarget { get; set; } // Only relevant for "onChange"
        public string Description { get; set; }
        public bool PassExecutionContext { get; set; }
    }

    public class AttributePlan
    {
        public AttributePlan()
        {
            SchemaName = string.Empty;
            DisplayName = string.Empty;
            DataType = "Text";
            IsRequired = false;
            Description = string.Empty;
            ChoiceOptions = new List<string>();
            LookupTargetTable = string.Empty;
            Action = ComponentAction.Create;
            IsSelected = true;
        }

        public string SchemaName { get; set; }
        public string DisplayName { get; set; }
        public string DataType { get; set; }
        public bool IsRequired { get; set; }
        public int? MaxLength { get; set; }
        public string Description { get; set; }
        public List<string> ChoiceOptions { get; set; }
        public string LookupTargetTable { get; set; }
        public ComponentAction Action { get; set; }
        public bool IsSelected { get; set; }
    }

    public class RelationshipPlan
    {
        public RelationshipPlan()
        {
            RelationshipType = "ManyToOne";
            ParentTable = string.Empty;
            ChildTable = string.Empty;
            LookupAttributeSchemaName = string.Empty;
            LookupAttributeDisplayName = string.Empty;
            Description = string.Empty;
            Action = ComponentAction.Create;
            IsSelected = true;
        }

        public string RelationshipType { get; set; }
        public string ParentTable { get; set; }
        public string ChildTable { get; set; }
        public string LookupAttributeSchemaName { get; set; }
        public string LookupAttributeDisplayName { get; set; }
        public string Description { get; set; }
        public ComponentAction Action { get; set; }
        public bool IsSelected { get; set; }

        private string _relationshipSchemaName;
        public string RelationshipSchemaName
        {
            get
            {
                if (!string.IsNullOrEmpty(_relationshipSchemaName)) return _relationshipSchemaName;
                if (!string.IsNullOrEmpty(ParentTable) && !string.IsNullOrEmpty(ChildTable) && !string.IsNullOrEmpty(LookupAttributeSchemaName))
                {
                    return string.Format("{0}_{1}_{2}", ParentTable.ToLowerInvariant(), ChildTable.ToLowerInvariant(), LookupAttributeSchemaName.ToLowerInvariant());
                }
                return string.Empty;
            }
            set { _relationshipSchemaName = value; }
        }
    }

    public enum LogLevel
    {
        Info,
        Success,
        Warning,
        Error
    }

    public class DeploymentLogEntry
    {
        public DeploymentLogEntry()
        {
            Timestamp = DateTime.Now;
            Level = LogLevel.Info;
            Message = string.Empty;
        }

        public DateTime Timestamp { get; set; }
        public LogLevel Level { get; set; }
        public string Message { get; set; }
    }
}
