using System;
using System.Collections.Generic;
using System.Linq;

namespace DataverseAI.TextToSolution.AppCode.Models.Modification
{
    public enum ChangeType
    {
        CreateTab,
        RemoveTab,
        CreateSection,
        RemoveSection,
        UpdateSectionColumns,
        MoveField,
        PlaceRow,
        RemoveField,
        CreateSubgrid,
        RemoveSubgrid,
        CreateAttribute,
        RemoveAttribute,
        UpdateViewColumns,
        UpdateScriptFunction,
        RemoveScriptFunction
    }

    public class PlannedChange
    {
        public PlannedChange()
        {
            Type = ChangeType.MoveField;
            Scope = ModificationScope.MainForm;
            TargetElement = string.Empty;
            Description = string.Empty;
            IsDeletion = false;
        }

        public ChangeType Type { get; set; }
        public ModificationScope Scope { get; set; }
        public string TargetElement { get; set; } // Tab name, Section name, or Field name
        public string TargetSection { get; set; } // Specific internal section name for PlaceRow / MoveField / CreateSubgrid
        public string Description { get; set; }   // Human-readable summary for preview
        public bool IsDeletion { get; set; }       // Flagged for high-impact confirmation
        public object Metadata { get; set; }      // Supporting details for apply
    }

    public class ChangeSet
    {
        public ChangeSet()
        {
            TableLogicalName = string.Empty;
            Changes = new List<PlannedChange>();
        }

        public string TableLogicalName { get; set; }
        public List<PlannedChange> Changes { get; set; }

        public bool HasDeletions
        {
            get { return Changes != null && Changes.Any(c => c.IsDeletion); }
        }

        public int Count
        {
            get { return Changes != null ? Changes.Count : 0; }
        }
    }

    public class ValidationResult
    {
        public ValidationResult()
        {
            Errors = new List<string>();
            Warnings = new List<string>();
            Clarifications = new List<string>();
        }

        public bool IsValid
        {
            get { return Errors.Count == 0; }
        }

        public bool HasErrors
        {
            get { return Errors.Count > 0; }
        }

        public List<string> Errors { get; set; }
        public List<string> Warnings { get; set; }
        public List<string> Clarifications { get; set; }
    }
}
