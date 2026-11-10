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
            RemovedAttributes = new List<string>();
            Clarifications = new List<string>();
        }

        [JsonProperty("mainForm")]
        public MainFormContract MainForm { get; set; }

        [JsonProperty("newAttributes")]
        public List<NewAttributeContract> NewAttributes { get; set; }

        [JsonProperty("removedAttributes")]
        public List<string> RemovedAttributes { get; set; }

        [JsonProperty("clarifications")]
        public List<string> Clarifications { get; set; }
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
}
