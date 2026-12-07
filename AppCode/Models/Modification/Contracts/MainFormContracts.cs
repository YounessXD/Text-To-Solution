using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts
{
    public class MainFormDesiredStateResponse
    {
        public MainFormDesiredStateResponse()
        {
            MainForm = new MainFormContract();
            NewAttributes = new List<NewAttributeContract>();
            UpdatedAttributes = new List<UpdatedAttributeContract>();
            RemovedAttributes = new List<string>();
            DeletedAttributes = new List<string>();
            AtomicOperations = new List<AtomicOperationContract>();
            Clarifications = new List<string>();
            AssistantMessage = string.Empty;
        }

        [JsonProperty("assistantMessage")]
        public string AssistantMessage { get; set; }

        [JsonProperty("mainForm")]
        public MainFormContract MainForm { get; set; }

        [JsonProperty("newAttributes")]
        public List<NewAttributeContract> NewAttributes { get; set; }

        [JsonProperty("updatedAttributes")]
        public List<UpdatedAttributeContract> UpdatedAttributes { get; set; }

        [JsonProperty("removedAttributes")]
        public List<string> RemovedAttributes { get; set; }

        [JsonProperty("deletedAttributes")]
        public List<string> DeletedAttributes { get; set; }

        [JsonProperty("atomicOperations")]
        public List<AtomicOperationContract> AtomicOperations { get; set; }

        [JsonProperty("clarifications")]
        public List<string> Clarifications { get; set; }
    }

    public class AssistantChatTurn
    {
        public AssistantChatTurn()
        {
            Role = "user";
            Message = string.Empty;
            OutcomeSummary = string.Empty;
            TimestampUtc = DateTime.UtcNow;
        }

        public string Role { get; set; } // "user" | "assistant" | "system"
        public string Message { get; set; }
        public string OutcomeSummary { get; set; }
        public DateTime TimestampUtc { get; set; }
    }

    public class MainFormContract
    {
        public MainFormContract()
        {
            Tabs = new List<FormTabContract>();
        }

        [JsonProperty("tabs")]
        public List<FormTabContract> Tabs { get; set; }
    }

    public class FormTabContract
    {
        public FormTabContract()
        {
            Name = string.Empty;
            DisplayName = string.Empty;
            Sections = new List<FormSectionContract>();
        }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("displayName")]
        public string DisplayName { get; set; }

        [JsonProperty("sections")]
        public List<FormSectionContract> Sections { get; set; }
    }

    public class FormSectionContract
    {
        public FormSectionContract()
        {
            Name = string.Empty;
            DisplayName = string.Empty;
            Columns = 1;
            Rows = new List<List<string>>();
            Subgrids = new List<FormSubgridContract>();
        }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("displayName")]
        public string DisplayName { get; set; }

        [JsonProperty("columns")]
        public int Columns { get; set; } // 1, 2, 3, or 4 cells per row

        [JsonProperty("rows")]
        public List<List<string>> Rows { get; set; } // Each row is an array of attribute logical names

        [JsonProperty("subgrids")]
        public List<FormSubgridContract> Subgrids { get; set; }
    }

    public class FormSubgridContract
    {
        public FormSubgridContract()
        {
            Name = string.Empty;
            Label = string.Empty;
            TargetEntity = string.Empty;
            RelationshipName = string.Empty;
        }

        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("label")]
        public string Label { get; set; }

        [JsonProperty("targetEntity")]
        public string TargetEntity { get; set; }

        [JsonProperty("relationshipName")]
        public string RelationshipName { get; set; }
    }

    public class NewAttributeContract
    {
        public NewAttributeContract()
        {
            LogicalName = string.Empty;
            DisplayName = string.Empty;
            DataType = "Text";
            IsRequired = false;
            ChoiceOptions = new List<string>();
            LookupTargetEntity = string.Empty;
        }

        [JsonProperty("logicalName")]
        public string LogicalName { get; set; }

        [JsonProperty("displayName")]
        public string DisplayName { get; set; }

        [JsonProperty("dataType")]
        public string DataType { get; set; } // Text, Money, WholeNumber, Decimal, DateTime, Choice, Boolean, Lookup

        [JsonProperty("isRequired")]
        public bool IsRequired { get; set; }

        [JsonProperty("choiceOptions")]
        public List<string> ChoiceOptions { get; set; }

        [JsonProperty("lookupTargetEntity")]
        public string LookupTargetEntity { get; set; }
    }

    public class UpdatedAttributeContract
    {
        public UpdatedAttributeContract()
        {
            LogicalName = string.Empty;
            DisplayName = string.Empty;
            Description = string.Empty;
            NewDataType = string.Empty;
            ChoiceOptions = new List<string>();
            AddedOptions = new List<string>();
            RemovedOptions = new List<string>();
        }

        [JsonProperty("logicalName")]
        public string LogicalName { get; set; }

        [JsonProperty("displayName")]
        public string DisplayName { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("newDataType")]
        public string NewDataType { get; set; }

        [JsonProperty("isRequired")]
        public bool? IsRequired { get; set; }

        [JsonProperty("maxLength")]
        public int? MaxLength { get; set; }

        [JsonProperty("choiceOptions")]
        public List<string> ChoiceOptions { get; set; }

        [JsonProperty("addedOptions")]
        public List<string> AddedOptions { get; set; }

        [JsonProperty("removedOptions")]
        public List<string> RemovedOptions { get; set; }
    }

    public class AtomicOperationContract
    {
        public AtomicOperationContract()
        {
            Op = string.Empty;
            Target = string.Empty;
            Section = string.Empty;
            Tab = string.Empty;
            DisplayName = string.Empty;
            Description = string.Empty;
            DataType = string.Empty;
            Options = new List<string>();
            OldOptionLabel = string.Empty;
            NewOptionLabel = string.Empty;
            Fields = new List<string>();
            TriggerField = string.Empty;
            TriggerValues = new List<string>();
            OperatorType = "in";
            FunctionName = string.Empty;
            JsCode = string.Empty;
            EventType = "onload";
            RegexPattern = string.Empty;
            ErrorMessage = string.Empty;
            HtmlContent = string.Empty;
            ParentEntity = string.Empty;
            RelationshipName = string.Empty;
            SortAttribute = string.Empty;
            FilterXml = string.Empty;
            AreaTitle = string.Empty;
            GroupTitle = string.Empty;
            ReferenceColumn = string.Empty;
            FilterOperator = string.Empty;
            FilterValue = string.Empty;
            StartDate = string.Empty;
            EndDate = string.Empty;
            LogicalGroup = "and";
            ViewName = string.Empty;
            RuleId = string.Empty;
            RuleName = string.Empty;
            Formula = string.Empty;
            ValueToSet = string.Empty;
            Conditions = new List<ViewFilterConditionContract>();
            RuleConditions = new List<BusinessRuleConditionContract>();
            ThenActions = new List<BusinessRuleActionContract>();
            ElseActions = new List<BusinessRuleActionContract>();
            Records = new List<Dictionary<string, object>>();
        }

        [JsonProperty("op")]
        public string Op { get; set; }

        [JsonProperty("target")]
        public string Target { get; set; }

        [JsonProperty("section")]
        public string Section { get; set; }

        [JsonProperty("tab")]
        public string Tab { get; set; }

        [JsonProperty("displayName")]
        public string DisplayName { get; set; }

        [JsonProperty("description")]
        public string Description { get; set; }

        [JsonProperty("dataType")]
        public string DataType { get; set; }

        [JsonProperty("columns")]
        public int? Columns { get; set; }

        [JsonProperty("visible")]
        public bool? Visible { get; set; }

        [JsonProperty("disabled")]
        public bool? Disabled { get; set; }

        [JsonProperty("required")]
        public bool? Required { get; set; }

        [JsonProperty("showLabel")]
        public bool? ShowLabel { get; set; }

        [JsonProperty("maxLength")]
        public int? MaxLength { get; set; }

        [JsonProperty("options")]
        public List<string> Options { get; set; }

        [JsonProperty("oldOptionLabel")]
        public string OldOptionLabel { get; set; }

        [JsonProperty("newOptionLabel")]
        public string NewOptionLabel { get; set; }

        [JsonProperty("fields")]
        public List<string> Fields { get; set; }

        [JsonProperty("triggerField")]
        public string TriggerField { get; set; }

        [JsonProperty("triggerValues")]
        public List<string> TriggerValues { get; set; }

        [JsonProperty("operatorType")]
        public string OperatorType { get; set; }

        [JsonProperty("clearValueWhenHidden")]
        public bool? ClearValueWhenHidden { get; set; }

        [JsonProperty("functionName")]
        public string FunctionName { get; set; }

        [JsonProperty("jsCode")]
        public string JsCode { get; set; }

        [JsonProperty("eventType")]
        public string EventType { get; set; }

        [JsonProperty("passExecutionContext")]
        public bool? PassExecutionContext { get; set; }

        [JsonProperty("regexPattern")]
        public string RegexPattern { get; set; }

        [JsonProperty("minValue")]
        public decimal? MinValue { get; set; }

        [JsonProperty("maxValue")]
        public decimal? MaxValue { get; set; }

        [JsonProperty("errorMessage")]
        public string ErrorMessage { get; set; }

        [JsonProperty("htmlContent")]
        public string HtmlContent { get; set; }

        [JsonProperty("parentEntity")]
        public string ParentEntity { get; set; }

        [JsonProperty("relationshipName")]
        public string RelationshipName { get; set; }

        [JsonProperty("width")]
        public int? Width { get; set; }

        [JsonProperty("sortAttribute")]
        public string SortAttribute { get; set; }

        [JsonProperty("sortDescending")]
        public bool? SortDescending { get; set; }

        [JsonProperty("filterXml")]
        public string FilterXml { get; set; }

        [JsonProperty("areaTitle")]
        public string AreaTitle { get; set; }

        [JsonProperty("groupTitle")]
        public string GroupTitle { get; set; }

        [JsonProperty("recordCount")]
        public int? RecordCount { get; set; }

        [JsonProperty("records")]
        public List<Dictionary<string, object>> Records { get; set; }

        [JsonProperty("columnPosition")]
        public int? ColumnPosition { get; set; }

        [JsonProperty("referenceColumn")]
        public string ReferenceColumn { get; set; }

        [JsonProperty("filterOperator")]
        public string FilterOperator { get; set; }

        [JsonProperty("filterValue")]
        public string FilterValue { get; set; }

        [JsonProperty("startDate")]
        public string StartDate { get; set; }

        [JsonProperty("endDate")]
        public string EndDate { get; set; }

        [JsonProperty("logicalGroup")]
        public string LogicalGroup { get; set; }

        [JsonProperty("viewName")]
        public string ViewName { get; set; }

        [JsonProperty("isDefault")]
        public bool? IsDefault { get; set; }

        [JsonProperty("conditions")]
        public List<ViewFilterConditionContract> Conditions { get; set; }

        [JsonProperty("ruleId")]
        public string RuleId { get; set; }

        [JsonProperty("ruleName")]
        public string RuleName { get; set; }

        [JsonProperty("formula")]
        public string Formula { get; set; }

        [JsonProperty("valueToSet")]
        public string ValueToSet { get; set; }

        [JsonProperty("ruleConditions")]
        public List<BusinessRuleConditionContract> RuleConditions { get; set; }

        [JsonProperty("thenActions")]
        public List<BusinessRuleActionContract> ThenActions { get; set; }

        [JsonProperty("elseActions")]
        public List<BusinessRuleActionContract> ElseActions { get; set; }
    }

    public class BusinessRuleConditionContract
    {
        public BusinessRuleConditionContract()
        {
            Field = string.Empty;
            Operator = "eq";
            Value = string.Empty;
            Values = new List<string>();
        }

        [JsonProperty("field")]
        public string Field { get; set; }

        [JsonProperty("attribute")]
        public string AttributeAlias
        {
            get { return Field; }
            set { if (string.IsNullOrWhiteSpace(Field)) Field = value; }
        }

        [JsonProperty("operator")]
        public string Operator { get; set; }

        [JsonProperty("value")]
        public string Value { get; set; }

        [JsonProperty("values")]
        public List<string> Values { get; set; }
    }

    public class BusinessRuleActionContract
    {
        public BusinessRuleActionContract()
        {
            ActionType = string.Empty;
            Target = string.Empty;
            Targets = new List<string>();
            Value = string.Empty;
            Formula = string.Empty;
            Options = new List<string>();
            NotificationLevel = "ERROR";
        }

        [JsonProperty("actionType")]
        public string ActionType { get; set; }

        [JsonProperty("action")]
        public string ActionAlias
        {
            get { return ActionType; }
            set { if (string.IsNullOrWhiteSpace(ActionType)) ActionType = value; }
        }

        [JsonProperty("target")]
        public string Target { get; set; }

        [JsonProperty("field")]
        public string FieldAlias
        {
            get { return Target; }
            set { if (string.IsNullOrWhiteSpace(Target)) Target = value; }
        }

        [JsonProperty("targets")]
        public List<string> Targets { get; set; }

        [JsonProperty("fields")]
        public List<string> FieldsAlias
        {
            get { return Targets; }
            set { if (Targets == null || Targets.Count == 0) Targets = value ?? new List<string>(); }
        }

        [JsonProperty("value")]
        public string Value { get; set; }

        [JsonProperty("formula")]
        public string Formula { get; set; }

        [JsonProperty("options")]
        public List<string> Options { get; set; }

        [JsonProperty("clearValueWhenHidden")]
        public bool? ClearValueWhenHidden { get; set; }

        [JsonProperty("notificationLevel")]
        public string NotificationLevel { get; set; }
    }

    public class ViewFilterConditionContract
    {
        public ViewFilterConditionContract()
        {
            Attribute = string.Empty;
            Operator = "eq";
            Value = string.Empty;
            Values = new List<string>();
            StartDate = string.Empty;
            EndDate = string.Empty;
        }

        [JsonProperty("attribute")]
        public string Attribute { get; set; }

        [JsonProperty("operator")]
        public string Operator { get; set; }

        [JsonProperty("value")]
        public string Value { get; set; }

        [JsonProperty("values")]
        public List<string> Values { get; set; }

        [JsonProperty("minValue")]
        public decimal? MinValue { get; set; }

        [JsonProperty("maxValue")]
        public decimal? MaxValue { get; set; }

        [JsonProperty("startDate")]
        public string StartDate { get; set; }

        [JsonProperty("endDate")]
        public string EndDate { get; set; }
    }
}
