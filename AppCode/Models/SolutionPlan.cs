using System;
using System.Collections.Generic;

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
            ViewColumns = new List<string>();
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
        public List<string> ViewColumns { get; set; }
        public bool IsSelected { get; set; }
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
            RelatedTables = new List<string>();
        }

        public string ScriptName { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string TargetTable { get; set; }
        public List<ScriptEventHandlerPlan> EventHandlers { get; set; }
        public string JavaScriptCode { get; set; }
        public List<string> RelatedTables { get; set; }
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
            IsSelected = true;
        }

        public string RelationshipType { get; set; }
        public string ParentTable { get; set; }
        public string ChildTable { get; set; }
        public string LookupAttributeSchemaName { get; set; }
        public string LookupAttributeDisplayName { get; set; }
        public string Description { get; set; }
        public bool IsSelected { get; set; }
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
