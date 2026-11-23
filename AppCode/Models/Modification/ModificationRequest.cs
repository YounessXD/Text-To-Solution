using System;

namespace DataverseAI.TextToSolution.AppCode.Models.Modification
{
    [Flags]
    public enum ModificationScope
    {
        None = 0,
        MainForm = 1 << 0,
        Views = 1 << 1,
        OtherForms = 1 << 2,
        Metadata = 1 << 3,
        Formulas = 1 << 4,
        JavaScript = 1 << 5,
        BusinessRules = 1 << 6
    }

    public class ModificationRequest
    {
        public ModificationRequest()
        {
            TargetTableLogicalName = string.Empty;
            Scopes = ModificationScope.None;
            Instruction = string.Empty;
        }

        public string TargetTableLogicalName { get; set; }
        public ModificationScope Scopes { get; set; }
        public string Instruction { get; set; }

        public bool HasScope(ModificationScope scope)
        {
            return (Scopes & scope) == scope;
        }
    }
}
