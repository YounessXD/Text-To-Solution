using System;
using System.Collections.Generic;

namespace DataverseAI.TextToSolution.AppCode.Models
{
    public class SolutionManifest
    {
        public SolutionManifest()
        {
            Solution = new SolutionMetadataPlan();
            Tables = new List<TableManifestItem>();
            Summary = string.Empty;
            Recommendations = new List<string>();
        }

        public SolutionMetadataPlan Solution { get; set; }
        public List<TableManifestItem> Tables { get; set; }
        public string Summary { get; set; }
        public List<string> Recommendations { get; set; }
    }

    public class TableManifestItem
    {
        public TableManifestItem()
        {
            SchemaName = string.Empty;
            DisplayName = string.Empty;
            Description = string.Empty;
            IsStandardTable = false;
            ScopeInstructions = string.Empty;
        }

        public string SchemaName { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public bool IsStandardTable { get; set; }
        public string ScopeInstructions { get; set; }
    }

    public class SolutionSummary
    {
        public SolutionSummary()
        {
            UniqueName = string.Empty;
            FriendlyName = string.Empty;
            PublisherPrefix = string.Empty;
            PublisherName = string.Empty;
            Version = "1.0.0.0";
            Description = string.Empty;
        }

        public Guid SolutionId { get; set; }
        public string UniqueName { get; set; }
        public string FriendlyName { get; set; }
        public string PublisherPrefix { get; set; }
        public string PublisherName { get; set; }
        public string Version { get; set; }
        public string Description { get; set; }

        public override string ToString()
        {
            return string.Format("{0} ({1}) v{2}", FriendlyName, UniqueName, Version);
        }
    }
}
