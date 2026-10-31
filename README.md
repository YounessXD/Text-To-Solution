# Text-to-Solution AI — XrmToolBox Plugin

> Transform natural language prompts into complete Microsoft Dataverse solutions, tables, columns, and relationships in seconds using Google Gemini and Anthropic Claude.

---

## 🌟 Overview

**Text-to-Solution AI** is an [XrmToolBox](https://www.xrmtoolbox.com) plugin designed for Microsoft Dataverse and Dynamics 365 makers, architects, and developers.

Instead of manually clicking through the Power Apps maker portal to create solutions, tables, primary columns, custom fields, choice option sets, and lookups, you simply describe what you want in plain English (or select a pre-built template):

> *"Create a Fleet Management solution. Include a Vehicle table (License Plate, Model, Year, VIN, Status: Active/Maintenance/Retired) and a Maintenance Record table (Service Date, Cost, Description, Service Type: Oil/Tires/Inspection/Repair) linked to the Vehicle."*

The AI translates your prompt into an enterprise-grade Dataverse schema, allows you to review and customize every table and column in an interactive visual tree, and deploys it straight into your connected Dataverse environment with a single click.

---

## 🚀 Key Features

1. **Multi-Model AI Engine**:
   - **Google Gemini**: Uses your exact preferred model `gemini-3.5-flash-lite` (with support for `gemini-2.5-flash` and `gemini-2.5-pro`).
   - **Anthropic Claude**: Supports `claude-3-5-sonnet-20241022` and `claude-3-5-haiku-20241022`.
   - Secure local API key storage (persisted across sessions via XrmToolBox's `SettingsManager`).

2. **Interactive 3-Tab Architecture**:
   - **Tab 1: 💬 AI Chat Assistant**: Conversational prompt input, starter templates (Fleet, Gym, Events, HR, IT Assets), and chat history.
   - **Tab 2: 📋 Schema Review & Architecture**: Full hierarchical `TreeView` of the proposed Solution, Tables, Columns (with data types, required flags, choice options), and Relationships. You can uncheck items you don't want or edit the Solution name and publisher prefix directly.
   - **Tab 3: 🚀 Live Deployment Logs**: Real-time step-by-step progress bar and color-coded log console (`[INFO]`, `[SUCCESS]`, `[WARNING]`, `[ERROR]`).

3. **Dataverse SDK Deployment (`IOrganizationService`)**:
   - Natively uses your active XrmToolBox environment connection without requiring extra OAuth tokens, app registrations, or CORS configuration.
   - Creates/verifies Publisher with custom prefix (e.g. `ai_` or your choice).
   - Creates/verifies Solution.
   - Creates Tables (`CreateEntityRequest`) with Primary Name column.
   - Creates Columns (`CreateAttributeRequest`) supporting:
     - Text (`StringAttributeMetadata`)
     - Multiline Text (`MemoAttributeMetadata`)
     - Whole Number (`IntegerAttributeMetadata`)
     - Decimal (`DecimalAttributeMetadata`)
     - Money / Currency (`MoneyAttributeMetadata`)
     - Date & Time (`DateTimeAttributeMetadata`)
     - Date Only (`DateTimeAttributeMetadata`)
     - Two Options / Yes-No (`BooleanAttributeMetadata`)
     - Choices / OptionSet (`PicklistAttributeMetadata`)
   - Creates 1:N / Lookup Relationships (`CreateOneToManyRequest`).
   - Adds all components to the solution (`AddSolutionComponentRequest`).
   - Automatically publishes customizations (`PublishAllXmlRequest`).

4. **Schema Export & Import**:
   - Export generated schemas to formatted `.json` files.
   - Import existing `.json` schemas to reuse or share with colleagues.

---

## 📁 Project Structure

```
xmltoolbox/
  ├── AppCode/
  │   ├── Helpers/
  │   │   ├── PromptTemplates.cs      # System prompts & Dataverse schema guidelines
  │   │   └── SchemaJsonParser.cs     # Robust JSON extractor & serializer
  │   ├── Models/
  │   │   ├── PluginSettings.cs       # AI keys & publisher default configurations
  │   │   └── SolutionPlan.cs         # Schema DTOs (Solution, Table, Attribute, Relationship)
  │   └── Services/
  │       ├── AiService.cs            # Gemini & Claude HTTP API clients
  │       └── DataverseDeploymentService.cs # Dataverse SDK execution engine
  ├── Forms/
  │   └── SettingsDialog.cs           # Configuration modal for API keys & models
  ├── TextToSolutionPlugin.cs         # XrmToolBox Plugin entry (PluginBase & MEF exports)
  ├── TextToSolutionControl.cs        # Main 3-Tab WinForms UserControl
  ├── DataverseAI.TextToSolution.csproj # MSBuild project file
  ├── DataverseAI.TextToSolution.nuspec # NuGet packaging specification
  ├── Build-And-Package.ps1          # 1-click build, local install & nupkg creation script
  └── README.md
```

---

## 🛠️ How to Test Locally in XrmToolBox Right Now

The plugin is already compiled and deployed to your local XrmToolBox plugins directory!

1. If XrmToolBox is currently open, **close it and reopen it**.
2. Click **Connect** in XrmToolBox and select your target Dataverse environment.
3. Open **Tools** or search for **"Text-to-Solution AI"**.
4. Click **AI Settings (Gemini / Claude)** on the top toolbar:
   - Select **Google Gemini** (pre-set to `gemini-3.5-flash-lite`) or **Anthropic Claude**.
   - Paste your API key and click **Test AI Connection**.
   - Click **Save**.
5. Select a prompt template or type your requirement in the chat box, then click **Generate Solution Schema**.
6. Switch to the **Schema Review** tab to inspect the tables and columns.
7. Click **Confirm & Deploy to Dataverse**!

---

## 📦 How to Publish to the XrmToolBox Tool Library

To publish your tool to the official XrmToolBox Tool Library (shown in your screenshot):

### Step 1: Create a NuGet.org Account
If you don't already have one, create an account on [nuget.org](https://www.nuget.org) and generate an API key from [nuget.org/account/apikeys](https://www.nuget.org/account/apikeys).

### Step 2: Build & Pack the NuGet Package
Run the included PowerShell script in this directory:
```powershell
.\Build-And-Package.ps1
```
This produces `nupkg\DataverseAI.TextToSolution.1.0.0.nupkg`.

### Step 3: Push to NuGet.org
Run:
```powershell
nuget push nupkg\DataverseAI.TextToSolution.1.0.0.nupkg -ApiKey YOUR_NUGET_KEY -Source https://api.nuget.org/v3/index.json
```

### Step 4: Indexing in XrmToolBox
Because the package has the tag `XrmToolBox` in its `.nuspec`, the official XrmToolBox Tool Library repository automatically indexes it. Once indexed, every XrmToolBox user worldwide can find, install, and update your tool directly from the **Tool Library** tab in XrmToolBox!
