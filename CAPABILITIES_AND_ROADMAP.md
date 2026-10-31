# Text-to-Solution AI: Current Capabilities & Future Roadmap

> **Document Scope**:  
> **Part 1** details what the system can do right now with the current implementation.  
> **Part 2** explores what can be achieved next, drawing directly from the [Microsoft Dataverse Web API (Create Table Row & Dataverse Services)](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/create-table-row) documentation and broader Power Apps / Dynamics 365 system capabilities.

---

## Part 1: What We Can Do Right Now (Current Implementation)

Our built tool is a full **XrmToolBox plugin** that bridges natural language AI with Microsoft Dataverse. Below is the complete breakdown of existing features:

### 1. Multi-Model AI Schema Generation
* **Google Gemini Integration**:
  * Uses your exact requested model: `gemini-3.5-flash-lite`.
  * Also supports `gemini-2.5-flash` and `gemini-2.5-pro`.
* **Anthropic Claude Integration**:
  * Supports `claude-3-5-sonnet-20241022` and `claude-3-5-haiku-20241022`.
* **Prompt to Structured Schema Engine**:
  * The user describes requirements in natural language (e.g., *"Create a Fleet Management solution with Vehicles, Drivers, and Maintenance Records"*).
  * System prompt enforces Dataverse architecture rules: lowercase schema names, prefix enforcement (`publisherPrefix_tableName`), primary name columns, and parent-child foreign key relationships.
