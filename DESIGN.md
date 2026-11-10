# DESIGN.md: Architecture for Dataverse AI Copilot Modification System

## 1. Executive Summary & Diagnostic of Current System

The current modification system in `DataverseAI.TextToSolution` was designed around an atomic, command-based operation vocabulary (`formOperations` such as `add_section`, `delete_section`, `move_field`, `add_field`, `add_subgrid`, etc., and `scriptPatches` such as `update_function`). While well-intentioned, this design suffers from severe architectural flaws that cause repeated production failures:

1. **Inexpressive Action Vocabulary**: The model is restricted to a fixed list of operations. Layout constructs such as "place three fields side by side in one row" cannot be cleanly expressed as an atomic command. The LLM either invents fake operations, hallucinates parameters, or fails.
2. **Project Pollution in Static Prompts**: Prompts are contaminated with hardcoded names from specific past client solutions (`dxc_`, `Parc Industriel`, `sec_general`, `123tesgo`).
3. **Example Hallucination Trap**: Prompts contain illustrative JSON examples with deletable-looking values (`"section": "123tesgo"`). Weak models (such as `gemini-3.5-flash-lite`) copy these example values literally into real output payloads, triggering unintended deletions and corruption.
4. **Fuzzy Table Targeting**: Target tables are guessed using substring scoring on user input (`promptLower.Contains(...)`), regularly picking the wrong table or overriding the user's intended focus.
5. **Dual-Application State Drift**: Operations are applied twice: first mutating the in-memory `FormLayoutPlan` inside `SchemaJsonParser.ApplyFormOperationsToLayout`, and then parsed and applied again to raw form XML inside `DataverseDeploymentService.ApplyFormOperationsToXml`. Because the two application routines have different heuristics and ordering logic, the in-memory plan and deployed XML diverge immediately.
6. **Silent Fallbacks**: When a referenced tab or section cannot be found, code silently routes changes to `layout.Tabs[0]` or skips them entirely without alerting the user. Tab matching also hardcodes French `"Général"`, conflicting with English `"General"` in prompts and other language bases.
7. **Contradictory Instructions**: The prompt mandates `"NEVER output a summary without emitting the actual surgical JSON operations"`, leaving the model no choice but to invent operations even when an instruction is ambiguous or impossible.
8. **Blind Deployment**: The user cannot inspect, review, or confirm the exact planned delta before it is written to Dataverse.

---

## 2. Target Architecture Overview

The new modification system shifts completely from an **imperative operation list** to a **declarative layout patch with code-driven diffing and surgical XML application**.

### Key Architectural Pillars:
- **Explicit Scope & Target Selection**: The user selects the exact target table from a dropdown and explicitly checks which scopes to modify (`MainForm`, `Views`, `OtherForms`, `Metadata`, `Formulas`, `JavaScript`). Only checked scopes are included in prompts.
- **Fresh Live State at Planning Time**: When the user requests a modification, the plugin fetches the latest live `systemform.formxml` and metadata directly from Dataverse. Planning never runs on stale cache.
- **Declarative Layout Patch (Incremental Placement Contract)**: The contract resolves the full-replacement vs partial-patch dilemma by adopting **Declarative Layout Patch**. The model only specifies the sections and field rows that need layout changes. Untouched sections and untouched fields within touched sections are preserved in place by code. A field is ONLY removed if explicitly listed in `removedAttributes`. This prevents weak models (Gemini Flash-Lite) from accidentally dropping fields.
- **Generic Diff Engine in Pure Code**: A deterministic C# diff engine compares the fresh live state against the desired layout patch to produce a strongly-typed `ChangeSet`.
- **Validation Before Diff**: Pre-validation guarantees that every referenced attribute, relationship, and section exists or is declared, and validates that row widths never exceed section column counts (`row.Count <= section.Columns`).
- **Clarification Path**: If the prompt is ambiguous, the LLM populates `clarifications: []`. The UI displays these questions to the user instead of guessing.
- **Preview & User Confirmation**: Every change is displayed in a visual Diff Preview screen with deletions highlighted in red. Metadata column deletions trigger a dedicated High-Impact Data Loss warning.
- **Surgical Live XML Patching (Never Wipe the Form XML)**: Deployment modifies *only the specific XML nodes touched by the diff* directly within the live `formxml` XDocument. It preserves 100% of existing event handlers, control class IDs, multi-language labels, headers, and footers. The in-memory plan serves purely as a read model for the UI.

---

## 3. End-to-End Workflow Diagram

