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
}
