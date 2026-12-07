<p align="center">
  <img src="https://raw.githubusercontent.com/YounessXD/Text-To-Solution/main/Resources/icon.png" alt="Text-to-Solution AI" width="88" height="88" />
</p>

<h1 align="center">Text-to-Solution AI</h1>

<p align="center">
  An XrmToolBox plugin for building and modifying Microsoft Dataverse / Dynamics 365 solutions from natural language.
</p>

<p align="center">
  <a href="https://www.xrmtoolbox.com/"><img src="https://img.shields.io/badge/XrmToolBox-Plugin-0078D4?style=flat-square" alt="XrmToolBox" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-green?style=flat-square" alt="MIT License" /></a>
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=flat-square" alt=".NET 4.8" />
</p>

## What It Does

**Text-to-Solution AI** connects to your active XrmToolBox Dataverse connection (`IOrganizationService`) and lets you create new solutions or update existing unmanaged solutions using Google Gemini or Anthropic Claude (bring your own API key).

Every AI-proposed change goes through a local schema validator and diff engine, opens in a review dialog before touching CRM, and saves a before/after snapshot so you can roll back if something goes wrong.

## Features

- **Generate new solutions:** Describe tables, columns (Text, Multiline, Choice, Money, Whole Number, Decimal, DateTime, Boolean, Lookup), and 1:N relationships, review the generated tree, and deploy directly to Dataverse.
- **Modify existing unmanaged solutions:** Load any unmanaged solution from your connected org to inspect its tables, Main Forms, public views, native Business Rules, and JS web resources.
- **Per-table conversation history:** Follow up on previous prompts in context (for example, adjusting column placement or changing a condition) or cancel a preview and ask for a revision.
- **Surgical FormXML and View patching:** Updates sections, column counts, field rows, subgrids, view column order, sorting, and FetchXML filters while preserving untouched `<header>`, `<footer>`, `<formLibraries>`, and `<Navigation>` nodes.
- **Native Business Rules (WF4 XAML):** Compiles conditional logic (`IF / THEN / ELSE` visibility, lock, requirement level, set value, error messages) into native Dynamics 365 `workflow` (`category = 2`) XAML compatible with the CRM Business Rule Designer.
- **Version history, rollback, and snapshots:** Tracks before/after snapshots (Form XML, SavedQuery Views, JS web resources, attribute labels, and Business Rules) with 1-click restore and portable `.dvsnap.json` export/import.
- **Gemini and Claude support (BYOK):** Supports the latest Google Gemini and Anthropic Claude models, plus a **Fetch Models** button in Settings to pull live model lists directly from your API key. Keys are stored locally through XrmToolBox's `SettingsManager`.

## How It Works

```
User Prompt + Table Context
        |
        v
  ScopePromptBuilder (Live FormXML, Views, Rules, JS & Chat History)
        |
        v
  Gemini / Claude API
        |
        v
  ModificationValidator -> DiffEngine (Typed ChangeSet)
        |
        v
  DiffPreviewDialog (Manual Review & Confirm)
        |
        v
  DataverseDeploymentService (Surgical XML / WF4 XAML / SDK)
        |
        v
  SolutionHistoryService (Before/After Snapshots & Rollback)
```

## Installation

### From XrmToolBox Tool Library
1. Open **XrmToolBox** and go to **Configuration > Tool Library**.
2. Search for **Text-to-Solution AI** and click **Install**.
3. Connect to your Dataverse / Dynamics 365 environment and launch the tool.
4. Click **Settings**, select **Google Gemini** or **Anthropic Claude**, enter your API key, and click **Test AI Connection** then **Save**.

### Building From Source
Requirements: Windows, `.NET Framework 4.8`, PowerShell, and `nuget.exe`.

```powershell
# Build Release DLL, deploy to local XrmToolBox Plugins folder, and create .nupkg
.\Build-And-Package.ps1

# Run unit tests (DiffEngine, Validator, and XML patcher round-trip tests)
.\run-tests.ps1
```

## Author

- **Youness BARKA** ([yns.barka@gmail.com](mailto:yns.barka@gmail.com))
- Issues & feedback: [github.com/YounessXD/Text-To-Solution/issues](https://github.com/YounessXD/Text-To-Solution/issues)

## License

MIT License. See [LICENSE](LICENSE) for details.