* **Enterprise Multi-Agent Engine (CEO + Deep Workers + C# Lego Assembly)**:
  * **Overcomes the 8,192 Token Limit**: Enterprise architectures (like AMDIE with 90+ tables and 1,000+ fields) exceed standard LLM single-turn response windows.
  * **CEO Agent (Orchestrator)**: First analyzes the global prompt, extracts the exact publisher prefix (e.g., `dxc`), detects standard CRM tables (`account`, `contact`, `lead`), and drafts a high-level Table Manifest.
  * **Deep Worker Specialists**: Spawns dedicated sub-prompts for each individual table in the manifest, allowing each table to use up to 8,192 tokens of detailed attributes, choices, and lookups without getting compressed or truncated.
  * **Deterministic C# "Lego" Engine**: C# memory receives each worker JSON chunk and deterministically assembles them into a single master `SolutionPlan` in RAM with 0% data loss and zero token bottlenecks.
* **Prompt Starter Templates**:
  * Pre-built 1-click templates for common enterprise patterns: **Fleet & Vehicles**, **Gym Memberships**, **Event Registration**, **HR Onboarding**, and **IT Asset Inventory**.

### 2. Interactive 3-Tab User Interface
* **Tab 1: 💬 AI Chat Assistant**:
  * Conversational stream displaying past prompts and AI architectural rationale.
  * Multi-line prompt input and real-time status banner.
* **Tab 2: 📋 Schema Review & Architecture Tree**:
  * **Interactive TreeView**: Displays the entire generated architecture (`Solution -> Tables -> Primary Column -> Attributes -> Relationships`).
  * **Granular Checkboxes**: Allows makers to include or exclude specific tables, columns, or relationships before committing.
  * **Editable Solution Header**: Direct modification of Solution Display Name, Unique Name, Publisher Prefix, and Version.
  * **Architecture Summary & Recommendations**: AI-provided guidance on design, security roles, and navigation.
  * **JSON Export & Import**: Save any generated schema to a `.json` file for offline sharing, team reviews, or re-importing later.
* **Tab 3: 🚀 Live Deployment Logs**:
  * Visual progress bar (0% to 100%).
  * Real-time console with color-coded log entries: `[INFO]`, `[SUCCESS]`, `[WARNING]`, and `[ERROR]`.
  * Copy log to clipboard and clear logs.

### 3. Dynamic Multi-Language Detection (Self-Healing)
* **Automatic Base Language Discovery**:
  * Queries `organization.languagecode` on the connected Dataverse instance.
  * Eliminates language mismatch faults (such as `Language code 1033 is not a valid language for this organization` on French `1036` or non-English environments).
* **Multi-Lingual Label Provisioning**:
  * Automatically provisions `LocalizedLabel` objects for the organization's base language and all provisioned language packs.
  * Dynamically localizes standard Two-Options / Booleans (e.g., "Oui"/"Non" for French, "Yes"/"No" for English).

### 4. Dataverse SDK Deployment Engine (`IOrganizationService`)
* **Zero Extra Authentication**:
  * Uses the active XrmToolBox connection without requiring Azure App Registrations, client secrets, or OAuth redirect configurations.
* **Automated Publisher Management**:
  * Verifies or creates the custom Publisher using the configured prefix.
* **Solution Management**:
  * Verifies or creates the Dataverse solution.
* **Table (Entity) Creation (`CreateEntityRequest`)**:
  * Creates custom User-Owned tables with designated Primary Name columns.
* **Typed Column (Attribute) Creation (`CreateAttributeRequest`)**:
  * **Single Line of Text** (`StringAttributeMetadata`)
  * **Multiple Lines of Text / Memo** (`MemoAttributeMetadata`)
  * **Whole Number** (`IntegerAttributeMetadata`)
  * **Decimal** (`DecimalAttributeMetadata`)
  * **Currency** (`MoneyAttributeMetadata`)
  * **Date and Time** (`DateTimeAttributeMetadata`)
  * **Date Only** (`DateTimeAttributeMetadata`)
  * **Two Options / Boolean** (`BooleanAttributeMetadata`)
  * **Choice / Picklist** (`PicklistAttributeMetadata` with generated OptionSet values)
* **Relationship Creation (`CreateOneToManyRequest`)**:
  * Creates 1:N lookups linking child tables to parent tables with cascade rules.
* **Solution Association (`AddSolutionComponentRequest`)**:
  * Adds all created entities to the target solution.
* **Publishing Customizations (`PublishAllXmlRequest`)**:
  * Compiles and publishes all changes across the Dataverse environment so they appear immediately in the Power Apps Maker portal.
* **Form Layout Automation (3 Columns & Logical Sections)**:
  * Modifies the default `systemform.formxml` for each newly created table.
  * Formats fields into **3 columns per row** (`columns="3"`).
  * Automatically creates structured sections: **General Information**, **Details & Configuration**, and **Notes & Status**.
  * Applies correct control `classid` per attribute data type (text, memo, number, money, date, choice, boolean, lookup).
* **JavaScript Client Script WebResources**:
  * Automatically generates JavaScript files with boilerplate `onLoad` and `onChange` event handlers.
  * Creates `webresource` records (Type 3 = JavaScript) in Dataverse.
  * Adds scripts to the target solution (`AddSolutionComponentRequest`).
  * Binds scripts to the main form event libraries.
* **Working SiteMap Navigation Auto-Injection**:
  * Inspects the environment's active `sitemap` XML.
  * Locates the primary `<Area>` and appends a dedicated navigation `<Group Title="...">`.
  * Injects each generated table as a `<SubArea Entity="...">` item.
  * Saves the modified XML back into the active SiteMap and publishes, making tables immediately clickable in the CRM navigation menu.
* **Real-Time Visual Generation Feedback**:
  * Prominent animated generation banner displaying live elapsed seconds (`1s`, `2s`, `3s`...).
  * Marquee animated progress bar.
  * Active status messages cycling through architecture design steps.
  * Dynamic Amber button state (`⏳ Generating (Xs)...`) with instant UI repaint (`Application.DoEvents()`).
  * Keyboard shortcut `Ctrl+Enter` support in prompt text box.

### 5. Packaging & Distribution
* **Official XrmToolBox Plugin Architecture**: Built on `PluginBase` with MEF exports (`IXrmToolBoxPlugin`), embedded icons, and native `SettingsManager` persistence.
* **Automated Packaging (`Build-And-Package.ps1`)**:
  * Automatically checks and closes any running `XrmToolBox.exe` instance to prevent DLL locking.
  * Builds in Release mode, deploys to `%APPDATA%\MscrmTools\XrmToolBox\Plugins`, and produces a ready-to-publish `.nupkg` package for NuGet.org.

---

## Part 2: What We Can Achieve Later (Future Roadmap & Dataverse Web API Capabilities)

Referencing the [Microsoft Dataverse Web API `create-table-row`](https://learn.microsoft.com/en-us/power-apps/developer/data-platform/webapi/create-table-row) documentation and broader Dataverse developer endpoints, here is what we can incorporate into subsequent versions of the tool:

### 1. AI-Powered Synthetic Mock Data Generation (From `create-table-row`)
Currently, the tool creates the schema (tables and columns). Using the documented `create-table-row` patterns, the tool can immediately populate realistic test data:

* **Basic Row Creation (`POST [Org URI]/api/data/v9.2/<entitysetname>`)**:
  * Prompt: *"Also populate 10 realistic test vendors with tax IDs and credit limits."*
  * The tool sends batch `POST` requests to populate rows immediately after the table is created.
* **Deep Insert (Atomic Creation of Related Records)**:
  * Documented in `create-table-row`: Dataverse allows creating a parent record and its related child records **in a single atomic HTTP request**.
  * Example from documentation:
    ```json
    POST [Organization URI]/api/data/v9.2/accounts
    {
      "name": "Acme Corp",
      "primarycontactid": { "firstname": "John", "lastname": "Doe" },
      "opportunity_customer_accounts": [
        {
          "name": "2026 Fleet Renewal",
          "Opportunity_Tasks": [ { "subject": "Schedule initial call" } ]
        }
      ]
    }
    ```
  * In our tool: AI can generate full relationship trees (e.g., a Vendor, its 3 Vendor Contacts, and 2 Purchase Invoices) in one single request.
* **Associating Records on Create (`@odata.bind`)**:
  * Documented in `create-table-row`: Linking new rows to existing records without separate associate requests:
    ```json
    {
      "name": "Maintenance Check",
      "flt_vehicleid@odata.bind": "/flt_vehicles(00000000-0000-0000-0000-000000000001)"
    }
    ```
  * Allows our tool to connect newly generated records to existing Dataverse data (Accounts, Contacts, System Users).
* **High-Speed Bulk Creation (`CreateMultiple`)**:
  * Uses the new Dataverse `CreateMultiple` endpoint to insert hundreds of records in seconds.
* **Duplicate Detection Control**:
  * Using the `MSCRM.SuppressDuplicateDetection: false` header to test data integrity and duplicate rules during AI data generation.
* **Upsert Operations (`PATCH` with Alternate Keys)**:
  * Creating or updating records conditionally without throwing primary key collision errors.

---

### 2. Auto-Generating Model-Driven Apps & Site Maps (`appmodule` & `sitemap`)
* **What Dataverse Supports**:
  * Model-Driven Apps are stored as `appmodule` records, and their navigation menus are stored as `sitemap` XML.
* **What Our Tool Can Do**:
  * Instead of leaving the user with bare tables, the tool can ask: *"Would you like me to create a Model-Driven App for this?"*
  * Generates an `appmodule` with a clean `sitemap` containing:
    * Area: Main Navigation
    * Group: Management / Configuration
    * SubAreas: Links directly to the newly created tables.
  * The user gets a **working web application with navigation** right inside their browser.

---

### 3. AI Form and View Layout Designer (`systemform` & `savedquery`)
* **Form XML Generation (`systemform`)**:
  * By default, Dataverse puts only the primary column on a new table's main form.
  * AI can generate custom `FormXml`:
    * Creating logical Tabs (e.g., "General Information", "Financial Details", "Audit").
    * Grouping columns into 2-column sections.
    * Embedding subgrids for child tables (e.g., showing the "Maintenance Records" subgrid directly on the "Vehicle" form).
* **View Customization (`savedquery`)**:
  * AI can generate useful system views with FetchXML queries:
    * E.g., *"Active Vehicles"*, *"Vehicles In Maintenance"*, *"Invoices Due This Month"*.
    * Configures default column widths, sort orders, and filters.

---

### 4. Power Fx Formula Columns & Rollup Calculations
* **Formula Columns (`FormulaAttributeMetadata`)**:
  * Dataverse now supports native **Power Fx formula columns** (replacing legacy calculated fields).
  * AI can write the formula directly:
    * `TotalAmount = UnitPrice * Quantity`
    * `FullName = Concatenate(FirstName, " ", LastName)`
    * `DaysOpen = DateDiff(CreatedOn, UtcNow(), TimeUnit.Days)`
* **Rollup Attributes**:
  * AI can configure rollup calculations across relationships:
    * E.g., Total maintenance cost rolled up to the parent Vehicle record.

---

### 5. Automated Client-Side JavaScript & Web Resources (`webresource`)
* **What the System Can Do**:
  * Dataverse forms support client scripting via JavaScript web resources attached to `OnLoad`, `OnChange`, and `OnSave` events.
* **Future AI Capability in the Tool**:
  * Makers can prompt: *"Add validation so that End Date cannot be before Start Date, and lock the Total Cost field if the status is Approved."*
  * The tool writes the JavaScript web resource, uploads it via `webresource` entity, attaches the event handlers to the form XML, and publishes!

---

### 6. Automated Business Rules (`workflow` Entity)
* **Declarative Client-Side Logic**:
  * Dataverse Business Rules can show error messages, hide/display fields, set default values, or set field requirement levels without code.
  * The tool can translate prompt instructions into Business Rule definitions and bundle them into the solution.

---

### 7. AI Persona-Based Security Roles (`role` & `privilege`)
* **Least-Privilege Security Design**:
  * An enterprise data model is incomplete without security roles.
  * The tool can analyze the created tables and generate tailored security roles:
    * **Manager Role**: Full Organization-level Create, Read, Write, Delete, Append, AppendTo.
    * **Operator / Contributor Role**: User/Business Unit-level Read & Write, no Delete.
    * **Viewer / Auditor Role**: Read-only permissions across all solution tables.
  * Automatically assigns the required privileges to the roles and adds them to the solution.

---

### 8. Batch / Transactional Changesets (`$batch`)
* **Atomic Deployments via Web API**:
  * Using OData `$batch` requests, multi-table operations can be packaged into a single transactional changeset.
  * If any table or column creation fails, the entire batch rolls back, guaranteeing zero orphaned or half-created metadata in production environments.

---

### 9. Custom APIs & Cloud Flow Webhooks
* **Custom API Definitions (`customapi`)**:
  * Dataverse allows developers to define Custom APIs with typed input/output parameters.
  * AI can scaffold custom business actions (e.g., `ai_ApproveInvoice`, `ai_CalculateTaxes`).
* **Power Automate Cloud Flow Stubs**:
  * Automatically generates flow definitions that trigger on row creation (e.g., sending an email or approval request when a new record is added).

---

## Summary Matrix

| Capability Area | Current Status (Part 1) | Future Roadmap (Part 2) |
| :--- | :--- | :--- |
| **Schema Generation** | Tables, Columns, 1:N Lookups, Primary Keys | Calculated Columns, Power Fx Formulas, Polymorphic Lookups |
| **Data Ingestion** | Schema only | Synthetic Mock Data, Deep Inserts, Bulk Operations (`CreateMultiple`), `@odata.bind` |
| **User Interface** | XrmToolBox Control (Chat + TreeView + Logs) | Model-Driven App (`appmodule`) & SiteMap generation |
| **Form & View Layout** | Default system forms | Multi-tab Form XML, Section layout, Custom Views with FetchXML |
| **Business Logic** | None | Client Script Web Resources (JS), Business Rules |
| **Security & Governance**| Custom Publisher & Prefix | Tailored Security Roles, Field Security Profiles |
| **Execution Protocol** | Dataverse SDK (`IOrganizationService`) | Hybrid SDK + Dataverse OData v9.2 Web API ($batch) |