```
+---------------------------------------------------------------------------------------------------+
|                                        WINFORMS UI                                                |
|  1. Target Table Dropdown: [ dxc_parcindustriel                      ▼ ]                          |
|  2. Scope Checkboxes:      [X] Main Form   [ ] Views   [ ] Metadata   [ ] JS   [ ] Formulas       |
|  3. Instruction Box:       "Put Code, Name, and Status side-by-side in a new 3-col section"       |
|  4. Dynamic Scope Summary: "Target: dxc_parcindustriel | Active Scopes: Main Form"               |
+-------------------------------------------------+-------------------------------------------------+
                                                  |
                                                  | Click "✨ Plan Modification"
                                                  v
+-------------------------------------------------+-------------------------------------------------+
|                                    FRESH DATA FETCH                                               |
|  - Query Dataverse for live systemform.formxml & entity metadata at planning time                 |
|  - Parse live formxml into baseline layout structure (Tabs, Sections, Rows, Cells, Subgrids)     |
+-------------------------------------------------+-------------------------------------------------+
                                                  |
                                                  v
+-------------------------------------------------+-------------------------------------------------+
|                                 SCOPE PROMPT BUILDER                                              |
|  - Injects live table attributes (names, types, labels)                                           |
|  - Injects live form tabs, sections, current rows, subgrids                                       |
|  - Zero hardcoded project names, zero deletable examples                                          |
|  - Embeds JSON schema definition for MainFormLayoutPatch                                          |
+-------------------------------------------------+-------------------------------------------------+
                                                  |
                                                  | LLM Request (Gemini Response Schema / Claude JSON)
                                                  v
+-------------------------------------------------+-------------------------------------------------+
|                                      LLM RESPONSE                                                 |
|  { "mainForm": { "tabs": [...] }, "newAttributes": [], "clarifications": [] }                    |
+-------------------------------------------------+-------------------------------------------------+
                                                  |
                                                  v
                                      [Clarifications Present?]
                                      /                       \
                               (Yes) /                         \ (No)
                                    v                           v
             +------------------------------+     +-------------------------------+
             | UI: Show Clarification Modal |     |      VALIDATION LAYER         |
             | Ask user for clarification   |     | - JSON schema conformance     |
             +------------------------------+     | - Row width <= section.Columns|
                                                  | - Attribute existence check   |
                                                  | - Subgrid relationship check  |
                                                  | - No silent fallbacks         |
                                                  +---------------+---------------+
                                                                  |
                                                           (Pass) | (Fail -> Show error dialog)
                                                                  v
                                                  +---------------+---------------+
                                                  |      GENERIC DIFF ENGINE      |
                                                  | Live formxml vs Desired Patch |
                                                  | -> Generates ChangeSet:       |
                                                  |    - CreateSection            |
                                                  |    - SetSectionColumns        |
                                                  |    - MoveField / PlaceInRow   |
                                                  |    - RemoveField (High Impact)|
                                                  |    - AddSubgrid               |
                                                  +---------------+---------------+
                                                                  |
                                                                  v
                                                  +---------------+---------------+
                                                  |      DIFF PREVIEW SCREEN      |
                                                  | - Grouped by Scope            |
                                                  | - Deletions highlighted       |
                                                  | - Data loss warnings on drop  |
                                                  | - User clicks [Confirm & Deploy]
                                                  +---------------+---------------+
                                                                  |
                                                                  v
                                                  +---------------+---------------+
                                                  |   SURGICAL LIVE XML PATCHING  |
                                                  | - Load live formxml           |
                                                  | - Surgically patch XML nodes  |
                                                  | - Preserve headers, handlers  |
                                                  | - Save XML & publish entity   |
                                                  | - Update UI read-model        |
                                                  | - Structured Audit Log        |
                                                  +-------------------------------+
```

---

## 4. UI Design & ModificationRequest Data Model

### A. Data Model (`ModificationRequest.cs`)

```csharp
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
        JavaScript = 1 << 5
    }

    public class ModificationRequest
    {
        public string TargetTableLogicalName { get; set; }
        public ModificationScope Scopes { get; set; }
        public string Instruction { get; set; }

        public bool HasScope(ModificationScope scope)
        {
            return (Scopes & scope) == scope;
        }
    }
}
```

### B. UI Controls in `TextToSolutionControl.cs`

1. **Target Table Selector (`ComboBox _cboTargetTable`)**:
   - Replaces fuzzy radio buttons and string search.
   - Populated with all tables in the active solution: `Display Name (logical_name)`.
   - Explicit selection; no guessing from user text.
2. **Scope Checkboxes (`CheckBox _chkScopeMainForm`, `_chkScopeViews`, `_chkScopeMetadata`, etc.)**:
   - `[X] Main Form` (Tabs, sections, field row placements, subgrids)
   - `[ ] Views` (Columns, filter criteria, sort order for active public grid)
   - `[ ] Other Forms` (Quick Create, Card forms)
   - `[ ] Metadata` (Create new columns, tables, relationships, choice options)
   - `[ ] Formulas` (Calculated columns and rollups)
   - `[ ] JavaScript` (Form event handlers and client validation code)
