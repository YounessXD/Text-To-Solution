# Dataverse AI: Functional Architecture of the Update & Modification Workflow

This document explains in detail how **updates and modifications** (Brownfield CRUD / Interactive Copilot) function in the **Text-to-Solution AI for XrmToolBox** plugin. It outlines the end-to-end pipeline, the exact C# methods invoked at each step, and the mechanisms used to ensure changes are applied surgically without destroying existing Dataverse configurations.

---

## 1. High-Level Concept: The Brownfield Challenge

In traditional AI code generators, asking an AI to "modify" or "update" a table often results in the LLM regenerating the entire schema from scratch, dropping existing fields, re-ordering tabs, and losing production relationships.

The **Text-to-Solution** architecture solves this by implementing a **4-Phase Delta Synchronization Engine**:

```mermaid
flowchart TD
    A["1. Live Dataverse Solution\n(Reverse-Engineering)"] -->|"DataverseSolutionLoader"| B["In-Memory SolutionPlan\n(Full Baseline)"]
    B -->|"PromptTemplates.GetSolutionCopilotPrompt"| C["AI Copilot (LLM)\nContext-Aware Delta Prompt"]
    User["User Prompt\n(e.g., 'Delete subgrid 123tesgo\n& change view columns')"] --> C
    C -->|"Returns JSON Delta with\n'action' flags"| D["SchemaJsonParser.ApplyCopilotDelta\n& MergeFormLayout"]
    D -->|"Updated SolutionPlan with\nExplicit Actions (Create/Update/Delete)"| E["DataverseDeploymentService.DeployDelta\n& ExecuteDeltaUpdates"]
    E -->|"Surgical Dataverse SDK Calls\n(Metadata, Web Resources, Form XML, Views)"| F["Dataverse Environment\n(Updated & Published)"]
```

---

## 2. Phase-by-Phase Method Breakdown

### Phase 1: Reverse-Engineering & Baseline Context Extraction

Before any modification can take place, the system must know the exact current state of the Dataverse solution.

#### Key Methods:
* **`DataverseSolutionLoader.LoadLiveSolution(string solutionUniqueName)`**
  * **Location**: `AppCode/Services/DataverseSolutionLoader.cs`
  * **Role**: Connects to Dataverse via `IOrganizationService`, retrieves the solution manifest, and identifies all solution components (`solutioncomponent`).
  * **Sub-operations**:
    1. `RetrieveAllEntitiesInSolution()`: Extracts table metadata, display names, and primary attributes.
    2. `RetrieveAttributesForEntity()`: Extracts all columns, data types, lengths, and OptionSet choice options.
    3. `RetrieveRelationshipsForEntity()`: Resolves 1:N, N:1, and N:N relationships.
    4. `RetrieveMainFormLayout()`: Queries `systemform` for the primary Main Form, parses `formxml`, and constructs the in-memory `FormLayoutPlan` (tabs, sections, columns, fields, and subgrids).
    5. `RetrievePublicViewsForEntity()`: Queries `savedquery` records, inspects `layoutxml`, and populates `table.ViewColumns`.
    6. `RetrieveClientScriptsForEntity()`: Fetches associated JavaScript web resources (`webresource`).

* **`PromptTemplates.GetSolutionCopilotPrompt(...)`**
  * **Location**: `AppCode/Helpers/PromptTemplates.cs`
  * **Role**: Builds the contextual prompt provided to the LLM.
  * **What it feeds the AI**:
    * Full table list and schema names.
    * Current fields and data types.
    * **`CURRENT FULL FORM LAYOUT (JSON baseline to modify)`**: The complete tab and section hierarchy, complete with field names and existing subgrids.
    * Available child tables for subgrids.
    * Current view columns (`viewColumns`) vs form layout (`formLayout`).
  * **Rules Enforced**:
    * Must use explicit delta actions: `"Create"`, `"Update"`, `"Delete"`, or `"Unchanged"`.
    * Distinguishes between **List View Columns** (`viewColumns`) and the **Record Form** (`formLayout`).
    * Deletion rules: To remove a section, subgrid, or field, omit it from the full layout or set `"action": "Delete"`.

---

### Phase 2: AI Reasoning & JSON Delta Generation

The user sends a prompt (e.g., *"In section 'Parc Industriel', delete section and subgrid '123tesgo' and add a new currency field 'frais_dossier'"*).

The AI responds with a structured JSON object containing:
1. `summary`: Human-readable description of what was changed.
2. `tables`: An array of modified tables, where each modified table contains:
   * `"action": "Update"`
   * New attributes with `"action": "Create"`
   * Removed attributes with `"action": "Delete"`
   * `formLayout`: The complete updated tab/section/subgrid tree.
   * `viewColumns`: The array of columns to display on public grid views.
   * `clientScripts`: Any updated or merged JavaScript handlers.

---

### Phase 3: Surgical Parsing & In-Memory Merging

The raw JSON delta is parsed and merged into the current `SolutionPlan` without wiping untouched tables or resurrecting deleted components.

#### Key Methods:
* **`SchemaJsonParser.ApplyCopilotDelta(string rawJson, SolutionPlan currentPlan)`**
  * **Location**: `AppCode/Helpers/SchemaJsonParser.cs`
  * **Role**: Orchestrates the delta application across tables, attributes, relationships, scripts, views, and forms.
  * **Steps**:
    1. `CleanJsonString(rawJson)`: Sanitizes markdown fences, BOMs, and whitespace.
    2. Identifies touched tables by `schemaName`. Untouched tables remain marked as `ComponentAction.Unchanged`.
    3. Merges attributes (`existingTable.Attributes`):
       * Matches existing attributes by `schemaName`.
       * Sets `Action = ComponentAction.Delete` for dropped columns.
       * Appends newly introduced attributes with `Action = ComponentAction.Create`.
       * Updates display names, descriptions, and choice lists for existing attributes.
    4. Merges view columns (`existingTable.ViewColumns`):
       * Overwrites view columns only when explicitly specified in the delta.
    5. Merges form layout via `MergeFormLayout()`.

* **`SchemaJsonParser.MergeFormLayout(FormLayoutPlan current, FormLayoutPlan incoming, TablePlan table)`**
  * **Location**: `AppCode/Helpers/SchemaJsonParser.cs`
  * **Role**: Merges the incoming AI form layout against the current form layout.
  * **Anti-Resurrection & Deletion Logic**:
    * **Explicit Deletions**: Any tab, section, or subgrid with `action == "Delete"` is skipped immediately.
    * **Authoritative Sections**: Iterates strictly over `incTab.Sections`. If a section was deleted by the AI (omitted from `incTab.Sections`), it is **not** resurrected from `curTab.Sections`.
    * **Authoritative Subgrids**: If `incSec.Subgrids` is empty (`[]`), the section subgrids list is set to empty. It does **not** fall back to `curSec.Subgrids`.
    * **Field Sanitization**:
      * Automatically strips out primary key GUIDs (`{table}id`) to prevent string-to-GUID parsing crashes.
      * Automatically filters out Dataverse audit/system fields (`createdon`, `modifiedon`, `ownerid`, `statecode`, `*_base`, etc.).
      * Automatically removes fields marked for deletion in `table.Attributes`.
    * **Primary Attribute Preservation**: Ensures that the table's primary name field (`table.PrimaryAttributeName`) is retained at position 0 of the identification section so Dataverse form validation passes.

---

### Phase 4: Delta Deployment to Dataverse

Once the in-memory plan is updated, the deployment service executes changes against the live Dataverse environment in strict dependency order.

#### Key Methods:
* **`DataverseDeploymentService.DeployDelta(SolutionPlan plan, ...)`**
  * **Location**: `AppCode/Services/DataverseDeploymentService.cs`
  * **Role**: Validates connection, ensures the solution publisher exists, computes the delta summary, and invokes `ExecuteDeltaUpdates`.

* **`DataverseDeploymentService.ExecuteDeltaUpdates(...)`**
  * **Location**: `AppCode/Services/DataverseDeploymentService.cs`
  * **Execution Order**:
    1. **Deletions (Reverse Dependency Order)**:
       * `DeleteClientScriptWebResource()`: Removes orphaned JS web resources.
       * `DeleteRelationshipMetadata()`: Drops 1:N / N:1 relationships.
       * `DeleteAttribute()`: Deletes removed columns via `DeleteAttributeRequest`.
       * `DeleteEntity()`: Deletes dropped custom tables via `DeleteEntityRequest`.
    2. **Creations**:
       * `CreateCustomEntity()`: Creates new tables via `CreateEntityRequest`.
       * `CreateAttribute()`: Creates new columns via `CreateAttributeRequest`.
       * `CreateOneToManyRelationship()`: Creates lookups and relationships.
    3. **Metadata Updates**:
       * `UpdateEntityMetadata()`: Updates table labels and descriptions.
       * `UpdateAttributeMetadata()`: Updates column labels, requirement levels, and OptionSet options.
    4. **Client Scripts (Web Resources & Event Handlers)**:
       * `CreateOrUpdateScriptWebResource()`: Publishes updated JavaScript code.
    5. **Form Layout Deployment (`ArrangeMainFormLayout`)**:
       * Applied to all tables in `tablesNeedingFormUpdate`.
    6. **View Configuration (`ConfigureViewsForTable`)**:
       * Applied **strictly** to tables that had forms updated or have `Action == Create || Action == Update`.
       * Untouched (`Unchanged`) tables are completely skipped.