3. **Scope Summary Box (`Label _lblScopeSummary`)**:
   - Dynamic label: `Target: <Table> | Active Scopes: Main Form`.
   - Informs the user exactly what context will be submitted to the LLM.
4. **Instruction Input (`TextBox _txtModificationInstruction`)**:
   - Clean multiline text box for prompt entry under the checked scopes.
5. **Diff Preview Dialog (`DiffPreviewDialog.cs`)**:
   - Modal window displayed before deployment.
   - Tree view/list grouped by Scope (`MainForm`, `Metadata`, etc.).
   - Added items in green (`+`), modified items in blue (`~`), deletions in bold red (`- [WARNING]`).
   - If metadata attribute deletion is requested, displays a secondary confirmation prompt:
     `"WARNING: Deleting column '{0}' will permanently erase all data in this column. Are you sure you wish to proceed?"`.

---

## 5. Contract Design Decision: Declarative Layout Patch

### Decision: Why Declarative Layout Patch over Full Section Replacement
- **Full Section Replacement Risk**: Under full section replacement, the model must output all existing fields in every section it touches. If an existing section has 10 fields and a weak model (Gemini 3.5 Flash-Lite) is asked to "put first_name and last_name side by side", it typically outputs only those 2 fields and forgets the other 8 fields. Under strict full-replacement semantics, those 8 fields would be permanently deleted from the form!
- **Declarative Layout Patch Semantics**:
  1. The model outputs only the sections it wants to add, rename, or re-layout. Untouched sections are left 100% intact.
  2. For a touched section, `rows` specifies the desired arrangement of the *targeted* fields (e.g. `[["attr_code", "attr_name", "attr_status"]]` for 3 fields side-by-side in row 1).
  3. Any existing fields in that section that are *not* explicitly positioned in `rows` and *not* listed in `removedAttributes` are automatically preserved in their section after the specified rows.
  4. A field is **only** removed from the form if it is explicitly listed in `removedAttributes`.
  5. If the user instruction is ambiguous or cannot be placed, the model returns items in `clarifications: []`.

---

## 6. Desired-State Contracts (C# Models & JSON Schemas)

### 1. MainForm Scope Contract

```csharp
namespace DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts
{
    public class MainFormDesiredStateResponse
    {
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
        [JsonProperty("tabs")]
        public List<FormTabContract> Tabs { get; set; }
    }

    public class FormTabContract
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("displayName")]
        public string DisplayName { get; set; }

        [JsonProperty("sections")]
        public List<FormSectionContract> Sections { get; set; }
    }

    public class FormSectionContract
    {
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
```

### 2. Single Representation in `FormSectionPlan`
To prevent the dual-state drift bug:
- `FormSectionPlan` uses **only** `List<List<string>> Rows`.
- The separate `List<string> Fields` property is removed. If any read-only helper is needed for UI tree display, it is exposed as a computed getter `IEnumerable<string> AllFields => Rows.SelectMany(r => r);` that cannot store a separate out-of-sync list.

---

## 7. Strict Validation Layer (`ModificationValidator.cs`)

Before passing the LLM response to the diff engine, the validator verifies:
1. **JSON Schema Validation**: Schema is enforced by Gemini's `response_schema` or validated via Newtonsoft.Json schema.
2. **Row Width Validation**: For every section, each row must satisfy:
   $$\text{row.Count} \le \text{section.Columns}$$
   If a row has 4 fields but the section has `columns: 3`, validation fails immediately with:
   `"Section '{section}' has 3 columns, but row [{fields}] defines 4 fields. Row width cannot exceed section columns."`
3. **Attribute Existence Check**: Every field logical name in `rows` must resolve to:
   - An existing attribute on the target table (verified against live metadata), OR
   - An attribute declared in `newAttributes`.
   Any unknown attribute reference is an immediate validation error.
4. **Subgrid Relationship Check**: Every subgrid must resolve to a valid relationship or valid child table.
5. **Tab & Section Target Resolution**: Tab/section matching resolves against the live form's XML attributes (`name`) and localized `<label description="..." />` using the organization's base language code (`_baseLanguageCode`). It never assumes a hardcoded language like `"Général"`.

---

## 8. Generic Diff Engine (`DiffEngine.cs`)

### Input
- `LiveState`: Freshly loaded from Dataverse `formxml` at planning time.
- `DesiredState`: Validated `MainFormDesiredStateResponse`.

### Output
A strongly typed `ChangeSet` containing `PlannedChange` items:

```csharp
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
    public ChangeType Type { get; set; }
    public ModificationScope Scope { get; set; }
    public string TargetElement { get; set; }
    public string Description { get; set; }
    public bool IsDeletion { get; set; }
    public object Metadata { get; set; }
}

public class ChangeSet
{
    public string TableLogicalName { get; set; }
    public List<PlannedChange> Changes { get; set; }
    public bool HasDeletions => Changes.Any(c => c.IsDeletion);
}
```

---

## 9. Deployment Architecture: Surgical Live XML Patching

Deployment does **not** wipe or regenerate form XML from the in-memory plan. Instead, it takes the live `formxml` document and applies only the changes in the `ChangeSet`:

### XML Patching Mechanism:
1. **Move / Place Fields in Rows**:
   - Locate the target `<section>` element by name or label.
   - For each desired row in `section.Rows`:
     - For each field in the row: locate the existing `<cell>` for that field anywhere in the form, detach it, and place it into the target `<row>`.
     - If the field is new (from `newAttributes`), generate a standard `<cell>` containing `<control id="{fieldName}" datafieldname="{fieldName}" classid="{classId}" />` and localized label.
     - Set `colspan="1"`, `showlabel="true"`.
     - If `row.Cells.Count < section.Columns`, pad the row with empty spacer cells:
       `<cell id="{guid}" showlabel="false"><labels><label description="" languagecode="{baseLang}" /></labels></cell>`.
2. **Update Columns**:
   - Change attribute `columns="N"` on `<section>`.
3. **Add Section**:
   - Append `<section name="{name}" columns="{cols}" id="{guid}" showlabel="true" showbar="false">` under the target `<tab>`'s `<sections>` container.
4. **Remove Field**:
   - Locate the `<cell>` holding the field and remove it. If its parent `<row>` becomes empty, remove the row.
5. **Subgrid Placement**:
   - Create a dedicated `<row>` with `<cell colspan="{cols}">` containing the subgrid control with parameter bindings.
6. **Preservation**:
   - 100% of unmodeled XML remains intact: `<formLibraries>`, `<events>`, `<header>`, `<footer>`, `<Navigation>`, custom parameter tags, and third-party controls.
7. **Read-Model Sync**:
   - The in-memory `TablePlan.FormLayout` is updated to reflect the new state so the UI tree view displays the changes.

---

## 10. Scope Implementation Roadmap

### Phase 1: MainForm Scope (Completed & Verified)
- Pure C# Diff Engine implementation and unit test suite (`DiffEngineTests.cs` - 11/11 assertions passed):
  1. Add section.
  2. Move field to another section.
  3. Place 3 fields side-by-side in one row with `columns: 3`.
  4. Remove field (confirming only declared `removedAttributes` are deleted; omitted fields preserved).
  5. Add subgrid.
  6. Reject unknown field (validation error).
  7. Reject row width exceeding section columns (validation error).
  8. No-op request (0 changes emitted).
- Surgical Live XML Patcher test suite (`XmlPatcherTests.cs` - 15/15 assertions passed):
  1. Identity / No-op patch leaves XML 100% byte-identical (`modified == false`).
  2. Surgical single move leaves `<header>`, `<footer>`, `<formLibraries>`, `<events>`, `<Navigation>` 100% byte-identical.
  3. Multi-column rows pad empty slots with `<cell userspacer="true">` to prevent layout shifts.
  4. Subgrids are inserted in dedicated `<row>` elements with `<cell colspan="{cols}">`.
- Concurrency Protection: `modifiedon` timestamp verified prior to deployment; aborts on conflict.
- Targeted Publish: Publishes only target entity via `<entities><entity>{logicalName}</entity></entities>`; rethrows any failure.
- Clarification Gating: UI halts execution immediately if LLM returns clarifications; prevents diff preview and deployment.
- UI integration (`_cboTargetTable`, `_chkScopeMainForm`, dynamic summary, diff preview dialog).
- Scope prompt builder without sample junk.

### Phase 2: Metadata Scope
- Creation of tables, attributes, choice options, and relationships.
- High-impact data loss confirmation dialog for `attributesToDelete`.

### Phase 3: JavaScript Scope
- Function-level patching (`functionName`, `body`, `action: "Create" | "Replace" | "Delete"`).
- Event handler binding to form events without wiping the rest of the script file.

### Phase 4: Views Scope
- SavedQuery list view columns, width, filter criteria, and sort order.

### Phase 5: Formulas Scope (Pre-Verification Required)
- Prior to implementing the contract: verify whether the target environment supports modern Dataverse Formula columns (`FormulaAttributeMetadata` with Power Fx) or classic Calculated columns (`CalculationCriteria` XML).

### Phase 6: Legacy Code Removal
- Delete `ApplyFormOperationsToLayout` from `SchemaJsonParser.cs`.
- Delete `ApplyFormOperationsToXml` from `DataverseDeploymentService.cs`.
- Remove legacy op-based copilot prompt and parser.