---

## 3. Deep-Dive: Form Layout & Subgrid Customization

Form XML in Dataverse is notoriously sensitive. Below is how `BuildCustomFormLayoutTabs` renders the customized form:

### Method: `DataverseDeploymentService.BuildCustomFormLayoutTabs(...)`
* **Location**: `AppCode/Services/DataverseDeploymentService.cs` (lines ~1983–2190)
* **Input**:
  * `tabsContainer`: The `<tabs>` element of the entity's `formxml`.
  * `table`: The `TablePlan` containing the merged `FormLayout`.
  * `scriptWebResourceName`: Name of the registered JavaScript library.
* **Functional Logic**:
  1. **Separates Controls**: Iterates over each section and categorizes elements into `fieldCells` and `subgridCells`.
  2. **Field Row Layout**:
     * Calculates `cols = secPlan.Columns` (1, 2, or 3).
     * Groups `fieldCells` into chunks of `cols`.
     * Pads incomplete rows with `BuildEmptyCellXml()` spacer cells.
  3. **Subgrid Full-Width Optimization**:
     * If a section contains a subgrid and no fields, it automatically sets `cols = 1` so the subgrid occupies 100% of the section width.
     * If a section has both fields and subgrids, the fields are rendered first in multi-column rows.
     * Each subgrid is rendered in its **own dedicated row** with `colspan="cols"` and **no spacer cells**, ensuring the grid stretches across the full width of the container.
  4. **Subgrid Control Definition (`BuildSubgridCellXml`)**:
     * Injects the standard Dataverse subgrid control (`ClassId = "{E7A81278-8635-4d40-9737-73362668B500}"`).
     * Associates the `<TargetEntityType>`, `<RelationshipName>`, and `<ViewId>`.
  5. **Form Publication**:
     * Updates the `systemform` record in Dataverse with the regenerated `formxml`.
     * Executes `PublishXmlRequest` targeting the entity to make the changes live immediately.

---

## 4. Summary of Modification Types and Associated Methods

| User Request Type | Affected C# Methods | What Changes in Dataverse |
| :--- | :--- | :--- |
| **Add a new field** | `SchemaJsonParser.ApplyCopilotDelta`<br>`DataverseDeploymentService.CreateAttribute`<br>`DataverseDeploymentService.BuildCustomFormLayoutTabs` | New column created via `CreateAttributeRequest`, added to Form XML, published. |
| **Delete a field** | `SchemaJsonParser.MergeFormLayout`<br>`DataverseDeploymentService.DeleteAttribute` | Column removed from Form XML, deleted from Dataverse via `DeleteAttributeRequest`. |
| **Delete a section or subgrid** | `SchemaJsonParser.MergeFormLayout`<br>`DataverseDeploymentService.ArrangeMainFormLayout` | Section/subgrid omitted or marked `action: "Delete"`; `MergeFormLayout` purges it; Form XML regenerated without it. |
| **Reorder tabs or sections** | `SchemaJsonParser.MergeFormLayout`<br>`DataverseDeploymentService.BuildCustomFormLayoutTabs` | Array order from AI is preserved directly into Form XML `<tabs>` and `<sections>` hierarchy. |
| **Make subgrid full-width** | `DataverseDeploymentService.BuildCustomFormLayoutTabs` | Section forced to 1 column or subgrid cell assigned `colspan="cols"` on a dedicated `<row>`. |
| **Update List View columns** | `SchemaJsonParser.ApplyCopilotDelta`<br>`DataverseDeploymentService.ConfigureViewsForTable` | `savedquery` record updated with new `<cell>` elements in `layoutxml` and `<attribute>` in `fetchxml`. |
| **Update / Add JavaScript** | `PromptTemplates.GetSolutionCopilotPrompt`<br>`DataverseDeploymentService.CreateOrUpdateScriptWebResource` | JavaScript functions merged; web resource updated; Form XML event handlers re-wired. |

---

## 5. Safety Measures and Protections

1. **Anti-Resurrection Guarantee**:
   * Incoming sections and subgrids are treated as authoritative. Omission by the AI is recognized as an intentional deletion, preventing deleted components from reappearing.
2. **Primary Key & System Field Filter**:
   * Dataverse throws fatal type errors if primary key GUIDs or system audit fields are bound to standard text/form controls. The parser and form builder automatically strip these fields before generating XML.
3. **Delta Scoping (View & Form Isolation)**:
   * During delta deployment, views (`ConfigureViewsForTable`) and forms (`ArrangeMainFormLayout`) are only touched for tables explicitly marked `Create`, `Update`, or present in `tablesNeedingFormUpdate`. All other tables in the solution remain untouched.
