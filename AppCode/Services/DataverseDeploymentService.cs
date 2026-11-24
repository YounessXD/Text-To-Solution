using System;
using System.Collections.Generic;
using System.Linq;
using System.ServiceModel;
using System.Xml.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using Microsoft.Crm.Sdk.Messages;
using System.Threading.Tasks;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services.Modification;
using DataverseAI.TextToSolution.AppCode.Helpers;
using ChangeType = DataverseAI.TextToSolution.AppCode.Models.Modification.ChangeType;

namespace DataverseAI.TextToSolution.AppCode.Services
{
    public class DataverseDeploymentService
    {
        private readonly IOrganizationService _service;
        private readonly Action<string, LogLevel> _logAction;
        private readonly Action<int, string> _progressAction;

        private int _baseLanguageCode = 1033;
        private List<int> _provisionedLanguages = new List<int>();
        private readonly Dictionary<string, string> _viewIdCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _relSchemaCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public DataverseDeploymentService(
            IOrganizationService service,
            Action<string, LogLevel> logAction,
            Action<int, string> progressAction)
        {
            _service = service;
            _logAction = logAction;
            _progressAction = progressAction;
        }

        public void Deploy(SolutionPlan plan)
        {
            if (plan == null) throw new ArgumentNullException("plan");

            _viewIdCache.Clear();
            _relSchemaCache.Clear();
            Log("Starting deployment of solution: " + plan.Solution.DisplayName, LogLevel.Info);
            Progress(3, "Detecting organization language...");

            // 0. Detect Organization Base Language (e.g. 1036 for French, 1033 for English, etc.)
            DetectOrganizationLanguages();

            // 1. Ensure Publisher
            Progress(8, "Verifying publisher...");
            Guid publisherId = EnsurePublisher(plan.Solution);

            // 2. Ensure Solution
            Progress(15, "Verifying Dataverse solution...");
            EnsureSolution(plan.Solution, publisherId);

            int totalTables = plan.Tables.Count(t => t.IsSelected);
            int tableIndex = 0;

            // 3. Create Tables
            foreach (var table in plan.Tables.Where(t => t.IsSelected))
            {
                tableIndex++;
                int pct = 20 + (int)((tableIndex / (double)Math.Max(1, totalTables)) * 30);
                Progress(pct, string.Format("Creating table {0}/{1}: {2}...", tableIndex, totalTables, table.DisplayName));

                EnsureTable(table, plan.Solution.UniqueName);
            }

            // 4. Create Columns / Attributes
            tableIndex = 0;
            foreach (var table in plan.Tables.Where(t => t.IsSelected))
            {
                tableIndex++;
                int pct = 50 + (int)((tableIndex / (double)Math.Max(1, totalTables)) * 20);
                Progress(pct, string.Format("Adding attributes for table {0}...", table.DisplayName));

                CreateAttributesForTable(table);
            }

            // 5. Create Relationships
            Progress(70, "Configuring entity relationships...");
            foreach (var table in plan.Tables.Where(t => t.IsSelected))
            {
                CreateRelationshipsForTable(table);
            }

            // 6. Optional: Create JavaScript Web Resource & Arrange Form Layout in 3 Columns
            tableIndex = 0;
            foreach (var table in plan.Tables.Where(t => t.IsSelected))
            {
                tableIndex++;
                int pct = 70 + (int)((tableIndex / (double)Math.Max(1, totalTables)) * 10);
                Progress(pct, string.Format("Configuring form layout & scripts for {0}...", table.DisplayName));

                string scriptName = null;
                if (plan.Solution.GenerateClientScript)
                {
                    scriptName = CreateFormScriptWebResource(table, plan.Solution.UniqueName, plan.Solution.PublisherPrefix);
                }

                if (plan.Solution.ArrangeFormLayout)
                {
                    ArrangeMainFormLayout(table, plan.Solution.FormColumnsPerRow, scriptName, plan);
                }
            }

            // 7. Publish Tables, Attributes, Relationships & Forms first to activate metadata cache
            Progress(78, "Publishing entity schema to active Dataverse cache...");
            Log("Publishing entity schema, columns, and relationships so metadata is active for view layouts...", LogLevel.Info);
            try
            {
                _service.Execute(new PublishAllXmlRequest());
                Log("Entity schema successfully published to metadata cache.", LogLevel.Success);
            }
            catch (Exception ex)
            {
                Log("Notice during intermediate schema publish: " + ex.Message, LogLevel.Warning);
            }

            // 8. Optional: Configure Entity Views (savedquery grid columns) with live published metadata
            if (plan.Solution.ConfigureViews)
            {
                tableIndex = 0;
                foreach (var table in plan.Tables.Where(t => t.IsSelected))
                {
                    tableIndex++;
                    int pct = 82 + (int)((tableIndex / (double)Math.Max(1, totalTables)) * 7);
                    Progress(pct, string.Format("Configuring view columns for {0}...", table.DisplayName));

                    ConfigureViewsForTable(table, plan);
                }
            }

            // 9. Optional: Create Dedicated Zone, Groups & SubAreas in SiteMap Navigation
            if (plan.Solution.AddToSiteMap)
            {
                Progress(90, "Updating SiteMap navigation menu (creating dedicated zone)...");
                UpdateSiteMapNavigation(plan);
            }

            // 10. Final Publish All Customizations (Views and SiteMap)
            Progress(94, "Publishing view layouts and navigation across Dataverse...");
            Log("Publishing final customizations (views, navigation)...", LogLevel.Info);
            try
            {
                _service.Execute(new PublishAllXmlRequest());
                Log("All customizations successfully published!", LogLevel.Success);
            }
            catch (Exception ex)
            {
                Log("Warning publishing customizations: " + ex.Message, LogLevel.Warning);
            }

            Progress(100, "Deployment completed successfully!");
            Log("Deployment finished! All tables, 3-column form layouts, entity grid views, scripts, and dedicated zone navigation are now live in Dataverse.", LogLevel.Success);
        }

        #region Delta Deployment Engine

        /// <summary>
        /// Asynchronously deploys only pending Create, Update, and Delete changes to Dataverse in dependency-safe order.
        /// </summary>
        public async System.Threading.Tasks.Task DeployDeltaPlanAsync(SolutionPlan plan)
        {
            await System.Threading.Tasks.Task.Run(() => DeployDelta(plan));
        }

        /// <summary>
        /// Executes a surgical delta deployment (Create, Update, Delete) against Dataverse.
        /// Unwires and publishes forms before deleting attributes/relationships to prevent dependency conflicts.
        /// </summary>
        public void DeployDelta(SolutionPlan plan)
        {
            if (plan == null) throw new ArgumentNullException("plan");

            _viewIdCache.Clear();
            _relSchemaCache.Clear();
            Log("Starting Delta Deployment for solution: " + (plan.Solution != null ? plan.Solution.DisplayName : "Plan"), LogLevel.Info);
            Progress(3, "Detecting organization language...");

            DetectOrganizationLanguages();
            Guid publisherId = EnsurePublisher(plan.Solution);
            EnsureSolution(plan.Solution, publisherId);

            var tablesToDelete = plan.Tables.Where(t => t.Action == ComponentAction.Delete).ToList();
            var tablesToCreate = plan.Tables.Where(t => t.Action == ComponentAction.Create).ToList();
            var tablesToUpdate = plan.Tables.Where(t => t.Action == ComponentAction.Update).ToList();

            var attrsToDelete = new List<Tuple<TablePlan, AttributePlan>>();
            var attrsToCreate = new List<Tuple<TablePlan, AttributePlan>>();
            var attrsToUpdate = new List<Tuple<TablePlan, AttributePlan>>();

            var relsToDelete = new List<Tuple<TablePlan, RelationshipPlan>>();
            var relsToCreate = new List<Tuple<TablePlan, RelationshipPlan>>();

            var scriptsToDelete = new List<Tuple<TablePlan, ClientScriptPlan>>();
            var scriptsToDeploy = new List<Tuple<TablePlan, ClientScriptPlan>>();

            var rulesToDelete = new List<Tuple<TablePlan, BusinessRulePlan>>();
            var rulesToDeploy = new List<Tuple<TablePlan, BusinessRulePlan>>();

            foreach (var table in plan.Tables)
            {
                if (table.Attributes != null)
                {
                    foreach (var a in table.Attributes)
                    {
                        if (a.Action == ComponentAction.Delete) attrsToDelete.Add(Tuple.Create(table, a));
                        else if (a.Action == ComponentAction.Create) attrsToCreate.Add(Tuple.Create(table, a));
                        else if (a.Action == ComponentAction.Update) attrsToUpdate.Add(Tuple.Create(table, a));
                    }
                }

                if (table.Relationships != null)
                {
                    foreach (var r in table.Relationships)
                    {
                        if (r.Action == ComponentAction.Delete) relsToDelete.Add(Tuple.Create(table, r));
                        else if (r.Action == ComponentAction.Create) relsToCreate.Add(Tuple.Create(table, r));
                    }
                }

                if (table.ClientScripts != null)
                {
                    foreach (var s in table.ClientScripts)
                    {
                        if (s.Action == ComponentAction.Delete) scriptsToDelete.Add(Tuple.Create(table, s));
                        else if (s.Action == ComponentAction.Create || s.Action == ComponentAction.Update) scriptsToDeploy.Add(Tuple.Create(table, s));
                    }
                }

                if (table.BusinessRules != null)
                {
                    foreach (var br in table.BusinessRules)
                    {
                        if (br == null) continue;
                        if (br.Action == ComponentAction.Delete)
                        {
                            rulesToDelete.Add(Tuple.Create(table, br));
                        }
                        else if ((br.Action == ComponentAction.Create || br.Action == ComponentAction.Update) &&
                                 (br.IsNativeWorkflow || !string.IsNullOrWhiteSpace(br.RawXaml)))
                        {
                            rulesToDeploy.Add(Tuple.Create(table, br));
                        }
                    }
                }

                if (table.ScriptPatches != null && table.ScriptPatches.Count > 0)
                {
                    var targetScript = table.ClientScripts != null ? table.ClientScripts.FirstOrDefault() : null;
                    if (targetScript == null)
                    {
                        string pfx = (plan.Solution != null && !string.IsNullOrWhiteSpace(plan.Solution.PublisherPrefix)) ? plan.Solution.PublisherPrefix : "dxc";
                        targetScript = new ClientScriptPlan
                        {
                            ScriptName = string.Format("{0}_{1}_scripts.js", pfx, table.SchemaName.ToLowerInvariant().Trim()),
                            DisplayName = string.Format("{0} Form Scripts", table.DisplayName),
                            TargetTable = table.SchemaName.ToLowerInvariant().Trim(),
                            Action = ComponentAction.Update
                        };
                        if (table.ClientScripts == null) table.ClientScripts = new List<ClientScriptPlan>();
                        table.ClientScripts.Add(targetScript);
                    }
                    if (!scriptsToDeploy.Any(x => x.Item1 == table && x.Item2 == targetScript))
                    {
                        scriptsToDeploy.Add(Tuple.Create(table, targetScript));
                    }
                }
            }

            int ruleCreationsCount = rulesToDeploy.Count(x => x.Item2.Action == ComponentAction.Create);
            int ruleUpdatesCount = rulesToDeploy.Count(x => x.Item2.Action == ComponentAction.Update);
            Log(string.Format("Delta summary: {0} deletions, {1} creations, {2} updates.",
                (tablesToDelete.Count + attrsToDelete.Count + relsToDelete.Count + scriptsToDelete.Count + rulesToDelete.Count),
                (tablesToCreate.Count + attrsToCreate.Count + relsToCreate.Count + ruleCreationsCount),
                (tablesToUpdate.Count + attrsToUpdate.Count + scriptsToDeploy.Count + ruleUpdatesCount)), LogLevel.Info);

            // Step 1: Pre-delete Form/View Unwiring
            if (attrsToDelete.Count > 0 || relsToDelete.Count > 0 || scriptsToDelete.Count > 0 || tablesToDelete.Count > 0)
            {
                Progress(10, "Step 1/5: Unwiring components marked for deletion from forms and views...");
                UnwireDeletedComponentsFromFormsAndViews(attrsToDelete, relsToDelete, scriptsToDelete, tablesToDelete);
            }

            // Step 2: Execute Deletions
            Progress(25, "Step 2/5: Executing deletions in Dataverse...");
            ExecuteDeltaDeletions(attrsToDelete, relsToDelete, scriptsToDelete, tablesToDelete, rulesToDelete);

            // Step 3: Execute Creations
            Progress(45, "Step 3/5: Executing creations (tables, columns, relationships)...");
            ExecuteDeltaCreations(tablesToCreate, attrsToCreate, relsToCreate, plan.Solution.UniqueName);

            // Step 4: Execute Updates
            Progress(65, "Step 4/5: Executing updates (attributes, choice options, scripts, business rules, form layouts)...");
            ExecuteDeltaUpdates(tablesToUpdate, attrsToUpdate, scriptsToDeploy, rulesToDeploy, plan);

            // Step 5: Update SiteMap & Final Publish
            Progress(85, "Step 5/5: Updating navigation & publishing all customizations...");
            if (plan.Solution.AddToSiteMap && (tablesToCreate.Count > 0 || tablesToDelete.Count > 0))
            {
                UpdateSiteMapNavigation(plan);
            }

            try
            {
                _service.Execute(new PublishAllXmlRequest());
                Log("All delta customizations published successfully!", LogLevel.Success);
            }
            catch (Exception ex)
            {
                Log("Notice publishing customizations: " + ex.Message, LogLevel.Warning);
            }

            // Step 6: Reset in-memory states to Unchanged and purge Delete items
            ResetDeltaPlanStates(plan, tablesToDelete, attrsToDelete, relsToDelete, scriptsToDelete, rulesToDelete);

            Progress(100, "Delta deployment completed successfully!");
            Log("Delta changes successfully applied and live in Dataverse!", LogLevel.Success);
        }

        private void UnwireDeletedComponentsFromFormsAndViews(
            List<Tuple<TablePlan, AttributePlan>> attrsToDelete,
            List<Tuple<TablePlan, RelationshipPlan>> relsToDelete,
            List<Tuple<TablePlan, ClientScriptPlan>> scriptsToDelete,
            List<TablePlan> tablesToDelete)
        {
            var affectedTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in attrsToDelete) affectedTables.Add(item.Item1.SchemaName);
            foreach (var item in relsToDelete) affectedTables.Add(item.Item1.SchemaName);
            foreach (var item in scriptsToDelete) affectedTables.Add(item.Item1.SchemaName);
            foreach (var item in tablesToDelete) affectedTables.Add(item.SchemaName);

            var deletedAttrNames = new HashSet<string>(attrsToDelete.Select(a => a.Item2.SchemaName.ToLowerInvariant().Trim()), StringComparer.OrdinalIgnoreCase);
            var deletedRelNames = new HashSet<string>(relsToDelete.Select(r => r.Item2.RelationshipSchemaName.ToLowerInvariant().Trim()), StringComparer.OrdinalIgnoreCase);
            var deletedScriptNames = new HashSet<string>(scriptsToDelete.Select(s => s.Item2.ScriptName.ToLowerInvariant().Trim()), StringComparer.OrdinalIgnoreCase);
            var deletedTableNames = new HashSet<string>(tablesToDelete.Select(t => t.SchemaName.ToLowerInvariant().Trim()), StringComparer.OrdinalIgnoreCase);

            foreach (var tableName in affectedTables)
            {
                if (string.IsNullOrWhiteSpace(tableName)) continue;
                string lowerTable = tableName.ToLowerInvariant().Trim();

                try
                {
                    var qForms = new QueryExpression("systemform")
                    {
                        ColumnSet = new ColumnSet("formid", "name", "formxml", "type")
                    };
                    qForms.Criteria.AddCondition("objecttypecode", ConditionOperator.Equal, lowerTable);
                    var forms = _service.RetrieveMultiple(qForms);

                    bool anyFormUpdated = false;
                    foreach (var formEntity in forms.Entities)
                    {
                        string formXml = formEntity.GetAttributeValue<string>("formxml");
                        if (string.IsNullOrWhiteSpace(formXml)) continue;

                        var doc = XDocument.Parse(formXml);
                        bool formModified = false;

                        // Remove <cell> referencing deleted attributes or subgrids
                        var cellsToRemove = doc.Descendants()
                            .Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase))
                            .Where(cell =>
                            {
                                var control = cell.Descendants().FirstOrDefault(c => c.Name.LocalName.Equals("control", StringComparison.OrdinalIgnoreCase));
                                if (control == null) return false;

                                string datafield = (string)control.Attribute("datafieldname");
                                if (!string.IsNullOrEmpty(datafield) && deletedAttrNames.Contains(datafield.ToLowerInvariant().Trim()))
                                    return true;

                                string ctrlId = (string)control.Attribute("id");
                                if (!string.IsNullOrEmpty(ctrlId) && deletedAttrNames.Contains(ctrlId.ToLowerInvariant().Trim()))
                                    return true;

                                var parameters = control.Descendants().FirstOrDefault(p => p.Name.LocalName.Equals("parameters", StringComparison.OrdinalIgnoreCase));
                                if (parameters != null)
                                {
                                    var targetEntity = parameters.Descendants().FirstOrDefault(t => t.Name.LocalName.Equals("TargetEntityType", StringComparison.OrdinalIgnoreCase));
                                    if (targetEntity != null && !string.IsNullOrEmpty(targetEntity.Value) && deletedTableNames.Contains(targetEntity.Value.ToLowerInvariant().Trim()))
                                        return true;

                                    var relName = parameters.Descendants().FirstOrDefault(r => r.Name.LocalName.Equals("RelationshipName", StringComparison.OrdinalIgnoreCase));
                                    if (relName != null && !string.IsNullOrEmpty(relName.Value) && deletedRelNames.Contains(relName.Value.ToLowerInvariant().Trim()))
                                        return true;
                                }

                                return false;
                            })
                            .ToList();

                        foreach (var cell in cellsToRemove)
                        {
                            var parentRow = cell.Parent;
                            cell.Remove();
                            formModified = true;

                            if (parentRow != null && !parentRow.Elements().Any(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)))
                            {
                                var parentSec = parentRow.Parent;
                                parentRow.Remove();
                                if (parentSec != null)
                                {
                                    var rowsContainer = parentSec.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("rows", StringComparison.OrdinalIgnoreCase));
                                    if (rowsContainer != null && !rowsContainer.Elements().Any())
                                    {
                                        parentSec.Remove();
                                    }
                                }
                            }
                        }

                        // Remove formLibraries matching deleted scripts
                        var formLibs = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("formLibraries", StringComparison.OrdinalIgnoreCase));
                        if (formLibs != null)
                        {
                            var libsToRemove = formLibs.Descendants()
                                .Where(l => l.Name.LocalName.Equals("Library", StringComparison.OrdinalIgnoreCase))
                                .Where(l =>
                                {
                                    string libName = (string)l.Attribute("name");
                                    return !string.IsNullOrEmpty(libName) && deletedScriptNames.Contains(libName.ToLowerInvariant().Trim());
                                })
                                .ToList();

                            foreach (var lib in libsToRemove)
                            {
                                lib.Remove();
                                formModified = true;
                            }

                            if (!formLibs.Elements().Any())
                            {
                                formLibs.Remove();
                            }
                        }

                        // Remove handlers matching deleted scripts
                        var eventsElem = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("events", StringComparison.OrdinalIgnoreCase));
                        if (eventsElem != null)
                        {
                            var handlersToRemove = eventsElem.Descendants()
                                .Where(e => e.Name.LocalName.Equals("Handler", StringComparison.OrdinalIgnoreCase))
                                .Where(h =>
                                {
                                    string libName = (string)h.Attribute("libraryName");
                                    return !string.IsNullOrEmpty(libName) && deletedScriptNames.Contains(libName.ToLowerInvariant().Trim());
                                })
                                .ToList();

                            foreach (var h in handlersToRemove)
                            {
                                var parentHandlers = h.Parent;
                                h.Remove();
                                formModified = true;

                                if (parentHandlers != null && !parentHandlers.Elements().Any())
                                {
                                    var evt = parentHandlers.Parent;
                                    if (evt != null) evt.Remove();
                                }
                            }

                            if (!eventsElem.Elements().Any())
                            {
                                eventsElem.Remove();
                            }
                        }

                        if (formModified)
                        {
                            var updateForm = new Entity("systemform") { Id = formEntity.Id };
                            updateForm["formxml"] = doc.ToString(SaveOptions.DisableFormatting);
                            _service.Update(updateForm);
                            anyFormUpdated = true;
                            Log(string.Format("Unwired deleted controls from form '{0}' on '{1}'.", formEntity.GetAttributeValue<string>("name"), lowerTable), LogLevel.Info);
                        }
                    }

                    // 2. Unwire from savedquery (views)
                    var qViews = new QueryExpression("savedquery")
                    {
                        ColumnSet = new ColumnSet("savedqueryid", "name", "layoutxml", "fetchxml")
                    };
                    qViews.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, lowerTable);
                    var views = _service.RetrieveMultiple(qViews);

                    foreach (var view in views.Entities)
                    {
                        string layoutXml = view.GetAttributeValue<string>("layoutxml");
                        string fetchXml = view.GetAttributeValue<string>("fetchxml");
                        bool viewModified = false;

                        if (!string.IsNullOrWhiteSpace(layoutXml))
                        {
                            var docLayout = XDocument.Parse(layoutXml);
                            var cellsToRemove = docLayout.Descendants()
                                .Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase))
                                .Where(c =>
                                {
                                    string name = (string)c.Attribute("name");
                                    return !string.IsNullOrEmpty(name) && deletedAttrNames.Contains(name.ToLowerInvariant().Trim());
                                })
                                .ToList();

                            if (cellsToRemove.Count > 0)
                            {
                                foreach (var c in cellsToRemove) c.Remove();
                                layoutXml = docLayout.ToString(SaveOptions.DisableFormatting);
                                viewModified = true;
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(fetchXml))
                        {
                            var docFetch = XDocument.Parse(fetchXml);
                            var attrsToRemove = docFetch.Descendants()
                                .Where(e => e.Name.LocalName.Equals("attribute", StringComparison.OrdinalIgnoreCase))
                                .Where(a =>
                                {
                                    string name = (string)a.Attribute("name");
                                    return !string.IsNullOrEmpty(name) && deletedAttrNames.Contains(name.ToLowerInvariant().Trim());
                                })
                                .ToList();

                            if (attrsToRemove.Count > 0)
                            {
                                foreach (var a in attrsToRemove) a.Remove();
                                fetchXml = docFetch.ToString(SaveOptions.DisableFormatting);
                                viewModified = true;
                            }
                        }

                        if (viewModified)
                        {
                            var updateView = new Entity("savedquery") { Id = view.Id };
                            updateView["layoutxml"] = layoutXml;
                            updateView["fetchxml"] = fetchXml;
                            _service.Update(updateView);
                            anyFormUpdated = true;
                        }
                    }

                    // Publish the entity immediately so Dataverse unblocks the attribute/relationship delete
                    if (anyFormUpdated)
                    {
                        try
                        {
                            var pubReq = new PublishXmlRequest
                            {
                                ParameterXml = string.Format("<importexportxml><entities><entity>{0}</entity></entities></importexportxml>", lowerTable)
                            };
                            _service.Execute(pubReq);
                            Log(string.Format("Published form/view unwiring for table '{0}'.", lowerTable), LogLevel.Info);
                        }
                        catch (Exception pubEx)
                        {
                            Log(string.Format("Notice publishing table '{0}' unwiring: {1}", lowerTable, pubEx.Message), LogLevel.Warning);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice during unwiring on '{0}': {1}", tableName, ex.Message), LogLevel.Warning);
                }
            }
        }

        private void ExecuteDeltaDeletions(
            List<Tuple<TablePlan, AttributePlan>> attrsToDelete,
            List<Tuple<TablePlan, RelationshipPlan>> relsToDelete,
            List<Tuple<TablePlan, ClientScriptPlan>> scriptsToDelete,
            List<TablePlan> tablesToDelete,
            List<Tuple<TablePlan, BusinessRulePlan>> rulesToDelete = null)
        {
            // 0. Delete Native Business Rules
            if (rulesToDelete != null)
            {
                foreach (var item in rulesToDelete)
                {
                    var table = item.Item1;
                    var rule = item.Item2;
                    if (table != null && rule != null)
                    {
                        DeleteNativeDataverseBusinessRule(table, table.SchemaName.ToLowerInvariant().Trim(), rule.RuleId, rule.Name);
                    }
                }
            }
            // 1. Delete Relationships
            foreach (var item in relsToDelete)
            {
                var rel = item.Item2;
                string relName = rel.RelationshipSchemaName;
                if (!string.IsNullOrWhiteSpace(relName))
                {
                    try
                    {
                        _service.Execute(new DeleteRelationshipRequest { Name = relName.Trim() });
                        Log(string.Format("Deleted relationship '{0}'.", relName), LogLevel.Success);
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("Notice deleting relationship '{0}': {1}", relName, ex.Message), LogLevel.Warning);
                    }
                }
            }

            // 2. Delete Attributes
            foreach (var item in attrsToDelete)
            {
                var table = item.Item1;
                var attr = item.Item2;
                string attrName = attr.SchemaName.ToLowerInvariant().Trim();

                if (attrName.EndsWith("_base", StringComparison.OrdinalIgnoreCase) ||
                    attrName.EndsWith("name", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    _service.Execute(new DeleteAttributeRequest
                    {
                        EntityLogicalName = table.SchemaName.ToLowerInvariant().Trim(),
                        LogicalName = attrName
                    });
                    Log(string.Format("Deleted column '{0}' from '{1}'.", attrName, table.DisplayName), LogLevel.Success);
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice deleting column '{0}' from '{1}': {2}", attrName, table.SchemaName, ex.Message), LogLevel.Warning);
                }
            }

            // 3. Delete WebResources
            foreach (var item in scriptsToDelete)
            {
                var script = item.Item2;
                string scriptName = script.ScriptName;
                if (!string.IsNullOrWhiteSpace(scriptName))
                {
                    try
                    {
                        var q = new QueryExpression("webresource")
                        {
                            ColumnSet = new ColumnSet("webresourceid", "name")
                        };
                        q.Criteria.AddCondition("name", ConditionOperator.Equal, scriptName.Trim());
                        var wrs = _service.RetrieveMultiple(q);
                        foreach (var wr in wrs.Entities)
                        {
                            _service.Delete("webresource", wr.Id);
                            Log(string.Format("Deleted WebResource '{0}'.", scriptName), LogLevel.Success);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("Notice deleting WebResource '{0}': {1}", scriptName, ex.Message), LogLevel.Warning);
                    }
                }
            }

            // 4. Delete Tables
            foreach (var table in tablesToDelete)
            {
                string tableName = table.SchemaName.ToLowerInvariant().Trim();
                try
                {
                    _service.Execute(new DeleteEntityRequest { LogicalName = tableName });
                    Log(string.Format("Deleted table '{0}' ({1}).", table.DisplayName, tableName), LogLevel.Success);
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice deleting table '{0}': {1}", tableName, ex.Message), LogLevel.Warning);
                }
            }
        }

        private void ExecuteDeltaCreations(
            List<TablePlan> tablesToCreate,
            List<Tuple<TablePlan, AttributePlan>> attrsToCreate,
            List<Tuple<TablePlan, RelationshipPlan>> relsToCreate,
            string solutionUniqueName)
        {
            // 1. Create Tables
            foreach (var table in tablesToCreate)
            {
                EnsureTable(table, solutionUniqueName);
            }

            // 2. Create Attributes
            foreach (var item in attrsToCreate)
            {
                var table = item.Item1;
                var attr = item.Item2;
                string tableLogicalName = table.SchemaName.ToLowerInvariant().Trim();
                string attrSchemaName = attr.SchemaName.ToLowerInvariant().Trim();

                if (string.Equals(attr.DataType, "Lookup", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!attrSchemaName.Contains("_"))
                {
                    Log(string.Format("Skipping non-prefixed attribute '{0}' on '{1}'.", attrSchemaName, tableLogicalName), LogLevel.Info);
                    continue;
                }

                try
                {
                    var metadata = BuildAttributeMetadata(attr);
                    _service.Execute(new CreateAttributeRequest
                    {
                        EntityName = tableLogicalName,
                        Attribute = metadata
                    });
                    Log(string.Format("Created column '{0}' ({1}, {2}) on '{3}'.", attr.DisplayName, attrSchemaName, attr.DataType, tableLogicalName), LogLevel.Success);
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice creating column '{0}' on '{1}': {2}", attrSchemaName, tableLogicalName, ex.Message), LogLevel.Warning);
                }
            }

            // 3. Create Relationships
            foreach (var item in relsToCreate)
            {
                var table = item.Item1;
                var rel = item.Item2;
                CreateSingleRelationship(table, rel);
            }
        }

        private void ExecuteDeltaUpdates(
            List<TablePlan> tablesToUpdate,
            List<Tuple<TablePlan, AttributePlan>> attrsToUpdate,
            List<Tuple<TablePlan, ClientScriptPlan>> scriptsToDeploy,
            List<Tuple<TablePlan, BusinessRulePlan>> rulesToDeploy,
            SolutionPlan plan)
        {
            // 0. Deploy / Update Native Dataverse Business Rules (workflow category = 2 + processtrigger)
            if (rulesToDeploy != null)
            {
                string solUnique = (plan != null && plan.Solution != null && !string.IsNullOrWhiteSpace(plan.Solution.UniqueName))
                    ? plan.Solution.UniqueName
                    : "Default";
                foreach (var item in rulesToDeploy)
                {
                    var table = item.Item1;
                    var rule = item.Item2;
                    if (table == null || rule == null) continue;
                    string tableLogical = table.SchemaName.ToLowerInvariant().Trim();
                    var contract = DataverseAtomicArsenal.BuildContractFromBusinessRulePlan(table, rule);
                    UpsertNativeDataverseBusinessRule(table, tableLogical, solUnique, rule, contract);
                }
            }
            // 1. Update Attributes
            foreach (var item in attrsToUpdate)
            {
                var table = item.Item1;
                var attr = item.Item2;
                string tableLogical = table.SchemaName.ToLowerInvariant().Trim();
                string attrLogical = attr.SchemaName.ToLowerInvariant().Trim();

                try
                {
                    var req = new RetrieveAttributeRequest
                    {
                        EntityLogicalName = tableLogical,
                        LogicalName = attrLogical,
                        RetrieveAsIfPublished = true
                    };
                    var resp = (RetrieveAttributeResponse)_service.Execute(req);
                    var currentMeta = resp.AttributeMetadata;

                    if (currentMeta != null)
                    {
                        currentMeta.DisplayName = CreateLabel(attr.DisplayName);
                        currentMeta.Description = CreateLabel(attr.Description ?? attr.DisplayName);
                        currentMeta.RequiredLevel = new AttributeRequiredLevelManagedProperty(
                            attr.IsRequired ? AttributeRequiredLevel.ApplicationRequired : AttributeRequiredLevel.None);

                        if (currentMeta is StringAttributeMetadata && attr.MaxLength.HasValue && attr.MaxLength.Value > 0)
                        {
                            ((StringAttributeMetadata)currentMeta).MaxLength = attr.MaxLength.Value;
                        }

                        _service.Execute(new UpdateAttributeRequest
                        {
                            EntityName = tableLogical,
                            Attribute = currentMeta
                        });
                        Log(string.Format("Updated column '{0}' on '{1}'.", attr.DisplayName, tableLogical), LogLevel.Success);

                        // If Picklist/Choice, insert any new options
                        if (currentMeta is PicklistAttributeMetadata && attr.ChoiceOptions != null && attr.ChoiceOptions.Count > 0)
                        {
                            var picklist = (PicklistAttributeMetadata)currentMeta;
                            var existingOptionLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            if (picklist.OptionSet != null && picklist.OptionSet.Options != null)
                            {
                                foreach (var opt in picklist.OptionSet.Options)
                                {
                                    if (opt.Label != null && opt.Label.UserLocalizedLabel != null && !string.IsNullOrEmpty(opt.Label.UserLocalizedLabel.Label))
                                    {
                                        existingOptionLabels.Add(opt.Label.UserLocalizedLabel.Label);
                                    }
                                }
                            }

                            foreach (var optLabel in attr.ChoiceOptions)
                            {
                                if (!string.IsNullOrWhiteSpace(optLabel) && !existingOptionLabels.Contains(optLabel.Trim()))
                                {
                                    try
                                    {
                                        var insertOpt = new InsertOptionValueRequest
                                        {
                                            EntityLogicalName = tableLogical,
                                            AttributeLogicalName = attrLogical,
                                            Label = CreateLabel(optLabel.Trim())
                                        };
                                        _service.Execute(insertOpt);
                                        Log(string.Format("Added choice option '{0}' to '{1}.{2}'.", optLabel, tableLogical, attrLogical), LogLevel.Success);
                                    }
                                    catch (Exception optEx)
                                    {
                                        Log(string.Format("Notice inserting choice option '{0}': {1}", optLabel, optEx.Message), LogLevel.Warning);
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice updating column '{0}' on '{1}': {2}", attrLogical, tableLogical, ex.Message), LogLevel.Warning);
                }
            }

            // 2. Deploy / Update WebResources
            foreach (var item in scriptsToDeploy)
            {
                var table = item.Item1;
                CreateFormScriptWebResource(table, plan.Solution.UniqueName, plan.Solution.PublisherPrefix);
            }

            // 3. Update Form Layouts for only TOUCHED tables in Delta deployment
            var tablesNeedingFormUpdate = new HashSet<TablePlan>();
            foreach (var t in tablesToUpdate) tablesNeedingFormUpdate.Add(t);
            foreach (var item in attrsToUpdate) tablesNeedingFormUpdate.Add(item.Item1);
            foreach (var item in scriptsToDeploy) tablesNeedingFormUpdate.Add(item.Item1);

            foreach (var t in plan.Tables)
            {
                if (t.Action != ComponentAction.Unchanged)
                {
                    tablesNeedingFormUpdate.Add(t);
                }
                else if (t.Attributes != null && t.Attributes.Any(a => a.Action != ComponentAction.Unchanged))
                {
                    tablesNeedingFormUpdate.Add(t);
                }
                else if (t.Relationships != null && t.Relationships.Any(r => r.Action != ComponentAction.Unchanged))
                {
                    tablesNeedingFormUpdate.Add(t);
                }
                else if (t.ClientScripts != null && t.ClientScripts.Any(s => s.Action != ComponentAction.Unchanged))
                {
                    tablesNeedingFormUpdate.Add(t);
                }
                else if (t.FormOperations != null && t.FormOperations.Count > 0)
                {
                    tablesNeedingFormUpdate.Add(t);
                }
                else if (t.ScriptPatches != null && t.ScriptPatches.Count > 0)
                {
                    tablesNeedingFormUpdate.Add(t);
                }
            }

            foreach (var table in tablesNeedingFormUpdate)
            {
                string scriptName = null;
                if (table.ClientScripts != null && table.ClientScripts.Count > 0)
                {
                    scriptName = table.ClientScripts[0].ScriptName;
                }
                ArrangeMainFormLayout(table, plan.Solution.FormColumnsPerRow, scriptName, plan);
            }

            // 4. Update Entity Grid Views (savedquery) ONLY for touched, created, or updated tables in Delta deployment
            var tablesNeedingViewUpdate = new HashSet<TablePlan>();
            foreach (var t in tablesNeedingFormUpdate) tablesNeedingViewUpdate.Add(t);
            foreach (var t in plan.Tables)
            {
                if (t.Action == ComponentAction.Create || t.Action == ComponentAction.Update)
                {
                    tablesNeedingViewUpdate.Add(t);
                }
            }

            foreach (var table in tablesNeedingViewUpdate)
            {
                ConfigureViewsForTable(table, plan);
            }
        }

        private void ResetDeltaPlanStates(
            SolutionPlan plan,
            List<TablePlan> tablesToDelete,
            List<Tuple<TablePlan, AttributePlan>> attrsToDelete,
            List<Tuple<TablePlan, RelationshipPlan>> relsToDelete,
            List<Tuple<TablePlan, ClientScriptPlan>> scriptsToDelete,
            List<Tuple<TablePlan, BusinessRulePlan>> rulesToDelete = null)
        {
            foreach (var t in tablesToDelete)
            {
                plan.Tables.Remove(t);
            }

            foreach (var item in attrsToDelete)
            {
                if (item.Item1.Attributes != null) item.Item1.Attributes.Remove(item.Item2);
            }

            foreach (var item in relsToDelete)
            {
                if (item.Item1.Relationships != null) item.Item1.Relationships.Remove(item.Item2);
            }

            foreach (var item in scriptsToDelete)
            {
                if (item.Item1.ClientScripts != null) item.Item1.ClientScripts.Remove(item.Item2);
            }

            if (rulesToDelete != null)
            {
                foreach (var item in rulesToDelete)
                {
                    if (item.Item1.BusinessRules != null) item.Item1.BusinessRules.Remove(item.Item2);
                }
            }

            foreach (var t in plan.Tables)
            {
                t.Action = ComponentAction.Unchanged;
                if (t.Attributes != null)
                {
                    foreach (var a in t.Attributes) a.Action = ComponentAction.Unchanged;
                }
                if (t.Relationships != null)
                {
                    foreach (var r in t.Relationships) r.Action = ComponentAction.Unchanged;
                }
                if (t.FormOperations != null) t.FormOperations.Clear();
                if (t.ScriptPatches != null) t.ScriptPatches.Clear();
                if (t.ClientScripts != null)
                {
                    foreach (var s in t.ClientScripts)
                    {
                        s.Action = ComponentAction.Unchanged;
                        if (s.ScriptPatches != null) s.ScriptPatches.Clear();
                    }
                }
                if (t.BusinessRules != null)
                {
                    foreach (var b in t.BusinessRules)
                    {
                        if (b != null) b.Action = ComponentAction.Unchanged;
                    }
                }
            }
        }

        #endregion

        #region Language Detection & Labels

        private void DetectOrganizationLanguages()
        {
            try
            {
                var q = new QueryExpression("organization")
                {
                    ColumnSet = new ColumnSet("languagecode"),
                    TopCount = 1
                };
                var results = _service.RetrieveMultiple(q);
                if (results.Entities.Count > 0 && results.Entities[0].Contains("languagecode"))
                {
                    _baseLanguageCode = results.Entities[0].GetAttributeValue<int>("languagecode");
                    Log(string.Format("Detected Organization Base Language Code: {0}", _baseLanguageCode), LogLevel.Info);
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice detecting organization base language: {0}. Defaulting to 1033.", ex.Message), LogLevel.Warning);
                _baseLanguageCode = 1033;
            }

            try
            {
                var langReq = new RetrieveProvisionedLanguagesRequest();
                var langResp = (RetrieveProvisionedLanguagesResponse)_service.Execute(langReq);
                if (langResp.RetrieveProvisionedLanguages != null && langResp.RetrieveProvisionedLanguages.Length > 0)
                {
                    _provisionedLanguages = new List<int>(langResp.RetrieveProvisionedLanguages);
                }
            }
            catch
            {
                _provisionedLanguages = new List<int> { _baseLanguageCode };
            }

            if (!_provisionedLanguages.Contains(_baseLanguageCode))
            {
                _provisionedLanguages.Add(_baseLanguageCode);
            }
        }

        private Label CreateLabel(string text)
        {
            if (string.IsNullOrEmpty(text)) text = " ";
            var label = new Label(text, _baseLanguageCode);

            if (_provisionedLanguages != null)
            {
                foreach (int lang in _provisionedLanguages)
                {
                    if (lang != _baseLanguageCode)
                    {
                        try
                        {
                            label.LocalizedLabels.Add(new LocalizedLabel(text, lang));
                        }
                        catch
                        {
                            // Ignore duplicates
                        }
                    }
                }
            }

            return label;
        }

        #endregion

        #region Publisher & Solution

        private Guid EnsurePublisher(SolutionMetadataPlan solution)
        {
            string prefix = (solution.PublisherPrefix ?? "ai").ToLowerInvariant().Trim();
            string pubUniqueName = (prefix + "_publisher").Trim();

            // Query existing publisher by prefix
            var q = new QueryExpression("publisher")
            {
                ColumnSet = new ColumnSet("publisherid", "uniquename", "customizationprefix"),
                Criteria = new FilterExpression(LogicalOperator.Or)
            };
            q.Criteria.AddCondition("customizationprefix", ConditionOperator.Equal, prefix);
            q.Criteria.AddCondition("uniquename", ConditionOperator.Equal, pubUniqueName);

            var results = _service.RetrieveMultiple(q);
            if (results.Entities.Count > 0)
            {
                Guid id = results.Entities[0].Id;
                Log(string.Format("Using existing Publisher '{0}' (Prefix: {1}).", results.Entities[0].GetAttributeValue<string>("uniquename"), prefix), LogLevel.Info);
                return id;
            }

            // Create new publisher
            Log(string.Format("Creating new Publisher '{0}' with prefix '{1}'...", pubUniqueName, prefix), LogLevel.Info);
            var pub = new Entity("publisher");
            pub["uniquename"] = pubUniqueName;
            pub["friendlyname"] = string.IsNullOrWhiteSpace(solution.PublisherName) ? (prefix.ToUpperInvariant() + " Publisher") : solution.PublisherName;
            pub["customizationprefix"] = prefix;

            Guid createdId = _service.Create(pub);
            Log(string.Format("Publisher '{0}' created successfully.", pubUniqueName), LogLevel.Success);
            return createdId;
        }

        private void EnsureSolution(SolutionMetadataPlan solution, Guid publisherId)
        {
            string uniqueName = solution.UniqueName.Trim();

            var q = new QueryExpression("solution")
            {
                ColumnSet = new ColumnSet("solutionid", "uniquename", "friendlyname", "version"),
                Criteria = new FilterExpression()
            };
            q.Criteria.AddCondition("uniquename", ConditionOperator.Equal, uniqueName);

            var results = _service.RetrieveMultiple(q);
            if (results.Entities.Count > 0)
            {
                var existing = results.Entities[0];
                string currentVer = existing.GetAttributeValue<string>("version");
                string targetVer = string.IsNullOrWhiteSpace(solution.Version) ? "1.0.0.0" : solution.Version.Trim();
                Log(string.Format("Found existing Solution '{0}' (Installed: {1}). Updating to Version: {2}...", uniqueName, currentVer ?? "1.0.0.0", targetVer), LogLevel.Info);

                var updateSol = new Entity("solution");
                updateSol.Id = existing.Id;
                updateSol["version"] = targetVer;
                if (!string.IsNullOrWhiteSpace(solution.DisplayName)) updateSol["friendlyname"] = solution.DisplayName;
                _service.Update(updateSol);
                Log(string.Format("Solution '{0}' updated to Version: {1}.", uniqueName, targetVer), LogLevel.Success);
                return;
            }

            Log(string.Format("Creating Solution '{0}' ({1})...", uniqueName, solution.DisplayName), LogLevel.Info);
            var sol = new Entity("solution");
            sol["uniquename"] = uniqueName;
            sol["friendlyname"] = solution.DisplayName;
            sol["publisherid"] = new EntityReference("publisher", publisherId);
            sol["version"] = string.IsNullOrWhiteSpace(solution.Version) ? "1.0.0.0" : solution.Version.Trim();
            sol["description"] = solution.Description ?? "Created by Text-to-Solution AI";

            _service.Create(sol);
            Log(string.Format("Solution '{0}' created successfully.", uniqueName), LogLevel.Success);
        }

        #endregion

        #region Tables & Attributes

        private void EnsureTable(TablePlan table, string solutionUniqueName)
        {
            string schemaName = table.SchemaName.ToLowerInvariant().Trim();
            string primaryAttrName = string.IsNullOrWhiteSpace(table.PrimaryAttributeName) 
                ? (schemaName + "name") 
                : table.PrimaryAttributeName.ToLowerInvariant().Trim();

            bool exists = false;
            try
            {
                var retrieveReq = new RetrieveEntityRequest
                {
                    LogicalName = schemaName,
                    EntityFilters = EntityFilters.Entity
                };
                var resp = (RetrieveEntityResponse)_service.Execute(retrieveReq);
                if (resp.EntityMetadata != null)
                {
                    exists = true;
                    Log(string.Format("Table '{0}' ({1}) already exists in Dataverse.", table.DisplayName, schemaName), LogLevel.Info);
                }
            }
            catch (FaultException)
            {
                exists = false;
            }
            catch (Exception)
            {
                exists = false;
            }

            if (!exists)
            {
                Log(string.Format("Creating Table '{0}' ({1})...", table.DisplayName, schemaName), LogLevel.Info);

                var createEntityReq = new CreateEntityRequest
                {
                    Entity = new EntityMetadata
                    {
                        SchemaName = schemaName,
                        DisplayName = CreateLabel(table.DisplayName),
                        DisplayCollectionName = CreateLabel(string.IsNullOrWhiteSpace(table.PluralName) ? (table.DisplayName + "s") : table.PluralName),
                        Description = CreateLabel(table.Description ?? table.DisplayName),
                        OwnershipType = OwnershipTypes.UserOwned,
                        IsActivity = false
                    },
                    PrimaryAttribute = new StringAttributeMetadata
                    {
                        SchemaName = primaryAttrName,
                        DisplayName = CreateLabel(string.IsNullOrWhiteSpace(table.PrimaryAttributeDisplayName) ? "Name" : table.PrimaryAttributeDisplayName),
                        RequiredLevel = new AttributeRequiredLevelManagedProperty(AttributeRequiredLevel.ApplicationRequired),
                        MaxLength = 150,
                        FormatName = StringFormatName.Text,
                        Description = CreateLabel("Primary Name column")
                    }
                };

                _service.Execute(createEntityReq);
                Log(string.Format("Table '{0}' created successfully.", table.DisplayName), LogLevel.Success);
            }

            // Add entity to solution
            try
            {
                var addCompReq = new AddSolutionComponentRequest
                {
                    ComponentType = 1, // 1 = Entity
                    ComponentId = GetEntityMetadataId(schemaName),
                    SolutionUniqueName = solutionUniqueName,
                    AddRequiredComponents = false,
                    DoNotIncludeSubcomponents = false
                };
                _service.Execute(addCompReq);
                Log(string.Format("Added table '{0}' to solution '{1}'.", schemaName, solutionUniqueName), LogLevel.Info);
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice adding table '{0}' to solution: {1}", schemaName, ex.Message), LogLevel.Warning);
            }
        }

        private Guid GetEntityMetadataId(string logicalName)
        {
            var req = new RetrieveEntityRequest
            {
                LogicalName = logicalName,
                EntityFilters = EntityFilters.Entity
            };
            var resp = (RetrieveEntityResponse)_service.Execute(req);
            return resp.EntityMetadata.MetadataId.GetValueOrDefault();
        }

        private void CreateAttributesForTable(TablePlan table)
        {
            string tableLogicalName = table.SchemaName.ToLowerInvariant().Trim();

            HashSet<string> existingAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var req = new RetrieveEntityRequest
                {
                    LogicalName = tableLogicalName,
                    EntityFilters = EntityFilters.Attributes
                };
                var resp = (RetrieveEntityResponse)_service.Execute(req);
                if (resp.EntityMetadata != null && resp.EntityMetadata.Attributes != null)
                {
                    foreach (var attr in resp.EntityMetadata.Attributes)
                    {
                        existingAttributes.Add(attr.LogicalName);
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Could not read attributes for '{0}': {1}", tableLogicalName, ex.Message), LogLevel.Warning);
            }

            foreach (var attr in table.Attributes.Where(a => a.IsSelected))
            {
                string attrSchemaName = attr.SchemaName.ToLowerInvariant().Trim();

                if (existingAttributes.Contains(attrSchemaName) || 
                    string.Equals(attrSchemaName, table.PrimaryAttributeName, StringComparison.OrdinalIgnoreCase))
                {
                    Log(string.Format("Attribute '{0}' ({1}) already exists on '{2}', skipping.", attr.DisplayName, attrSchemaName, tableLogicalName), LogLevel.Info);
                    continue;
                }

                if (string.Equals(attr.DataType, "Lookup", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // If attribute schema name doesn't contain an underscore, it cannot be a custom attribute in Dataverse
                if (!attrSchemaName.Contains("_"))
                {
                    Log(string.Format("Skipping non-prefixed system/invalid attribute '{0}' on '{1}'.", attrSchemaName, tableLogicalName), LogLevel.Info);
                    continue;
                }

                try
                {
                    AttributeMetadata metadata = BuildAttributeMetadata(attr);
                    var createAttrReq = new CreateAttributeRequest
                    {
                        EntityName = tableLogicalName,
                        Attribute = metadata
                    };

                    _service.Execute(createAttrReq);
                    Log(string.Format("Created column '{0}' ({1}, {2}) on '{3}'.", attr.DisplayName, attrSchemaName, attr.DataType, tableLogicalName), LogLevel.Success);
                }
                catch (Exception ex)
                {
                    Log(string.Format("Failed to create column '{0}': {1}", attrSchemaName, ex.Message), LogLevel.Error);
                }
            }
        }

        private AttributeMetadata BuildAttributeMetadata(AttributePlan attr)
        {
            AttributeMetadata metadata;
            string type = (attr.DataType ?? "Text").Trim();

            if (type.Equals("MultilineText", StringComparison.OrdinalIgnoreCase))
            {
                metadata = new MemoAttributeMetadata
                {
                    MaxLength = 4000,
                    Format = StringFormat.TextArea
                };
            }
            else if (type.Equals("WholeNumber", StringComparison.OrdinalIgnoreCase))
            {
                metadata = new IntegerAttributeMetadata
                {
                    Format = IntegerFormat.None,
                    MinValue = -2147483648,
                    MaxValue = 2147483647
                };
            }
            else if (type.Equals("Decimal", StringComparison.OrdinalIgnoreCase))
            {
                metadata = new DecimalAttributeMetadata
                {
                    Precision = 2,
                    MinValue = -100000000000m,
                    MaxValue = 100000000000m
                };
            }
            else if (type.Equals("Money", StringComparison.OrdinalIgnoreCase))
            {
                metadata = new MoneyAttributeMetadata
                {
                    Precision = 2,
                    MinValue = -100000000000.0,
                    MaxValue = 100000000000.0
                };
            }
            else if (type.Equals("DateOnly", StringComparison.OrdinalIgnoreCase))
            {
                metadata = new DateTimeAttributeMetadata
                {
                    Format = DateTimeFormat.DateOnly
                };
            }
            else if (type.Equals("DateTime", StringComparison.OrdinalIgnoreCase))
            {
                metadata = new DateTimeAttributeMetadata
                {
                    Format = DateTimeFormat.DateAndTime
                };
            }
            else if (type.Equals("Boolean", StringComparison.OrdinalIgnoreCase))
            {
                string trueText = (_baseLanguageCode == 1036) ? "Oui" : "Yes";
                string falseText = (_baseLanguageCode == 1036) ? "Non" : "No";

                metadata = new BooleanAttributeMetadata
                {
                    OptionSet = new BooleanOptionSetMetadata(
                        new OptionMetadata(CreateLabel(trueText), 1),
                        new OptionMetadata(CreateLabel(falseText), 0)
                    )
                };
            }
            else if (type.Equals("Choice", StringComparison.OrdinalIgnoreCase))
            {
                var picklist = new PicklistAttributeMetadata
                {
                    OptionSet = new OptionSetMetadata
                    {
                        IsGlobal = false,
                        OptionSetType = OptionSetType.Picklist
                    }
                };

                int optVal = 100000000;
                var options = (attr.ChoiceOptions != null && attr.ChoiceOptions.Count > 0)
                    ? attr.ChoiceOptions
                    : new List<string> { "Option 1", "Option 2" };

                foreach (var opt in options)
                {
                    picklist.OptionSet.Options.Add(new OptionMetadata(CreateLabel(opt), optVal++));
                }

                metadata = picklist;
            }
            else
            {
                metadata = new StringAttributeMetadata
                {
                    MaxLength = attr.MaxLength.HasValue ? attr.MaxLength.Value : 150,
                    FormatName = StringFormatName.Text
                };
            }

            metadata.SchemaName = attr.SchemaName.ToLowerInvariant().Trim();
            metadata.DisplayName = CreateLabel(attr.DisplayName);
            metadata.Description = CreateLabel(attr.Description ?? attr.DisplayName);
            metadata.RequiredLevel = new AttributeRequiredLevelManagedProperty(
                attr.IsRequired ? AttributeRequiredLevel.ApplicationRequired : AttributeRequiredLevel.None);

            return metadata;
        }

        private void CreateRelationshipsForTable(TablePlan table)
        {
            if (table.Relationships == null || table.Relationships.Count == 0) return;

            foreach (var rel in table.Relationships.Where(r => r.IsSelected))
            {
                CreateSingleRelationship(table, rel);
            }
        }

        private void CreateSingleRelationship(TablePlan table, RelationshipPlan rel)
        {
            if (rel == null) return;

            var nonChildableEntities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "systemuser", "territory", "businessunit", "transactioncurrency", "organization", "uom", "uomschedule"
            };

            var systemLookupFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "ownerid", "owninguser", "owningbusinessunit", "businessunitid", "transactioncurrencyid", 
                "parentcustomerid", "parentaccountid", "parentcontactid", "regardingobjectid", 
                "createdby", "modifiedby", "managerid"
            };

            string parent = (rel.ParentTable ?? "").ToLowerInvariant().Trim();
            string child = (string.IsNullOrWhiteSpace(rel.ChildTable) ? table.SchemaName : rel.ChildTable).ToLowerInvariant().Trim();
            string lookupSchemaName = (rel.LookupAttributeSchemaName ?? "").ToLowerInvariant().Trim();

            if (string.IsNullOrWhiteSpace(parent) || string.IsNullOrWhiteSpace(child) || string.IsNullOrWhiteSpace(lookupSchemaName))
                return;

            if (nonChildableEntities.Contains(child))
            {
                Log(string.Format("Skipping relationship: Entity '{0}' cannot be the child in a custom relationship.", child), LogLevel.Info);
                return;
            }

            if (systemLookupFields.Contains(lookupSchemaName))
            {
                Log(string.Format("Skipping relationship with native system lookup attribute '{0}'.", lookupSchemaName), LogLevel.Info);
                return;
            }

            if (!lookupSchemaName.Contains("_"))
            {
                Log(string.Format("Skipping lookup '{0}' because custom attributes must contain a publisher prefix.", lookupSchemaName), LogLevel.Warning);
                return;
            }

            string referencedAttr = parent + "id";
            if (parent == "appointment" || parent == "task" || parent == "email" || parent == "phonecall" || parent == "activitypointer")
            {
                referencedAttr = "activityid";
            }

            Log(string.Format("Creating relationship: {0} (1) -> (N) {1} (Lookup: {2})...", parent, child, lookupSchemaName), LogLevel.Info);

            try
            {
                var oneToManyReq = new CreateOneToManyRequest
                {
                    OneToManyRelationship = new OneToManyRelationshipMetadata
                    {
                        ReferencedEntity = parent,
                        ReferencedAttribute = referencedAttr,
                        ReferencingEntity = child,
                        SchemaName = string.Format("{0}_{1}_{2}", parent, child, lookupSchemaName),
                        AssociatedMenuConfiguration = new AssociatedMenuConfiguration
                        {
                            Behavior = AssociatedMenuBehavior.UseCollectionName,
                            Group = AssociatedMenuGroup.Details,
                            Order = 10000
                        },
                        // Referential cascade: allows multiple 1:N lookups without Parental constraint conflicts
                        CascadeConfiguration = new CascadeConfiguration
                        {
                            Assign = CascadeType.NoCascade,
                            Delete = CascadeType.RemoveLink,
                            Merge = CascadeType.NoCascade,
                            Reparent = CascadeType.NoCascade,
                            Share = CascadeType.NoCascade,
                            Unshare = CascadeType.NoCascade,
                            RollupView = CascadeType.NoCascade
                        }
                    },
                    Lookup = new LookupAttributeMetadata
                    {
                        SchemaName = lookupSchemaName,
                        DisplayName = CreateLabel(string.IsNullOrWhiteSpace(rel.LookupAttributeDisplayName) ? "Parent Record" : rel.LookupAttributeDisplayName),
                        Description = CreateLabel(rel.Description ?? "Lookup relationship"),
                        RequiredLevel = new AttributeRequiredLevelManagedProperty(AttributeRequiredLevel.None)
                    }
                };

                _service.Execute(oneToManyReq);
                Log(string.Format("Relationship created for '{0}' -> '{1}'.", child, parent), LogLevel.Success);
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice on relationship ({0}): {1}", lookupSchemaName, ex.Message), LogLevel.Warning);
            }
        }

        #endregion

        #region Form Layout & Section Grouping

        private void ArrangeMainFormLayout(TablePlan table, int columnsPerRow, string scriptWebResourceName, SolutionPlan plan)
        {
            try
            {
                var q = new QueryExpression("systemform")
                {
                    ColumnSet = new ColumnSet("formid", "name", "formxml"),
                    Criteria = new FilterExpression()
                };
                q.Criteria.AddCondition("objecttypecode", ConditionOperator.Equal, table.SchemaName.ToLowerInvariant());
                q.Criteria.AddCondition("type", ConditionOperator.Equal, 2); // 2 = Main form

                var forms = _service.RetrieveMultiple(q);
                if (forms.Entities.Count == 0) return;

                var formEntity = forms.Entities[0];
                string rawXml = formEntity.GetAttributeValue<string>("formxml");
                if (string.IsNullOrWhiteSpace(rawXml)) return;

                var doc = XDocument.Parse(rawXml);
                var tabsContainer = doc.Descendants("tabs").FirstOrDefault();
                if (tabsContainer == null) return;

                var updateForm = new Entity("systemform") { Id = formEntity.Id };

                bool hasFormOperations = table.FormOperations != null && table.FormOperations.Count > 0;
                bool isExistingTable = table.Action != ComponentAction.Create;

                if (hasFormOperations)
                {
                    // SURGICAL STATE-PRESERVING PATCHING (Never wipe the form XML!)
                    ApplyFormOperationsToXml(doc, table.FormOperations, table, plan);

                    if (!string.IsNullOrEmpty(scriptWebResourceName))
                    {
                        AttachScriptToFormEvents(doc, scriptWebResourceName, table, plan);
                    }

                    updateForm["formxml"] = doc.ToString(SaveOptions.DisableFormatting);
                    _service.Update(updateForm);

                    try
                    {
                        var pubReq = new PublishXmlRequest
                        {
                            ParameterXml = string.Format("<importexportxml><entities><entity>{0}</entity></entities></importexportxml>", table.SchemaName.ToLowerInvariant().Trim())
                        };
                        _service.Execute(pubReq);
                    }
                    catch (Exception pubEx)
                    {
                        Log(string.Format("Notice publishing form for '{0}': {1}", table.DisplayName, pubEx.Message), LogLevel.Warning);
                    }

                    Log(string.Format("Surgically applied {0} form operation(s) to '{1}' main form without wiping existing sections.", 
                        table.FormOperations.Count, table.DisplayName), LogLevel.Success);
                    return;
                }
                else if (isExistingTable && (table.FormLayout == null || table.FormLayout.Tabs == null || table.FormLayout.Tabs.Count == 0))
                {
                    // Existing table with no form layout changes requested: do NOT touch form XML tabs!
                    if (!string.IsNullOrEmpty(scriptWebResourceName))
                    {
                        AttachScriptToFormEvents(doc, scriptWebResourceName, table, plan);
                        updateForm["formxml"] = doc.ToString(SaveOptions.DisableFormatting);
                        _service.Update(updateForm);
                    }
                    return;
                }

                // Clear existing tabs to rebuild a pristine enterprise form ONLY when creating a brand new table
                tabsContainer.Elements().Remove();

                string langCode = _baseLanguageCode.ToString();
                bool isFr = (_baseLanguageCode == 1036);

                var selectedAttrs = table.Attributes != null ? table.Attributes.Where(a => a.IsSelected).ToList() : new List<AttributePlan>();
                int detailsCols = 3;
                int validChildrenCount = 0;

                if (table.FormLayout != null && table.FormLayout.Tabs != null && table.FormLayout.Tabs.Count > 0)
                {
                    BuildCustomFormLayoutTabs(tabsContainer, table, scriptWebResourceName, plan, langCode, isFr);
                }
                else
                {
                    string primaryName = string.IsNullOrWhiteSpace(table.PrimaryAttributeName) ? (table.SchemaName + "name") : table.PrimaryAttributeName;
                    string primaryDisplay = string.IsNullOrWhiteSpace(table.PrimaryAttributeDisplayName) ? "Nom" : table.PrimaryAttributeDisplayName;
                var memoAttrs = selectedAttrs.Where(a => string.Equals(a.DataType, "MultilineText", StringComparison.OrdinalIgnoreCase)).ToList();
                var regularAttrs = selectedAttrs.Where(a => !string.Equals(a.DataType, "MultilineText", StringComparison.OrdinalIgnoreCase)).ToList();

                // Segregate Header/Key attributes (Status, Code, Reference, Date, Lookup) for the 2-column section
                var headerAttrs = new List<AttributePlan>();
                var detailsAttrs = new List<AttributePlan>();

                string pkGuid = (table.SchemaName + "id").ToLowerInvariant().Trim();
                foreach (var attr in regularAttrs)
                {
                    if (string.Equals(attr.SchemaName, primaryName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string lower = attr.SchemaName.ToLowerInvariant().Trim();
                    if (lower == pkGuid ||
                        lower == "createdon" || lower == "createdby" || lower == "createdonbehalfby" ||
                        lower == "modifiedon" || lower == "modifiedby" || lower == "modifiedonbehalfby" ||
                        lower == "transactioncurrencyid" || lower == "exchangerate" ||
                        lower == "statecode" || lower == "statuscode" ||
                        lower == "ownerid" || lower == "owningbusinessunit" || lower == "owninguser" || lower == "owningteam" ||
                        lower == "versionnumber" || lower == "importsequencenumber" || lower == "overriddencreatedon" ||
                        lower.EndsWith("_base"))
                    {
                        continue;
                    }

                    if (headerAttrs.Count < 4 && (
                        string.Equals(attr.DataType, "Choice", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(attr.DataType, "Lookup", StringComparison.OrdinalIgnoreCase) ||
                        lower.Contains("statut") || lower.Contains("status") ||
                        lower.Contains("code") || lower.Contains("numero") ||
                        lower.Contains("date") || lower.Contains("phase")))
                    {
                        headerAttrs.Add(attr);
                    }
                    else
                    {
                        detailsAttrs.Add(attr);
                    }
                }

                // =========================================================================
                // TAB 1: GÉNÉRAL (General) - Multi-Section Structured Architecture
                // =========================================================================
                var tabGeneral = new XElement("tab",
                    new XAttribute("name", "tab_general"),
                    new XAttribute("verticallayout", "true"),
                    new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                    new XAttribute("IsUserDefined", "0"),
                    new XElement("labels",
                        new XElement("label",
                            new XAttribute("description", isFr ? "Général" : "General"),
                            new XAttribute("languagecode", langCode)
                        )
                    )
                );

                var sectionsGeneral = new XElement("sections");

                // --- Section 1.1: Synthèse & Identifiants (2 columns side-by-side) ---
                var secSummary = new XElement("section",
                    new XAttribute("name", "sec_summary"),
                    new XAttribute("showlabel", "true"),
                    new XAttribute("showbar", "false"),
                    new XAttribute("columns", "2"),
                    new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                    new XAttribute("IsUserDefined", "0"),
                    new XElement("labels",
                        new XElement("label",
                            new XAttribute("description", isFr ? "Synthèse & Identification" : "Summary & Identification"),
                            new XAttribute("languagecode", langCode)
                        )
                    )
                );

                var summaryCells = new List<XElement>();
                summaryCells.Add(BuildCellXml(primaryName, primaryDisplay, "Text"));

                foreach (var hAttr in headerAttrs)
                {
                    summaryCells.Add(BuildCellXml(hAttr.SchemaName, hAttr.DisplayName, hAttr.DataType));
                }

                // Pad cells to ensure even pairs in 2-column layout
                if (summaryCells.Count % 2 != 0)
                {
                    summaryCells.Add(BuildEmptyCellXml());
                }

                var summaryRows = new XElement("rows");
                for (int i = 0; i < summaryCells.Count; i += 2)
                {
                    summaryRows.Add(new XElement("row", summaryCells[i], summaryCells[i + 1]));
                }
                secSummary.Add(summaryRows);
                sectionsGeneral.Add(secSummary);

                // --- Section 1.2: Informations Détaillées (Dynamic 2 or 3 columns) ---
                detailsCols = 3;
                if (detailsAttrs.Count > 0)
                {
                    detailsCols = detailsAttrs.Count <= 2 ? 2 : 3;
                    var secDetails = new XElement("section",
                        new XAttribute("name", "sec_details"),
                        new XAttribute("showlabel", "true"),
                        new XAttribute("showbar", "false"),
                        new XAttribute("columns", detailsCols.ToString()),
                        new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                        new XAttribute("IsUserDefined", "0"),
                        new XElement("labels",
                            new XElement("label",
                                new XAttribute("description", isFr ? "Données & Paramètres" : "Details & Metrics"),
                                new XAttribute("languagecode", langCode)
                            )
                        )
                    );

                    var detailCells = new List<XElement>();
                    foreach (var dAttr in detailsAttrs)
                    {
                        detailCells.Add(BuildCellXml(dAttr.SchemaName, dAttr.DisplayName, dAttr.DataType));
                    }

                    // Pad to multiple of detailsCols
                    while (detailCells.Count % detailsCols != 0)
                    {
                        detailCells.Add(BuildEmptyCellXml());
                    }

                    var detailRows = new XElement("rows");
                    for (int i = 0; i < detailCells.Count; i += detailsCols)
                    {
                        var row = new XElement("row");
                        for (int c = 0; c < detailsCols; c++)
                        {
                            row.Add(detailCells[i + c]);
                        }
                        detailRows.Add(row);
                    }
                    secDetails.Add(detailRows);
                    sectionsGeneral.Add(secDetails);
                }

                // --- Section 1.3: Notes, Descriptions & Remarques (Full-width 1 column) ---
                if (memoAttrs.Count > 0)
                {
                    var secNotes = new XElement("section",
                        new XAttribute("name", "sec_notes"),
                        new XAttribute("showlabel", "true"),
                        new XAttribute("showbar", "false"),
                        new XAttribute("columns", "1"),
                        new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                        new XAttribute("IsUserDefined", "0"),
                        new XElement("labels",
                            new XElement("label",
                                new XAttribute("description", isFr ? "Notes & Descriptions Détaillées" : "Notes & Descriptions"),
                                new XAttribute("languagecode", langCode)
                            )
                        )
                    );

                    var memoRows = new XElement("rows");
                    foreach (var memo in memoAttrs)
                    {
                        memoRows.Add(new XElement("row", BuildCellXml(memo.SchemaName, memo.DisplayName, "MultilineText")));
                    }
                    secNotes.Add(memoRows);
                    sectionsGeneral.Add(secNotes);
                }

                tabGeneral.Add(new XElement("columns", new XElement("column", new XAttribute("width", "100%"), sectionsGeneral)));
                tabsContainer.Add(tabGeneral);

                // =========================================================================
                // TAB 2: SOUS-GRILLES & RELATIONS (Child Subgrids for 1:N Relationships)
                // Filter strictly to REAL business child records (Commissions, Sub-items, etc.)
                // Never clutter forms with BPF phases, history logs, status tracking, or sub-locations.
                // =========================================================================
                string currentTableSchema = table.SchemaName.ToLowerInvariant();
                var childRelationships = new List<Tuple<TablePlan, RelationshipPlan>>();

                if (plan != null && plan.Tables != null)
                {
                    foreach (var candidateChild in plan.Tables)
                    {
                        if (candidateChild.Relationships == null) continue;
                        foreach (var rel in candidateChild.Relationships)
                        {
                            if (string.Equals(rel.ParentTable, currentTableSchema, StringComparison.OrdinalIgnoreCase))
                            {
                                if (IsImportantBusinessChild(currentTableSchema, candidateChild.SchemaName))
                                {
                                    childRelationships.Add(Tuple.Create(candidateChild, rel));
                                }
                            }
                        }
                    }
                }

                // Deduplicate by child schema and take max 4 important subgrids
                var candidateChildren = childRelationships
                    .GroupBy(c => c.Item1.SchemaName.ToLowerInvariant())
                    .Select(g => g.First())
                    .Take(4)
                    .ToList();

                // Only keep children that have a REAL, valid savedquery ViewId in Dataverse
                var validChildren = new List<Tuple<TablePlan, RelationshipPlan, string>>();
                foreach (var childItem in candidateChildren)
                {
                    string viewId = GetDefaultViewIdForEntity(childItem.Item1.SchemaName);
                    if (!string.IsNullOrEmpty(viewId))
                    {
                        validChildren.Add(Tuple.Create(childItem.Item1, childItem.Item2, viewId));
                    }
                    else
                    {
                        Log(string.Format("Notice: Skipping subgrid for '{0}' on form '{1}' because no active public view exists.", 
                            childItem.Item1.DisplayName, table.DisplayName), LogLevel.Info);
                    }
                }

                if (validChildren.Count > 0)
                {
                    string subgridTabTitle = isFr ? "Éléments Associés" : "Related Records";
                    if (currentTableSchema.Contains("projet") || currentTableSchema.Contains("opportunite"))
                    {
                        subgridTabTitle = isFr ? "Commissions & Éléments Associés" : "Commissions & Related";
                    }

                    var tabSubgrids = new XElement("tab",
                        new XAttribute("name", "tab_related_entities"),
                        new XAttribute("verticallayout", "true"),
                        new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                        new XAttribute("IsUserDefined", "0"),
                        new XElement("labels",
                            new XElement("label",
                                new XAttribute("description", subgridTabTitle),
                                new XAttribute("languagecode", langCode)
                            )
                        )
                    );

                    var subgridSections = new XElement("sections");

                    if (validChildren.Count == 1)
                    {
                        // Single subgrid: clean 1-column full-width
                        var childItem = validChildren[0];
                        var childTable = childItem.Item1;
                        var rel = childItem.Item2;
                        string viewId = childItem.Item3;
                        string subgridId = "subgrid_" + childTable.SchemaName;
                        string subgridTitle = string.IsNullOrWhiteSpace(childTable.PluralName) 
                            ? (childTable.DisplayName + "s") 
                            : childTable.PluralName;

                        var secGrid = new XElement("section",
                            new XAttribute("name", "sec_subgrid_" + childTable.SchemaName),
                            new XAttribute("showlabel", "true"),
                            new XAttribute("showbar", "false"),
                            new XAttribute("columns", "1"),
                            new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("IsUserDefined", "0"),
                            new XElement("labels",
                                new XElement("label",
                                    new XAttribute("description", subgridTitle),
                                    new XAttribute("languagecode", langCode)
                                )
                            ),
                            new XElement("rows",
                                new XElement("row",
                                    BuildSubgridCellXml(subgridId, subgridTitle, currentTableSchema, childTable.SchemaName, rel.LookupAttributeSchemaName, viewId, plan)
                                )
                            )
                        );
                        subgridSections.Add(secGrid);
                    }
                    else
                    {
                        // 2, 3, or 4 subgrids: Structured 2-Column Grid (side-by-side, no endless vertical scrolling)
                        var secGrid = new XElement("section",
                            new XAttribute("name", "sec_subgrids_grid"),
                            new XAttribute("showlabel", "true"),
                            new XAttribute("showbar", "false"),
                            new XAttribute("columns", "2"),
                            new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("IsUserDefined", "0"),
                            new XElement("labels",
                                new XElement("label",
                                    new XAttribute("description", subgridTabTitle),
                                    new XAttribute("languagecode", langCode)
                                )
                            )
                        );

                        var gridCells = new List<XElement>();
                        foreach (var childItem in validChildren)
                        {
                            var childTable = childItem.Item1;
                            var rel = childItem.Item2;
                            string viewId = childItem.Item3;
                            string subgridId = "subgrid_" + childTable.SchemaName;
                            string subgridTitle = string.IsNullOrWhiteSpace(childTable.PluralName)
                                ? (childTable.DisplayName + "s")
                                : childTable.PluralName;

                            gridCells.Add(BuildSubgridCellXml(subgridId, subgridTitle, currentTableSchema, childTable.SchemaName, rel.LookupAttributeSchemaName, viewId, plan));
                        }

                        if (gridCells.Count % 2 != 0)
                        {
                            gridCells.Add(BuildEmptyCellXml());
                        }

                        var gridRows = new XElement("rows");
                        for (int i = 0; i < gridCells.Count; i += 2)
                        {
                            gridRows.Add(new XElement("row", gridCells[i], gridCells[i + 1]));
                        }
                        secGrid.Add(gridRows);
                        subgridSections.Add(secGrid);
                    }

                    tabSubgrids.Add(new XElement("columns", new XElement("column", new XAttribute("width", "100%"), subgridSections)));
                    tabsContainer.Add(tabSubgrids);
                    validChildrenCount = validChildren.Count;
                }
                }

                // =========================================================================
                // FORM HEADER (Top KPI Bar: Status, Owner, CreatedOn)
                // =========================================================================
                var headerElem = doc.Descendants("header").FirstOrDefault();
                if (headerElem != null)
                {
                    var headerRows = headerElem.Descendants("rows").FirstOrDefault();
                    if (headerRows != null)
                    {
                        headerRows.Elements().Remove();
                        var headerRow = new XElement("row");

                        // Add key status or owner to header
                        var statusAttr = selectedAttrs.FirstOrDefault(a => 
                            a.SchemaName.EndsWith("statuscode", StringComparison.OrdinalIgnoreCase) ||
                            a.SchemaName.Contains("statut") || a.SchemaName.Contains("status"));

                        if (statusAttr != null)
                        {
                            headerRow.Add(BuildCellXml(statusAttr.SchemaName, statusAttr.DisplayName, statusAttr.DataType));
                        }

                        // Add Owner or Primary Lookup to header
                        var ownerAttr = selectedAttrs.FirstOrDefault(a => 
                            string.Equals(a.SchemaName, "ownerid", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a.DataType, "Lookup", StringComparison.OrdinalIgnoreCase));

                        if (ownerAttr != null && (statusAttr == null || !string.Equals(ownerAttr.SchemaName, statusAttr.SchemaName, StringComparison.OrdinalIgnoreCase)))
                        {
                            headerRow.Add(BuildCellXml(ownerAttr.SchemaName, ownerAttr.DisplayName, ownerAttr.DataType));
                        }

                        if (headerRow.Elements().Any())
                        {
                            headerRows.Add(headerRow);
                        }
                    }
                }

                // =========================================================================
                // Attach Client Scripts (WebResource) to Form Events
                // =========================================================================
                if (!string.IsNullOrEmpty(scriptWebResourceName))
                {
                    AttachScriptToFormEvents(doc, scriptWebResourceName, table, plan);
                }

                updateForm["formxml"] = doc.ToString(SaveOptions.DisableFormatting);
                _service.Update(updateForm);

                try
                {
                    var pubReq = new PublishXmlRequest
                    {
                        ParameterXml = string.Format("<importexportxml><entities><entity>{0}</entity></entities></importexportxml>", table.SchemaName.ToLowerInvariant().Trim())
                    };
                    _service.Execute(pubReq);
                }
                catch (Exception pubEx)
                {
                    Log(string.Format("Notice publishing form for '{0}': {1}", table.DisplayName, pubEx.Message), LogLevel.Warning);
                }

                if (table.FormLayout != null && table.FormLayout.Tabs != null && table.FormLayout.Tabs.Count > 0)
                {
                    Log(string.Format("Arranged Main Form for '{0}' according to custom FormLayoutPlan ({1} tabs).", table.DisplayName, table.FormLayout.Tabs.Count), LogLevel.Success);
                }
                else
                {
                    Log(string.Format("Arranged Main Form for '{0}' into multi-tab layout (Header Tiles, Summary 2-col, Details {1}-col, {2} Business Subgrids).", 
                        table.DisplayName, detailsCols, validChildrenCount), LogLevel.Success);
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice configuring form layout for '{0}': {1}", table.DisplayName, ex.Message), LogLevel.Warning);
            }
        }

        public bool ApplyMainFormChangeSetToXml(XDocument doc, ChangeSet changeSet, TablePlan table, SolutionPlan plan)
        {
            if (doc == null || changeSet == null || changeSet.Changes == null || changeSet.Changes.Count == 0) return false;
            bool modified = false;
            string langCode = _baseLanguageCode.ToString();

            foreach (var change in changeSet.Changes)
            {
                if (change == null) continue;

                // 1. CREATE TAB
                if (change.Type == ChangeType.CreateTab)
                {
                    var tabContract = change.Metadata as FormTabContract;
                    string tabName = !string.IsNullOrWhiteSpace(change.TargetElement) ? change.TargetElement.Trim() : ("tab_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    string tabLabel = (tabContract != null && !string.IsNullOrWhiteSpace(tabContract.DisplayName)) ? tabContract.DisplayName.Trim() : tabName;

                    var existingTab = FindTabElement(doc, tabName);
                    if (existingTab == null)
                    {
                        var tabsContainer = doc.Descendants("tabs").FirstOrDefault();
                        if (tabsContainer == null)
                        {
                            tabsContainer = new XElement("tabs");
                            if (doc.Root != null) doc.Root.Add(tabsContainer);
                        }

                        var newTab = new XElement("tab",
                            new XAttribute("name", tabName),
                            new XAttribute("verticallayout", "true"),
                            new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("IsUserDefined", "0"),
                            new XElement("labels",
                                new XElement("label",
                                    new XAttribute("description", tabLabel),
                                    new XAttribute("languagecode", langCode)
                                )
                            ),
                            new XElement("columns",
                                new XElement("column",
                                    new XAttribute("width", "100%"),
                                    new XElement("sections")
                                )
                            )
                        );
                        tabsContainer.Add(newTab);
                        modified = true;
                    }
                }
                // 2. CREATE SECTION
                else if (change.Type == ChangeType.CreateSection)
                {
                    var secContract = change.Metadata as FormSectionContract;
                    string secName = !string.IsNullOrWhiteSpace(change.TargetElement) ? change.TargetElement.Trim() : ("sec_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    string secLabel = (secContract != null && !string.IsNullOrWhiteSpace(secContract.DisplayName)) ? secContract.DisplayName.Trim() : secName;
                    int cols = (secContract != null && secContract.Columns > 0) ? secContract.Columns : 1;
                    if (cols > 4) cols = 4;

                    var existingSec = FindSectionElement(doc, secName);
                    if (existingSec == null)
                    {
                        var targetTab = doc.Descendants("tab").FirstOrDefault();
                        var sectionsContainer = targetTab != null ? targetTab.Descendants("sections").FirstOrDefault() : null;
                        if (sectionsContainer != null)
                        {
                            var newSec = new XElement("section",
                                new XAttribute("name", secName),
                                new XAttribute("showlabel", "true"),
                                new XAttribute("showbar", "false"),
                                new XAttribute("columns", cols.ToString()),
                                new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                                new XAttribute("IsUserDefined", "0"),
                                new XElement("labels",
                                    new XElement("label",
                                        new XAttribute("description", secLabel),
                                        new XAttribute("languagecode", langCode)
                                    )
                                ),
                                new XElement("rows")
                            );
                            sectionsContainer.Add(newSec);
                            modified = true;
                        }
                    }
                }
                // 3. UPDATE SECTION COLUMNS
                else if (change.Type == ChangeType.UpdateSectionColumns)
                {
                    string secIdentifier = change.TargetElement;
                    var secElem = FindSectionElement(doc, secIdentifier);
                    if (secElem != null && change.Metadata is int)
                    {
                        int newCols = (int)change.Metadata;
                        if (newCols > 0 && newCols <= 4)
                        {
                            secElem.SetAttributeValue("columns", newCols.ToString());
                            modified = true;
                        }
                    }
                }
                // 4. PLACE ROW / MOVE FIELD
                else if (change.Type == ChangeType.PlaceRow || change.Type == ChangeType.MoveField)
                {
                    var rowFields = change.Metadata as List<string>;
                    if (rowFields == null && !string.IsNullOrWhiteSpace(change.TargetElement))
                    {
                        rowFields = change.TargetElement.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(s => s.Trim()).ToList();
                    }

                    if (rowFields != null && rowFields.Count > 0)
                    {
                        // Find target section: prioritize explicit change.TargetSection, fallback to description matching
                        XElement targetSecElem = null;
                        if (!string.IsNullOrWhiteSpace(change.TargetSection))
                        {
                            targetSecElem = FindSectionElement(doc, change.TargetSection);
                        }

                        if (targetSecElem == null && !string.IsNullOrWhiteSpace(change.Description))
                        {
                            foreach (var s in doc.Descendants("section"))
                            {
                                string sName = (string)s.Attribute("name");
                                string sDesc = "";
                                var lbl = s.Descendants("label").FirstOrDefault();
                                if (lbl != null) sDesc = (string)lbl.Attribute("description");

                                if ((!string.IsNullOrEmpty(sName) && change.Description.IndexOf(sName, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                    (!string.IsNullOrEmpty(sDesc) && change.Description.IndexOf(sDesc, StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    targetSecElem = s;
                                    break;
                                }
                            }
                        }

                        if (targetSecElem == null)
                        {
                            targetSecElem = doc.Descendants("section").FirstOrDefault();
                        }

                        if (targetSecElem != null)
                        {
                            var rowsElem = targetSecElem.Element("rows");
                            if (rowsElem == null)
                            {
                                rowsElem = new XElement("rows");
                                targetSecElem.Add(rowsElem);
                            }

                            int secCols = 1;
                            int.TryParse((string)targetSecElem.Attribute("columns"), out secCols);
                            if (secCols < 1) secCols = 1;

                            var newRowElem = new XElement("row");
                            foreach (var fName in rowFields)
                            {
                                string fClean = fName.ToLowerInvariant().Trim();
                                var existingCell = doc.Descendants("cell")
                                    .FirstOrDefault(c => c.Descendants("control")
                                        .Any(ctrl => string.Equals((string)ctrl.Attribute("datafieldname"), fClean, StringComparison.OrdinalIgnoreCase) ||
                                                     string.Equals((string)ctrl.Attribute("id"), fClean, StringComparison.OrdinalIgnoreCase)));

                                if (existingCell != null)
                                {
                                    var oldRow = existingCell.Parent;
                                    existingCell.Remove();
                                    if (oldRow != null)
                                    {
                                        if (!oldRow.Elements("cell").Any(c => !string.Equals((string)c.Attribute("userspacer"), "true", StringComparison.OrdinalIgnoreCase)))
                                        {
                                            oldRow.Remove();
                                        }
                                        else
                                        {
                                            var oldSec = oldRow.Ancestors("section").FirstOrDefault();
                                            int oldCols = 1;
                                            if (oldSec != null) int.TryParse((string)oldSec.Attribute("columns"), out oldCols);
                                            if (oldCols < 1) oldCols = 1;
                                            while (oldRow.Elements("cell").Count() < oldCols)
                                            {
                                                oldRow.Add(BuildEmptyCellXml());
                                            }
                                        }
                                    }
                                    existingCell.SetAttributeValue("colspan", "1");
                                    newRowElem.Add(existingCell);
                                }
                                else
                                {
                                    string fDisplay = fClean;
                                    string fType = "Text";
                                    if (table != null && table.Attributes != null)
                                    {
                                        var aMatch = table.Attributes.FirstOrDefault(a => string.Equals(a.SchemaName, fClean, StringComparison.OrdinalIgnoreCase));
                                        if (aMatch != null)
                                        {
                                            fDisplay = aMatch.DisplayName;
                                            fType = aMatch.DataType;
                                        }
                                    }
                                    newRowElem.Add(BuildCellXml(fClean, fDisplay, fType));
                                }
                            }

                            while (newRowElem.Elements("cell").Count() < secCols)
                            {
                                newRowElem.Add(BuildEmptyCellXml());
                            }

                            rowsElem.Add(newRowElem);
                            modified = true;
                        }
                    }
                }
                // 5. REMOVE FIELD (or REMOVE ATTRIBUTE from form)
                else if (change.Type == ChangeType.RemoveField || change.Type == ChangeType.RemoveAttribute)
                {
                    string targetField = (change.TargetElement ?? "").ToLowerInvariant().Trim();
                    var targetCell = doc.Descendants("cell")
                        .FirstOrDefault(c => c.Descendants("control")
                            .Any(ctrl => string.Equals((string)ctrl.Attribute("datafieldname"), targetField, StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals((string)ctrl.Attribute("id"), targetField, StringComparison.OrdinalIgnoreCase)));

                    if (targetCell != null)
                    {
                        var parentRow = targetCell.Parent;
                        targetCell.Remove();
                        if (parentRow != null)
                        {
                            if (!parentRow.Elements("cell").Any(c => !string.Equals((string)c.Attribute("userspacer"), "true", StringComparison.OrdinalIgnoreCase)))
                            {
                                parentRow.Remove();
                            }
                            else
                            {
                                var sec = parentRow.Ancestors("section").FirstOrDefault();
                                int secCols = 1;
                                if (sec != null) int.TryParse((string)sec.Attribute("columns"), out secCols);
                                if (secCols < 1) secCols = 1;
                                while (parentRow.Elements("cell").Count() < secCols)
                                {
                                    parentRow.Add(BuildEmptyCellXml());
                                }
                            }
                        }
                        modified = true;
                    }
                }
                // 6. CREATE SUBGRID
                else if (change.Type == ChangeType.CreateSubgrid)
                {
                    var sg = change.Metadata as FormSubgridContract;
                    if (sg != null)
                    {
                        XElement targetSecElem = null;
                        if (!string.IsNullOrWhiteSpace(change.TargetSection))
                        {
                            targetSecElem = FindSectionElement(doc, change.TargetSection);
                        }

                        if (targetSecElem == null && !string.IsNullOrWhiteSpace(change.Description))
                        {
                            foreach (var s in doc.Descendants("section"))
                            {
                                string sName = (string)s.Attribute("name");
                                string sDesc = "";
                                var lbl = s.Descendants("label").FirstOrDefault();
                                if (lbl != null) sDesc = (string)lbl.Attribute("description");

                                if ((!string.IsNullOrEmpty(sName) && change.Description.IndexOf(sName, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                    (!string.IsNullOrEmpty(sDesc) && change.Description.IndexOf(sDesc, StringComparison.OrdinalIgnoreCase) >= 0))
                                {
                                    targetSecElem = s;
                                    break;
                                }
                            }
                        }

                        if (targetSecElem == null)
                        {
                            targetSecElem = doc.Descendants("section").FirstOrDefault();
                        }

                        if (targetSecElem != null)
                        {
                            var rowsElem = targetSecElem.Element("rows");
                            if (rowsElem == null)
                            {
                                rowsElem = new XElement("rows");
                                targetSecElem.Add(rowsElem);
                            }

                            string targetEntity = !string.IsNullOrWhiteSpace(sg.TargetEntity) ? sg.TargetEntity.ToLowerInvariant().Trim() : "";
                            string viewId = GetDefaultViewIdForEntity(targetEntity);
                            if (string.IsNullOrWhiteSpace(viewId)) viewId = "{00000000-0000-0000-0000-000000000000}";
                            string subgridId = !string.IsNullOrWhiteSpace(sg.Name) ? sg.Name : ("subgrid_" + targetEntity);
                            string subTitle = !string.IsNullOrWhiteSpace(sg.Label) ? sg.Label : targetEntity;
                            string lookupField = !string.IsNullOrWhiteSpace(sg.RelationshipName) ? sg.RelationshipName : (table.SchemaName + "id");

                            var subCell = BuildSubgridCellXml(subgridId, subTitle, table.SchemaName, targetEntity, lookupField, viewId, plan);
                            int secCols = 1;
                            int.TryParse((string)targetSecElem.Attribute("columns"), out secCols);
                            if (secCols > 1)
                            {
                                subCell.SetAttributeValue("colspan", secCols.ToString());
                            }
                            rowsElem.Add(new XElement("row", subCell));
                            modified = true;
                        }
                    }
                }
                // 7. UPDATE ATTRIBUTE / RENAME FORM FIELD LABEL / RECREATE ATTRIBUTE (update cell label & control classid)
                else if (change.Type == ChangeType.UpdateAttribute ||
                         change.Type == ChangeType.RenameFormFieldLabel ||
                         change.Type == ChangeType.RecreateAttribute)
                {
                    string targetField = (change.TargetElement ?? "").ToLowerInvariant().Trim();
                    string newLabel = null;
                    string newDataType = null;

                    var ua = change.Metadata as UpdatedAttributeContract;
                    var na = change.Metadata as NewAttributeContract;
                    var op = change.Metadata as AtomicOperationContract;

                    if (ua != null)
                    {
                        newLabel = ua.DisplayName;
                        newDataType = ua.NewDataType;
                    }
                    else if (na != null)
                    {
                        newLabel = na.DisplayName;
                        newDataType = na.DataType;
                    }
                    else if (op != null)
                    {
                        newLabel = op.DisplayName;
                        newDataType = op.DataType;
                    }

                    var targetCells = doc.Descendants("cell")
                        .Where(c => c.Descendants("control")
                            .Any(ctrl => string.Equals((string)ctrl.Attribute("datafieldname"), targetField, StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals((string)ctrl.Attribute("id"), targetField, StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                    if (targetCells.Count > 0)
                    {
                        foreach (var cell in targetCells)
                        {
                            if (!string.IsNullOrWhiteSpace(newLabel))
                            {
                                var labelsElem = cell.Element("labels");
                                if (labelsElem == null)
                                {
                                    labelsElem = new XElement("labels");
                                    cell.AddFirst(labelsElem);
                                }
                                var lbls = labelsElem.Elements("label").ToList();
                                if (lbls.Count > 0)
                                {
                                    foreach (var lbl in lbls)
                                    {
                                        lbl.SetAttributeValue("description", newLabel.Trim());
                                    }
                                }
                                else
                                {
                                    labelsElem.Add(new XElement("label",
                                        new XAttribute("description", newLabel.Trim()),
                                        new XAttribute("languagecode", langCode)));
                                }
                                modified = true;
                            }

                            if (!string.IsNullOrWhiteSpace(newDataType))
                            {
                                var ctrl = cell.Descendants("control").FirstOrDefault();
                                if (ctrl != null)
                                {
                                    var sampleCell = BuildCellXml(targetField, newLabel ?? targetField, newDataType);
                                    var sampleCtrl = sampleCell.Element("control");
                                    if (sampleCtrl != null && sampleCtrl.Attribute("classid") != null)
                                    {
                                        ctrl.SetAttributeValue("classid", (string)sampleCtrl.Attribute("classid"));
                                        modified = true;
                                    }
                                }
                            }
                        }
                    }
                    else if (change.Type == ChangeType.RecreateAttribute && !string.IsNullOrWhiteSpace(change.TargetSection))
                    {
                        var secElem = FindSectionElement(doc, change.TargetSection) ?? doc.Descendants("section").FirstOrDefault();
                        if (secElem != null)
                        {
                            var rowsElem = secElem.Element("rows");
                            if (rowsElem == null)
                            {
                                rowsElem = new XElement("rows");
                                secElem.Add(rowsElem);
                            }
                            int secCols = 1;
                            int.TryParse((string)secElem.Attribute("columns"), out secCols);
                            if (secCols < 1) secCols = 1;

                            var newRow = new XElement("row", BuildCellXml(targetField, newLabel ?? targetField, newDataType ?? "Choice"));
                            while (newRow.Elements("cell").Count() < secCols)
                            {
                                newRow.Add(BuildEmptyCellXml());
                            }
                            rowsElem.Add(newRow);
                            modified = true;
                        }
                    }
                }
                // 8. RENAME / VISIBILITY / REMOVE TAB
                else if (change.Type == ChangeType.RenameTab || change.Type == ChangeType.SetTabVisibility || change.Type == ChangeType.RemoveTab)
                {
                    var tabElem = FindTabElement(doc, change.TargetElement);
                    if (tabElem != null)
                    {
                        var op = change.Metadata as AtomicOperationContract;
                        if (change.Type == ChangeType.RemoveTab)
                        {
                            tabElem.Remove();
                            modified = true;
                        }
                        else if (change.Type == ChangeType.RenameTab && op != null && !string.IsNullOrWhiteSpace(op.DisplayName))
                        {
                            foreach (var lbl in tabElem.Elements("labels").Elements("label"))
                            {
                                lbl.SetAttributeValue("description", op.DisplayName.Trim());
                            }
                            modified = true;
                        }
                        else if (change.Type == ChangeType.SetTabVisibility && op != null && op.Visible.HasValue)
                        {
                            tabElem.SetAttributeValue("visible", op.Visible.Value ? "true" : "false");
                            modified = true;
                        }
                    }
                }
                // 9. RENAME / VISIBILITY / REMOVE SECTION
                else if (change.Type == ChangeType.RenameSection || change.Type == ChangeType.SetSectionVisibility || change.Type == ChangeType.RemoveSection)
                {
                    var secElem = FindSectionElement(doc, change.TargetElement);
                    if (secElem != null)
                    {
                        var op = change.Metadata as AtomicOperationContract;
                        if (change.Type == ChangeType.RemoveSection)
                        {
                            secElem.Remove();
                            modified = true;
                        }
                        else if (change.Type == ChangeType.RenameSection && op != null && !string.IsNullOrWhiteSpace(op.DisplayName))
                        {
                            foreach (var lbl in secElem.Elements("labels").Elements("label"))
                            {
                                lbl.SetAttributeValue("description", op.DisplayName.Trim());
                            }
                            modified = true;
                        }
                        else if (change.Type == ChangeType.SetSectionVisibility && op != null && op.Visible.HasValue)
                        {
                            secElem.SetAttributeValue("visible", op.Visible.Value ? "true" : "false");
                            modified = true;
                        }
                    }
                }
                // 10. SET FORM FIELD STATE (ReadOnly, Visible, ShowLabel)
                else if (change.Type == ChangeType.SetFormFieldState)
                {
                    string targetField = (change.TargetElement ?? "").ToLowerInvariant().Trim();
                    var op = change.Metadata as AtomicOperationContract;
                    var cell = doc.Descendants("cell")
                        .FirstOrDefault(c => c.Descendants("control")
                            .Any(ctrl => string.Equals((string)ctrl.Attribute("datafieldname"), targetField, StringComparison.OrdinalIgnoreCase) ||
                                         string.Equals((string)ctrl.Attribute("id"), targetField, StringComparison.OrdinalIgnoreCase)));
                    if (cell != null && op != null)
                    {
                        if (op.ShowLabel.HasValue) cell.SetAttributeValue("showlabel", op.ShowLabel.Value ? "true" : "false");
                        if (op.Visible.HasValue) cell.SetAttributeValue("visible", op.Visible.Value ? "true" : "false");
                        var ctrl = cell.Descendants("control").FirstOrDefault();
                        if (ctrl != null && op.Disabled.HasValue)
                        {
                            ctrl.SetAttributeValue("disabled", op.Disabled.Value ? "true" : "false");
                        }
                        modified = true;
                    }
                }
                // 11. REMOVE SUBGRID
                else if (change.Type == ChangeType.RemoveSubgrid)
                {
                    string subgridName = (change.TargetElement ?? "").Trim();
                    var subgridCtrls = doc.Descendants("control")
                        .Where(c => string.Equals((string)c.Attribute("id"), subgridName, StringComparison.OrdinalIgnoreCase) ||
                                    (c.Element("parameters") != null && c.Element("parameters").Element("TargetEntityType") != null &&
                                     string.Equals(c.Element("parameters").Element("TargetEntityType").Value, subgridName, StringComparison.OrdinalIgnoreCase)))
                        .ToList();
                    foreach (var ctrl in subgridCtrls)
                    {
                        var cell = ctrl.Ancestors("cell").FirstOrDefault();
                        if (cell != null)
                        {
                            var row = cell.Parent;
                            cell.Remove();
                            if (row != null && !row.Elements("cell").Any()) row.Remove();
                            modified = true;
                        }
                    }
                }
                // 12. ADD / REMOVE HEADER FIELD
                else if (change.Type == ChangeType.AddHeaderField || change.Type == ChangeType.RemoveHeaderField)
                {
                    string targetField = (change.TargetElement ?? "").ToLowerInvariant().Trim();
                    var headerElem = doc.Descendants("header").FirstOrDefault();
                    if (headerElem != null)
                    {
                        var headerRows = headerElem.Descendants("rows").FirstOrDefault();
                        if (headerRows != null)
                        {
                            if (change.Type == ChangeType.RemoveHeaderField)
                            {
                                var hCell = headerRows.Descendants("cell")
                                    .FirstOrDefault(c => c.Descendants("control")
                                        .Any(ctrl => string.Equals((string)ctrl.Attribute("datafieldname"), targetField, StringComparison.OrdinalIgnoreCase)));
                                if (hCell != null)
                                {
                                    hCell.Remove();
                                    modified = true;
                                }
                            }
                            else
                            {
                                var hRow = headerRows.Element("row");
                                if (hRow == null)
                                {
                                    hRow = new XElement("row");
                                    headerRows.Add(hRow);
                                }
                                var attrMatch = table != null && table.Attributes != null
                                    ? table.Attributes.FirstOrDefault(a => string.Equals(a.SchemaName, targetField, StringComparison.OrdinalIgnoreCase))
                                    : null;
                                var cell = BuildCellXml(targetField, attrMatch != null ? attrMatch.DisplayName : targetField, attrMatch != null ? attrMatch.DataType : "Text");
                                var ctrl = cell.Element("control");
                                if (ctrl != null) ctrl.SetAttributeValue("id", "header_" + targetField);
                                hRow.Add(cell);
                                modified = true;
                            }
                        }
                    }
                }
                // 13. EMBED WEBRESOURCE OR HTML5 DASHBOARD ON FORM
                else if (change.Type == ChangeType.EmbedWebResourceOnForm || change.Type == ChangeType.CreateHtmlDashboard)
                {
                    var op = change.Metadata as AtomicOperationContract;
                    string wrName = !string.IsNullOrWhiteSpace(change.TargetElement) ? change.TargetElement.Trim() : "dxc_deadline_dashboard.html";
                    string wrLabel = (op != null && !string.IsNullOrWhiteSpace(op.DisplayName)) ? op.DisplayName.Trim() : wrName;
                    var secElem = !string.IsNullOrWhiteSpace(change.TargetSection)
                        ? FindSectionElement(doc, change.TargetSection)
                        : doc.Descendants("section").FirstOrDefault();

                    if (secElem != null)
                    {
                        var rowsElem = secElem.Element("rows");
                        if (rowsElem == null)
                        {
                            rowsElem = new XElement("rows");
                            secElem.Add(rowsElem);
                        }
                        int secCols = 1;
                        int.TryParse((string)secElem.Attribute("columns"), out secCols);
                        if (secCols < 1) secCols = 1;

                        string ctrlId = "WebResource_" + System.Text.RegularExpressions.Regex.Replace(wrName, @"[^a-zA-Z0-9_]", "_");
                        var wrCell = new XElement("cell",
                            new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("showlabel", "true"),
                            new XAttribute("colspan", secCols.ToString()),
                            new XAttribute("rowspan", "12"),
                            new XElement("labels",
                                new XElement("label",
                                    new XAttribute("description", wrLabel),
                                    new XAttribute("languagecode", langCode)
                                )
                            ),
                            new XElement("control",
                                new XAttribute("id", ctrlId),
                                new XAttribute("classid", "{9FDF5F91-88B1-47f4-AD53-C11EFC01A01D}"),
                                new XElement("parameters",
                                    new XElement("Url", wrName),
                                    new XElement("PassParameters", "true"),
                                    new XElement("Security", "false"),
                                    new XElement("Scrolling", "auto"),
                                    new XElement("Border", "false")
                                )
                            )
                        );
                        rowsElem.Add(new XElement("row", wrCell));
                        modified = true;
                    }
                }
                // 14. BIND / UNBIND FORM EVENT
                else if (change.Type == ChangeType.BindFormEvent || change.Type == ChangeType.UnbindFormEvent)
                {
                    var op = change.Metadata as AtomicOperationContract ?? new AtomicOperationContract { FunctionName = change.TargetElement };
                    string pfx = (plan != null && plan.Solution != null && !string.IsNullOrWhiteSpace(plan.Solution.PublisherPrefix))
                        ? plan.Solution.PublisherPrefix.ToLowerInvariant().Trim()
                        : "dxc";
                    string tblName = (table != null && !string.IsNullOrWhiteSpace(table.SchemaName)) ? table.SchemaName.ToLowerInvariant().Trim() : "entity";
                    string libName = (table != null && table.ClientScripts != null && table.ClientScripts.Count > 0 && !string.IsNullOrWhiteSpace(table.ClientScripts[0].ScriptName))
                        ? table.ClientScripts[0].ScriptName
                        : (tblName.StartsWith(pfx + "_") ? tblName + "_scripts.js" : (pfx + "_" + tblName + "_scripts.js"));

                    if (change.Type == ChangeType.BindFormEvent)
                    {
                        BindSingleEventHandlerInFormXml(doc, libName, op.EventType ?? "onload", op.FunctionName ?? change.TargetElement, op.Target);
                        modified = true;
                    }
                    else
                    {
                        string fnFilter = !string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName.Trim() : (change.TargetElement ?? "");
                        if (RemoveMatchingFormHandlers(doc, table, fnFilter, op.EventType, op.Target))
                        {
                            modified = true;
                        }
                    }
                }
            }

            return modified;
        }

        private bool RemoveMatchingFormHandlers(XDocument doc, TablePlan table, string functionName, string eventType, string fieldLogicalName)
        {
            if (doc == null) return false;

            string fn = (functionName ?? "").Trim();
            bool matchAnyFn = string.IsNullOrWhiteSpace(fn) || fn == "*" || string.Equals(fn, "all", StringComparison.OrdinalIgnoreCase);

            string ev = (eventType ?? "").Trim().ToLowerInvariant();
            bool matchAnyEv = string.IsNullOrWhiteSpace(ev) || ev == "*" || ev == "all";

            string fld = !string.IsNullOrWhiteSpace(fieldLogicalName)
                ? DataverseAtomicArsenal.ResolveFieldLogicalName(table, fieldLogicalName)
                : "";
            bool matchAnyField = string.IsNullOrWhiteSpace(fld) || fld == "*";

            bool removedAny = false;
            var handlers = doc.Descendants()
                .Where(e => e.Name.LocalName.Equals("Handler", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var h in handlers)
            {
                string hFn = ((string)h.Attribute("functionName") ?? "").Trim();
                if (!matchAnyFn && !string.Equals(hFn, fn, StringComparison.OrdinalIgnoreCase))
                    continue;

                var evElem = h.Ancestors().FirstOrDefault(a => a.Name.LocalName.Equals("event", StringComparison.OrdinalIgnoreCase));
                string parentEvName = evElem != null ? (((string)evElem.Attribute("name") ?? "").Trim().ToLowerInvariant()) : "";
                string parentAttr = evElem != null ? (((string)evElem.Attribute("attribute") ?? "").Trim().ToLowerInvariant()) : "";

                if (!matchAnyEv && !string.Equals(parentEvName, ev, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!matchAnyField && !string.Equals(parentAttr, fld, StringComparison.OrdinalIgnoreCase))
                    continue;

                var handlersContainer = h.Parent;
                h.Remove();
                removedAny = true;

                // Clean up empty <event> container AND empty <events> parent (FormXML XSD forbids empty <events/>)
                if (evElem != null && (handlersContainer == null || !handlersContainer.Elements().Any(x => x.Name.LocalName.Equals("Handler", StringComparison.OrdinalIgnoreCase))))
                {
                    var eventsContainer = evElem.Parent;
                    evElem.Remove();
                    if (eventsContainer != null &&
                        eventsContainer.Name.LocalName.Equals("events", StringComparison.OrdinalIgnoreCase) &&
                        !eventsContainer.Elements().Any(x => x.Name.LocalName.Equals("event", StringComparison.OrdinalIgnoreCase)))
                    {
                        eventsContainer.Remove();
                    }
                }
            }

            // Defensive cleanup: ensure no empty <events/> elements remain in FormXML
            if (removedAny)
            {
                var emptyEvents = doc.Descendants()
                    .Where(e => e.Name.LocalName.Equals("events", StringComparison.OrdinalIgnoreCase) &&
                                !e.Elements().Any(x => x.Name.LocalName.Equals("event", StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                foreach (var ee in emptyEvents) ee.Remove();
            }

            if (table != null && table.ClientScripts != null)
            {
                foreach (var script in table.ClientScripts)
                {
                    if (script == null || script.EventHandlers == null) continue;
                    script.EventHandlers.RemoveAll(eh =>
                        eh != null &&
                        (matchAnyFn || string.Equals((eh.FunctionName ?? "").Trim(), fn, StringComparison.OrdinalIgnoreCase)) &&
                        (matchAnyEv || string.Equals((eh.EventType ?? "").Trim(), ev, StringComparison.OrdinalIgnoreCase)) &&
                        (matchAnyField || string.Equals((eh.FieldTarget ?? "").Trim(), fld, StringComparison.OrdinalIgnoreCase)));
                }
            }

            return removedAny;
        }

        private void BindSingleEventHandlerInFormXml(XDocument doc, string scriptWebResourceName, string eventType, string functionName, string fieldLogicalName)
        {
            if (doc == null || doc.Root == null || string.IsNullOrWhiteSpace(functionName)) return;

            var formElem = doc.Root;
            var formLibs = formElem.Element("formLibraries");
            if (formLibs == null)
            {
                formLibs = new XElement("formLibraries");
                formElem.Add(formLibs);
            }
            if (!formLibs.Elements("Library").Any(l => string.Equals((string)l.Attribute("name"), scriptWebResourceName, StringComparison.OrdinalIgnoreCase)))
            {
                formLibs.Add(new XElement("Library",
                    new XAttribute("name", scriptWebResourceName),
                    new XAttribute("libraryUniqueId", "{" + Guid.NewGuid().ToString() + "}")
                ));
            }

            var eventsElem = formElem.Element("events");
            if (eventsElem == null)
            {
                eventsElem = new XElement("events");
                formElem.Add(eventsElem);
            }

            string ev = (eventType ?? "onload").Trim().ToLowerInvariant();
            XElement evElem = null;

            if (ev == "onchange" && !string.IsNullOrWhiteSpace(fieldLogicalName))
            {
                string attr = fieldLogicalName.Trim().ToLowerInvariant();
                evElem = eventsElem.Elements("event").FirstOrDefault(e =>
                    string.Equals((string)e.Attribute("name"), "onchange", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("attribute"), attr, StringComparison.OrdinalIgnoreCase));
                if (evElem == null)
                {
                    evElem = new XElement("event",
                        new XAttribute("name", "onchange"),
                        new XAttribute("attribute", attr),
                        new XAttribute("application", "false"),
                        new XAttribute("active", "true"),
                        new XElement("Handlers")
                    );
                    eventsElem.Add(evElem);
                }
            }
            else
            {
                evElem = eventsElem.Elements("event").FirstOrDefault(e =>
                    string.Equals((string)e.Attribute("name"), ev, StringComparison.OrdinalIgnoreCase) &&
                    e.Attribute("attribute") == null);
                if (evElem == null)
                {
                    evElem = new XElement("event",
                        new XAttribute("name", ev),
                        new XAttribute("application", "false"),
                        new XAttribute("active", "true"),
                        new XElement("Handlers")
                    );
                    eventsElem.Add(evElem);
                }
            }

            var handlersElem = evElem.Element("Handlers");
            if (handlersElem == null)
            {
                handlersElem = new XElement("Handlers");
                evElem.Add(handlersElem);
            }

            if (!handlersElem.Elements("Handler").Any(h => string.Equals((string)h.Attribute("functionName"), functionName, StringComparison.OrdinalIgnoreCase)))
            {
                handlersElem.Add(new XElement("Handler",
                    new XAttribute("functionName", functionName),
                    new XAttribute("libraryName", scriptWebResourceName),
                    new XAttribute("handlerUniqueId", "{" + Guid.NewGuid().ToString() + "}"),
                    new XAttribute("enabled", "true"),
                    new XAttribute("passExecutionContext", "true")
                ));
            }
        }

        private static int GetOptionSetValue(Entity entity, string attributeName)
        {
            if (entity != null && entity.Contains(attributeName))
            {
                var osv = entity.GetAttributeValue<OptionSetValue>(attributeName);
                if (osv != null) return osv.Value;
            }
            return -1;
        }

        public async Task<bool> DeployMainFormChangeSetAsync(
            TablePlan table,
            ChangeSet changeSet,
            SolutionPlan plan,
            Action<string> statusCallback = null)
        {
            if (table == null) throw new ArgumentNullException("table");
            if (changeSet == null || changeSet.Changes == null || changeSet.Changes.Count == 0) return true;

            return await Task.Run(() =>
            {
                string tableLogical = table.SchemaName.ToLowerInvariant().Trim();
                string pfx = (plan != null && plan.Solution != null && !string.IsNullOrWhiteSpace(plan.Solution.PublisherPrefix))
                    ? plan.Solution.PublisherPrefix.ToLowerInvariant().Trim()
                    : "dxc";
                string solUnique = (plan != null && plan.Solution != null && !string.IsNullOrWhiteSpace(plan.Solution.UniqueName))
                    ? plan.Solution.UniqueName.Trim()
                    : "Default";

                DetectOrganizationLanguages();

                // 0. Query live systemform first (for concurrency check and pre-unwiring of dropped/recreated columns)
                if (statusCallback != null) statusCallback(string.Format("Fetching live main form for '{0}'...", table.DisplayName));
                var formQ = new QueryExpression("systemform")
                {
                    ColumnSet = new ColumnSet("formid", "name", "formxml", "type", "versionnumber"),
                    Criteria = new FilterExpression
                    {
                        Conditions =
                        {
                            new ConditionExpression("objecttypecode", ConditionOperator.Equal, tableLogical)
                        }
                    }
                };
                var formResults = _service.RetrieveMultiple(formQ);
                if (formResults.Entities.Count == 0)
                {
                    throw new InvalidOperationException(string.Format("No systemform found for entity '{0}'.", tableLogical));
                }

                Entity formEntity = null;
                foreach (var f in formResults.Entities)
                {
                    if (GetOptionSetValue(f, "type") == 2)
                    {
                        formEntity = f;
                        break;
                    }
                }
                if (formEntity == null) formEntity = formResults.Entities[0];

                if (table.BaselineFormVersion.HasValue && formEntity.Contains("versionnumber"))
                {
                    long currentVersion = formEntity.GetAttributeValue<long>("versionnumber");
                    if (currentVersion != table.BaselineFormVersion.Value)
                    {
                        throw new InvalidOperationException(string.Format(
                            "Concurrency Conflict: The main form for table '{0}' was modified in Dataverse (version changed from {1} to {2} since planning). Deployment aborted to prevent overwriting concurrent changes.",
                            table.DisplayName,
                            table.BaselineFormVersion.Value,
                            currentVersion));
                    }
                }

                string rawXml = formEntity.GetAttributeValue<string>("formxml");
                if (string.IsNullOrWhiteSpace(rawXml))
                {
                    throw new InvalidOperationException("Live form XML is empty.");
                }

                var doc = XDocument.Parse(rawXml);

                // 1. Handle RecreateAttribute (Type Conversion) & RemoveAttribute (Permanent Metadata Deletion)
                var dropOrRecreateChanges = changeSet.Changes
                    .Where(c => c.Type == ChangeType.RecreateAttribute || c.Type == ChangeType.RemoveAttribute)
                    .ToList();

                if (dropOrRecreateChanges.Count > 0)
                {
                    // Remember which section each recreated attribute was in so we can restore it cleanly!
                    var recreatedOriginalSection = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    bool tempUnwired = false;

                    foreach (var dc in dropOrRecreateChanges)
                    {
                        string colLogical = (dc.TargetElement ?? "").ToLowerInvariant().Trim();
                        if (string.IsNullOrEmpty(colLogical)) continue;

                        foreach (var fEnt in formResults.Entities)
                        {
                            string fXml = fEnt.GetAttributeValue<string>("formxml");
                            if (string.IsNullOrWhiteSpace(fXml)) continue;
                            var fDoc = (fEnt.Id == formEntity.Id) ? doc : XDocument.Parse(fXml);
                            var cellsToStrip = fDoc.Descendants("cell")
                                .Where(c => c.Descendants("control")
                                    .Any(ctrl => string.Equals((string)ctrl.Attribute("datafieldname"), colLogical, StringComparison.OrdinalIgnoreCase) ||
                                                 string.Equals((string)ctrl.Attribute("id"), colLogical, StringComparison.OrdinalIgnoreCase)))
                                .ToList();

                            if (cellsToStrip.Count > 0)
                            {
                                var parentSec = cellsToStrip[0].Ancestors("section").FirstOrDefault();
                                if (parentSec != null && !recreatedOriginalSection.ContainsKey(colLogical))
                                {
                                    recreatedOriginalSection[colLogical] = (string)parentSec.Attribute("name");
                                }

                                foreach (var cell in cellsToStrip)
                                {
                                    var pRow = cell.Parent;
                                    cell.Remove();
                                    if (pRow != null && !pRow.Elements("cell").Any(c => !string.Equals((string)c.Attribute("userspacer"), "true", StringComparison.OrdinalIgnoreCase)))
                                    {
                                        pRow.Remove();
                                    }
                                }

                                var updF = new Entity("systemform") { Id = fEnt.Id };
                                updF["formxml"] = fDoc.ToString(SaveOptions.DisableFormatting);
                                _service.Update(updF);
                                tempUnwired = true;
                            }
                        }

                        // Also strip column from any savedquery views so DeleteAttributeRequest succeeds without dependency errors
                        StripColumnFromEntityViews(tableLogical, colLogical);
                    }

                    if (tempUnwired)
                    {
                        try
                        {
                            _service.Execute(new PublishXmlRequest
                            {
                                ParameterXml = string.Format("<importexportxml><entities><entity>{0}</entity></entities></importexportxml>", tableLogical)
                            });
                        }
                        catch { }
                    }

                    // Now execute DeleteAttributeRequest and (for RecreateAttribute) CreateAttributeRequest
                    foreach (var dc in dropOrRecreateChanges)
                    {
                        string colLogical = (dc.TargetElement ?? "").ToLowerInvariant().Trim();
                        if (string.IsNullOrEmpty(colLogical)) continue;

                        if (statusCallback != null) statusCallback(string.Format("Deleting old column metadata '{0}' on '{1}'...", colLogical, table.DisplayName));
                        try
                        {
                            _service.Execute(new DeleteAttributeRequest
                            {
                                EntityLogicalName = tableLogical,
                                LogicalName = colLogical
                            });
                            Log(string.Format("Deleted column metadata '{0}' from '{1}'.", colLogical, table.DisplayName), LogLevel.Info);
                        }
                        catch (Exception delEx)
                        {
                            Log(string.Format("Notice deleting column '{0}': {1}", colLogical, delEx.Message), LogLevel.Warning);
                        }

                        if (dc.Type == ChangeType.RecreateAttribute)
                        {
                            var na = dc.Metadata as NewAttributeContract;
                            if (na != null)
                            {
                                if (string.IsNullOrWhiteSpace(dc.TargetSection) && recreatedOriginalSection.ContainsKey(colLogical))
                                {
                                    dc.TargetSection = recreatedOriginalSection[colLogical];
                                }

                                if (statusCallback != null) statusCallback(string.Format("Recreating column '{0}' as {1} on '{2}'...", na.DisplayName, na.DataType, table.DisplayName));
                                var attrPlan = new AttributePlan
                                {
                                    SchemaName = colLogical,
                                    DisplayName = !string.IsNullOrWhiteSpace(na.DisplayName) ? na.DisplayName : colLogical,
                                    DataType = !string.IsNullOrWhiteSpace(na.DataType) ? na.DataType : "Choice",
                                    IsRequired = na.IsRequired,
                                    ChoiceOptions = na.ChoiceOptions ?? new List<string>(),
                                    LookupTargetTable = na.LookupTargetEntity,
                                    Action = ComponentAction.Create
                                };

                                try
                                {
                                    var metadata = BuildAttributeMetadata(attrPlan);
                                    _service.Execute(new CreateAttributeRequest
                                    {
                                        EntityName = tableLogical,
                                        Attribute = metadata
                                    });
                                    Log(string.Format("Recreated column '{0}' ({1}) with new type '{2}' on '{3}'.",
                                        attrPlan.DisplayName, colLogical, attrPlan.DataType, table.DisplayName), LogLevel.Success);

                                    if (table.Attributes == null) table.Attributes = new List<AttributePlan>();
                                    table.Attributes.RemoveAll(a => string.Equals(a.SchemaName, colLogical, StringComparison.OrdinalIgnoreCase));
                                    table.Attributes.Add(attrPlan);
                                }
                                catch (Exception recEx)
                                {
                                    Log(string.Format("Failed recreating column '{0}': {1}", colLogical, recEx.Message), LogLevel.Error);
                                    throw;
                                }
                            }
                        }
                    }
                }

                // 2. Create any brand-new attributes
                var newAttrChanges = changeSet.Changes.Where(c => c.Type == ChangeType.CreateAttribute).ToList();
                foreach (var ac in newAttrChanges)
                {
                    var na = ac.Metadata as NewAttributeContract;
                    if (na != null)
                    {
                        if (statusCallback != null) statusCallback(string.Format("Creating new column '{0}' on '{1}'...", na.DisplayName, table.DisplayName));

                        var attrPlan = new AttributePlan
                        {
                            SchemaName = na.LogicalName,
                            DisplayName = na.DisplayName,
                            DataType = na.DataType,
                            IsRequired = na.IsRequired,
                            ChoiceOptions = na.ChoiceOptions != null ? na.ChoiceOptions : new List<string>(),
                            LookupTargetTable = na.LookupTargetEntity,
                            Action = ComponentAction.Create
                        };

                        try
                        {
                            var metadata = BuildAttributeMetadata(attrPlan);
                            _service.Execute(new CreateAttributeRequest
                            {
                                EntityName = tableLogical,
                                Attribute = metadata
                            });
                            Log(string.Format("Created column '{0}' ({1}) on '{2}'.", na.DisplayName, na.LogicalName, table.DisplayName), LogLevel.Success);
                            if (table.Attributes == null) table.Attributes = new List<AttributePlan>();
                            if (!table.Attributes.Any(a => string.Equals(a.SchemaName, na.LogicalName, StringComparison.OrdinalIgnoreCase)))
                            {
                                table.Attributes.Add(attrPlan);
                            }
                        }
                        catch (Exception attrEx)
                        {
                            Log(string.Format("Notice creating column '{0}': {1}", na.LogicalName, attrEx.Message), LogLevel.Warning);
                        }
                    }
                }

                // 3. Process Metadata Updates (Rename Attribute Label, Requirement Level, MaxLength, Choice Options)
                ExecuteMetadataAndOptionSetChanges(table, tableLogical, changeSet, statusCallback);

                // 4. Process Table & Relationship Atomic Operations
                ExecuteTableAndRelationshipAtomicChanges(table, tableLogical, changeSet, plan, statusCallback);

                // 5. Process Client JavaScript Rules & Functions (Visibility, Section Hiding, Option Filtering, Validation)
                bool jsEventsBound = ExecuteClientScriptAndRuleChanges(doc, table, tableLogical, pfx, solUnique, changeSet, statusCallback);

                // 6. Process HTML5 Dashboard WebResources
                ExecuteHtmlDashboardChanges(table, tableLogical, pfx, solUnique, changeSet, statusCallback);

                // 7. Surgically apply ChangeSet to Form XML
                if (statusCallback != null) statusCallback(string.Format("Applying {0} surgical modification(s) to form XML...", changeSet.Count));
                bool modified = ApplyMainFormChangeSetToXml(doc, changeSet, table, plan) || jsEventsBound;

                if (modified)
                {
                    var updateForm = new Entity("systemform") { Id = formEntity.Id };
                    updateForm["formxml"] = doc.ToString(SaveOptions.DisableFormatting);
                    _service.Update(updateForm);
                }

                // 8. Process View Changes (Add/Remove/Reorder columns, Sort/Filter)
                ExecuteViewAtomicChanges(table, tableLogical, changeSet, plan, statusCallback);

                // 9. Process SiteMap Navigation Changes
                ExecuteSiteMapAtomicChanges(table, changeSet, plan, statusCallback);

                // 10. Publish Entity Customizations
                if (statusCallback != null) statusCallback(string.Format("Publishing entity '{0}' customizations...", table.DisplayName));
                try
                {
                    var pubReq = new PublishXmlRequest
                    {
                        ParameterXml = string.Format("<importexportxml><entities><entity>{0}</entity></entities></importexportxml>", tableLogical)
                    };
                    _service.Execute(pubReq);
                }
                catch (Exception pubEx)
                {
                    Log(string.Format("Failed publishing customizations for '{0}': {1}", table.DisplayName, pubEx.Message), LogLevel.Error);
                    throw new InvalidOperationException(string.Format("Failed to publish customizations for entity '{0}': {1}", table.DisplayName, pubEx.Message), pubEx);
                }

                // 11. Process Sample Data Seeding / Bulk Record Operations
                ExecuteDataSeedingAtomicChanges(table, tableLogical, changeSet, statusCallback);

                Log(string.Format("Surgically deployed {0} planned change(s) to '{1}' without wiping existing sections.",
                    changeSet.Count, table.DisplayName), LogLevel.Success);

                return true;
            });
        }

        private void StripColumnFromEntityViews(string tableLogical, string colLogical)
        {
            if (_service == null || string.IsNullOrWhiteSpace(tableLogical) || string.IsNullOrWhiteSpace(colLogical)) return;
            try
            {
                var q = new QueryExpression("savedquery")
                {
                    ColumnSet = new ColumnSet("savedqueryid", "layoutxml", "fetchxml")
                };
                q.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, tableLogical);
                var views = _service.RetrieveMultiple(q);

                foreach (var v in views.Entities)
                {
                    string lXml = v.GetAttributeValue<string>("layoutxml");
                    string fXml = v.GetAttributeValue<string>("fetchxml");
                    bool vMod = false;
                    var updV = new Entity("savedquery") { Id = v.Id };

                    if (!string.IsNullOrWhiteSpace(lXml) && lXml.IndexOf(colLogical, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        try
                        {
                            var lDoc = XDocument.Parse(lXml);
                            var cells = lDoc.Descendants().Where(e =>
                                e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                                string.Equals((string)e.Attribute("name"), colLogical, StringComparison.OrdinalIgnoreCase)).ToList();
                            if (cells.Count > 0)
                            {
                                foreach (var c in cells) c.Remove();
                                updV["layoutxml"] = lDoc.ToString(SaveOptions.DisableFormatting);
                                vMod = true;
                            }
                        }
                        catch { }
                    }

                    if (!string.IsNullOrWhiteSpace(fXml) && fXml.IndexOf(colLogical, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        try
                        {
                            var fDoc = XDocument.Parse(fXml);
                            var attrs = fDoc.Descendants().Where(e =>
                                (e.Name.LocalName.Equals("attribute", StringComparison.OrdinalIgnoreCase) && string.Equals((string)e.Attribute("name"), colLogical, StringComparison.OrdinalIgnoreCase)) ||
                                (e.Name.LocalName.Equals("order", StringComparison.OrdinalIgnoreCase) && string.Equals((string)e.Attribute("attribute"), colLogical, StringComparison.OrdinalIgnoreCase)) ||
                                (e.Name.LocalName.Equals("condition", StringComparison.OrdinalIgnoreCase) && string.Equals((string)e.Attribute("attribute"), colLogical, StringComparison.OrdinalIgnoreCase))).ToList();
                            if (attrs.Count > 0)
                            {
                                foreach (var a in attrs) a.Remove();
                                updV["fetchxml"] = fDoc.ToString(SaveOptions.DisableFormatting);
                                vMod = true;
                            }
                        }
                        catch { }
                    }

                    if (vMod)
                    {
                        try { _service.Update(updV); } catch { }
                    }
                }
            }
            catch { }
        }

        private void ExecuteMetadataAndOptionSetChanges(TablePlan table, string tableLogical, ChangeSet changeSet, Action<string> statusCallback)
        {
            if (_service == null || changeSet == null || changeSet.Changes == null) return;

            foreach (var chg in changeSet.Changes)
            {
                if (chg == null) continue;
                string colLogical = (chg.TargetElement ?? "").ToLowerInvariant().Trim();
                if (string.IsNullOrEmpty(colLogical)) continue;

                if (chg.Type == ChangeType.UpdateAttribute)
                {
                    var ua = chg.Metadata as UpdatedAttributeContract;
                    var op = chg.Metadata as AtomicOperationContract;
                    string newLabel = ua != null ? ua.DisplayName : (op != null ? op.DisplayName : null);
                    string newDesc = ua != null ? ua.Description : (op != null ? op.Description : null);
                    bool? newReq = ua != null ? ua.IsRequired : (op != null ? op.Required : null);
                    int? newMaxLen = ua != null ? ua.MaxLength : (op != null ? op.MaxLength : null);

                    if (statusCallback != null) statusCallback(string.Format("Updating metadata for column '{0}'...", colLogical));

                    try
                    {
                        var retResp = (RetrieveAttributeResponse)_service.Execute(new RetrieveAttributeRequest
                        {
                            EntityLogicalName = tableLogical,
                            LogicalName = colLogical,
                            RetrieveAsIfPublished = true
                        });

                        if (retResp != null && retResp.AttributeMetadata != null)
                        {
                            var attrMeta = retResp.AttributeMetadata;
                            if (!string.IsNullOrWhiteSpace(newLabel))
                            {
                                attrMeta.DisplayName = CreateLabel(newLabel.Trim());
                            }
                            if (!string.IsNullOrWhiteSpace(newDesc))
                            {
                                attrMeta.Description = CreateLabel(newDesc.Trim());
                            }
                            if (newReq.HasValue)
                            {
                                attrMeta.RequiredLevel = new AttributeRequiredLevelManagedProperty(
                                    newReq.Value ? AttributeRequiredLevel.ApplicationRequired : AttributeRequiredLevel.None);
                            }
                            if (newMaxLen.HasValue && attrMeta is StringAttributeMetadata)
                            {
                                ((StringAttributeMetadata)attrMeta).MaxLength = newMaxLen.Value;
                            }

                            _service.Execute(new UpdateAttributeRequest
                            {
                                EntityName = tableLogical,
                                Attribute = attrMeta,
                                MergeLabels = false
                            });

                            if (table.Attributes != null)
                            {
                                var localAttr = table.Attributes.FirstOrDefault(a => string.Equals(a.SchemaName, colLogical, StringComparison.OrdinalIgnoreCase));
                                if (localAttr != null)
                                {
                                    if (!string.IsNullOrWhiteSpace(newLabel)) localAttr.DisplayName = newLabel.Trim();
                                    if (newReq.HasValue) localAttr.IsRequired = newReq.Value;
                                }
                            }

                            Log(string.Format("Updated column metadata '{0}' on '{1}' (DisplayName='{2}').", colLogical, table.DisplayName, newLabel ?? colLogical), LogLevel.Success);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("Notice updating attribute '{0}': {1}", colLogical, ex.Message), LogLevel.Warning);
                    }
                }
                else if (chg.Type == ChangeType.AddChoiceOptions || chg.Type == ChangeType.RemoveChoiceOptions || chg.Type == ChangeType.RenameChoiceOption)
                {
                    try
                    {
                        var retResp = (RetrieveAttributeResponse)_service.Execute(new RetrieveAttributeRequest
                        {
                            EntityLogicalName = tableLogical,
                            LogicalName = colLogical,
                            RetrieveAsIfPublished = true
                        });
                        var pickMeta = retResp != null ? retResp.AttributeMetadata as PicklistAttributeMetadata : null;
                        if (pickMeta == null || pickMeta.OptionSet == null) continue;

                        if (chg.Type == ChangeType.AddChoiceOptions)
                        {
                            var opts = chg.Metadata as List<string>;
                            if (opts == null && chg.Metadata is UpdatedAttributeContract)
                                opts = ((UpdatedAttributeContract)chg.Metadata).AddedOptions;
                            if (opts != null)
                            {
                                foreach (var optLabel in opts)
                                {
                                    if (string.IsNullOrWhiteSpace(optLabel)) continue;
                                    bool exists = pickMeta.OptionSet.Options.Any(o =>
                                        o.Label != null && o.Label.UserLocalizedLabel != null &&
                                        string.Equals(o.Label.UserLocalizedLabel.Label, optLabel.Trim(), StringComparison.OrdinalIgnoreCase));
                                    if (!exists)
                                    {
                                        _service.Execute(new InsertOptionValueRequest
                                        {
                                            EntityLogicalName = tableLogical,
                                            AttributeLogicalName = colLogical,
                                            Label = CreateLabel(optLabel.Trim())
                                        });
                                        Log(string.Format("Added Choice option '{0}' to '{1}'.", optLabel.Trim(), colLogical), LogLevel.Success);
                                    }
                                }
                            }
                        }
                        else if (chg.Type == ChangeType.RemoveChoiceOptions)
                        {
                            var opts = chg.Metadata as List<string>;
                            if (opts == null && chg.Metadata is UpdatedAttributeContract)
                                opts = ((UpdatedAttributeContract)chg.Metadata).RemovedOptions;
                            if (opts != null)
                            {
                                foreach (var optLabel in opts)
                                {
                                    if (string.IsNullOrWhiteSpace(optLabel)) continue;
                                    var matchOpt = pickMeta.OptionSet.Options.FirstOrDefault(o =>
                                        (o.Label != null && o.Label.UserLocalizedLabel != null &&
                                         string.Equals(o.Label.UserLocalizedLabel.Label, optLabel.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                                        (o.Value.HasValue && o.Value.Value.ToString() == optLabel.Trim()));
                                    if (matchOpt != null && matchOpt.Value.HasValue)
                                    {
                                        _service.Execute(new DeleteOptionValueRequest
                                        {
                                            EntityLogicalName = tableLogical,
                                            AttributeLogicalName = colLogical,
                                            Value = matchOpt.Value.Value
                                        });
                                        Log(string.Format("Removed Choice option '{0}' from '{1}'.", optLabel.Trim(), colLogical), LogLevel.Success);
                                    }
                                }
                            }
                        }
                        else if (chg.Type == ChangeType.RenameChoiceOption)
                        {
                            var op = chg.Metadata as AtomicOperationContract;
                            if (op != null && !string.IsNullOrWhiteSpace(op.OldOptionLabel) && !string.IsNullOrWhiteSpace(op.NewOptionLabel))
                            {
                                var matchOpt = pickMeta.OptionSet.Options.FirstOrDefault(o =>
                                    o.Label != null && o.Label.UserLocalizedLabel != null &&
                                    string.Equals(o.Label.UserLocalizedLabel.Label, op.OldOptionLabel.Trim(), StringComparison.OrdinalIgnoreCase));
                                if (matchOpt != null && matchOpt.Value.HasValue)
                                {
                                    _service.Execute(new UpdateOptionValueRequest
                                    {
                                        EntityLogicalName = tableLogical,
                                        AttributeLogicalName = colLogical,
                                        Value = matchOpt.Value.Value,
                                        Label = CreateLabel(op.NewOptionLabel.Trim()),
                                        MergeLabels = false
                                    });
                                    Log(string.Format("Renamed Choice option '{0}' to '{1}' on '{2}'.", op.OldOptionLabel, op.NewOptionLabel, colLogical), LogLevel.Success);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("Notice modifying OptionSet on '{0}': {1}", colLogical, ex.Message), LogLevel.Warning);
                    }
                }
            }
        }

        private void ExecuteTableAndRelationshipAtomicChanges(TablePlan table, string tableLogical, ChangeSet changeSet, SolutionPlan plan, Action<string> statusCallback)
        {
            if (_service == null || changeSet == null || changeSet.Changes == null) return;

            foreach (var chg in changeSet.Changes)
            {
                if (chg == null) continue;
                var op = chg.Metadata as AtomicOperationContract;

                if (chg.Type == ChangeType.RenameTable && op != null && !string.IsNullOrWhiteSpace(op.DisplayName))
                {
                    try
                    {
                        string tgtTbl = !string.IsNullOrWhiteSpace(chg.TargetElement) ? chg.TargetElement.ToLowerInvariant().Trim() : tableLogical;
                        var entResp = (RetrieveEntityResponse)_service.Execute(new RetrieveEntityRequest
                        {
                            LogicalName = tgtTbl,
                            EntityFilters = EntityFilters.Entity,
                            RetrieveAsIfPublished = true
                        });
                        if (entResp != null && entResp.EntityMetadata != null)
                        {
                            entResp.EntityMetadata.DisplayName = CreateLabel(op.DisplayName.Trim());
                            _service.Execute(new UpdateEntityRequest
                            {
                                Entity = entResp.EntityMetadata,
                                MergeLabels = false
                            });
                            Log(string.Format("Renamed table '{0}' to '{1}'.", tgtTbl, op.DisplayName), LogLevel.Success);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("Notice renaming table: {0}", ex.Message), LogLevel.Warning);
                    }
                }
                else if (chg.Type == ChangeType.DeleteTable)
                {
                    try
                    {
                        string tgtTbl = (chg.TargetElement ?? "").ToLowerInvariant().Trim();
                        if (!string.IsNullOrEmpty(tgtTbl) && tgtTbl.Contains("_"))
                        {
                            _service.Execute(new DeleteEntityRequest { LogicalName = tgtTbl });
                            Log(string.Format("Deleted custom table '{0}'.", tgtTbl), LogLevel.Success);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("Notice deleting table: {0}", ex.Message), LogLevel.Warning);
                    }
                }
                else if (chg.Type == ChangeType.CreateLookupRelationship && op != null)
                {
                    var relPlan = new RelationshipPlan
                    {
                        ParentTable = op.ParentEntity,
                        ChildTable = tableLogical,
                        LookupAttributeSchemaName = chg.TargetElement,
                        LookupAttributeDisplayName = !string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName : chg.TargetElement,
                        RelationshipSchemaName = op.RelationshipName,
                        IsSelected = true
                    };
                    CreateSingleRelationship(table, relPlan);
                }
                else if (chg.Type == ChangeType.DeleteRelationship)
                {
                    try
                    {
                        string relName = (chg.TargetElement ?? "").Trim();
                        if (!string.IsNullOrEmpty(relName))
                        {
                            _service.Execute(new DeleteRelationshipRequest { Name = relName });
                            Log(string.Format("Deleted relationship '{0}'.", relName), LogLevel.Success);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("Notice deleting relationship: {0}", ex.Message), LogLevel.Warning);
                    }
                }
            }
        }

        private bool ExecuteClientScriptAndRuleChanges(
            XDocument doc,
            TablePlan table,
            string tableLogical,
            string pfx,
            string solUnique,
            ChangeSet changeSet,
            Action<string> statusCallback)
        {
            if (_service == null || changeSet == null || changeSet.Changes == null) return false;

            var ruleChanges = changeSet.Changes.Where(c =>
                c.Type == ChangeType.UpsertBusinessRule ||
                c.Type == ChangeType.DeleteBusinessRule ||
                c.Type == ChangeType.AddFieldLockRule ||
                c.Type == ChangeType.AddFieldRequirementRule ||
                c.Type == ChangeType.AddSetFieldValueRule ||
                c.Type == ChangeType.AddCalculatedFieldRule ||
                c.Type == ChangeType.AddErrorNotificationRule ||
                c.Type == ChangeType.AddFieldVisibilityRule ||
                c.Type == ChangeType.AddSectionVisibilityRule ||
                c.Type == ChangeType.AddDynamicOptionFilterRule ||
                c.Type == ChangeType.AddFieldValidationRule ||
                c.Type == ChangeType.UpdateScriptFunction ||
                c.Type == ChangeType.RemoveScriptFunction).ToList();

            if (ruleChanges.Count == 0) return false;

            if (statusCallback != null) statusCallback("Synthesizing & deploying Business Rules & Client API logic...");

            string scriptName = (table.ClientScripts != null && table.ClientScripts.Count > 0 && !string.IsNullOrWhiteSpace(table.ClientScripts[0].ScriptName))
                ? table.ClientScripts[0].ScriptName
                : (tableLogical.StartsWith(pfx + "_", StringComparison.OrdinalIgnoreCase)
                    ? tableLogical + "_scripts.js"
                    : string.Format("{0}_{1}_scripts.js", pfx, tableLogical));

            var patches = new List<ScriptPatch>();
            var eventsToBind = new List<Tuple<string, string, string>>(); // eventType, functionName, fieldLogical
            var functionsToUnbind = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (table.BusinessRules == null) table.BusinessRules = new List<BusinessRulePlan>();

            foreach (var rc in ruleChanges)
            {
                var op = rc.Metadata as AtomicOperationContract ?? new AtomicOperationContract { Target = rc.TargetElement };

                if (rc.Type == ChangeType.UpsertBusinessRule ||
                    rc.Type == ChangeType.AddFieldVisibilityRule ||
                    rc.Type == ChangeType.AddFieldLockRule ||
                    rc.Type == ChangeType.AddFieldRequirementRule ||
                    rc.Type == ChangeType.AddSetFieldValueRule ||
                    rc.Type == ChangeType.AddCalculatedFieldRule ||
                    rc.Type == ChangeType.AddErrorNotificationRule)
                {
                    string fnName;
                    List<string> trigFields;
                    BusinessRulePlan brPlan;
                    string jsBody = DataverseAtomicArsenal.SynthesizeBusinessRuleJs(table, op, out fnName, out trigFields, out brPlan);
                    bool needsJsFallback = DataverseAtomicArsenal.RequiresClientJavaScriptFallback(table, op);

                    // Always unbind any previous JS handlers for this rule function
                    functionsToUnbind.Add(fnName);

                    bool nativeActive = false;
                    if (brPlan != null)
                    {
                        // Create or update + wire ProcessTriggers + activate native Dataverse Business Rule (workflow category = 2) BEFORE deciding JS cleanup
                        if (statusCallback != null) statusCallback(string.Format("Deploying native Dataverse Business Rule '{0}'...", brPlan.Name));
                        nativeActive = UpsertNativeDataverseBusinessRule(table, tableLogical, solUnique, brPlan, op);
                    }

                    bool useJsFallback = needsJsFallback || (brPlan != null && !nativeActive);
                    if (useJsFallback)
                    {
                        if (!needsJsFallback && brPlan != null && !nativeActive)
                        {
                            Log(string.Format("Native Business Rule '{0}' could not be fully activated with ProcessTriggers; keeping client JS fallback '{1}' active so rule executes at runtime.", brPlan.Name, fnName), LogLevel.Warning);
                        }

                        patches.Add(new ScriptPatch { Action = "update_function", FunctionName = fnName, NewCode = jsBody });
                        eventsToBind.Add(Tuple.Create("onload", fnName, ""));
                        if (trigFields != null)
                        {
                            foreach (var tf in trigFields)
                            {
                                if (!string.IsNullOrWhiteSpace(tf))
                                {
                                    eventsToBind.Add(Tuple.Create("onchange", fnName, tf));
                                }
                            }
                        }
                    }
                    else
                    {
                        // Pure Native Business Rule (workflow category = 2) is Activated with ProcessTriggers:
                        // Remove any legacy generated br_* JS function of the same name so no duplicate JS is used
                        patches.Add(new ScriptPatch { Action = "delete_function", FunctionName = fnName });
                    }

                    if (brPlan != null)
                    {
                        brPlan.IsNativeWorkflow = nativeActive || !needsJsFallback;
                        if (table.BusinessRules == null) table.BusinessRules = new List<BusinessRulePlan>();
                        table.BusinessRules.RemoveAll(r =>
                            (brPlan.WorkflowId.HasValue && r.WorkflowId.HasValue && r.WorkflowId.Value == brPlan.WorkflowId.Value) ||
                            string.Equals(r.RuleId, fnName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(r.Name, brPlan.Name, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrWhiteSpace(fnName) && !string.IsNullOrWhiteSpace(r.Description) && r.Description.IndexOf("[" + fnName + "]", StringComparison.OrdinalIgnoreCase) >= 0));
                        table.BusinessRules.Add(brPlan);
                    }
                }
                else if (rc.Type == ChangeType.DeleteBusinessRule)
                {
                    string fnName = !string.IsNullOrWhiteSpace(op.RuleId)
                        ? op.RuleId.Trim()
                        : (!string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName.Trim() : rc.TargetElement);
                    string ruleName = !string.IsNullOrWhiteSpace(op.RuleName)
                        ? op.RuleName.Trim()
                        : (!string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName.Trim() : fnName);

                    if (!string.IsNullOrWhiteSpace(fnName) || !string.IsNullOrWhiteSpace(ruleName))
                    {
                        if (!string.IsNullOrWhiteSpace(fnName))
                        {
                            functionsToUnbind.Add(fnName);
                            patches.Add(new ScriptPatch { Action = "delete_function", FunctionName = fnName });
                        }
                        DeleteNativeDataverseBusinessRule(table, tableLogical, fnName, ruleName);
                        table.BusinessRules.RemoveAll(r =>
                            string.Equals(r.RuleId, fnName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(r.Name, ruleName, StringComparison.OrdinalIgnoreCase));
                    }
                }
                else if (rc.Type == ChangeType.AddSectionVisibilityRule)
                {
                    string fnName, trigField;
                    string jsBody = DataverseAtomicArsenal.SynthesizeSectionOrTabVisibilityRuleJs(table, op, out fnName, out trigField);
                    functionsToUnbind.Add(fnName);
                    patches.Add(new ScriptPatch { Action = "update_function", FunctionName = fnName, NewCode = jsBody });
                    eventsToBind.Add(Tuple.Create("onload", fnName, ""));
                    if (!string.IsNullOrWhiteSpace(trigField))
                    {
                        eventsToBind.Add(Tuple.Create("onchange", fnName, trigField));
                    }
                }
                else if (rc.Type == ChangeType.AddDynamicOptionFilterRule)
                {
                    string fnName, trigField;
                    string jsBody = DataverseAtomicArsenal.SynthesizeDynamicOptionFilterRuleJs(table, op, out fnName, out trigField);
                    functionsToUnbind.Add(fnName);
                    patches.Add(new ScriptPatch { Action = "update_function", FunctionName = fnName, NewCode = jsBody });
                    eventsToBind.Add(Tuple.Create("onload", fnName, ""));
                    if (!string.IsNullOrWhiteSpace(trigField))
                    {
                        eventsToBind.Add(Tuple.Create("onchange", fnName, trigField));
                    }
                }
                else if (rc.Type == ChangeType.AddFieldValidationRule)
                {
                    string fnName, targetField;
                    string jsBody = DataverseAtomicArsenal.SynthesizeFieldValidationRuleJs(table, op, out fnName, out targetField);
                    functionsToUnbind.Add(fnName);
                    patches.Add(new ScriptPatch { Action = "update_function", FunctionName = fnName, NewCode = jsBody });
                    if (!string.IsNullOrWhiteSpace(targetField))
                    {
                        eventsToBind.Add(Tuple.Create("onchange", fnName, targetField));
                    }
                }
                else if (rc.Type == ChangeType.UpdateScriptFunction)
                {
                    string fnName = !string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName.Trim() : rc.TargetElement;
                    if (!string.IsNullOrWhiteSpace(fnName) && !string.IsNullOrWhiteSpace(op.JsCode))
                    {
                        patches.Add(new ScriptPatch { Action = "update_function", FunctionName = fnName, NewCode = op.JsCode });
                        // Only bind a handler if EventType was explicitly requested OR no handler exists for this function yet
                        bool alreadyBound = doc != null && doc.Descendants()
                            .Any(e => e.Name.LocalName.Equals("Handler", StringComparison.OrdinalIgnoreCase) &&
                                      string.Equals(((string)e.Attribute("functionName") ?? "").Trim(), fnName, StringComparison.OrdinalIgnoreCase));
                        if (!string.IsNullOrWhiteSpace(op.EventType) || !alreadyBound)
                        {
                            eventsToBind.Add(Tuple.Create(op.EventType ?? "onload", fnName, op.Target ?? ""));
                        }
                    }
                }
                else if (rc.Type == ChangeType.RemoveScriptFunction)
                {
                    string fnName = !string.IsNullOrWhiteSpace(op.FunctionName) ? op.FunctionName.Trim() : rc.TargetElement;
                    if (!string.IsNullOrWhiteSpace(fnName))
                    {
                        functionsToUnbind.Add(fnName);
                        patches.Add(new ScriptPatch { Action = "delete_function", FunctionName = fnName });
                        if (table.BusinessRules != null)
                        {
                            table.BusinessRules.RemoveAll(r => !r.IsNativeWorkflow && string.Equals(r.RuleId, fnName, StringComparison.OrdinalIgnoreCase));
                        }
                    }
                }
            }

            if (patches.Count > 0)
            {
                bool hasUpdates = patches.Any(p => !string.Equals(p.Action, "delete_function", StringComparison.OrdinalIgnoreCase) &&
                                                   !string.Equals(p.Action, "remove_function", StringComparison.OrdinalIgnoreCase) &&
                                                   !string.IsNullOrEmpty(p.NewCode));
                bool hasDeletes = patches.Any(p => string.Equals(p.Action, "delete_function", StringComparison.OrdinalIgnoreCase) ||
                                                   string.Equals(p.Action, "remove_function", StringComparison.OrdinalIgnoreCase));
                bool hadExistingScript = table.ClientScripts != null && table.ClientScripts.Count > 0 && !string.IsNullOrWhiteSpace(table.ClientScripts[0].JavaScriptCode);

                if (hasUpdates || hadExistingScript || hasDeletes)
                {
                    if (table.ScriptPatches == null) table.ScriptPatches = new List<ScriptPatch>();
                    table.ScriptPatches.AddRange(patches);

                    if (table.ClientScripts == null || table.ClientScripts.Count == 0)
                    {
                        string baseJs = string.Join("\n\n", patches.Where(p => !string.IsNullOrEmpty(p.NewCode)).Select(p => p.NewCode));
                        if (hasUpdates)
                        {
                            table.ClientScripts = new List<ClientScriptPlan>
                            {
                                new ClientScriptPlan
                                {
                                    ScriptName = scriptName,
                                    JavaScriptCode = baseJs,
                                    ScriptPatches = patches
                                }
                            };
                        }
                    }
                    else
                    {
                        foreach (var cs in table.ClientScripts)
                        {
                            if (cs == null) continue;
                            cs.ScriptPatches = patches;
                            cs.JavaScriptCode = SchemaJsonParser.ApplyScriptPatches(cs.JavaScriptCode ?? "", patches);
                            if (string.IsNullOrWhiteSpace(cs.JavaScriptCode) && hasDeletes)
                            {
                                cs.JavaScriptCode = "// No active custom JavaScript functions.\r\n";
                            }
                        }
                    }

                    if (table.ClientScripts != null && table.ClientScripts.Count > 0 &&
                        (!string.IsNullOrWhiteSpace(table.ClientScripts[0].JavaScriptCode) || hasDeletes))
                    {
                        string deployedScriptName = CreateFormScriptWebResource(table, solUnique, pfx);
                        if (!string.IsNullOrEmpty(deployedScriptName))
                        {
                            scriptName = deployedScriptName;
                        }
                    }

                    table.ScriptPatches.Clear();
                }
            }

            bool boundAny = false;
            if (doc != null && functionsToUnbind.Count > 0)
            {
                foreach (var unbindFn in functionsToUnbind)
                {
                    if (RemoveMatchingFormHandlers(doc, table, unbindFn, null, null))
                    {
                        boundAny = true;
                    }
                }
            }

            foreach (var ev in eventsToBind)
            {
                BindSingleEventHandlerInFormXml(doc, scriptName, ev.Item1, ev.Item2, ev.Item3);
                boundAny = true;
            }

            return boundAny;
        }

        private string _cachedWorkflowSdkVersion = null;

        private string DetectServerWorkflowAssemblyVersion()
        {
            if (!string.IsNullOrWhiteSpace(_cachedWorkflowSdkVersion))
                return _cachedWorkflowSdkVersion;

            if (_service != null)
            {
                // 1. Inspect existing workflow XAML in CRM (avoid ConditionOperator.NotNull on ntext column)
                try
                {
                    var q = new QueryExpression("workflow")
                    {
                        ColumnSet = new ColumnSet("xaml"),
                        TopCount = 10
                    };
                    q.Criteria.AddCondition("type", ConditionOperator.Equal, 1); // 1 = Definition
                    var res = _service.RetrieveMultiple(q);
                    foreach (var wf in res.Entities)
                    {
                        string xaml = wf.GetAttributeValue<string>("xaml");
                        if (string.IsNullOrWhiteSpace(xaml)) continue;
                        var m = System.Text.RegularExpressions.Regex.Match(xaml, @"Microsoft\.Crm\.Workflow,\s*Version=(\d+\.\d+\.\d+\.\d+)");
                        if (m.Success)
                        {
                            _cachedWorkflowSdkVersion = m.Groups[1].Value;
                            return _cachedWorkflowSdkVersion;
                        }
                    }
                }
                catch { }

                // 2. Fallback to RetrieveVersion request to match server major version (e.g. 8.0.0.0 vs 9.0.0.0)
                try
                {
                    var verResp = _service.Execute(new OrganizationRequest("RetrieveVersion"));
                    if (verResp != null && verResp.Results != null && verResp.Results.Contains("Version"))
                    {
                        string serverVer = Convert.ToString(verResp.Results["Version"]) ?? "";
                        string[] parts = serverVer.Split('.');
                        int major;
                        if (parts.Length > 0 && int.TryParse(parts[0], out major) && major >= 5 && major <= 9)
                        {
                            _cachedWorkflowSdkVersion = string.Format("{0}.0.0.0", major);
                            return _cachedWorkflowSdkVersion;
                        }
                    }
                }
                catch { }
            }

            _cachedWorkflowSdkVersion = "9.0.0.0";
            return _cachedWorkflowSdkVersion;
        }

        private string ResolveLivePicklistOptionValue(string tableLogical, string fieldLogical, string rawLabelOrVal)
        {
            if (_service == null || string.IsNullOrWhiteSpace(tableLogical) || string.IsNullOrWhiteSpace(fieldLogical) || string.IsNullOrWhiteSpace(rawLabelOrVal))
                return rawLabelOrVal;

            int parsedInt;
            if (int.TryParse(rawLabelOrVal.Trim(), out parsedInt))
                return parsedInt.ToString();

            try
            {
                var attrResp = (RetrieveAttributeResponse)_service.Execute(new RetrieveAttributeRequest
                {
                    EntityLogicalName = tableLogical.ToLowerInvariant().Trim(),
                    LogicalName = fieldLogical.ToLowerInvariant().Trim(),
                    RetrieveAsIfPublished = true
                });
                var enumMeta = attrResp.AttributeMetadata as EnumAttributeMetadata;
                if (enumMeta != null && enumMeta.OptionSet != null && enumMeta.OptionSet.Options != null)
                {
                    string target = rawLabelOrVal.Trim();
                    foreach (var opt in enumMeta.OptionSet.Options)
                    {
                        if (!opt.Value.HasValue) continue;
                        if (opt.Label != null && opt.Label.UserLocalizedLabel != null &&
                            string.Equals(opt.Label.UserLocalizedLabel.Label, target, StringComparison.OrdinalIgnoreCase))
                        {
                            return opt.Value.Value.ToString();
                        }
                        if (opt.Label != null && opt.Label.LocalizedLabels != null)
                        {
                            foreach (var ll in opt.Label.LocalizedLabels)
                            {
                                if (ll != null && string.Equals(ll.Label, target, StringComparison.OrdinalIgnoreCase))
                                    return opt.Value.Value.ToString();
                            }
                        }
                    }
                }
            }
            catch { }

            return rawLabelOrVal;
        }

        internal static string GetFullExceptionMessage(Exception ex)
        {
            if (ex == null) return "";
            var sb = new System.Text.StringBuilder();
            var cur = ex;
            int depth = 0;
            while (cur != null && depth < 6)
            {
                if (sb.Length > 0) sb.Append(" -> ");
                sb.Append(cur.Message);
                var fault = cur as FaultException<OrganizationServiceFault>;
                if (fault != null && fault.Detail != null)
                {
                    if (!string.IsNullOrWhiteSpace(fault.Detail.Message) &&
                        !string.Equals(fault.Detail.Message, cur.Message, StringComparison.OrdinalIgnoreCase))
                    {
                        sb.Append(" [Fault: ").Append(fault.Detail.Message).Append("]");
                    }
                    if (fault.Detail.InnerFault != null && !string.IsNullOrWhiteSpace(fault.Detail.InnerFault.Message))
                    {
                        sb.Append(" [InnerFault: ").Append(fault.Detail.InnerFault.Message).Append("]");
                    }
                }
                cur = cur.InnerException;
                depth++;
            }
            return sb.ToString();
        }

        internal static Guid FindMainFormId(IOrganizationService service, string entityLogical)
        {
            if (service == null || string.IsNullOrWhiteSpace(entityLogical))
                return Guid.Empty;

            try
            {
                var q = new QueryExpression("systemform")
                {
                    ColumnSet = new ColumnSet("formid", "name", "type", "isdefault")
                };
                q.Criteria.AddCondition("objecttypecode", ConditionOperator.Equal, entityLogical.ToLowerInvariant().Trim());
                var forms = service.RetrieveMultiple(q);
                if (forms == null || forms.Entities.Count == 0) return Guid.Empty;

                var mainForms = forms.Entities
                    .Where(f => { var t = f.GetAttributeValue<OptionSetValue>("type"); return t != null && t.Value == 2; })
                    .ToList();

                if (mainForms.Count > 0)
                {
                    var defMain = mainForms.FirstOrDefault(f => f.GetAttributeValue<bool>("isdefault"));
                    return (defMain ?? mainForms[0]).Id;
                }
                return forms.Entities[0].Id;
            }
            catch
            {
                return Guid.Empty;
            }
        }

        internal static void DeleteProcessTriggersForWorkflow(IOrganizationService service, Guid workflowId)
        {
            if (service == null || workflowId == Guid.Empty) return;
            try
            {
                var ptQ = new QueryExpression("processtrigger")
                {
                    ColumnSet = new ColumnSet("processtriggerid")
                };
                ptQ.Criteria.AddCondition("processid", ConditionOperator.Equal, workflowId);
                var existing = service.RetrieveMultiple(ptQ);
                foreach (var pt in existing.Entities)
                {
                    try { service.Delete("processtrigger", pt.Id); }
                    catch { }
                }
            }
            catch { }
        }

        private static bool TryCreateSingleProcessTrigger(
            IOrganizationService service,
            Guid workflowId,
            string entityLogical,
            Guid mainFormId,
            string eventName,
            string controlName,
            Action<string, LogLevel> log)
        {
            if (service == null || workflowId == Guid.Empty || string.IsNullOrWhiteSpace(eventName) || string.IsNullOrWhiteSpace(entityLogical))
                return false;

            string normEntity = entityLogical.ToLowerInvariant().Trim();

            // Attempt sequence matching live Dynamics 365 native Business Rules:
            // 1. All-Forms trigger (scope=1, formid=null) — matches Workflow.Scope=4 ("Tous les formulaires")
            // 2. Specific Main Form trigger (formid + scope=1)
            // 3. Entity-scoped fallback (scope=2, no formid)
            var attempts = new List<Action<Entity>>();

            attempts.Add(e =>
            {
                e["scope"] = new OptionSetValue(1); // 1 = Form / All Forms (matches native CRM rules)
            });

            if (mainFormId != Guid.Empty)
            {
                attempts.Add(e =>
                {
                    e["formid"] = new EntityReference("systemform", mainFormId);
                    e["scope"] = new OptionSetValue(1); // 1 = Specific Main Form
                });
                attempts.Add(e =>
                {
                    e["formid"] = new EntityReference("systemform", mainFormId);
                });
            }

            attempts.Add(e =>
            {
                e["scope"] = new OptionSetValue(2); // 2 = Entity
            });

            Exception lastEx = null;
            foreach (var configureScope in attempts)
            {
                try
                {
                    var pt = new Entity("processtrigger");
                    pt["processid"] = new EntityReference("workflow", workflowId);
                    pt["primaryentitytypecode"] = normEntity;
                    pt["event"] = eventName;
                    if (!string.IsNullOrWhiteSpace(controlName))
                    {
                        pt["controltype"] = new OptionSetValue(1); // 1 = Attribute
                        pt["controlname"] = controlName.ToLowerInvariant().Trim();
                    }
                    configureScope(pt);
                    service.Create(pt);
                    return true;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                }
            }

            if (log != null && lastEx != null)
            {
                log(string.Format("Notice creating ProcessTrigger ({0}{1}) for workflow {2}: {3}",
                    eventName,
                    string.IsNullOrWhiteSpace(controlName) ? "" : ":" + controlName,
                    workflowId,
                    GetFullExceptionMessage(lastEx)), LogLevel.Warning);
            }
            return false;
        }

        internal static int CreateProcessTriggersForBusinessRule(
            IOrganizationService service,
            Guid workflowId,
            string entityLogical,
            Guid mainFormId,
            IEnumerable<string> triggerFields,
            Action<string, LogLevel> log)
        {
            if (service == null || workflowId == Guid.Empty || string.IsNullOrWhiteSpace(entityLogical)) return 0;

            int created = 0;
            if (TryCreateSingleProcessTrigger(service, workflowId, entityLogical, mainFormId, "load", null, log))
            {
                created++;
            }

            if (triggerFields != null)
            {
                var distinctFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in triggerFields)
                {
                    if (string.IsNullOrWhiteSpace(f)) continue;
                    string norm = f.ToLowerInvariant().Trim();
                    if (distinctFields.Add(norm))
                    {
                        if (TryCreateSingleProcessTrigger(service, workflowId, entityLogical, mainFormId, "change", norm, log))
                        {
                            created++;
                        }
                    }
                }
            }
            return created;
        }

        private bool UpsertNativeDataverseBusinessRule(
            TablePlan table,
            string tableLogical,
            string solUnique,
            BusinessRulePlan brPlan,
            AtomicOperationContract op)
        {
            if (_service == null || brPlan == null || string.IsNullOrWhiteSpace(tableLogical))
                return false;

            try
            {
                string detectedVer = DetectServerWorkflowAssemblyVersion();
                var candidateVersions = new List<string>();
                if (!string.IsNullOrWhiteSpace(detectedVer)) candidateVersions.Add(detectedVer);
                if (!candidateVersions.Contains("8.0.0.0", StringComparer.OrdinalIgnoreCase)) candidateVersions.Add("8.0.0.0");
                if (!candidateVersions.Contains("9.0.0.0", StringComparer.OrdinalIgnoreCase)) candidateVersions.Add("9.0.0.0");

                if (_baseLanguageCode <= 0) DetectOrganizationLanguages();
                int langLcid = _baseLanguageCode > 0 ? _baseLanguageCode : 1033;

                Func<string, string, string> optResolver = (col, lbl) => ResolveLivePicklistOptionValue(tableLogical, col, lbl);

                // Check if this Business Rule already exists on the entity BEFORE synthesizing XAML
                // so x:Class="XrmWorkflow<guid>" matches the exact workflow record ID (matching native CRM format).
                Guid existingWfId = brPlan.WorkflowId ?? Guid.Empty;
                int existingStateCode = 0;

                try
                {
                    var wq = new QueryExpression("workflow")
                    {
                        ColumnSet = new ColumnSet("workflowid", "name", "description", "statecode")
                    };
                    wq.Criteria.AddCondition("primaryentity", ConditionOperator.Equal, tableLogical);
                    wq.Criteria.AddCondition("category", ConditionOperator.Equal, 2); // 2 = Business Rule
                    wq.Criteria.AddCondition("type", ConditionOperator.Equal, 1);     // 1 = Definition

                    var wfRes = _service.RetrieveMultiple(wq);
                    foreach (var w in wfRes.Entities)
                    {
                        string wName = w.GetAttributeValue<string>("name") ?? "";
                        string wDesc = w.GetAttributeValue<string>("description") ?? "";
                        if ((existingWfId != Guid.Empty && w.Id == existingWfId) ||
                            string.Equals(wName.Trim(), (brPlan.Name ?? "").Trim(), StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrWhiteSpace(brPlan.RuleId) && wDesc.IndexOf("[" + brPlan.RuleId + "]", StringComparison.OrdinalIgnoreCase) >= 0) ||
                            (!string.IsNullOrWhiteSpace(brPlan.RuleId) && wDesc.IndexOf(brPlan.RuleId, StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            existingWfId = w.Id;
                            var sc = w.GetAttributeValue<OptionSetValue>("statecode");
                            existingStateCode = sc != null ? sc.Value : 0;
                            break;
                        }
                    }
                }
                catch { }

                Guid plannedWfId = existingWfId != Guid.Empty ? existingWfId : Guid.NewGuid();

                var candidateXamls = new List<string>();
                if (op != null)
                {
                    foreach (var cv in candidateVersions)
                    {
                        candidateXamls.Add(DataverseAtomicArsenal.SynthesizeNativeBusinessRuleXaml(table, op, cv, true, optResolver, false, langLcid, plannedWfId));
                    }
                }
                else if (!string.IsNullOrWhiteSpace(brPlan.RawXaml))
                {
                    candidateXamls.Add(brPlan.RawXaml);
                }

                if (candidateXamls.Count == 0)
                {
                    Log(string.Format("Skipped native Business Rule '{0}': no valid workflow XAML could be generated.", brPlan.Name), LogLevel.Warning);
                    return false;
                }

                brPlan.RawXaml = candidateXamls[0];
                brPlan.IsNativeWorkflow = true;

                // Collect trigger fields (condition fields) for ProcessTrigger event="change" bindings
                var triggerFields = new List<string>();
                if (brPlan.TriggerFields != null) triggerFields.AddRange(brPlan.TriggerFields);
                if (op != null && op.RuleConditions != null)
                {
                    foreach (var c in op.RuleConditions)
                    {
                        if (c == null || string.IsNullOrWhiteSpace(c.Field)) continue;
                        string resolved = DataverseAtomicArsenal.ResolveFieldLogicalName(table, c.Field);
                        if (!string.IsNullOrWhiteSpace(resolved) &&
                            !triggerFields.Contains(resolved, StringComparer.OrdinalIgnoreCase))
                        {
                            triggerFields.Add(resolved);
                        }
                    }
                }
                brPlan.TriggerFields = triggerFields;

                Guid mainFormId = FindMainFormId(_service, tableLogical);
                if (mainFormId == Guid.Empty)
                {
                    Log(string.Format("Notice: No Main SystemForm found for '{0}'; ProcessTriggers will bind with All-Forms scope.", tableLogical), LogLevel.Warning);
                }

                string wfDesc = string.Format("{0} [{1}]",
                    brPlan.Description ?? brPlan.Name,
                    brPlan.RuleId ?? "");
                if (wfDesc.Length > 240) wfDesc = wfDesc.Substring(0, 240);

                Guid targetWfId = existingWfId;
                Exception lastXamlEx = null;

                if (targetWfId != Guid.Empty)
                {
                    // Deactivate first if active (statecode != 0) so Dataverse permits ProcessTrigger & XAML updates
                    if (existingStateCode != 0)
                    {
                        try
                        {
                            var deactReq = new OrganizationRequest("SetState");
                            deactReq["EntityMoniker"] = new EntityReference("workflow", targetWfId);
                            deactReq["State"] = new OptionSetValue(0);  // Draft
                            deactReq["Status"] = new OptionSetValue(1); // Draft
                            _service.Execute(deactReq);
                        }
                        catch (Exception deactEx)
                        {
                            Log(string.Format("Notice deactivating Business Rule '{0}' ({1}) before update: {2}",
                                brPlan.Name, targetWfId, GetFullExceptionMessage(deactEx)), LogLevel.Warning);
                        }
                    }

                    bool updated = false;
                    foreach (var xamlAttempt in candidateXamls)
                    {
                        try
                        {
                            var upd = new Entity("workflow") { Id = targetWfId };
                            upd["name"] = brPlan.Name;
                            upd["description"] = wfDesc;
                            upd["scope"] = new OptionSetValue(4); // 4 = Entity / All Forms
                            upd["xaml"] = xamlAttempt;
                            _service.Update(upd);
                            brPlan.RawXaml = xamlAttempt;
                            updated = true;
                            break;
                        }
                        catch (Exception exUpd)
                        {
                            lastXamlEx = exUpd;
                        }
                    }

                    if (!updated && lastXamlEx != null)
                        throw lastXamlEx;
                }
                else
                {
                    foreach (var xamlAttempt in candidateXamls)
                    {
                        bool createdOk = false;
                        // Try full PBL attributes first, then fallback to minimal attribute set
                        for (int pass = 0; pass < 2 && !createdOk; pass++)
                        {
                            try
                            {
                                var wf = (pass == 0) ? new Entity("workflow") { Id = plannedWfId } : new Entity("workflow");
                                wf["name"] = brPlan.Name;
                                wf["category"] = new OptionSetValue(2); // 2 = Business Rule (PBL)
                                wf["type"] = new OptionSetValue(1);     // 1 = Definition
                                wf["primaryentity"] = tableLogical;
                                wf["scope"] = new OptionSetValue(4);    // 4 = Entity / All Forms
                                wf["description"] = wfDesc;
                                wf["xaml"] = xamlAttempt;
                                if (pass == 0)
                                {
                                    wf["mode"] = new OptionSetValue(0); // 0 = Background (PBL)
                                    wf["ondemand"] = false;
                                    wf["subprocess"] = false;
                                    wf["syncworkflowlogonfailure"] = false;
                                    wf["triggeroncreate"] = false;
                                    wf["triggerondelete"] = false;
                                }

                                targetWfId = _service.Create(wf);
                                brPlan.RawXaml = xamlAttempt;
                                createdOk = targetWfId != Guid.Empty;
                            }
                            catch (Exception exCreate)
                            {
                                lastXamlEx = exCreate;
                            }
                        }
                        if (createdOk) break;
                    }

                    if (targetWfId == Guid.Empty && lastXamlEx != null)
                        throw lastXamlEx;
                }

                if (targetWfId != Guid.Empty)
                {
                    brPlan.WorkflowId = targetWfId;
                    brPlan.IsNativeWorkflow = true;

                    // Add Business Rule process to the unmanaged solution (ComponentType = 29 = Workflow/Process)
                    if (!string.IsNullOrWhiteSpace(solUnique) &&
                        !string.Equals(solUnique, "Default", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(solUnique, "Active", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            _service.Execute(new AddSolutionComponentRequest
                            {
                                ComponentType = 29,
                                ComponentId = targetWfId,
                                SolutionUniqueName = solUnique,
                                AddRequiredComponents = false
                            });
                        }
                        catch (Exception solEx)
                        {
                            Log(string.Format("Notice adding Business Rule '{0}' ({1}) to solution '{2}': {3}",
                                brPlan.Name, targetWfId, solUnique, GetFullExceptionMessage(solEx)), LogLevel.Warning);
                        }
                    }

                    // While workflow is still in Draft state, wire ProcessTrigger records so Dynamics Form Editor & runtime show/fire this rule
                    DeleteProcessTriggersForWorkflow(_service, targetWfId);
                    int createdTriggers = CreateProcessTriggersForBusinessRule(_service, targetWfId, tableLogical, mainFormId, triggerFields, Log);
                    if (createdTriggers == 0)
                    {
                        Log(string.Format("Warning: Created 0 ProcessTrigger records for Business Rule '{0}' ({1}); Classic Form Editor may not display it.", brPlan.Name, targetWfId), LogLevel.Warning);
                    }

                    // Activate the Business Rule (State = 1 Activated, Status = 2 Activated)
                    bool activated = false;
                    Exception lastActEx = null;

                    try
                    {
                        var actReq = new OrganizationRequest("SetState");
                        actReq["EntityMoniker"] = new EntityReference("workflow", targetWfId);
                        actReq["State"] = new OptionSetValue(1);
                        actReq["Status"] = new OptionSetValue(2);
                        _service.Execute(actReq);
                        activated = true;
                    }
                    catch (Exception actEx)
                    {
                        lastActEx = actEx;
                        foreach (var xamlAttempt in candidateXamls)
                        {
                            if (string.Equals(xamlAttempt, brPlan.RawXaml, StringComparison.Ordinal)) continue;
                            try
                            {
                                var updFallback = new Entity("workflow") { Id = targetWfId };
                                updFallback["xaml"] = xamlAttempt;
                                _service.Update(updFallback);
                                brPlan.RawXaml = xamlAttempt;

                                var actReq2 = new OrganizationRequest("SetState");
                                actReq2["EntityMoniker"] = new EntityReference("workflow", targetWfId);
                                actReq2["State"] = new OptionSetValue(1);
                                actReq2["Status"] = new OptionSetValue(2);
                                _service.Execute(actReq2);
                                activated = true;
                                break;
                            }
                            catch (Exception exAct2)
                            {
                                lastActEx = exAct2;
                            }
                        }
                    }

                    // Post-activation readback verification
                    bool liveStateActive = false;
                    bool hasClientData = false;
                    try
                    {
                        var verifyWf = _service.Retrieve("workflow", targetWfId, new ColumnSet("statecode", "statuscode", "clientdata"));
                        var vsc = verifyWf != null ? verifyWf.GetAttributeValue<OptionSetValue>("statecode") : null;
                        liveStateActive = vsc != null && vsc.Value == 1;
                        string cdata = verifyWf != null ? verifyWf.GetAttributeValue<string>("clientdata") : null;
                        hasClientData = !string.IsNullOrWhiteSpace(cdata);
                    }
                    catch { }

                    if (activated && liveStateActive)
                    {
                        Log(string.Format("Created & Activated native Dataverse Business Rule (workflow category=2) '{0}' ({1}) on '{2}' with {3} ProcessTrigger(s){4}.",
                            brPlan.Name, targetWfId, tableLogical, createdTriggers, hasClientData ? " [clientdata compiled]" : ""), LogLevel.Success);
                        return createdTriggers > 0;
                    }
                    else if (activated)
                    {
                        Log(string.Format("Business Rule '{0}' ({1}) SetState executed, but live statecode was not Active (triggers={2}).",
                            brPlan.Name, targetWfId, createdTriggers), LogLevel.Warning);
                        return false;
                    }
                    else
                    {
                        Log(string.Format("Created native Business Rule '{0}' ({1}) in Draft state (activation failed: {2}).",
                            brPlan.Name, targetWfId, GetFullExceptionMessage(lastActEx)), LogLevel.Warning);
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice deploying native Business Rule '{0}': {1}", brPlan.Name, GetFullExceptionMessage(ex)), LogLevel.Warning);
            }

            return false;
        }

        private void DeleteNativeDataverseBusinessRule(
            TablePlan table,
            string tableLogical,
            string ruleId,
            string ruleName)
        {
            if (_service == null || string.IsNullOrWhiteSpace(tableLogical))
                return;

            try
            {
                var wq = new QueryExpression("workflow")
                {
                    ColumnSet = new ColumnSet("workflowid", "name", "description", "statecode")
                };
                wq.Criteria.AddCondition("primaryentity", ConditionOperator.Equal, tableLogical);
                wq.Criteria.AddCondition("category", ConditionOperator.Equal, 2); // 2 = Business Rule
                wq.Criteria.AddCondition("type", ConditionOperator.Equal, 1);     // 1 = Definition

                var wfRes = _service.RetrieveMultiple(wq);
                foreach (var w in wfRes.Entities)
                {
                    string wName = w.GetAttributeValue<string>("name") ?? "";
                    string wDesc = w.GetAttributeValue<string>("description") ?? "";
                    bool match =
                        (!string.IsNullOrWhiteSpace(ruleName) && string.Equals(wName.Trim(), ruleName.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrWhiteSpace(ruleId) && string.Equals(wName.Trim(), ruleId.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrWhiteSpace(ruleId) && wDesc.IndexOf(ruleId, StringComparison.OrdinalIgnoreCase) >= 0);

                    if (match)
                    {
                        var sc = w.GetAttributeValue<OptionSetValue>("statecode");
                        if (sc != null && sc.Value != 0)
                        {
                            try
                            {
                                var deactReq = new OrganizationRequest("SetState");
                                deactReq["EntityMoniker"] = new EntityReference("workflow", w.Id);
                                deactReq["State"] = new OptionSetValue(0);
                                deactReq["Status"] = new OptionSetValue(1);
                                _service.Execute(deactReq);
                            }
                            catch { }
                        }

                        DeleteProcessTriggersForWorkflow(_service, w.Id);
                        _service.Delete("workflow", w.Id);
                        Log(string.Format("Deleted native Dataverse Business Rule '{0}' ({1}) from '{2}'.", wName, w.Id, tableLogical), LogLevel.Success);
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice deleting native Business Rule '{0}': {1}", ruleName ?? ruleId, GetFullExceptionMessage(ex)), LogLevel.Warning);
            }
        }

        private void ExecuteHtmlDashboardChanges(
            TablePlan table,
            string tableLogical,
            string pfx,
            string solUnique,
            ChangeSet changeSet,
            Action<string> statusCallback)
        {
            if (_service == null || changeSet == null || changeSet.Changes == null) return;

            var dashChanges = changeSet.Changes.Where(c => c.Type == ChangeType.CreateHtmlDashboard).ToList();
            foreach (var dc in dashChanges)
            {
                var op = dc.Metadata as AtomicOperationContract ?? new AtomicOperationContract();
                string wrName = !string.IsNullOrWhiteSpace(dc.TargetElement) ? dc.TargetElement.Trim() : (pfx + "_" + tableLogical + "_dashboard.html");
                if (!wrName.Contains("_")) wrName = pfx + "_" + wrName;
                if (!wrName.EndsWith(".html", StringComparison.OrdinalIgnoreCase) && !wrName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                    wrName += ".html";

                dc.TargetElement = wrName;
                string displayTitle = !string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName.Trim() : (table.DisplayName + " Dashboard");
                string htmlContent = DataverseAtomicArsenal.SynthesizeHtmlDashboardWebResource(table, op, pfx);

                if (statusCallback != null) statusCallback(string.Format("Deploying HTML5 Dashboard WebResource '{0}'...", wrName));

                try
                {
                    var q = new QueryExpression("webresource")
                    {
                        ColumnSet = new ColumnSet("webresourceid", "name")
                    };
                    q.Criteria.AddCondition("name", ConditionOperator.Equal, wrName);
                    var existing = _service.RetrieveMultiple(q);

                    Guid wrId;
                    if (existing.Entities.Count > 0)
                    {
                        wrId = existing.Entities[0].Id;
                        var upd = new Entity("webresource") { Id = wrId };
                        upd["content"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(htmlContent));
                        upd["displayname"] = displayTitle;
                        _service.Update(upd);
                    }
                    else
                    {
                        var wr = new Entity("webresource");
                        wr["name"] = wrName;
                        wr["displayname"] = displayTitle;
                        wr["webresourcetype"] = new OptionSetValue(1); // 1 = Webpage (HTML)
                        wr["content"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(htmlContent));
                        wrId = _service.Create(wr);

                        try
                        {
                            _service.Execute(new AddSolutionComponentRequest
                            {
                                ComponentType = 61,
                                ComponentId = wrId,
                                SolutionUniqueName = solUnique,
                                AddRequiredComponents = false
                            });
                        }
                        catch { }
                    }

                    try
                    {
                        _service.Execute(new PublishXmlRequest
                        {
                            ParameterXml = string.Format("<importexportxml><webresources><webresource>{0}</webresource></webresources></importexportxml>", wrId)
                        });
                    }
                    catch { }

                    Log(string.Format("Deployed HTML5 Dashboard WebResource '{0}' ({1}).", wrName, displayTitle), LogLevel.Success);
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice deploying HTML5 Dashboard '{0}': {1}", wrName, ex.Message), LogLevel.Warning);
                }
            }
        }

        private void ExecuteViewAtomicChanges(TablePlan table, string tableLogical, ChangeSet changeSet, SolutionPlan plan, Action<string> statusCallback)
        {
            if (_service == null || changeSet == null || changeSet.Changes == null) return;

            var viewChanges = changeSet.Changes.Where(c =>
                c.Scope == ModificationScope.Views ||
                c.Type == ChangeType.AddViewColumn ||
                c.Type == ChangeType.RemoveViewColumn ||
                c.Type == ChangeType.UpdateViewColumns ||
                c.Type == ChangeType.MoveViewColumnPosition ||
                c.Type == ChangeType.SetViewColumnWidth ||
                c.Type == ChangeType.SwapViewColumns ||
                c.Type == ChangeType.RestoreDefaultViewColumns ||
                c.Type == ChangeType.SetViewSortAndFilter ||
                c.Type == ChangeType.AddViewFilterCondition ||
                c.Type == ChangeType.RemoveViewFilterCondition ||
                c.Type == ChangeType.ClearViewFilters ||
                c.Type == ChangeType.CreatePublicView ||
                c.Type == ChangeType.RenameOrSetDefaultView).ToList();

            if (viewChanges.Count == 0) return;

            if (statusCallback != null) statusCallback(string.Format("Applying surgical view & FetchXML updates for '{0}'...", table.DisplayName));

            // Cache live Picklist option label -> integer value mappings for FetchXML filter resolution
            var optionCache = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            Func<string, string, string> optionResolver = (fieldLogical, rawLabelOrVal) =>
            {
                if (string.IsNullOrWhiteSpace(fieldLogical) || string.IsNullOrWhiteSpace(rawLabelOrVal)) return rawLabelOrVal;
                int parsedInt;
                if (int.TryParse(rawLabelOrVal.Trim(), out parsedInt)) return parsedInt.ToString();

                Dictionary<string, int> map;
                if (!optionCache.TryGetValue(fieldLogical, out map))
                {
                    map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        var attrReq = new RetrieveAttributeRequest
                        {
                            EntityLogicalName = tableLogical,
                            LogicalName = fieldLogical.ToLowerInvariant(),
                            RetrieveAsIfPublished = true
                        };
                        var attrResp = (RetrieveAttributeResponse)_service.Execute(attrReq);
                        var enumMeta = attrResp.AttributeMetadata as EnumAttributeMetadata;
                        if (enumMeta != null && enumMeta.OptionSet != null && enumMeta.OptionSet.Options != null)
                        {
                            foreach (var opt in enumMeta.OptionSet.Options)
                            {
                                if (!opt.Value.HasValue) continue;
                                string lbl = (opt.Label != null && opt.Label.UserLocalizedLabel != null)
                                    ? opt.Label.UserLocalizedLabel.Label
                                    : null;
                                if (!string.IsNullOrWhiteSpace(lbl))
                                    map[lbl.Trim()] = opt.Value.Value;
                                if (opt.Label != null && opt.Label.LocalizedLabels != null)
                                {
                                    foreach (var ll in opt.Label.LocalizedLabels)
                                    {
                                        if (ll != null && !string.IsNullOrWhiteSpace(ll.Label))
                                            map[ll.Label.Trim()] = opt.Value.Value;
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                    optionCache[fieldLogical] = map;
                }

                int matchedVal;
                if (map.TryGetValue(rawLabelOrVal.Trim(), out matchedVal))
                    return matchedVal.ToString();

                var partial = map.FirstOrDefault(kv => kv.Key.IndexOf(rawLabelOrVal.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
                if (!string.IsNullOrEmpty(partial.Key))
                    return partial.Value.ToString();

                return rawLabelOrVal;
            };

            try
            {
                var q = new QueryExpression("savedquery")
                {
                    ColumnSet = new ColumnSet("savedqueryid", "name", "layoutxml", "fetchxml", "querytype", "isdefault", "returnedtypecode")
                };
                q.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, tableLogical);
                q.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0);
                var typeFilter = new FilterExpression(LogicalOperator.Or);
                typeFilter.AddCondition("querytype", ConditionOperator.Equal, 0); // Public Views
                typeFilter.AddCondition("querytype", ConditionOperator.Equal, 2); // Associated Views
                q.Criteria.AddFilter(typeFilter);

                var viewsResult = _service.RetrieveMultiple(q);
                var publicViews = viewsResult.Entities
                    .Where(e => e.GetAttributeValue<int>("querytype") == 0)
                    .OrderByDescending(e => e.GetAttributeValue<bool>("isdefault"))
                    .ToList();
                var associatedViews = viewsResult.Entities
                    .Where(e => e.GetAttributeValue<int>("querytype") == 2)
                    .ToList();

                foreach (var vc in viewChanges)
                {
                    var op = vc.Metadata as AtomicOperationContract ?? new AtomicOperationContract
                    {
                        Op = vc.Type == ChangeType.AddViewColumn ? "view_add_column"
                           : vc.Type == ChangeType.RemoveViewColumn ? "view_remove_column"
                           : "view_insert_or_move_column_at_position",
                        Target = vc.TargetElement
                    };

                    if (vc.Type == ChangeType.CreatePublicView)
                    {
                        var templateView = publicViews.FirstOrDefault();
                        if (templateView != null)
                        {
                            string baseLayout = templateView.GetAttributeValue<string>("layoutxml");
                            string baseFetch = templateView.GetAttributeValue<string>("fetchxml");
                            if (op.Fields != null && op.Fields.Count > 0)
                            {
                                var colOp = new AtomicOperationContract
                                {
                                    Op = "view_reorder_columns_preserving_rest",
                                    Fields = op.Fields
                                };
                                DataverseAtomicArsenal.ApplySurgicalViewPatch(table, colOp, ref baseLayout, ref baseFetch, optionResolver);
                            }
                            if (!string.IsNullOrWhiteSpace(op.SortAttribute))
                            {
                                var sortOp = new AtomicOperationContract
                                {
                                    Op = "view_set_primary_sort",
                                    SortAttribute = op.SortAttribute,
                                    SortDescending = op.SortDescending
                                };
                                DataverseAtomicArsenal.ApplySurgicalViewPatch(table, sortOp, ref baseLayout, ref baseFetch, optionResolver);
                            }

                            string newViewName = !string.IsNullOrWhiteSpace(op.ViewName)
                                ? op.ViewName.Trim()
                                : (!string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName.Trim() : (table.DisplayName + " - Custom View"));

                            var newView = new Entity("savedquery");
                            newView["name"] = newViewName;
                            newView["returnedtypecode"] = tableLogical;
                            newView["querytype"] = 0;
                            newView["isdefault"] = op.IsDefault.HasValue && op.IsDefault.Value;
                            newView["layoutxml"] = baseLayout;
                            newView["fetchxml"] = baseFetch;
                            Guid newViewId = _service.Create(newView);
                            Log(string.Format("Created new public view '{0}' ({1}) on '{2}'.", newViewName, newViewId, tableLogical), LogLevel.Success);
                        }
                        continue;
                    }

                    if (vc.Type == ChangeType.RenameOrSetDefaultView)
                    {
                        var targetView = publicViews.FirstOrDefault();
                        if (targetView != null)
                        {
                            var upd = new Entity("savedquery") { Id = targetView.Id };
                            if (!string.IsNullOrWhiteSpace(op.ViewName)) upd["name"] = op.ViewName.Trim();
                            else if (!string.IsNullOrWhiteSpace(op.DisplayName)) upd["name"] = op.DisplayName.Trim();
                            if (op.IsDefault.HasValue) upd["isdefault"] = op.IsDefault.Value;
                            _service.Update(upd);
                            Log(string.Format("Updated public view metadata on '{0}'.", tableLogical), LogLevel.Success);
                        }
                        continue;
                    }

                    // Apply surgical layout & FetchXML patch to active public views (and column patches to associated views)
                    var targetViews = new List<Entity>(publicViews);
                    bool isColumnOp = vc.Type == ChangeType.AddViewColumn ||
                                      vc.Type == ChangeType.RemoveViewColumn ||
                                      vc.Type == ChangeType.MoveViewColumnPosition ||
                                      vc.Type == ChangeType.UpdateViewColumns ||
                                      vc.Type == ChangeType.SetViewColumnWidth ||
                                      vc.Type == ChangeType.SwapViewColumns ||
                                      vc.Type == ChangeType.RestoreDefaultViewColumns;
                    if (isColumnOp)
                    {
                        targetViews.AddRange(associatedViews);
                    }

                    foreach (var v in targetViews)
                    {
                        string vName = v.GetAttributeValue<string>("name") ?? "Public View";
                        string lXml = v.GetAttributeValue<string>("layoutxml");
                        string fXml = v.GetAttributeValue<string>("fetchxml");

                        string origL = lXml;
                        string origF = fXml;

                        DataverseAtomicArsenal.ApplySurgicalViewPatch(table, op, ref lXml, ref fXml, optionResolver);

                        if (!string.Equals(origL, lXml, StringComparison.Ordinal) ||
                            !string.Equals(origF, fXml, StringComparison.Ordinal))
                        {
                            var upd = new Entity("savedquery") { Id = v.Id };
                            if (!string.Equals(origL, lXml, StringComparison.Ordinal))
                                upd["layoutxml"] = lXml;
                            if (!string.Equals(origF, fXml, StringComparison.Ordinal))
                                upd["fetchxml"] = fXml;

                            _service.Update(upd);
                            v["layoutxml"] = lXml;
                            v["fetchxml"] = fXml;
                            Log(string.Format("Surgically updated view '{0}' on '{1}': {2}", vName, tableLogical, vc.Description), LogLevel.Success);
                        }
                    }
                }

                // Sync in-memory table.ViewColumns from the primary public view's updated layoutxml
                var primaryPublic = publicViews.FirstOrDefault();
                if (primaryPublic != null)
                {
                    string finalLayout = primaryPublic.GetAttributeValue<string>("layoutxml");
                    if (!string.IsNullOrWhiteSpace(finalLayout))
                    {
                        try
                        {
                            var lDoc = XDocument.Parse(finalLayout);
                            var updatedCols = lDoc.Descendants("cell")
                                .Select(c => (string)c.Attribute("name"))
                                .Where(n => !string.IsNullOrWhiteSpace(n))
                                .ToList();
                            if (updatedCols.Count > 0)
                            {
                                table.ViewColumns = updatedCols;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice applying surgical view updates on '{0}': {1}", tableLogical, ex.Message), LogLevel.Warning);
            }
        }

        private void ExecuteSiteMapAtomicChanges(TablePlan table, ChangeSet changeSet, SolutionPlan plan, Action<string> statusCallback)
        {
            if (_service == null || changeSet == null || changeSet.Changes == null) return;
            bool hasSitemapChanges = changeSet.Changes.Any(c => c.Type == ChangeType.AddSiteMapSubArea || c.Type == ChangeType.RemoveSiteMapSubArea);
            if (!hasSitemapChanges || plan == null) return;

            if (statusCallback != null) statusCallback("Updating SiteMap navigation...");
            UpdateSiteMapNavigation(plan);
        }

        private void ExecuteDataSeedingAtomicChanges(TablePlan table, string tableLogical, ChangeSet changeSet, Action<string> statusCallback)
        {
            if (_service == null || changeSet == null || changeSet.Changes == null) return;

            var seedChanges = changeSet.Changes.Where(c => c.Type == ChangeType.SeedSampleRecords).ToList();
            foreach (var sc in seedChanges)
            {
                var op = sc.Metadata as AtomicOperationContract;
                int count = (op != null && op.RecordCount.HasValue && op.RecordCount.Value > 0) ? op.RecordCount.Value : 10;
                if (count > 50) count = 50;

                if (statusCallback != null) statusCallback(string.Format("Seeding {0} sample test records into '{1}'...", count, table.DisplayName));

                string primaryAttr = !string.IsNullOrWhiteSpace(table.PrimaryAttributeName)
                    ? table.PrimaryAttributeName.ToLowerInvariant().Trim()
                    : (tableLogical + "name");

                int created = 0;
                for (int i = 1; i <= count; i++)
                {
                    try
                    {
                        var rec = new Entity(tableLogical);
                        rec[primaryAttr] = string.Format("{0} — Sample #{1:00}", table.DisplayName, i);

                        if (table.Attributes != null)
                        {
                            foreach (var attr in table.Attributes)
                            {
                                if (attr == null || string.IsNullOrWhiteSpace(attr.SchemaName)) continue;
                                string aName = attr.SchemaName.ToLowerInvariant().Trim();
                                if (aName == primaryAttr || aName == tableLogical + "id") continue;
                                string dt = (attr.DataType ?? "Text").ToLowerInvariant();

                                if (dt == "datetime" || dt == "dateonly")
                                {
                                    rec[aName] = DateTime.UtcNow.Date.AddDays((i % 7) - 1);
                                }
                                else if (dt == "wholenumber")
                                {
                                    rec[aName] = i * 10;
                                }
                                else if (dt == "money")
                                {
                                    rec[aName] = new Money(1000m * i);
                                }
                                else if (dt == "decimal")
                                {
                                    rec[aName] = 100.5m * i;
                                }
                                else if (dt == "boolean")
                                {
                                    rec[aName] = (i % 2 == 0);
                                }
                            }
                        }

                        _service.Create(rec);
                        created++;
                    }
                    catch { }
                }

                if (created > 0)
                {
                    Log(string.Format("Seeded {0} sample test record(s) into '{1}'.", created, table.DisplayName), LogLevel.Success);
                }
            }
        }

        private bool ApplyFormOperationsToXml(XDocument doc, List<FormOperation> operations, TablePlan table, SolutionPlan plan)
        {
            if (doc == null || operations == null || operations.Count == 0) return false;
            bool modified = false;
            string langCode = _baseLanguageCode.ToString();

            foreach (var op in operations)
            {
                if (op == null || string.IsNullOrWhiteSpace(op.Op)) continue;
                string action = op.Op.ToLowerInvariant().Trim();

                // 1. ADD SECTION
                if (action == "add_section")
                {
                    string targetTabName = !string.IsNullOrWhiteSpace(op.Tab) ? op.Tab.Trim() : "Général";
                    var tabElem = FindTabElement(doc, targetTabName);
                    if (tabElem == null)
                    {
                        tabElem = doc.Descendants("tab").FirstOrDefault();
                    }
                    if (tabElem == null)
                    {
                        var tabsElem = doc.Descendants("tabs").FirstOrDefault();
                        if (tabsElem == null)
                        {
                            tabsElem = new XElement("tabs");
                            if (doc.Root != null) doc.Root.Add(tabsElem);
                        }
                        tabElem = new XElement("tab",
                            new XAttribute("name", "tab_" + Guid.NewGuid().ToString("N").Substring(0, 8)),
                            new XAttribute("verticallayout", "true"),
                            new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("IsUserDefined", "0"),
                            new XElement("labels",
                                new XElement("label",
                                    new XAttribute("description", targetTabName),
                                    new XAttribute("languagecode", langCode)
                                )
                            )
                        );
                        tabsElem.Add(tabElem);
                    }

                    var sectionsElem = tabElem.Descendants("sections").FirstOrDefault();
                    if (sectionsElem == null)
                    {
                        sectionsElem = new XElement("sections");
                        var colElem = tabElem.Descendants("column").FirstOrDefault();
                        if (colElem == null)
                        {
                            var colsElem = new XElement("columns");
                            colElem = new XElement("column", new XAttribute("width", "100%"));
                            colsElem.Add(colElem);
                            tabElem.Add(colsElem);
                        }
                        colElem.Add(sectionsElem);
                    }

                    string secName = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : ("sec_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    string secDisplayName = !string.IsNullOrWhiteSpace(op.DisplayName) ? op.DisplayName.Trim() : secName;
                    int cols = op.Columns > 0 ? op.Columns : 1;

                    var newSecElem = new XElement("section",
                        new XAttribute("name", secName),
                        new XAttribute("showlabel", "true"),
                        new XAttribute("showbar", "false"),
                        new XAttribute("columns", cols.ToString()),
                        new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                        new XAttribute("IsUserDefined", "0"),
                        new XElement("labels",
                            new XElement("label",
                                new XAttribute("description", secDisplayName),
                                new XAttribute("languagecode", langCode)
                            )
                        ),
                        new XElement("rows")
                    );

                    var rowsElem = newSecElem.Element("rows");

                    if (!string.IsNullOrWhiteSpace(op.Field))
                    {
                        string fld = op.Field.ToLowerInvariant().Trim();
                        var attr = table.Attributes != null ? table.Attributes.FirstOrDefault(a => string.Equals(a.SchemaName, fld, StringComparison.OrdinalIgnoreCase)) : null;
                        string dName = attr != null ? attr.DisplayName : fld;
                        string dType = attr != null ? attr.DataType : "Text";
                        rowsElem.Add(new XElement("row", BuildCellXml(fld, dName, dType)));
                    }

                    if (op.Subgrid != null)
                    {
                        string targetEntity = op.Subgrid.TargetEntity;
                        string viewId = GetDefaultViewIdForEntity(targetEntity);
                        if (string.IsNullOrWhiteSpace(viewId)) viewId = "{00000000-0000-0000-0000-000000000000}";
                        string subgridId = !string.IsNullOrWhiteSpace(op.Subgrid.Name) ? op.Subgrid.Name : ("subgrid_" + targetEntity);
                        string subTitle = !string.IsNullOrWhiteSpace(op.Subgrid.Label) ? op.Subgrid.Label : targetEntity;
                        string lookupField = !string.IsNullOrWhiteSpace(op.Subgrid.RelationshipName) ? op.Subgrid.RelationshipName : (table.SchemaName + "id");
                        rowsElem.Add(new XElement("row", BuildSubgridCellXml(subgridId, subTitle, table.SchemaName, targetEntity, lookupField, viewId, plan)));
                    }

                    XElement afterSecElem = null;
                    if (!string.IsNullOrWhiteSpace(op.AfterSection))
                    {
                        afterSecElem = FindSectionElement(tabElem, op.AfterSection);
                    }

                    if (afterSecElem != null)
                    {
                        afterSecElem.AddAfterSelf(newSecElem);
                    }
                    else
                    {
                        sectionsElem.Add(newSecElem);
                    }
                    modified = true;
                }
                // 2. DELETE SECTION
                else if (action == "delete_section" || action == "remove_section")
                {
                    string targetSec = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : op.DisplayName;
                    if (!string.IsNullOrWhiteSpace(targetSec))
                    {
                        var secElem = FindSectionElement(doc, targetSec);
                        if (secElem != null)
                        {
                            secElem.Remove();
                            modified = true;
                        }
                    }
                }
                // 3. UPDATE SECTION
                else if (action == "update_section")
                {
                    string targetSec = !string.IsNullOrWhiteSpace(op.Section) ? op.Section.Trim() : op.DisplayName;
                    if (!string.IsNullOrWhiteSpace(targetSec))
                    {
                        var secElem = FindSectionElement(doc, targetSec);
                        if (secElem != null)
                        {
                            if (op.Columns > 0)
                            {
                                secElem.SetAttributeValue("columns", op.Columns.ToString());
                                modified = true;
                            }
                            if (!string.IsNullOrWhiteSpace(op.DisplayName))
                            {
                                var lbl = secElem.Descendants("label").FirstOrDefault();
                                if (lbl != null)
                                {
                                    lbl.SetAttributeValue("description", op.DisplayName.Trim());
                                    modified = true;
                                }
                            }
                        }
                    }
                }
                // 4. ADD FIELD
                else if (action == "add_field")
                {
                    if (!string.IsNullOrWhiteSpace(op.Field))
                    {
                        string fieldName = op.Field.ToLowerInvariant().Trim();
                        XElement targetSecElem = null;
                        if (!string.IsNullOrWhiteSpace(op.Section))
                        {
                            targetSecElem = FindSectionElement(doc, op.Section);
                        }
                        if (targetSecElem == null)
                        {
                            Log(string.Format("Notice: Target section '{0}' not found for add_field '{1}', falling back to default section.", op.Section, fieldName), LogLevel.Warning);
                            targetSecElem = doc.Descendants("section").FirstOrDefault();
                        }

                        if (targetSecElem != null)
                        {
                            var rowsElem = targetSecElem.Element("rows");
                            if (rowsElem == null)
                            {
                                rowsElem = new XElement("rows");
                                targetSecElem.Add(rowsElem);
                            }

                            var existingCell = targetSecElem.Descendants("cell").FirstOrDefault(c => CellMatchesField(c, fieldName));

                            if (existingCell != null)
                            {
                                if (!string.IsNullOrWhiteSpace(op.AfterField) || !string.IsNullOrWhiteSpace(op.BeforeField) || op.Index.HasValue)
                                {
                                    var parentRow = existingCell.Parent;
                                    var cellClone = new XElement(existingCell);
                                    existingCell.Remove();
                                    if (parentRow != null && !parentRow.Elements("cell").Any())
                                    {
                                        parentRow.Remove();
                                    }
                                    var newRow = new XElement("row", cellClone);
                                    InsertRowAtPosition(rowsElem, newRow, op.AfterField, op.BeforeField, op.Index);
                                    modified = true;
                                }
                                else
                                {
                                    Log(string.Format("Field '{0}' already exists on section, preserving position.", fieldName), LogLevel.Info);
                                }
                            }
                            else
                            {
                                var attr = table.Attributes != null 
                                    ? table.Attributes.FirstOrDefault(a => string.Equals(a.SchemaName, fieldName, StringComparison.OrdinalIgnoreCase))
                                    : null;

                                string displayName = attr != null ? attr.DisplayName : fieldName;
                                string dataType = attr != null ? attr.DataType : "Text";

                                var cellElem = BuildCellXml(fieldName, displayName, dataType);
                                var newRow = new XElement("row", cellElem);
                                InsertRowAtPosition(rowsElem, newRow, op.AfterField, op.BeforeField, op.Index);
                                modified = true;
                            }
                        }
                    }
                }
                // 4b. MOVE / REORDER FIELD
                else if (action == "move_field" || action == "reorder_field")
                {
                    if (!string.IsNullOrWhiteSpace(op.Field))
                    {
                        string fieldName = op.Field.ToLowerInvariant().Trim();

                        // 1. Locate existing cell anywhere in the form XML
                        var existingCell = doc.Descendants("cell").FirstOrDefault(c => CellMatchesField(c, fieldName));
                        XElement cellToPlace = null;

                        if (existingCell != null)
                        {
                            var parentRow = existingCell.Parent;
                            cellToPlace = new XElement(existingCell);
                            existingCell.Remove();
                            if (parentRow != null && !parentRow.Elements("cell").Any())
                            {
                                parentRow.Remove();
                            }
                        }
                        else
                        {
                            var attr = table.Attributes != null 
                                ? table.Attributes.FirstOrDefault(a => string.Equals(a.SchemaName, fieldName, StringComparison.OrdinalIgnoreCase))
                                : null;
                            string displayName = attr != null ? attr.DisplayName : fieldName;
                            string dataType = attr != null ? attr.DataType : "Text";
                            cellToPlace = BuildCellXml(fieldName, displayName, dataType);
                        }

                        // 2. Identify target section
                        XElement targetSecElem = null;
                        if (!string.IsNullOrWhiteSpace(op.Section))
                        {
                            targetSecElem = FindSectionElement(doc, op.Section);
                        }
                        if (targetSecElem == null)
                        {
                            Log(string.Format("Notice: Target section '{0}' not found for move_field '{1}', falling back to default section.", op.Section, fieldName), LogLevel.Warning);
                            targetSecElem = doc.Descendants("section").FirstOrDefault();
                        }

                        if (targetSecElem != null)
                        {
                            var rowsElem = targetSecElem.Element("rows");
                            if (rowsElem == null)
                            {
                                rowsElem = new XElement("rows");
                                targetSecElem.Add(rowsElem);
                            }

                            var newRow = new XElement("row", cellToPlace);
                            InsertRowAtPosition(rowsElem, newRow, op.AfterField, op.BeforeField, op.Index);
                            modified = true;
                        }
                    }
                }
                // 5. REMOVE FIELD
                else if (action == "remove_field" || action == "delete_field")
                {
                    if (!string.IsNullOrWhiteSpace(op.Field))
                    {
                        string fieldName = op.Field.ToLowerInvariant().Trim();
                        var cellsToRemove = doc.Descendants("cell")
                            .Where(cell =>
                            {
                                var control = cell.Descendants("control").FirstOrDefault();
                                if (control == null) return false;

                                string ctrlId = (string)control.Attribute("id");
                                string datafield = (string)control.Attribute("datafieldname");

                                return string.Equals(ctrlId, fieldName, StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(datafield, fieldName, StringComparison.OrdinalIgnoreCase);
                            })
                            .ToList();

                        foreach (var cell in cellsToRemove)
                        {
                            var parentRow = cell.Parent;
                            cell.Remove();
                            if (parentRow != null && !parentRow.Elements("cell").Any())
                            {
                                parentRow.Remove();
                            }
                            modified = true;
                        }
                    }
                }
                // 6. ADD SUBGRID
                else if (action == "add_subgrid")
                {
                    var sg = op.Subgrid;
                    if (sg == null && !string.IsNullOrWhiteSpace(op.SubgridName))
                    {
                        sg = new SubgridPlan { Name = op.SubgridName, Label = op.DisplayName ?? op.SubgridName };
                    }
                    if (sg != null)
                    {
                        XElement targetSecElem = null;
                        if (!string.IsNullOrWhiteSpace(op.Section))
                        {
                            targetSecElem = FindSectionElement(doc, op.Section);
                        }
                        if (targetSecElem == null)
                        {
                            targetSecElem = doc.Descendants("section").FirstOrDefault();
                        }

                        if (targetSecElem != null)
                        {
                            var rowsElem = targetSecElem.Element("rows");
                            if (rowsElem == null)
                            {
                                rowsElem = new XElement("rows");
                                targetSecElem.Add(rowsElem);
                            }

                            string targetEntity = !string.IsNullOrWhiteSpace(sg.TargetEntity) ? sg.TargetEntity.ToLowerInvariant().Trim() : string.Empty;
                            if (string.IsNullOrEmpty(targetEntity) && plan != null && plan.Tables != null)
                            {
                                string curTbl = table.SchemaName.ToLowerInvariant().Trim();
                                foreach (var cand in plan.Tables)
                                {
                                    if (cand.Relationships != null && cand.Relationships.Any(r => string.Equals(r.ParentTable, curTbl, StringComparison.OrdinalIgnoreCase)))
                                    {
                                        targetEntity = cand.SchemaName.ToLowerInvariant().Trim();
                                        break;
                                    }
                                }
                            }

                            if (!string.IsNullOrEmpty(targetEntity))
                            {
                                string viewId = GetDefaultViewIdForEntity(targetEntity);
                                if (string.IsNullOrWhiteSpace(viewId)) viewId = "{00000000-0000-0000-0000-000000000000}";
                                string subgridId = !string.IsNullOrWhiteSpace(sg.Name) ? sg.Name : ("subgrid_" + targetEntity);
                                string subTitle = !string.IsNullOrWhiteSpace(sg.Label) ? sg.Label : targetEntity;
                                string lookupField = !string.IsNullOrWhiteSpace(sg.RelationshipName) ? sg.RelationshipName : (table.SchemaName + "id");

                                var existingCtrls = targetSecElem.Descendants("control")
                                    .Where(c => string.Equals((string)c.Attribute("id"), subgridId, StringComparison.OrdinalIgnoreCase))
                                    .ToList();
                                foreach (var ec in existingCtrls)
                                {
                                    var cell = ec.Ancestors("cell").FirstOrDefault();
                                    if (cell != null)
                                    {
                                        var row = cell.Parent;
                                        cell.Remove();
                                        if (row != null && !row.Elements("cell").Any()) row.Remove();
                                    }
                                }

                                var subCell = BuildSubgridCellXml(subgridId, subTitle, table.SchemaName, targetEntity, lookupField, viewId, plan);
                                string secColsStr = (string)targetSecElem.Attribute("columns") ?? "1";
                                int secCols;
                                if (int.TryParse(secColsStr, out secCols) && secCols > 1)
                                {
                                    subCell.SetAttributeValue("colspan", secCols.ToString());
                                }
                                rowsElem.Add(new XElement("row", subCell));
                                modified = true;
                            }
                        }
                    }
                }
                // 7. DELETE SUBGRID
                else if (action == "delete_subgrid" || action == "remove_subgrid")
                {
                    string subgridName = !string.IsNullOrWhiteSpace(op.SubgridName) ? op.SubgridName.Trim() : (op.Subgrid != null ? op.Subgrid.Name : op.Section);
                    if (!string.IsNullOrWhiteSpace(subgridName))
                    {
                        var subgridCtrls = doc.Descendants("control")
                            .Where(c =>
                            {
                                string id = (string)c.Attribute("id");
                                if (!string.IsNullOrEmpty(id) && string.Equals(id, subgridName, StringComparison.OrdinalIgnoreCase))
                                    return true;

                                var param = c.Element("parameters");
                                if (param != null)
                                {
                                    var target = param.Element("TargetEntityType");
                                    if (target != null && string.Equals(target.Value, subgridName, StringComparison.OrdinalIgnoreCase))
                                        return true;
                                }
                                return false;
                            })
                            .ToList();

                        foreach (var ctrl in subgridCtrls)
                        {
                            var cell = ctrl.Ancestors("cell").FirstOrDefault();
                            if (cell != null)
                            {
                                var row = cell.Parent;
                                cell.Remove();
                                if (row != null && !row.Elements("cell").Any())
                                {
                                    row.Remove();
                                }
                                modified = true;
                            }
                        }
                    }
                }
            }

            return modified;
        }

        private XElement FindTabElement(XContainer container, string tabIdentifier)
        {
            if (container == null || string.IsNullOrWhiteSpace(tabIdentifier)) return null;
            string target = tabIdentifier.Trim();
            string normTarget = DiffEngine.NormalizeForMatching(target);

            return container.Descendants("tab").FirstOrDefault(t =>
            {
                string name = (string)t.Attribute("name");
                if (!string.IsNullOrEmpty(name))
                {
                    if (string.Equals(name, target, StringComparison.OrdinalIgnoreCase)) return true;
                    if (!string.IsNullOrEmpty(normTarget) && DiffEngine.NormalizeForMatching(name) == normTarget) return true;
                }

                var lbl = t.Descendants("label").FirstOrDefault();
                if (lbl != null)
                {
                    string desc = (string)lbl.Attribute("description");
                    if (!string.IsNullOrEmpty(desc))
                    {
                        if (string.Equals(desc, target, StringComparison.OrdinalIgnoreCase) || desc.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                        if (!string.IsNullOrEmpty(normTarget) && DiffEngine.NormalizeForMatching(desc) == normTarget)
                            return true;
                    }
                }
                return false;
            });
        }

        private static bool CellMatchesField(XElement cell, string fieldName)
        {
            if (cell == null || string.IsNullOrWhiteSpace(fieldName)) return false;
            var control = cell.Descendants("control").FirstOrDefault();
            if (control == null) return false;
            string id = (string)control.Attribute("id");
            string datafield = (string)control.Attribute("datafieldname");
            return string.Equals(id, fieldName, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(datafield, fieldName, StringComparison.OrdinalIgnoreCase);
        }

        private static void InsertRowAtPosition(XElement rowsElem, XElement newRow, string afterField, string beforeField, int? index)
        {
            if (rowsElem == null || newRow == null) return;

            if (!string.IsNullOrWhiteSpace(afterField))
            {
                var targetRow = rowsElem.Elements("row").FirstOrDefault(r => 
                    r.Elements("cell").Any(c => CellMatchesField(c, afterField)));
                if (targetRow != null)
                {
                    targetRow.AddAfterSelf(newRow);
                    return;
                }
            }

            if (!string.IsNullOrWhiteSpace(beforeField))
            {
                var targetRow = rowsElem.Elements("row").FirstOrDefault(r => 
                    r.Elements("cell").Any(c => CellMatchesField(c, beforeField)));
                if (targetRow != null)
                {
                    targetRow.AddBeforeSelf(newRow);
                    return;
                }
            }

            if (index.HasValue)
            {
                var existingRows = rowsElem.Elements("row").ToList();
                int targetIdx = index.Value > 0 ? index.Value - 1 : 0;
                if (targetIdx == 0 && existingRows.Count > 0)
                {
                    existingRows[0].AddBeforeSelf(newRow);
                    return;
                }
                else if (targetIdx > 0 && targetIdx < existingRows.Count)
                {
                    existingRows[targetIdx].AddBeforeSelf(newRow);
                    return;
                }
            }

            // Default: append to end of section
            rowsElem.Add(newRow);
        }

        private XElement FindSectionElement(XContainer container, string sectionIdentifier)
        {
            if (container == null || string.IsNullOrWhiteSpace(sectionIdentifier)) return null;
            string target = sectionIdentifier.Trim();
            string normTarget = DiffEngine.NormalizeForMatching(target);

            return container.Descendants("section").FirstOrDefault(s =>
            {
                string name = (string)s.Attribute("name");
                if (!string.IsNullOrEmpty(name))
                {
                    if (string.Equals(name, target, StringComparison.OrdinalIgnoreCase)) return true;
                    if (!string.IsNullOrEmpty(normTarget) && DiffEngine.NormalizeForMatching(name) == normTarget) return true;
                }

                var lbl = s.Descendants("label").FirstOrDefault();
                if (lbl != null)
                {
                    string desc = (string)lbl.Attribute("description");
                    if (!string.IsNullOrEmpty(desc))
                    {
                        if (string.Equals(desc, target, StringComparison.OrdinalIgnoreCase) || desc.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                        if (!string.IsNullOrEmpty(normTarget) && DiffEngine.NormalizeForMatching(desc) == normTarget)
                            return true;
                    }
                }
                return false;
            });
        }

        private void AttachScriptToFormEvents(XDocument doc, string scriptWebResourceName, TablePlan table, SolutionPlan plan)
        {
            if (doc == null || string.IsNullOrEmpty(scriptWebResourceName)) return;

            var formElem = doc.Root;
            if (formElem == null) return;

            var formLibs = formElem.Element("formLibraries");
            if (formLibs == null)
            {
                formLibs = new XElement("formLibraries");
                formElem.Add(formLibs);
            }

            if (!formLibs.Elements("Library").Any(l => (string)l.Attribute("name") == scriptWebResourceName))
            {
                formLibs.Add(new XElement("Library",
                    new XAttribute("name", scriptWebResourceName),
                    new XAttribute("libraryUniqueId", "{" + Guid.NewGuid().ToString() + "}")
                ));
            }

            var eventsElem = formElem.Element("events");
            if (eventsElem == null)
            {
                eventsElem = new XElement("events");
                formElem.Add(eventsElem);
            }

            var customScript = (table.ClientScripts != null) ? table.ClientScripts.FirstOrDefault() : null;
            var handlers = (customScript != null && customScript.EventHandlers != null && customScript.EventHandlers.Count > 0)
                ? customScript.EventHandlers
                : new List<ScriptEventHandlerPlan>
                {
                    new ScriptEventHandlerPlan { EventType = "onLoad", FunctionName = table.SchemaName.ToLowerInvariant() + "_onLoad" }
                };

            foreach (var handler in handlers)
            {
                string eType = (handler.EventType ?? "onLoad").ToLowerInvariant();
                string fName = handler.FunctionName;
                if (string.IsNullOrEmpty(fName)) continue;

                if (eType == "onload")
                {
                    var onLoadEvent = eventsElem.Elements("event").FirstOrDefault(e => (string)e.Attribute("name") == "onload");
                    if (onLoadEvent == null)
                    {
                        onLoadEvent = new XElement("event",
                            new XAttribute("name", "onload"),
                            new XAttribute("application", "false"),
                            new XAttribute("active", "true"),
                            new XElement("Handlers")
                        );
                        eventsElem.Add(onLoadEvent);
                    }

                    var handlersElem = onLoadEvent.Element("Handlers");
                    if (handlersElem != null && !handlersElem.Elements("Handler").Any(h => (string)h.Attribute("functionName") == fName))
                    {
                        handlersElem.Add(new XElement("Handler",
                            new XAttribute("functionName", fName),
                            new XAttribute("libraryName", scriptWebResourceName),
                            new XAttribute("handlerUniqueId", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("enabled", "true"),
                            new XAttribute("passExecutionContext", "true")
                        ));
                    }
                }
                else if (eType == "onsave")
                {
                    var onSaveEvent = eventsElem.Elements("event").FirstOrDefault(e => (string)e.Attribute("name") == "onsave");
                    if (onSaveEvent == null)
                    {
                        onSaveEvent = new XElement("event",
                            new XAttribute("name", "onsave"),
                            new XAttribute("application", "false"),
                            new XAttribute("active", "true"),
                            new XElement("Handlers")
                        );
                        eventsElem.Add(onSaveEvent);
                    }

                    var handlersElem = onSaveEvent.Element("Handlers");
                    if (handlersElem != null && !handlersElem.Elements("Handler").Any(h => (string)h.Attribute("functionName") == fName))
                    {
                        handlersElem.Add(new XElement("Handler",
                            new XAttribute("functionName", fName),
                            new XAttribute("libraryName", scriptWebResourceName),
                            new XAttribute("handlerUniqueId", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("enabled", "true"),
                            new XAttribute("passExecutionContext", "true")
                        ));
                    }
                }
                else if (eType == "onchange" && !string.IsNullOrWhiteSpace(handler.FieldTarget))
                {
                    string targetAttr = handler.FieldTarget.ToLowerInvariant().Trim();
                    if (table.Attributes != null)
                    {
                        string pfx = (plan != null && plan.Solution != null && !string.IsNullOrWhiteSpace(plan.Solution.PublisherPrefix)) 
                            ? plan.Solution.PublisherPrefix.ToLowerInvariant().Trim() 
                            : "dxc";

                        var matchedAttr = table.Attributes.FirstOrDefault(a => 
                            string.Equals(a.SchemaName, targetAttr, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a.SchemaName, pfx + "_" + targetAttr, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(a.DisplayName, targetAttr, StringComparison.OrdinalIgnoreCase));

                        if (matchedAttr != null)
                        {
                            targetAttr = matchedAttr.SchemaName;
                        }
                    }

                    var onChangeEvent = eventsElem.Elements("event").FirstOrDefault(e => 
                        (string)e.Attribute("name") == "onchange" && 
                        string.Equals((string)e.Attribute("attribute"), targetAttr, StringComparison.OrdinalIgnoreCase));

                    if (onChangeEvent == null)
                    {
                        onChangeEvent = new XElement("event",
                            new XAttribute("name", "onchange"),
                            new XAttribute("attribute", targetAttr),
                            new XAttribute("application", "false"),
                            new XAttribute("active", "true"),
                            new XElement("Handlers")
                        );
                        eventsElem.Add(onChangeEvent);
                    }

                    var handlersElem = onChangeEvent.Element("Handlers");
                    if (handlersElem != null && !handlersElem.Elements("Handler").Any(h => (string)h.Attribute("functionName") == fName))
                    {
                        handlersElem.Add(new XElement("Handler",
                            new XAttribute("functionName", fName),
                            new XAttribute("libraryName", scriptWebResourceName),
                            new XAttribute("handlerUniqueId", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("enabled", "true"),
                            new XAttribute("passExecutionContext", "true")
                        ));
                    }
                }
            }
        }

        private void BuildCustomFormLayoutTabs(XElement tabsContainer, TablePlan table, string scriptWebResourceName, SolutionPlan plan, string langCode, bool isFr)
        {
            var layout = table.FormLayout;
            if (layout == null || layout.Tabs == null || layout.Tabs.Count == 0) return;

            var attrMap = new Dictionary<string, AttributePlan>(StringComparer.OrdinalIgnoreCase);
            if (table.Attributes != null)
            {
                foreach (var a in table.Attributes)
                {
                    if (!string.IsNullOrEmpty(a.SchemaName) && !attrMap.ContainsKey(a.SchemaName))
                        attrMap[a.SchemaName] = a;
                }
            }

            string primaryName = string.IsNullOrWhiteSpace(table.PrimaryAttributeName) ? (table.SchemaName + "name") : table.PrimaryAttributeName;
            string primaryDisplay = string.IsNullOrWhiteSpace(table.PrimaryAttributeDisplayName) ? "Nom" : table.PrimaryAttributeDisplayName;

            foreach (var tabPlan in layout.Tabs)
            {
                string tabName = !string.IsNullOrWhiteSpace(tabPlan.Name) ? tabPlan.Name : ("tab_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                string tabLabel = !string.IsNullOrWhiteSpace(tabPlan.DisplayName) ? tabPlan.DisplayName : "General";

                var tabElem = new XElement("tab",
                    new XAttribute("name", tabName),
                    new XAttribute("verticallayout", "true"),
                    new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                    new XAttribute("IsUserDefined", "0"),
                    new XElement("labels",
                        new XElement("label",
                            new XAttribute("description", tabLabel),
                            new XAttribute("languagecode", langCode)
                        )
                    )
                );

                var sectionsElem = new XElement("sections");

                if (tabPlan.Sections != null)
                {
                    foreach (var secPlan in tabPlan.Sections)
                    {
                        string secName = !string.IsNullOrWhiteSpace(secPlan.Name) ? secPlan.Name : ("sec_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                        string secLabel = !string.IsNullOrWhiteSpace(secPlan.DisplayName) ? secPlan.DisplayName : "Section";

                        var fieldCells = new List<XElement>();
                        var subgridCells = new List<XElement>();

                        // Add fields
                        if (secPlan.Fields != null)
                        {
                            foreach (var fld in secPlan.Fields)
                            {
                                if (string.IsNullOrWhiteSpace(fld)) continue;
                                string fldTrim = fld.Trim();
                                string lower = fldTrim.ToLowerInvariant();
                                string pk = (table.SchemaName + "id").ToLowerInvariant().Trim();

                                // Primary key GUID and system attributes must NEVER be placed as controls on the form!
                                if (lower == pk ||
                                    lower == "createdon" || lower == "createdby" || lower == "createdonbehalfby" ||
                                    lower == "modifiedon" || lower == "modifiedby" || lower == "modifiedonbehalfby" ||
                                    lower == "transactioncurrencyid" || lower == "exchangerate" ||
                                    lower == "statecode" || lower == "statuscode" ||
                                    lower == "ownerid" || lower == "owningbusinessunit" || lower == "owninguser" || lower == "owningteam" ||
                                    lower == "versionnumber" || lower == "importsequencenumber" || lower == "overriddencreatedon" ||
                                    lower.EndsWith("_base"))
                                {
                                    continue;
                                }

                                if (string.Equals(fldTrim, primaryName, StringComparison.OrdinalIgnoreCase))
                                {
                                    fieldCells.Add(BuildCellXml(primaryName, primaryDisplay, "Text"));
                                }
                                else if (attrMap.ContainsKey(fldTrim))
                                {
                                    var a = attrMap[fldTrim];
                                    fieldCells.Add(BuildCellXml(a.SchemaName, a.DisplayName, a.DataType));
                                }
                                else
                                {
                                    var match = table.Attributes != null ? table.Attributes.FirstOrDefault(a =>
                                        string.Equals(a.DisplayName, fldTrim, StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(a.SchemaName, fldTrim, StringComparison.OrdinalIgnoreCase)) : null;

                                    if (match != null)
                                    {
                                        fieldCells.Add(BuildCellXml(match.SchemaName, match.DisplayName, match.DataType));
                                    }
                                    else
                                    {
                                        fieldCells.Add(BuildCellXml(fldTrim, fldTrim, "Text"));
                                    }
                                }
                            }
                        }

                        // Add subgrids
                        if (secPlan.Subgrids != null)
                        {
                            foreach (var sub in secPlan.Subgrids)
                            {
                                if (sub == null) continue;
                                if (string.Equals(sub.Action, "Delete", StringComparison.OrdinalIgnoreCase)) continue;

                                string targetEntity = !string.IsNullOrWhiteSpace(sub.TargetEntity)
                                    ? sub.TargetEntity.ToLowerInvariant().Trim()
                                    : string.Empty;

                                // Fallback resolution: if targetEntity is empty, search plan child tables
                                if (string.IsNullOrWhiteSpace(targetEntity) && plan != null && plan.Tables != null)
                                {
                                    string curTbl = table.SchemaName.ToLowerInvariant().Trim();
                                    foreach (var candidateChild in plan.Tables)
                                    {
                                        if (candidateChild.Relationships == null) continue;
                                        bool isChild = candidateChild.Relationships.Any(r =>
                                            string.Equals(r.ParentTable, curTbl, StringComparison.OrdinalIgnoreCase) ||
                                            (!string.IsNullOrEmpty(sub.RelationshipName) && string.Equals(r.RelationshipSchemaName, sub.RelationshipName, StringComparison.OrdinalIgnoreCase)));

                                        if (isChild)
                                        {
                                            targetEntity = candidateChild.SchemaName.ToLowerInvariant().Trim();
                                            sub.TargetEntity = targetEntity;
                                            break;
                                        }
                                    }
                                }

                                if (string.IsNullOrWhiteSpace(targetEntity)) continue;

                                string viewId = GetDefaultViewIdForEntity(targetEntity);
                                if (string.IsNullOrWhiteSpace(viewId)) viewId = "{00000000-0000-0000-0000-000000000000}";

                                string subgridId = !string.IsNullOrWhiteSpace(sub.SubgridId) ? sub.SubgridId : ("subgrid_" + targetEntity);
                                string subTitle = !string.IsNullOrWhiteSpace(sub.Title) ? sub.Title : (!string.IsNullOrWhiteSpace(sub.Label) ? sub.Label : targetEntity);
                                string lookupField = !string.IsNullOrWhiteSpace(sub.RelationshipName) ? sub.RelationshipName : (table.SchemaName + "id");

                                subgridCells.Add(BuildSubgridCellXml(subgridId, subTitle, table.SchemaName, targetEntity, lookupField, viewId, plan));
                            }
                        }

                        bool hasSubgrids = subgridCells.Count > 0;
                        bool hasFields = fieldCells.Count > 0;

                        int cols = secPlan.Columns > 0 && secPlan.Columns <= 3 ? secPlan.Columns : 2;
                        // If section has only subgrids (no fields), force 1 column so subgrid spans 100% full width!
                        if (hasSubgrids && !hasFields)
                        {
                            cols = 1;
                        }

                        var secElem = new XElement("section",
                            new XAttribute("name", secName),
                            new XAttribute("showlabel", "true"),
                            new XAttribute("showbar", "false"),
                            new XAttribute("columns", cols.ToString()),
                            new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                            new XAttribute("IsUserDefined", "0"),
                            new XElement("labels",
                                new XElement("label",
                                    new XAttribute("description", secLabel),
                                    new XAttribute("languagecode", langCode)
                                )
                            )
                        );

                        var rowsElem = new XElement("rows");

                        // 1. Render field cells in rows of 'cols' (padded with empty cells)
                        if (hasFields)
                        {
                            while (fieldCells.Count % cols != 0)
                            {
                                fieldCells.Add(BuildEmptyCellXml());
                            }
                            for (int i = 0; i < fieldCells.Count; i += cols)
                            {
                                var rowElem = new XElement("row");
                                for (int c = 0; c < cols; c++)
                                {
                                    rowElem.Add(fieldCells[i + c]);
                                }
                                rowsElem.Add(rowElem);
                            }
                        }

                        // 2. Render each subgrid in its OWN dedicated full-width row!
                        if (hasSubgrids)
                        {
                            foreach (var subCell in subgridCells)
                            {
                                if (cols > 1)
                                {
                                    subCell.SetAttributeValue("colspan", cols.ToString());
                                }
                                rowsElem.Add(new XElement("row", subCell));
                            }
                        }

                        secElem.Add(rowsElem);
                        sectionsElem.Add(secElem);
                    }
                }

                tabElem.Add(new XElement("columns", new XElement("column", new XAttribute("width", "100%"), sectionsElem)));
                tabsContainer.Add(tabElem);
            }
        }

        private string GetDefaultViewIdForEntity(string entityLogicalName)
        {
            if (string.IsNullOrWhiteSpace(entityLogicalName)) return null;
            string key = entityLogicalName.ToLowerInvariant().Trim();

            if (_viewIdCache.ContainsKey(key) && !string.IsNullOrWhiteSpace(_viewIdCache[key]))
            {
                return _viewIdCache[key];
            }

            if (_service == null) return "{00000000-0000-0000-0000-000000000000}";

            try
            {
                var q = new QueryExpression("savedquery")
                {
                    ColumnSet = new ColumnSet("savedqueryid", "name", "isdefault"),
                    TopCount = 1
                };
                q.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, key);
                q.Criteria.AddCondition("querytype", ConditionOperator.Equal, 0); // 0 = Main public view
                q.AddOrder("isdefault", OrderType.Descending); // Prefer default view

                var results = _service.RetrieveMultiple(q);
                if (results.Entities.Count > 0)
                {
                    string formattedViewId = "{" + results.Entities[0].Id.ToString() + "}";
                    _viewIdCache[key] = formattedViewId;
                    return formattedViewId;
                }
                else
                {
                    // Fallback: try query without querytype restriction (e.g. Associated view or Advanced Find)
                    var qFallback = new QueryExpression("savedquery")
                    {
                        ColumnSet = new ColumnSet("savedqueryid", "name"),
                        TopCount = 1
                    };
                    qFallback.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, key);
                    var resultsFallback = _service.RetrieveMultiple(qFallback);
                    if (resultsFallback.Entities.Count > 0)
                    {
                        string formattedViewId = "{" + resultsFallback.Entities[0].Id.ToString() + "}";
                        _viewIdCache[key] = formattedViewId;
                        return formattedViewId;
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice retrieving public view for '{0}': {1}", entityLogicalName, ex.Message), LogLevel.Warning);
            }

            return null;
        }

        private XElement BuildEmptyCellXml()
        {
            return new XElement("cell",
                new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                new XAttribute("showlabel", "false"),
                new XAttribute("userspacer", "true"),
                new XElement("labels",
                    new XElement("label",
                        new XAttribute("description", ""),
                        new XAttribute("languagecode", _baseLanguageCode.ToString())
                    )
                )
            );
        }

        private XElement BuildSubgridCellXml(string controlId, string displayLabel, string parentTable, string childTargetEntity, string lookupSchemaName, string viewId)
        {
            return BuildSubgridCellXml(controlId, displayLabel, parentTable, childTargetEntity, lookupSchemaName, viewId, null);
        }

        private XElement BuildSubgridCellXml(string controlId, string displayLabel, string parentTable, string childTargetEntity, string lookupSchemaName, string viewId, SolutionPlan plan)
        {
            // ClassID for native Dataverse Subgrid Control
            string subgridClassId = "{E7A81278-8635-4D9E-8D4D-59480B391C5B}";

            // Dynamically resolve exact Relationship SchemaName (guaranteed to match Dataverse)
            string relationshipName = ResolveRelationshipSchemaName(parentTable, childTargetEntity, lookupSchemaName, plan);

            return new XElement("cell",
                new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                new XAttribute("showlabel", "true"),
                new XAttribute("auto", "false"),
                new XAttribute("rowspan", "6"),
                new XElement("labels",
                    new XElement("label",
                        new XAttribute("description", displayLabel),
                        new XAttribute("languagecode", _baseLanguageCode.ToString())
                    )
                ),
                new XElement("control",
                    new XAttribute("id", controlId),
                    new XAttribute("classid", subgridClassId),
                    new XAttribute("indicationOfSubgrid", "true"),
                    new XElement("parameters",
                        new XElement("TargetEntityType", childTargetEntity),
                        new XElement("ViewId", viewId),
                        new XElement("ViewIds", viewId),
                        new XElement("RelationshipName", relationshipName),
                        new XElement("AutoExpand", "Auto"),
                        new XElement("EnableQuickFind", "true"),
                        new XElement("EnableViewPicker", "false"),
                        new XElement("EnableJumpBar", "true"),
                        new XElement("ChartGridMode", "All"),
                        new XElement("RecordsPerPage", "8")
                    )
                )
            );
        }

        private string ResolveRelationshipSchemaName(string parentTable, string childTargetEntity, string relationshipOrLookup, SolutionPlan plan)
        {
            if (string.IsNullOrWhiteSpace(parentTable) || string.IsNullOrWhiteSpace(childTargetEntity))
                return relationshipOrLookup ?? string.Empty;

            string parent = parentTable.ToLowerInvariant().Trim();
            string child = childTargetEntity.ToLowerInvariant().Trim();
            string rel = (relationshipOrLookup ?? string.Empty).ToLowerInvariant().Trim();

            // 1. If rel already starts with "parent_child_", it's already fully qualified!
            string expectedPrefix = parent + "_" + child + "_";
            if (rel.StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return rel;
            }

            // 2. If rel starts with "parent_" and contains child:
            if (rel.StartsWith(parent + "_", StringComparison.OrdinalIgnoreCase) && rel.Contains(child))
            {
                return rel;
            }

            // 3. Search in the SolutionPlan for the child table's relationships pointing to parent
            if (plan != null && plan.Tables != null)
            {
                var childTable = plan.Tables.FirstOrDefault(t => string.Equals(t.SchemaName, child, StringComparison.OrdinalIgnoreCase));
                if (childTable != null && childTable.Relationships != null)
                {
                    var match = childTable.Relationships.FirstOrDefault(r => string.Equals(r.ParentTable, parent, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        if (!string.IsNullOrEmpty(match.RelationshipSchemaName))
                        {
                            return match.RelationshipSchemaName;
                        }
                        if (!string.IsNullOrEmpty(match.LookupAttributeSchemaName))
                        {
                            return string.Format("{0}_{1}_{2}", parent, child, match.LookupAttributeSchemaName.ToLowerInvariant().Trim());
                        }
                    }
                }
            }

            // 4. Query Dataverse EntityMetadata for OneToManyRelationships on parentTable pointing to childTargetEntity
            string cachedRel = QueryLiveRelationshipName(parent, child, rel);
            if (!string.IsNullOrEmpty(cachedRel))
            {
                return cachedRel;
            }

            // 5. Fallback: if rel contains an underscore and parent/child, use it; otherwise format parent_child_rel
            if (!string.IsNullOrEmpty(rel))
            {
                if (rel.Contains("_") && !rel.StartsWith("dxc_") && !rel.StartsWith("new_"))
                {
                    return rel;
                }
                return string.Format("{0}_{1}_{2}", parent, child, rel);
            }

            return string.Format("{0}_{1}_{0}id", parent, child);
        }

        private string QueryLiveRelationshipName(string parentTable, string childTable, string fallbackRel)
        {
            string cacheKey = parentTable + "->" + childTable;
            if (_relSchemaCache.ContainsKey(cacheKey))
            {
                return _relSchemaCache[cacheKey];
            }

            try
            {
                var req = new RetrieveEntityRequest
                {
                    LogicalName = parentTable,
                    EntityFilters = EntityFilters.Relationships,
                    RetrieveAsIfPublished = true
                };
                var resp = (RetrieveEntityResponse)_service.Execute(req);
                if (resp != null && resp.EntityMetadata != null && resp.EntityMetadata.OneToManyRelationships != null)
                {
                    // Find relationship where ReferencingEntity == childTable
                    foreach (var r in resp.EntityMetadata.OneToManyRelationships)
                    {
                        if (string.Equals(r.ReferencingEntity, childTable, StringComparison.OrdinalIgnoreCase))
                        {
                            if (!string.IsNullOrEmpty(fallbackRel))
                            {
                                if (string.Equals(r.SchemaName, fallbackRel, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(r.ReferencingAttribute, fallbackRel, StringComparison.OrdinalIgnoreCase) ||
                                    (r.SchemaName != null && r.SchemaName.EndsWith("_" + fallbackRel, StringComparison.OrdinalIgnoreCase)))
                                {
                                    _relSchemaCache[cacheKey] = r.SchemaName;
                                    return r.SchemaName;
                                }
                            }
                        }
                    }

                    var firstRel = resp.EntityMetadata.OneToManyRelationships.FirstOrDefault(r =>
                        string.Equals(r.ReferencingEntity, childTable, StringComparison.OrdinalIgnoreCase) &&
                        (r.IsCustomRelationship.HasValue && r.IsCustomRelationship.Value || (r.SchemaName != null && r.SchemaName.Contains("_"))));

                    if (firstRel != null && !string.IsNullOrEmpty(firstRel.SchemaName))
                    {
                        _relSchemaCache[cacheKey] = firstRel.SchemaName;
                        return firstRel.SchemaName;
                    }
                }
            }
            catch
            {
                // Ignore metadata query errors
            }

            _relSchemaCache[cacheKey] = null;
            return null;
        }

        private XElement BuildCellXml(string schemaName, string displayName, string dataType)
        {
            // Exact standard Dataverse Control ClassIDs
            string classId = "{4273EDBD-AC1D-40d3-9FB2-095C621B552D}"; // Textbox Single Line of Text
            string dt = (dataType ?? "Text").ToLowerInvariant();

            if (dt == "multilinetext")
                classId = "{E0DECE4B-6FC8-4a8f-A065-082708572369}";
            else if (dt == "wholenumber")
                classId = "{C6D124CA-7EDA-4a60-AEA9-7FB8D318B68F}";
            else if (dt == "decimal")
                classId = "{C3EFE0C3-0EC6-42be-8349-CBD9079DFD8E}";
            else if (dt == "money")
                classId = "{533B9E00-756B-4312-95A0-DC888637AC78}";
            else if (dt == "datetime" || dt == "dateonly")
                classId = "{5B773807-9FB2-42db-97C3-7A91EFF8ADFF}";
            else if (dt == "boolean")
                classId = "{67FAC785-CD58-4f9f-ABB3-4B7DDC6ED5ED}";
            else if (dt == "choice")
                classId = "{3EF39988-22BB-4f0b-BBBE-64B5A3748AEE}";
            else if (dt == "lookup")
                classId = "{270BD3DB-D9AF-4782-9025-509E298DEC0A}";

            return new XElement("cell",
                new XAttribute("id", "{" + Guid.NewGuid().ToString() + "}"),
                new XAttribute("showlabel", "true"),
                new XAttribute("locklevel", "0"),
                new XElement("labels",
                    new XElement("label",
                        new XAttribute("description", displayName ?? schemaName),
                        new XAttribute("languagecode", _baseLanguageCode.ToString())
                    )
                ),
                new XElement("control",
                    new XAttribute("id", schemaName),
                    new XAttribute("classid", classId),
                    new XAttribute("datafieldname", schemaName),
                    new XAttribute("disabled", "false")
                )
            );
        }

        #endregion

        #region Client Scripts (WebResource)

        private string CreateFormScriptWebResource(TablePlan table, string solutionUniqueName, string prefix)
        {
            try
            {
                string p = string.IsNullOrWhiteSpace(prefix) ? "ai" : prefix.ToLowerInvariant().Trim();
                string tblName = table.SchemaName.ToLowerInvariant().Trim();
                string scriptName = tblName.StartsWith(p + "_", StringComparison.Ordinal)
                    ? tblName + "_scripts.js"
                    : string.Format("{0}_{1}_scripts.js", p, tblName);
                string scriptDisplayName = string.Format("{0} Form Scripts", table.DisplayName);

                // Use custom AI-generated script code or patches if available
                string jsCode = null;
                var customScript = table.ClientScripts != null ? table.ClientScripts.FirstOrDefault() : null;
                bool hasPendingPatches = (table.ScriptPatches != null && table.ScriptPatches.Count > 0) ||
                                         (customScript != null && customScript.ScriptPatches != null && customScript.ScriptPatches.Count > 0);
                if (customScript != null && (!string.IsNullOrWhiteSpace(customScript.JavaScriptCode) || hasPendingPatches))
                {
                    jsCode = customScript.JavaScriptCode ?? "";
                    if (!string.IsNullOrWhiteSpace(customScript.ScriptName))
                    {
                        scriptName = customScript.ScriptName;
                    }
                }
                else
                {
                    // Check if table is an operational entity that should have at least a fallback script
                    string s = (table.SchemaName ?? "").ToLowerInvariant().Trim();
                    bool isOperational = s == "lead" || s == "account" || s == "contact" || s == "appointment" ||
                                         s.Contains("opportunite") || s.Contains("projet") || s.Contains("demarchage") ||
                                         s.Contains("actionbusiness") || s.Contains("evenement") || s.Contains("delegation") ||
                                         s.Contains("aftercare") || s.Contains("doleance") || s.Contains("mou");
                    if (!isOperational)
                    {
                        // Pure reference/lookup table: do not create useless web resource
                        return null;
                    }

                    jsCode = string.Format(
@"/**
 * Form Script for {0} ({1})
 * Generated automatically by Text-to-Solution AI
 */
function {1}_onLoad(executionContext) {{
    var formContext = executionContext.getFormContext();
    console.log('{0} form loaded.');
}}
", table.DisplayName, table.SchemaName.ToLowerInvariant().Trim());
                }

                var q = new QueryExpression("webresource")
                {
                    ColumnSet = new ColumnSet("webresourceid", "name", "content"),
                    Criteria = new FilterExpression()
                };
                q.Criteria.AddCondition("name", ConditionOperator.Equal, scriptName);
                var existing = _service.RetrieveMultiple(q);

                Guid wrId;
                if (existing.Entities.Count > 0)
                {
                    wrId = existing.Entities[0].Id;

                    var patches = (table.ScriptPatches != null && table.ScriptPatches.Count > 0)
                        ? table.ScriptPatches
                        : (customScript != null && customScript.ScriptPatches != null && customScript.ScriptPatches.Count > 0
                            ? customScript.ScriptPatches
                            : null);

                    if (patches != null && patches.Count > 0)
                    {
                        string currentCode = null;
                        string b64 = existing.Entities[0].GetAttributeValue<string>("content");
                        if (!string.IsNullOrEmpty(b64))
                        {
                            try
                            {
                                currentCode = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b64));
                            }
                            catch { }
                        }

                        if (string.IsNullOrEmpty(currentCode) && customScript != null && !string.IsNullOrEmpty(customScript.BaselineJavaScriptCode))
                        {
                            currentCode = customScript.BaselineJavaScriptCode;
                        }

                        if (string.IsNullOrEmpty(currentCode))
                        {
                            currentCode = jsCode;
                        }

                        jsCode = SchemaJsonParser.ApplyScriptPatches(currentCode, patches);
                        if (string.IsNullOrWhiteSpace(jsCode))
                        {
                            jsCode = "// No active custom JavaScript functions.\r\n";
                        }
                        if (customScript != null)
                        {
                            customScript.JavaScriptCode = jsCode;
                        }
                    }

                    if (string.IsNullOrWhiteSpace(jsCode))
                    {
                        jsCode = "// No active custom JavaScript functions.\r\n";
                    }

                    var updateWr = new Entity("webresource");
                    updateWr.Id = wrId;
                    updateWr["content"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(jsCode));
                    _service.Update(updateWr);

                    try
                    {
                        var pubWr = new PublishXmlRequest
                        {
                            ParameterXml = string.Format("<importexportxml><webresources><webresource>{0}</webresource></webresources></importexportxml>", wrId)
                        };
                        _service.Execute(pubWr);
                    }
                    catch { }

                    Log(string.Format("Surgically updated JavaScript WebResource '{0}' ({1} lines of client logic).", 
                        scriptName, jsCode.Split('\n').Length), LogLevel.Success);
                    return scriptName;
                }

                var wr = new Entity("webresource");
                wr["name"] = scriptName;
                wr["displayname"] = scriptDisplayName;
                wr["webresourcetype"] = new OptionSetValue(3); // 3 = JavaScript
                wr["content"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(jsCode));

                wrId = _service.Create(wr);

                try
                {
                    var pubWr = new PublishXmlRequest
                    {
                        ParameterXml = string.Format("<importexportxml><webresources><webresource>{0}</webresource></webresources></importexportxml>", wrId)
                    };
                    _service.Execute(pubWr);
                }
                catch { }

                Log(string.Format("Created JavaScript WebResource '{0}' ({1} lines of client logic).", 
                    scriptName, jsCode.Split('\n').Length), LogLevel.Success);

                try
                {
                    var addCompReq = new AddSolutionComponentRequest
                    {
                        ComponentType = 61, // 61 = WebResource
                        ComponentId = wrId,
                        SolutionUniqueName = solutionUniqueName,
                        AddRequiredComponents = false,
                        DoNotIncludeSubcomponents = false
                    };
                    _service.Execute(addCompReq);
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice adding WebResource to solution: {0}", ex.Message), LogLevel.Warning);
                }

                return scriptName;
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice creating WebResource for '{0}': {1}", table.DisplayName, ex.Message), LogLevel.Warning);
                return null;
            }
        }

        #endregion

        #region View Configuration (savedquery)

        /// <summary>
        /// Configures entity views (savedquery) with real live business columns, formatted widths, and valid fetchxml.
        /// </summary>
        private void ConfigureViewsForTable(TablePlan table, SolutionPlan plan)
        {
            if (table == null) return;
            string entityLogicalName = table.SchemaName.ToLowerInvariant().Trim();
            string pfx = (plan.Solution.PublisherPrefix ?? "").ToLowerInvariant().Trim();

            try
            {
                // 1. Retrieve the real, live entity metadata directly from Dataverse
                var entityReq = new RetrieveEntityRequest
                {
                    LogicalName = entityLogicalName,
                    EntityFilters = EntityFilters.Entity | EntityFilters.Attributes,
                    RetrieveAsIfPublished = true
                };
                var entityResp = (RetrieveEntityResponse)_service.Execute(entityReq);
                if (entityResp == null || entityResp.EntityMetadata == null)
                {
                    Log(string.Format("Could not retrieve metadata for '{0}' to configure views.", entityLogicalName), LogLevel.Warning);
                    return;
                }

                var meta = entityResp.EntityMetadata;
                string primaryKey = !string.IsNullOrEmpty(meta.PrimaryIdAttribute) 
                    ? meta.PrimaryIdAttribute.ToLowerInvariant() 
                    : (entityLogicalName + "id");

                string primaryName = !string.IsNullOrEmpty(meta.PrimaryNameAttribute) 
                    ? meta.PrimaryNameAttribute.ToLowerInvariant() 
                    : (!string.IsNullOrEmpty(table.PrimaryAttributeName) ? table.PrimaryAttributeName.ToLowerInvariant() : "name");

                bool isStd = IsStandardEntity(entityLogicalName);

                // 2. Select valid, real business columns from Dataverse metadata
                var candidateCols = new List<AttributeMetadata>();
                if (meta.Attributes != null)
                {
                    foreach (var attr in meta.Attributes)
                    {
                        if (attr == null || string.IsNullOrWhiteSpace(attr.LogicalName)) continue;
                        string colName = attr.LogicalName.ToLowerInvariant().Trim();

                        // Skip primary id, primary name, and createdon (they have dedicated placement)
                        if (colName == primaryKey || colName == primaryName || colName == "createdon") continue;

                        // Skip virtual child attributes (e.g. choice ...name, money ..._base)
                        if (attr.AttributeOf != null) continue;

                        // Skip memo / multiline text columns (horizontal grids cannot cleanly display multi-line text)
                        if (attr.AttributeType.HasValue && attr.AttributeType.Value == AttributeTypeCode.Memo) continue;

                        // Skip internal system and audit attributes
                        if (colName == "createdby" || colName == "modifiedby" || colName == "modifiedon" ||
                            colName == "ownerid" || colName == "owningbusinessunit" || colName == "owninguser" || colName == "owningteam" ||
                            colName == "statecode" || colName == "statuscode" || colName == "versionnumber" ||
                            colName == "importsequencenumber" || colName == "overriddencreatedon" ||
                            colName == "timezoneruleversionnumber" || colName == "utcconversiontimezonecode" ||
                            colName == "organizationid" || colName == "processid" || colName == "stageid" || colName == "traversedpath")
                            continue;

                        candidateCols.Add(attr);
                    }
                }

                // Check if explicit viewColumns were provided on the table plan
                var sortedCols = new List<AttributeMetadata>();
                bool hasExplicitViewCols = (table.ViewColumns != null && table.ViewColumns.Count > 0);

                if (hasExplicitViewCols)
                {
                    foreach (var vCol in table.ViewColumns)
                    {
                        if (string.IsNullOrWhiteSpace(vCol)) continue;
                        string vc = vCol.ToLowerInvariant().Trim();

                        // 1. Direct match on LogicalName
                        var match = candidateCols.FirstOrDefault(c => c.LogicalName.Equals(vc, StringComparison.OrdinalIgnoreCase));

                        // 2. Match with/without publisher prefix
                        if (match == null && !string.IsNullOrEmpty(pfx))
                        {
                            if (!vc.StartsWith(pfx + "_"))
                            {
                                match = candidateCols.FirstOrDefault(c => c.LogicalName.Equals(pfx + "_" + vc, StringComparison.OrdinalIgnoreCase));
                            }
                            else
                            {
                                string stripped = vc.Substring((pfx + "_").Length);
                                match = candidateCols.FirstOrDefault(c => c.LogicalName.Equals(stripped, StringComparison.OrdinalIgnoreCase));
                            }
                        }

                        // 3. Exact DisplayName (localized label) match
                        if (match == null)
                        {
                            match = candidateCols.FirstOrDefault(c => 
                                c.DisplayName != null && c.DisplayName.UserLocalizedLabel != null && 
                                string.Equals(c.DisplayName.UserLocalizedLabel.Label, vCol.Trim(), StringComparison.OrdinalIgnoreCase));
                        }

                        // 4. Normalized DisplayName match (strip accents, punctuation, spaces, m² -> m2)
                        if (match == null)
                        {
                            string normVc = NormalizeText(vc);
                            match = candidateCols.FirstOrDefault(c => 
                                c.DisplayName != null && c.DisplayName.UserLocalizedLabel != null && 
                                NormalizeText(c.DisplayName.UserLocalizedLabel.Label).Equals(normVc, StringComparison.OrdinalIgnoreCase));
                        }

                        // 5. Match against table.Attributes plan
                        if (match == null && table.Attributes != null)
                        {
                            var attrPlan = table.Attributes.FirstOrDefault(a => 
                                string.Equals(a.SchemaName, vc, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(a.DisplayName, vCol.Trim(), StringComparison.OrdinalIgnoreCase) ||
                                NormalizeText(a.DisplayName).Equals(NormalizeText(vc), StringComparison.OrdinalIgnoreCase));
                            if (attrPlan != null)
                            {
                                match = candidateCols.FirstOrDefault(c => c.LogicalName.Equals(attrPlan.SchemaName, StringComparison.OrdinalIgnoreCase));
                            }
                        }

                        // 6. Substring / keyword match (e.g. "prix" in "dxc_prixm2" or "Prix au m² (MAD)")
                        if (match == null)
                        {
                            match = candidateCols.FirstOrDefault(c => 
                                c.LogicalName.IndexOf(vc, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                (c.DisplayName != null && c.DisplayName.UserLocalizedLabel != null && 
                                 c.DisplayName.UserLocalizedLabel.Label.IndexOf(vCol.Trim(), StringComparison.OrdinalIgnoreCase) >= 0));
                        }

                        if (match != null && !sortedCols.Contains(match))
                        {
                            sortedCols.Add(match);
                        }
                        else
                        {
                            Log(string.Format("Notice: View column '{0}' could not be matched with active attributes on '{1}'.", vCol, table.DisplayName), LogLevel.Info);
                        }
                    }
                }

                // If NO explicit columns were provided by user, rank candidate business columns automatically
                if (!hasExplicitViewCols && sortedCols.Count == 0)
                {
                    sortedCols = candidateCols
                        .OrderByDescending(a => !string.IsNullOrEmpty(pfx) && a.LogicalName.StartsWith(pfx + "_", StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(a => a.IsCustomAttribute.HasValue && a.IsCustomAttribute.Value)
                        .ThenByDescending(a => a.RequiredLevel != null && a.RequiredLevel.Value == AttributeRequiredLevel.ApplicationRequired)
                        .ThenBy(a => GetAttributeTypeSortRank(a))
                        .Take(6)
                        .ToList();
                }

                // 3. Query all active savedquery records for this entity
                var q = new QueryExpression("savedquery")
                {
                    ColumnSet = new ColumnSet("savedqueryid", "name", "querytype", "isdefault", "layoutxml", "fetchxml", "returnedtypecode")
                };
                q.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, entityLogicalName);
                q.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0); // Active views only

                var viewRecords = _service.RetrieveMultiple(q);
                if (viewRecords.Entities.Count == 0)
                {
                    Log(string.Format("No active savedquery views found for table '{0}'.", table.DisplayName), LogLevel.Info);
                    return;
                }

                int updatedCount = 0;
                var updatedColNames = new List<string>();
                foreach (var c in sortedCols)
                {
                    string label = (c.DisplayName != null && c.DisplayName.UserLocalizedLabel != null) 
                        ? c.DisplayName.UserLocalizedLabel.Label 
                        : c.LogicalName;
                    updatedColNames.Add(string.Format("{0} ({1})", label, c.LogicalName));
                }

                foreach (var view in viewRecords.Entities)
                {
                    int qType = view.GetAttributeValue<int>("querytype");
                    bool isDef = view.GetAttributeValue<bool>("isdefault");
                    string viewName = view.GetAttributeValue<string>("name") ?? "View";

                    // ONLY configure:
                    // - querytype == 0: Public / Main Grid Views (e.g. "Parcs Industriels actifs", "Dossiers d'Implantation actifs")
                    // - querytype == 2: Associated Views (Form Subgrids)
                    // - querytype == 64: Lookup Views (Lookup dialog search grids)
                    // Skip querytype == 1 (Advanced Find) to prevent server validation faults
                    if (qType != 0 && qType != 2 && qType != 64) continue;

                    // For Lookup Views (64), pick top 3 columns for clean compact popups
                    var viewCols = (qType == 64) ? sortedCols.Take(3).ToList() : sortedCols;

                    try
                    {
                        bool success = false;
                        if (isStd)
                        {
                            success = AppendMetadataColumnsToStandardView(view, viewCols, primaryKey, primaryName);
                        }
                        else
                        {
                            success = ConfigureCustomTableViewFromMetadata(view, viewCols, primaryKey, primaryName);
                        }

                        if (success)
                        {
                            updatedCount++;
                            string typeDesc = (qType == 0 && isDef) ? "Default Public View" : (qType == 0 ? "Public View" : (qType == 2 ? "Associated View" : "Lookup View"));
                            Log(string.Format("  -> Configured view '{0}' ({1}) with {2} columns.", viewName, typeDesc, viewCols.Count + 2), LogLevel.Info);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("  -> Notice configuring view '{0}' (type {1}): {2}", viewName, qType, ex.Message), LogLevel.Warning);
                    }
                }

                if (updatedCount > 0)
                {
                    Log(string.Format("Configured {0} view(s) for '{1}' with {2} columns: [{3}, {4}, Créé le].", 
                        updatedCount, table.DisplayName, sortedCols.Count + 2, primaryName, string.Join(", ", updatedColNames.ToArray())), LogLevel.Success);

                    // Publish entity views immediately
                    try
                    {
                        var pubReq = new PublishXmlRequest
                        {
                            ParameterXml = string.Format("<importexportxml><entities><entity>{0}</entity></entities></importexportxml>", entityLogicalName)
                        };
                        _service.Execute(pubReq);
                    }
                    catch
                    {
                        // Final publish will handle all
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice configuring views for '{0}': {1}", table.DisplayName, ex.Message), LogLevel.Warning);
            }
        }

        private bool ConfigureCustomTableViewFromMetadata(Entity view, List<AttributeMetadata> cols, string primaryKey, string primaryName)
        {
            string entityLogicalName = view.GetAttributeValue<string>("returnedtypecode");
            string rawLayout = view.GetAttributeValue<string>("layoutxml");
            string rawFetch = view.GetAttributeValue<string>("fetchxml");

            string newLayout = BuildViewLayoutXmlFromMetadata(entityLogicalName, primaryKey, primaryName, cols, rawLayout);
            string newFetch = BuildViewFetchXmlFromMetadata(entityLogicalName, primaryKey, primaryName, cols, rawFetch);

            if (!string.IsNullOrEmpty(newLayout) && !string.IsNullOrEmpty(newFetch))
            {
                var updateView = new Entity("savedquery");
                updateView.Id = view.Id;
                updateView["layoutxml"] = newLayout;
                updateView["fetchxml"] = newFetch;
                _service.Update(updateView);
                return true;
            }
            return false;
        }

        private bool AppendMetadataColumnsToStandardView(Entity view, List<AttributeMetadata> cols, string primaryKey, string primaryName)
        {
            if (cols == null || cols.Count == 0) return false;

            string rawLayout = view.GetAttributeValue<string>("layoutxml");
            string rawFetch = view.GetAttributeValue<string>("fetchxml");
            if (string.IsNullOrWhiteSpace(rawLayout) || string.IsNullOrWhiteSpace(rawFetch)) return false;

            try
            {
                var docLayout = XDocument.Parse(rawLayout);
                var row = docLayout.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("row", StringComparison.OrdinalIgnoreCase));
                if (row == null) return false;

                var existingCells = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in row.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)))
                {
                    string cn = (string)c.Attribute("name");
                    if (!string.IsNullOrEmpty(cn)) existingCells.Add(cn);
                }

                var createdOnCell = row.Elements().FirstOrDefault(e => 
                    e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string)e.Attribute("name"), "createdon", StringComparison.OrdinalIgnoreCase));

                bool addedAny = false;
                foreach (var attr in cols)
                {
                    string colName = attr.LogicalName.ToLowerInvariant().Trim();
                    if (!existingCells.Contains(colName))
                    {
                        var newCell = new XElement("cell",
                            new XAttribute("name", colName),
                            new XAttribute("width", GetAttributeMetadataColumnWidth(attr).ToString())
                        );

                        if (createdOnCell != null)
                        {
                            createdOnCell.AddBeforeSelf(newCell);
                        }
                        else
                        {
                            row.Add(newCell);
                        }
                        existingCells.Add(colName);
                        addedAny = true;
                    }
                }

                if (!addedAny) return false;

                var docFetch = XDocument.Parse(rawFetch);
                var entityElem = docFetch.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("entity", StringComparison.OrdinalIgnoreCase));
                if (entityElem == null) return false;

                var existingFetchAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in entityElem.Elements().Where(e => e.Name.LocalName.Equals("attribute", StringComparison.OrdinalIgnoreCase)))
                {
                    string an = (string)a.Attribute("name");
                    if (!string.IsNullOrEmpty(an)) existingFetchAttrs.Add(an);
                }

                var firstNonAttr = entityElem.Elements().FirstOrDefault(e => !e.Name.LocalName.Equals("attribute", StringComparison.OrdinalIgnoreCase));

                foreach (var attr in cols)
                {
                    string colName = attr.LogicalName.ToLowerInvariant().Trim();
                    if (!existingFetchAttrs.Contains(colName))
                    {
                        var newAttrElem = new XElement("attribute", new XAttribute("name", colName));
                        if (firstNonAttr != null)
                        {
                            firstNonAttr.AddBeforeSelf(newAttrElem);
                        }
                        else
                        {
                            entityElem.Add(newAttrElem);
                        }
                        existingFetchAttrs.Add(colName);
                    }
                }

                var updateView = new Entity("savedquery");
                updateView.Id = view.Id;
                updateView["layoutxml"] = docLayout.ToString(SaveOptions.DisableFormatting);
                updateView["fetchxml"] = docFetch.ToString(SaveOptions.DisableFormatting);
                _service.Update(updateView);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private string BuildViewLayoutXmlFromMetadata(string entityLogicalName, string primaryKey, string primaryName, List<AttributeMetadata> cols, string rawLayout)
        {
            XDocument doc = null;
            XElement grid = null;
            XElement row = null;

            if (!string.IsNullOrWhiteSpace(rawLayout))
            {
                try
                {
                    doc = XDocument.Parse(rawLayout);
                    grid = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("grid", StringComparison.OrdinalIgnoreCase));
                    if (grid != null)
                    {
                        row = grid.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("row", StringComparison.OrdinalIgnoreCase));
                    }
                }
                catch
                {
                    doc = null;
                    grid = null;
                    row = null;
                }
            }

            if (doc == null || grid == null)
            {
                grid = new XElement("grid",
                    new XAttribute("name", "resultset"),
                    new XAttribute("jump", primaryName),
                    new XAttribute("select", "1"),
                    new XAttribute("icon", "1"),
                    new XAttribute("preview", "1")
                );
                doc = new XDocument(grid);
            }

            if (row == null)
            {
                row = new XElement("row",
                    new XAttribute("name", "result"),
                    new XAttribute("id", primaryKey)
                );
                grid.Add(row);
            }
            else
            {
                // Clear all existing cells so we build the clean ordered column list
                row.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)).Remove();
            }

            // 1. Primary Name column (width 250)
            row.Add(new XElement("cell",
                new XAttribute("name", primaryName),
                new XAttribute("width", "250")
            ));

            // 2. Business columns
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            added.Add(primaryName);
            added.Add(primaryKey);

            foreach (var col in cols)
            {
                string colName = col.LogicalName.ToLowerInvariant().Trim();
                if (added.Contains(colName)) continue;

                int width = GetAttributeMetadataColumnWidth(col);
                row.Add(new XElement("cell",
                    new XAttribute("name", colName),
                    new XAttribute("width", width.ToString())
                ));
                added.Add(colName);
            }

            // 3. Created On column (width 125)
            row.Add(new XElement("cell",
                new XAttribute("name", "createdon"),
                new XAttribute("width", "125")
            ));

            return doc.ToString(SaveOptions.DisableFormatting);
        }

        private string BuildViewFetchXmlFromMetadata(string entityLogicalName, string primaryKey, string primaryName, List<AttributeMetadata> cols, string rawFetch)
        {
            XDocument doc = null;
            XElement entityElem = null;

            if (!string.IsNullOrWhiteSpace(rawFetch))
            {
                try
                {
                    doc = XDocument.Parse(rawFetch);
                    entityElem = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("entity", StringComparison.OrdinalIgnoreCase));
                }
                catch
                {
                    doc = null;
                    entityElem = null;
                }
            }

            if (doc == null || entityElem == null)
            {
                doc = new XDocument(
                    new XElement("fetch",
                        new XAttribute("version", "1.0"),
                        new XAttribute("output-format", "xml-platform"),
                        new XAttribute("mapping", "logical"),
                        new XElement("entity",
                            new XAttribute("name", entityLogicalName),
                            new XElement("filter",
                                new XAttribute("type", "and"),
                                new XElement("condition",
                                    new XAttribute("attribute", "statecode"),
                                    new XAttribute("operator", "eq"),
                                    new XAttribute("value", "0")
                                )
                            )
                        )
                    )
                );
                entityElem = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("entity", StringComparison.OrdinalIgnoreCase));
            }

            // Remove existing attributes from entity
            var oldAttrs = entityElem.Elements().Where(e => e.Name.LocalName.Equals("attribute", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var oa in oldAttrs) oa.Remove();

            // Collect all attributes to add
            var newAttrs = new List<string>();
            newAttrs.Add(primaryName);

            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            added.Add(primaryName);

            foreach (var col in cols)
            {
                string colName = col.LogicalName.ToLowerInvariant().Trim();
                if (!added.Contains(colName) && colName != "createdon" && colName != primaryKey)
                {
                    newAttrs.Add(colName);
                    added.Add(colName);
                }
            }

            if (!added.Contains("createdon"))
            {
                newAttrs.Add("createdon");
            }

            if (!added.Contains(primaryKey))
            {
                newAttrs.Add(primaryKey);
            }

            var attrElements = new List<XElement>();
            foreach (var a in newAttrs)
            {
                attrElements.Add(new XElement("attribute", new XAttribute("name", a)));
            }

            // Insert attributes at the very beginning of <entity>
            var firstChild = entityElem.Elements().FirstOrDefault();
            if (firstChild != null)
            {
                firstChild.AddBeforeSelf(attrElements);
            }
            else
            {
                entityElem.Add(attrElements);
            }

            // Ensure order element exists if not present
            bool hasOrder = entityElem.Elements().Any(e => e.Name.LocalName.Equals("order", StringComparison.OrdinalIgnoreCase));
            if (!hasOrder && !string.IsNullOrEmpty(primaryName))
            {
                entityElem.Add(new XElement("order",
                    new XAttribute("attribute", primaryName),
                    new XAttribute("descending", "false")
                ));
            }

            return doc.ToString(SaveOptions.DisableFormatting);
        }

        private static int GetAttributeMetadataColumnWidth(AttributeMetadata attr)
        {
            if (attr == null || !attr.AttributeType.HasValue) return 150;

            switch (attr.AttributeType.Value)
            {
                case AttributeTypeCode.Lookup:
                case AttributeTypeCode.Customer:
                case AttributeTypeCode.Owner:
                    return 175;

                case AttributeTypeCode.Picklist:
                case AttributeTypeCode.State:
                case AttributeTypeCode.Status:
                    return 140;

                case AttributeTypeCode.Money:
                    return 130;

                case AttributeTypeCode.DateTime:
                    return 130;

                case AttributeTypeCode.Integer:
                case AttributeTypeCode.Decimal:
                case AttributeTypeCode.Double:
                case AttributeTypeCode.BigInt:
                    return 110;

                case AttributeTypeCode.Boolean:
                    return 100;

                case AttributeTypeCode.Memo:
                    return 250;

                case AttributeTypeCode.String:
                default:
                    return 160;
            }
        }

        private static int GetAttributeTypeSortRank(AttributeMetadata attr)
        {
            if (attr == null || !attr.AttributeType.HasValue) return 10;

            switch (attr.AttributeType.Value)
            {
                case AttributeTypeCode.Picklist:
                case AttributeTypeCode.State:
                case AttributeTypeCode.Status:
                    return 1;

                case AttributeTypeCode.Lookup:
                case AttributeTypeCode.Customer:
                    return 2;

                case AttributeTypeCode.Money:
                    return 3;

                case AttributeTypeCode.Integer:
                case AttributeTypeCode.Decimal:
                case AttributeTypeCode.Double:
                case AttributeTypeCode.BigInt:
                    return 4;

                case AttributeTypeCode.DateTime:
                    return 5;

                case AttributeTypeCode.String:
                    return 6;

                case AttributeTypeCode.Boolean:
                    return 7;

                default:
                    return 8;
            }
        }

        private static bool IsStandardEntity(string entityLogicalName)
        {
            if (string.IsNullOrWhiteSpace(entityLogicalName)) return false;
            string s = entityLogicalName.ToLowerInvariant().Trim();
            return s == "account" || s == "contact" || s == "lead" || s == "opportunity" ||
                   s == "incident" || s == "systemuser" || s == "team" || s == "territory" ||
                   s == "appointment" || s == "task" || s == "email" || s == "phonecall" ||
                   !s.Contains("_");
        }

        private static string NormalizeText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            string s = text.Trim().ToLowerInvariant();
            s = s.Replace("é", "e").Replace("è", "e").Replace("ê", "e").Replace("ë", "e")
                 .Replace("à", "a").Replace("â", "a").Replace("ä", "a")
                 .Replace("î", "i").Replace("ï", "i")
                 .Replace("ô", "o").Replace("ö", "o")
                 .Replace("ù", "u").Replace("û", "u").Replace("ü", "u")
                 .Replace("ç", "c")
                 .Replace("²", "2").Replace("³", "3");
            return System.Text.RegularExpressions.Regex.Replace(s, @"[^a-z0-9]", "");
        }

        #endregion

        #region SiteMap Navigation

        /// <summary>
        /// Creates a dedicated Zone (Area), functional Groups, and linked Sous-Zones (SubAreas) in the active SiteMap.
        /// </summary>
        private void UpdateSiteMapNavigation(SolutionPlan plan)
        {
            try
            {
                Log("Scanning environment for active SiteMap navigation...", LogLevel.Info);
                var q = new QueryExpression("sitemap")
                {
                    ColumnSet = new ColumnSet("sitemapid", "sitemapname", "sitemapxml")
                };
                var results = _service.RetrieveMultiple(q);
                if (results.Entities.Count == 0)
                {
                    Log("No editable SiteMap found in current environment.", LogLevel.Info);
                    return;
                }

                var sitemapRecord = results.Entities[0];
                string rawXml = sitemapRecord.GetAttributeValue<string>("sitemapxml");
                if (string.IsNullOrWhiteSpace(rawXml)) return;

                var doc = XDocument.Parse(rawXml);
                var root = doc.Root;
                if (root == null)
                {
                    root = new XElement("SiteMap");
                    doc.Add(root);
                }

                XNamespace ns = root.Name.Namespace;

                string solUnique = (plan.Solution.UniqueName ?? "solution").ToLowerInvariant().Trim();
                string areaId = "area_" + solUnique;
                string areaTitle = !string.IsNullOrWhiteSpace(plan.Solution.DisplayName) 
                    ? plan.Solution.DisplayName.Trim() 
                    : "Business Solution";

                // 1. Check or CREATE NEW ZONE (<Area>)
                var area = root.Elements().FirstOrDefault(e => 
                    e.Name.LocalName.Equals("Area", StringComparison.OrdinalIgnoreCase) && 
                    string.Equals((string)e.Attribute("Id"), areaId, StringComparison.OrdinalIgnoreCase));

                int baseLang = _baseLanguageCode > 0 ? _baseLanguageCode : 1036;

                if (area == null)
                {
                    Log(string.Format("Creating new dedicated SiteMap Zone (Area) '{0}' (Id: {1})...", areaTitle, areaId), LogLevel.Info);
                    area = new XElement(ns + "Area",
                        new XAttribute("Id", areaId),
                        new XAttribute("Title", areaTitle),
                        new XAttribute("ShowGroups", "true")
                    );

                    var areaTitles = new XElement(ns + "Titles");
                    areaTitles.Add(new XElement(ns + "Title", new XAttribute("LCID", baseLang), new XAttribute("Title", areaTitle)));
                    if (baseLang != 1033)
                    {
                        areaTitles.Add(new XElement(ns + "Title", new XAttribute("LCID", 1033), new XAttribute("Title", areaTitle)));
                    }
                    area.Add(areaTitles);

                    // Place this new Zone at the beginning so it is the default Zone when opening the app
                    var firstArea = root.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Area", StringComparison.OrdinalIgnoreCase));
                    if (firstArea != null)
                    {
                        firstArea.AddBeforeSelf(area);
                    }
                    else
                    {
                        root.Add(area);
                    }
                }
                else
                {
                    area.SetAttributeValue("Title", areaTitle);
                    area.SetAttributeValue("ShowGroups", "true");
                }

                // 2. Clean up any groups belonging to this solution from OTHER areas (e.g. from previous runs)
                string pfx = (plan.Solution.PublisherPrefix ?? "dxc").ToLowerInvariant().Trim();
                string legacyGroupId = "grp_" + solUnique;

                var otherAreas = root.Elements()
                    .Where(e => e.Name.LocalName.Equals("Area", StringComparison.OrdinalIgnoreCase) && e != area)
                    .ToList();

                foreach (var otherArea in otherAreas)
                {
                    var groupsToRemove = otherArea.Elements()
                        .Where(g => g.Name.LocalName.Equals("Group", StringComparison.OrdinalIgnoreCase) &&
                                   (string.Equals((string)g.Attribute("Id"), legacyGroupId, StringComparison.OrdinalIgnoreCase) ||
                                    ((string)g.Attribute("Id") ?? "").StartsWith("grp_" + pfx + "_", StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                    foreach (var g in groupsToRemove)
                    {
                        g.Remove();
                    }
                }

                // 3. Clean up legacy single-dump group inside our dedicated Area if it exists
                var legacyGroupInArea = area.Elements()
                    .Where(g => g.Name.LocalName.Equals("Group", StringComparison.OrdinalIgnoreCase) &&
                               string.Equals((string)g.Attribute("Id"), legacyGroupId, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                foreach (var lg in legacyGroupInArea) lg.Remove();

                // 4. Define organized functional groups
                var primaryTables = plan.Tables
                    .Where(t => t.IsSelected && !IsInternalChildTable(t.SchemaName))
                    .ToList();

                if (primaryTables.Count == 0)
                {
                    primaryTables = plan.Tables.Where(t => t.IsSelected).ToList();
                }

                bool hasAmdieKeywords = primaryTables.Any(t =>
                    t.SchemaName.IndexOf("projet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.SchemaName.IndexOf("demarchage", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.SchemaName.IndexOf("opportunite", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.SchemaName.IndexOf("mou", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.SchemaName.IndexOf("aftercare", StringComparison.OrdinalIgnoreCase) >= 0);

                var domainDefs = new List<Tuple<string, string, string>>();
                if (hasAmdieKeywords)
                {
                    domainDefs.Add(Tuple.Create("demarchage", "grp_" + pfx + "_demarchage", "Projets & Démarchage"));
                    domainDefs.Add(Tuple.Create("commissions", "grp_" + pfx + "_commissions", "Commissions & Décisions"));
                    domainDefs.Add(Tuple.Create("actions_events", "grp_" + pfx + "_events", "Actions Business & Salons"));
                    domainDefs.Add(Tuple.Create("foncier", "grp_" + pfx + "_foncier", "Foncier & Territoire"));
                    domainDefs.Add(Tuple.Create("aftercare", "grp_" + pfx + "_aftercare", "Aftercare & Conventions"));
                    domainDefs.Add(Tuple.Create("referentiels", "grp_" + pfx + "_referentiels", "Référentiels"));
                }
                else
                {
                    domainDefs.Add(Tuple.Create("metier", "grp_" + pfx + "_metier", "Gestion Métier"));
                    domainDefs.Add(Tuple.Create("referentiels", "grp_" + pfx + "_referentiels", "Référentiels & Paramètres"));
                }

                int addedCount = 0;
                int groupCount = 0;

                // 5. Create Group(s) and Sous-Zone(s) (SubAreas) inside our dedicated Zone
                foreach (var def in domainDefs)
                {
                    string domainKey = def.Item1;
                    string groupId = def.Item2;
                    string groupTitle = def.Item3;

                    var tablesInDomain = primaryTables
                        .Where(t => GetTableSiteMapDomain(t.SchemaName, hasAmdieKeywords) == domainKey)
                        .ToList();

                    if (tablesInDomain.Count == 0) continue;

                    var groupElem = area.Elements().FirstOrDefault(g => 
                        g.Name.LocalName.Equals("Group", StringComparison.OrdinalIgnoreCase) && 
                        string.Equals((string)g.Attribute("Id"), groupId, StringComparison.OrdinalIgnoreCase));

                    if (groupElem == null)
                    {
                        groupElem = new XElement(ns + "Group",
                            new XAttribute("Id", groupId),
                            new XAttribute("Title", groupTitle)
                        );

                        var groupTitles = new XElement(ns + "Titles");
                        groupTitles.Add(new XElement(ns + "Title", new XAttribute("LCID", baseLang), new XAttribute("Title", groupTitle)));
                        if (baseLang != 1033)
                        {
                            groupTitles.Add(new XElement(ns + "Title", new XAttribute("LCID", 1033), new XAttribute("Title", groupTitle)));
                        }
                        groupElem.Add(groupTitles);

                        area.Add(groupElem);
                        groupCount++;
                    }

                    foreach (var table in tablesInDomain)
                    {
                        string subAreaId = "nav_" + table.SchemaName.ToLowerInvariant();
                        var existingSubArea = groupElem.Elements().FirstOrDefault(s =>
                            s.Name.LocalName.Equals("SubArea", StringComparison.OrdinalIgnoreCase) &&
                            (string.Equals((string)s.Attribute("Id"), subAreaId, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals((string)s.Attribute("Entity"), table.SchemaName, StringComparison.OrdinalIgnoreCase)));

                        if (existingSubArea == null)
                        {
                            var subAreaElem = new XElement(ns + "SubArea",
                                new XAttribute("Id", subAreaId),
                                new XAttribute("Entity", table.SchemaName.ToLowerInvariant()),
                                new XAttribute("Title", table.DisplayName)
                            );

                            var subAreaTitles = new XElement(ns + "Titles");
                            subAreaTitles.Add(new XElement(ns + "Title", new XAttribute("LCID", baseLang), new XAttribute("Title", table.DisplayName)));
                            if (baseLang != 1033)
                            {
                                subAreaTitles.Add(new XElement(ns + "Title", new XAttribute("LCID", 1033), new XAttribute("Title", table.DisplayName)));
                            }
                            subAreaElem.Add(subAreaTitles);

                            groupElem.Add(subAreaElem);
                            addedCount++;
                        }
                    }
                }

                var sitemapUpdate = new Entity("sitemap");
                sitemapUpdate.Id = sitemapRecord.Id;
                sitemapUpdate["sitemapxml"] = doc.ToString(SaveOptions.DisableFormatting);
                _service.Update(sitemapUpdate);

                Log(string.Format("Successfully updated SiteMap: created/configured Zone '{0}', organized {1} primary tables across {2} functional module groups.", 
                    areaTitle, addedCount, groupCount), LogLevel.Success);
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice updating SiteMap navigation: {0}", ex.Message), LogLevel.Warning);
            }
        }

        #endregion

        #region Navigation and Business Structure Helpers

        private static bool IsImportantBusinessChild(string parentSchema, string childSchema)
        {
            if (string.IsNullOrWhiteSpace(childSchema)) return false;
            string child = childSchema.ToLowerInvariant().Trim();
            string parent = (parentSchema ?? "").ToLowerInvariant().Trim();

            // Self-referencing lookups shouldn't create a subgrid tab
            if (string.Equals(child, parent, StringComparison.OrdinalIgnoreCase))
                return false;

            // BPF stage entities (BPF stages render natively in CRM process bar header)
            if (child.Contains("bpf") || child.Contains("phase") || child.Contains("stage"))
                return false;

            // History / audit entities
            if (child.Contains("historique") || child.Contains("history") || child.Contains("audit") || child.Contains("log"))
                return false;

            // Technical tracking or status logging tables
            if (child.Contains("suivi") || child.Contains("status") || child.Contains("statut"))
                return false;

            // Junction, micro-details, or child-location tables
            if (child.Contains("localisation") || child.Contains("criimplique") || child.Contains("sousevenement") ||
                child.Contains("contactdelorganisateur") || child.Contains("paysevsnement") || child.Contains("evnementegide") ||
                child.Contains("regionamenageur") || child.Contains("abpays") || child.Contains("absecteur") ||
                child.Contains("abprospect") || child.Contains("partenairesab") || child.Contains("eventinstitutions") ||
                child.Contains("qualificationopportunite") || child.Contains("accompagnementopportunite") || child.Contains("avenantmouloi"))
                return false;

            return true;
        }

        private static bool IsInternalChildTable(string schemaName)
        {
            if (string.IsNullOrWhiteSpace(schemaName)) return false;
            string s = schemaName.ToLowerInvariant().Trim();

            if (s.Contains("bpf") || s.Contains("phase") || s.Contains("stage")) return true;
            if (s.Contains("historique") || s.Contains("history") || s.Contains("audit") || s.Contains("log")) return true;
            if (s.Contains("suivi") || s.Contains("status") || s.Contains("statut")) return true;
            if (s.Contains("localisation") || s.Contains("criimplique") || s.Contains("sousevenement") ||
                s.Contains("contactdelorganisateur") || s.Contains("paysevsnement") || s.Contains("evnementegide") ||
                s.Contains("regionamenageur") || s.Contains("abpays") || s.Contains("absecteur") ||
                s.Contains("abprospect") || s.Contains("partenairesab") || s.Contains("eventinstitutions") ||
                s.Contains("qualificationopportunite") || s.Contains("accompagnementopportunite") || s.Contains("avenantmouloi"))
                return true;

            return false;
        }

        private static string GetTableSiteMapDomain(string schemaName)
        {
            return GetTableSiteMapDomain(schemaName, true);
        }

        private static string GetTableSiteMapDomain(string schemaName, bool hasAmdieKeywords)
        {
            string s = (schemaName ?? "").ToLowerInvariant().Trim();

            if (!hasAmdieKeywords)
            {
                if (s.Contains("param") || s.Contains("ref") || s.Contains("type") || s.Contains("config") ||
                    s.Contains("pays") || s.Contains("secteur") || s == "territory" || s == "systemuser")
                    return "referentiels";
                return "metier";
            }

            if (s == "account" || s == "contact" || s == "lead" || s == "appointment" ||
                s.Contains("projetdemarchage") || s.Contains("opportunite") || s.Contains("fichedidentificationprojet") || s.Contains("mou"))
                return "demarchage";

            if (s.Contains("ctps") || s.Contains("comitederdaction") || s.Contains("cni") || s.Contains("ccs"))
                return "commissions";

            if (s.Contains("actionbusiness") || s.Contains("evenement") || s.Contains("delegation") || s.Contains("organisateur") || s.Contains("parcdexposition"))
                return "actions_events";

            if (s.Contains("foncier") || s.Contains("zoneeconomique") || s.Contains("amenageur"))
                return "foncier";

            if (s.Contains("aftercare") || s.Contains("doleance") || s.Contains("convention"))
                return "aftercare";

            if (s.Contains("pays") || s.Contains("secteur") || s == "territory" || s == "systemuser")
                return "referentiels";

            return "demarchage";
        }

        #endregion

        #region Solution & Component Cleanup

        /// <summary>
        /// Asynchronously wipes an unmanaged solution and all its generated components from Dataverse.
        /// </summary>
        public async System.Threading.Tasks.Task DeleteSolutionAndComponentsAsync(string solutionUniqueName, string publisherPrefix, SolutionPlan plan = null)
        {
            await System.Threading.Tasks.Task.Run(() => DeleteSolutionAndComponents(solutionUniqueName, publisherPrefix, plan));
        }

        /// <summary>
        /// Completely wipes an unmanaged test solution and all its generated components in the exact dependency-safe sequence
        /// required by Dataverse to prevent dependency errors.
        /// </summary>
        public void DeleteSolutionAndComponents(string solutionUniqueName, string publisherPrefix, SolutionPlan plan = null)
        {
            string solName = (solutionUniqueName ?? "").Trim();
            string pfx = (string.IsNullOrWhiteSpace(publisherPrefix) ? "dxc" : publisherPrefix).ToLowerInvariant().Trim();
            string pfxUnderscore = pfx + "_";

            Log(string.Format("Starting dependency-safe wipe of unmanaged solution '{0}' and all '{1}' components from Dataverse...", solName, pfxUnderscore), LogLevel.Info);
            Progress(5, "Scanning environment metadata...");

            // 0. Pre-scan: Retrieve all custom entities matching prefix
            var customEntityMetadata = GetAllCustomEntityMetadata(pfx, plan);
            var customTableNames = new HashSet<string>(customEntityMetadata.Select(e => e.LogicalName.ToLowerInvariant().Trim()), StringComparer.OrdinalIgnoreCase);

            var standardTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "account", "contact", "lead", "appointment", "systemuser", "territory"
            };
            if (plan != null && plan.Tables != null)
            {
                foreach (var t in plan.Tables)
                {
                    string s = (t.SchemaName ?? "").ToLowerInvariant().Trim();
                    if (!string.IsNullOrEmpty(s) && !s.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase))
                    {
                        standardTables.Add(s);
                    }
                }
            }

            var deletedRelationships = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Step 1: Clean SiteMap (sitemap) and App Modules
            Progress(10, "Step 1/6: Cleaning SiteMap navigation entries & App Modules...");
            CleanSiteMapEntries(pfx, solName, customTableNames, customEntityMetadata);

            // Step 2: Strip Custom <cell> Controls, Subgrids, Scripts & Views from ALL Forms and Views, then PublishAll
            Progress(25, "Step 2/6: Stripping custom fields, lookups & subgrids from Forms and Views...");
            StripAllFormsAndViews(pfx, standardTables, customTableNames);

            // Step 3: Delete Custom Relationships & Lookups on Standard Tables
            Progress(45, "Step 3/6: Deleting custom relationships & columns on standard tables...");
            CleanStandardTables(pfx, standardTables, deletedRelationships);

            // Step 4: Delete Custom 1:N / N:N Relationships Between {prefix}_* Tables
            Progress(60, "Step 4/6: Severing relationships between custom tables...");
            DeleteCustomTableRelationships(pfx, customEntityMetadata, deletedRelationships);

            // Step 5: Delete Custom Tables in Leaf-First Order (with RetrieveDependenciesForDeleteRequest inspection)
            Progress(75, "Step 5/6: Deleting custom tables (leaf-first order)...");
            DeleteCustomTablesLeafFirst(pfx, customEntityMetadata);

            // Step 6: Delete Custom WebResources ({prefix}_*.js)
            Progress(88, "Step 6/6: Deleting custom WebResources...");
            DeleteCustomWebResources(pfx);

            // Step 7: Delete the Unmanaged Solution Container & Final Publish
            Progress(95, "Finalizing: Deleting unmanaged solution container...");
            DeleteUnmanagedSolutionContainer(solName);

            Progress(100, "Solution & components cleanup completed successfully!");
            Log(string.Format("Cleanup completed successfully! Solution '{0}' and all '{1}' components have been wiped from Dataverse.", solName, pfxUnderscore), LogLevel.Success);
        }

        private List<EntityMetadata> GetAllCustomEntityMetadata(string prefix, SolutionPlan plan)
        {
            string pfxUnderscore = prefix + "_";
            var result = new List<EntityMetadata>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                var reqAll = new RetrieveAllEntitiesRequest
                {
                    EntityFilters = EntityFilters.Entity | EntityFilters.Relationships,
                    RetrieveAsIfPublished = true
                };
                var respAll = (RetrieveAllEntitiesResponse)_service.Execute(reqAll);
                if (respAll != null && respAll.EntityMetadata != null)
                {
                    foreach (var e in respAll.EntityMetadata)
                    {
                        if (e.LogicalName != null && e.LogicalName.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase))
                        {
                            result.Add(e);
                            seenNames.Add(e.LogicalName);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice retrieving all entities metadata: {0}", ex.Message), LogLevel.Warning);
            }

            if (plan != null && plan.Tables != null)
            {
                foreach (var t in plan.Tables)
                {
                    string s = (t.SchemaName ?? "").ToLowerInvariant().Trim();
                    if (s.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase) && !seenNames.Contains(s))
                    {
                        try
                        {
                            var reqOne = new RetrieveEntityRequest
                            {
                                LogicalName = s,
                                EntityFilters = EntityFilters.Entity | EntityFilters.Relationships,
                                RetrieveAsIfPublished = true
                            };
                            var respOne = (RetrieveEntityResponse)_service.Execute(reqOne);
                            if (respOne != null && respOne.EntityMetadata != null)
                            {
                                result.Add(respOne.EntityMetadata);
                                seenNames.Add(s);
                            }
                        }
                        catch { }
                    }
                }
            }

            return result;
        }

        private void CleanSiteMapEntries(string prefix, string solutionUniqueName, HashSet<string> customTableNames, List<EntityMetadata> customEntities)
        {
            Log("Scanning active SiteMap and App Modules for navigation entries...", LogLevel.Info);
            string pfxUnderscore = prefix + "_";

            try
            {
                var q = new QueryExpression("sitemap")
                {
                    ColumnSet = new ColumnSet("sitemapid", "sitemapname", "sitemapxml")
                };
                var results = _service.RetrieveMultiple(q);
                bool anySitemapUpdated = false;

                foreach (var sitemapRecord in results.Entities)
                {
                    string rawXml = sitemapRecord.GetAttributeValue<string>("sitemapxml");
                    if (string.IsNullOrWhiteSpace(rawXml)) continue;

                    var doc = XDocument.Parse(rawXml);
                    bool modified = false;

                    // Match SubArea ignoring namespaces
                    var subAreasToRemove = doc.Descendants()
                        .Where(e => e.Name.LocalName.Equals("SubArea", StringComparison.OrdinalIgnoreCase))
                        .Where(s =>
                        {
                            string ent = (string)s.Attribute("Entity") ?? (string)s.Attribute("entity");
                            string id = (string)s.Attribute("Id") ?? (string)s.Attribute("id");

                            bool matchEntity = !string.IsNullOrEmpty(ent) &&
                                               (ent.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase) ||
                                                customTableNames.Contains(ent));

                            bool matchId = !string.IsNullOrEmpty(id) &&
                                           (id.IndexOf(pfxUnderscore, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            id.IndexOf("nav_" + prefix, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            (!string.IsNullOrEmpty(solutionUniqueName) && id.IndexOf(solutionUniqueName, StringComparison.OrdinalIgnoreCase) >= 0));

                            return matchEntity || matchId;
                        })
                        .ToList();

                    foreach (var sa in subAreasToRemove)
                    {
                        string ent = (string)sa.Attribute("Entity") ?? (string)sa.Attribute("Id") ?? "unknown";
                        sa.Remove();
                        modified = true;
                        Log(string.Format("Removed SubArea '{0}' from SiteMap.", ent), LogLevel.Info);
                    }

                    // Remove empty Groups (ignoring namespaces)
                    var groups = doc.Descendants()
                        .Where(e => e.Name.LocalName.Equals("Group", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    foreach (var g in groups)
                    {
                        bool hasSubAreas = g.Descendants().Any(e => e.Name.LocalName.Equals("SubArea", StringComparison.OrdinalIgnoreCase));
                        if (!hasSubAreas)
                        {
                            string gid = (string)g.Attribute("Id") ?? (string)g.Attribute("id") ?? "unnamed";
                            g.Remove();
                            modified = true;
                            Log(string.Format("Removed empty Group '{0}' from SiteMap.", gid), LogLevel.Info);
                        }
                    }

                    // Remove empty Areas (ignoring namespaces)
                    var areas = doc.Descendants()
                        .Where(e => e.Name.LocalName.Equals("Area", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    foreach (var a in areas)
                    {
                        bool hasSubAreas = a.Descendants().Any(e => e.Name.LocalName.Equals("SubArea", StringComparison.OrdinalIgnoreCase));
                        if (!hasSubAreas)
                        {
                            string aid = (string)a.Attribute("Id") ?? (string)a.Attribute("id") ?? "unnamed";
                            a.Remove();
                            modified = true;
                            Log(string.Format("Removed empty Area '{0}' from SiteMap.", aid), LogLevel.Info);
                        }
                    }

                    if (modified)
                    {
                        var update = new Entity("sitemap") { Id = sitemapRecord.Id };
                        update["sitemapxml"] = doc.ToString(SaveOptions.DisableFormatting);
                        _service.Update(update);
                        anySitemapUpdated = true;
                        Log(string.Format("Successfully updated SiteMap '{0}'.", sitemapRecord.GetAttributeValue<string>("sitemapname") ?? sitemapRecord.Id.ToString()), LogLevel.Success);
                    }
                }

                // Also check appmodulecomponent records linking custom entities to Model-Driven Apps
                if (customEntities != null)
                {
                    foreach (var em in customEntities)
                    {
                        if (!em.MetadataId.HasValue) continue;
                        try
                        {
                            var qAppComp = new QueryExpression("appmodulecomponent")
                            {
                                ColumnSet = new ColumnSet("appmodulecomponentid", "objectid", "componenttype")
                            };
                            qAppComp.Criteria.AddCondition("objectid", ConditionOperator.Equal, em.MetadataId.Value);
                            var appComps = _service.RetrieveMultiple(qAppComp);
                            foreach (var ac in appComps.Entities)
                            {
                                try
                                {
                                    _service.Delete("appmodulecomponent", ac.Id);
                                    Log(string.Format("Removed AppModuleComponent for entity '{0}'.", em.LogicalName), LogLevel.Info);
                                }
                                catch { }
                            }
                        }
                        catch { }
                    }
                }

                if (anySitemapUpdated)
                {
                    try
                    {
                        _service.Execute(new PublishAllXmlRequest());
                        Log("SiteMap changes published.", LogLevel.Success);
                    }
                    catch (Exception ex)
                    {
                        Log("Notice publishing SiteMap: " + ex.Message, LogLevel.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Notice cleaning SiteMap: " + ex.Message, LogLevel.Warning);
            }
        }

        private void StripAllFormsAndViews(string prefix, HashSet<string> standardTables, HashSet<string> customTableNames)
        {
            string pfxUnderscore = prefix + "_";
            var allTables = new HashSet<string>(standardTables, StringComparer.OrdinalIgnoreCase);
            foreach (var ct in customTableNames)
            {
                allTables.Add(ct);
            }

            Log(string.Format("Stripping custom <cell> controls, subgrids & scripts from forms across {0} tables...", allTables.Count), LogLevel.Info);
            bool anyFormUpdated = false;

            foreach (var tableLogicalName in allTables)
            {
                bool isCustomTable = customTableNames.Contains(tableLogicalName);

                try
                {
                    var qForms = new QueryExpression("systemform")
                    {
                        ColumnSet = new ColumnSet("formid", "name", "formxml", "type")
                    };
                    qForms.Criteria.AddCondition("objecttypecode", ConditionOperator.Equal, tableLogicalName);
                    var forms = _service.RetrieveMultiple(qForms);

                    foreach (var formEntity in forms.Entities)
                    {
                        string formXml = formEntity.GetAttributeValue<string>("formxml");
                        if (string.IsNullOrWhiteSpace(formXml)) continue;

                        var doc = XDocument.Parse(formXml);
                        bool formModified = false;

                        // 1. Remove all <cell> elements that reference prefix_* fields or subgrids
                        var cellsToRemove = doc.Descendants()
                            .Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase))
                            .Where(cell =>
                            {
                                var control = cell.Descendants().FirstOrDefault(c => c.Name.LocalName.Equals("control", StringComparison.OrdinalIgnoreCase));
                                if (control == null) return false;

                                // Attribute datafieldname
                                string datafield = (string)control.Attribute("datafieldname");
                                if (!string.IsNullOrEmpty(datafield) && datafield.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase))
                                    return true;

                                // Control id
                                string ctrlId = (string)control.Attribute("id");
                                if (!string.IsNullOrEmpty(ctrlId) && ctrlId.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase))
                                    return true;

                                // Subgrid parameters (TargetEntityType or RelationshipName)
                                var parameters = control.Descendants().FirstOrDefault(p => p.Name.LocalName.Equals("parameters", StringComparison.OrdinalIgnoreCase));
                                if (parameters != null)
                                {
                                    var targetEntity = parameters.Descendants().FirstOrDefault(t => t.Name.LocalName.Equals("TargetEntityType", StringComparison.OrdinalIgnoreCase));
                                    if (targetEntity != null && !string.IsNullOrEmpty(targetEntity.Value) &&
                                        (targetEntity.Value.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase) || customTableNames.Contains(targetEntity.Value)))
                                    {
                                        return true;
                                    }

                                    var relName = parameters.Descendants().FirstOrDefault(r => r.Name.LocalName.Equals("RelationshipName", StringComparison.OrdinalIgnoreCase));
                                    if (relName != null && !string.IsNullOrEmpty(relName.Value) &&
                                        relName.Value.IndexOf(pfxUnderscore, StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        return true;
                                    }
                                }

                                return false;
                            })
                            .ToList();

                        foreach (var cell in cellsToRemove)
                        {
                            var parentRow = cell.Parent;
                            cell.Remove();
                            formModified = true;

                            // Clean parent row if now empty
                            if (parentRow != null && !parentRow.Elements().Any(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)))
                            {
                                var parentSection = parentRow.Parent;
                                parentRow.Remove();

                                // Clean parent section if now empty
                                if (parentSection != null)
                                {
                                    var rowsContainer = parentSection.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("rows", StringComparison.OrdinalIgnoreCase));
                                    if (rowsContainer != null && !rowsContainer.Elements().Any())
                                    {
                                        parentSection.Remove();
                                    }
                                }
                            }
                        }

                        // 2. Strip formLibraries
                        var formLibs = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("formLibraries", StringComparison.OrdinalIgnoreCase));
                        if (formLibs != null)
                        {
                            if (isCustomTable)
                            {
                                formLibs.Remove();
                                formModified = true;
                            }
                            else
                            {
                                var libsToRemove = formLibs.Elements()
                                    .Where(e => e.Name.LocalName.Equals("Library", StringComparison.OrdinalIgnoreCase))
                                    .Where(l =>
                                    {
                                        string name = (string)l.Attribute("name");
                                        return !string.IsNullOrEmpty(name) && name.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase);
                                    })
                                    .ToList();

                                foreach (var l in libsToRemove)
                                {
                                    l.Remove();
                                    formModified = true;
                                }

                                if (!formLibs.Elements().Any())
                                {
                                    formLibs.Remove();
                                }
                            }
                        }

                        // 3. Strip events
                        var eventsElem = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("events", StringComparison.OrdinalIgnoreCase));
                        if (eventsElem != null)
                        {
                            if (isCustomTable)
                            {
                                eventsElem.Remove();
                                formModified = true;
                            }
                            else
                            {
                                var handlersToRemove = eventsElem.Descendants()
                                    .Where(e => e.Name.LocalName.Equals("Handler", StringComparison.OrdinalIgnoreCase))
                                    .Where(h =>
                                    {
                                        string libName = (string)h.Attribute("libraryName");
                                        return !string.IsNullOrEmpty(libName) && libName.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase);
                                    })
                                    .ToList();

                                foreach (var h in handlersToRemove)
                                {
                                    var parentHandlers = h.Parent;
                                    h.Remove();
                                    formModified = true;

                                    if (parentHandlers != null && !parentHandlers.Elements().Any())
                                    {
                                        var evt = parentHandlers.Parent;
                                        if (evt != null) evt.Remove();
                                    }
                                }

                                if (!eventsElem.Elements().Any())
                                {
                                    eventsElem.Remove();
                                }
                            }
                        }

                        if (formModified)
                        {
                            var updateForm = new Entity("systemform") { Id = formEntity.Id };
                            updateForm["formxml"] = doc.ToString(SaveOptions.DisableFormatting);
                            _service.Update(updateForm);
                            anyFormUpdated = true;
                            Log(string.Format("Stripped custom fields/subgrids from form '{0}' ({1}).", formEntity.GetAttributeValue<string>("name"), tableLogicalName), LogLevel.Info);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice checking forms on '{0}': {1}", tableLogicalName, ex.Message), LogLevel.Warning);
                }
            }

            // Also clean savedquery (views) on standard tables
            foreach (var stdTable in standardTables)
            {
                try
                {
                    var qViews = new QueryExpression("savedquery")
                    {
                        ColumnSet = new ColumnSet("savedqueryid", "name", "layoutxml", "fetchxml", "returnedtypecode")
                    };
                    qViews.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, stdTable);
                    var views = _service.RetrieveMultiple(qViews);

                    foreach (var view in views.Entities)
                    {
                        bool viewModified = false;
                        string layoutXml = view.GetAttributeValue<string>("layoutxml");
                        string fetchXml = view.GetAttributeValue<string>("fetchxml");

                        if (!string.IsNullOrWhiteSpace(layoutXml))
                        {
                            var docLayout = XDocument.Parse(layoutXml);
                            var cellsToRemove = docLayout.Descendants()
                                .Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase))
                                .Where(c =>
                                {
                                    string name = (string)c.Attribute("name");
                                    return !string.IsNullOrEmpty(name) && name.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase);
                                })
                                .ToList();

                            if (cellsToRemove.Count > 0)
                            {
                                foreach (var c in cellsToRemove) c.Remove();
                                layoutXml = docLayout.ToString(SaveOptions.DisableFormatting);
                                viewModified = true;
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(fetchXml))
                        {
                            var docFetch = XDocument.Parse(fetchXml);
                            var attrsToRemove = docFetch.Descendants()
                                .Where(e => e.Name.LocalName.Equals("attribute", StringComparison.OrdinalIgnoreCase))
                                .Where(a =>
                                {
                                    string name = (string)a.Attribute("name");
                                    return !string.IsNullOrEmpty(name) && name.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase);
                                })
                                .ToList();

                            if (attrsToRemove.Count > 0)
                            {
                                foreach (var a in attrsToRemove) a.Remove();
                                fetchXml = docFetch.ToString(SaveOptions.DisableFormatting);
                                viewModified = true;
                            }
                        }

                        if (viewModified)
                        {
                            var updateView = new Entity("savedquery") { Id = view.Id };
                            updateView["layoutxml"] = layoutXml;
                            updateView["fetchxml"] = fetchXml;
                            _service.Update(updateView);
                            anyFormUpdated = true;
                            Log(string.Format("Removed '{0}_*' columns from view '{1}' ({2}).", prefix, view.GetAttributeValue<string>("name"), stdTable), LogLevel.Info);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice checking views on '{0}': {1}", stdTable, ex.Message), LogLevel.Warning);
                }
            }

            // CRITICAL: Publish all XML immediately so all form and view locks are released in Dataverse!
            if (anyFormUpdated)
            {
                try
                {
                    Log("Publishing Form & View changes to release Dataverse component locks...", LogLevel.Info);
                    _service.Execute(new PublishAllXmlRequest());
                    Log("Form & View locks released successfully!", LogLevel.Success);
                }
                catch (Exception pubEx)
                {
                    Log("Notice publishing form/view changes: " + pubEx.Message, LogLevel.Warning);
                }
            }
        }

        private void CleanStandardTables(string prefix, HashSet<string> standardTables, HashSet<string> deletedRelationships)
        {
            string pfxUnderscore = prefix + "_";

            foreach (var stdTable in standardTables)
            {
                try
                {
                    var retrieveReq = new RetrieveEntityRequest
                    {
                        LogicalName = stdTable,
                        EntityFilters = EntityFilters.Attributes | EntityFilters.Relationships,
                        RetrieveAsIfPublished = true
                    };
                    var retrieveResp = (RetrieveEntityResponse)_service.Execute(retrieveReq);
                    var meta = retrieveResp.EntityMetadata;

                    // Delete custom 1:N relationships
                    if (meta.OneToManyRelationships != null)
                    {
                        foreach (var rel in meta.OneToManyRelationships)
                        {
                            if (deletedRelationships.Contains(rel.SchemaName)) continue;

                            bool isMatch = (rel.SchemaName != null && rel.SchemaName.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase)) ||
                                           (rel.SchemaName != null && rel.SchemaName.Contains("_" + pfxUnderscore)) ||
                                           (rel.ReferencingEntity != null && rel.ReferencingEntity.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase)) ||
                                           (rel.ReferencedEntity != null && rel.ReferencedEntity.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase));

                            if (isMatch && rel.IsCustomRelationship == true)
                            {
                                try
                                {
                                    _service.Execute(new DeleteRelationshipRequest { Name = rel.SchemaName });
                                    deletedRelationships.Add(rel.SchemaName);
                                    Log(string.Format("Deleted 1:N relationship '{0}' on standard table '{1}'.", rel.SchemaName, stdTable), LogLevel.Info);
                                }
                                catch (Exception ex)
                                {
                                    Log(string.Format("Notice deleting relationship '{0}' on '{1}': {2}", rel.SchemaName, stdTable, ex.Message), LogLevel.Warning);
                                }
                            }
                        }
                    }

                    // Delete custom N:N relationships
                    if (meta.ManyToManyRelationships != null)
                    {
                        foreach (var rel in meta.ManyToManyRelationships)
                        {
                            if (deletedRelationships.Contains(rel.SchemaName)) continue;

                            bool isMatch = (rel.SchemaName != null && rel.SchemaName.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase)) ||
                                           (rel.SchemaName != null && rel.SchemaName.Contains("_" + pfxUnderscore)) ||
                                           (rel.Entity1LogicalName != null && rel.Entity1LogicalName.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase)) ||
                                           (rel.Entity2LogicalName != null && rel.Entity2LogicalName.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase));

                            if (isMatch && rel.IsCustomRelationship == true)
                            {
                                try
                                {
                                    _service.Execute(new DeleteRelationshipRequest { Name = rel.SchemaName });
                                    deletedRelationships.Add(rel.SchemaName);
                                    Log(string.Format("Deleted N:N relationship '{0}' on standard table '{1}'.", rel.SchemaName, stdTable), LogLevel.Info);
                                }
                                catch (Exception ex)
                                {
                                    Log(string.Format("Notice deleting N:N relationship '{0}' on '{1}': {2}", rel.SchemaName, stdTable, ex.Message), LogLevel.Warning);
                                }
                            }
                        }
                    }

                    // Delete custom attributes - skipping virtual/child attributes
                    if (meta.Attributes != null)
                    {
                        foreach (var attr in meta.Attributes)
                        {
                            if (attr.IsCustomAttribute != true) continue;
                            if (attr.LogicalName == null || !attr.LogicalName.StartsWith(pfxUnderscore, StringComparison.OrdinalIgnoreCase)) continue;

                            // Skip child / virtual attributes that cannot be deleted directly
                            if (!string.IsNullOrEmpty(attr.AttributeOf)) continue;
                            if (attr.LogicalName.EndsWith("_base", StringComparison.OrdinalIgnoreCase)) continue;
                            if (attr.AttributeType.HasValue && attr.AttributeType.Value == AttributeTypeCode.Virtual) continue;
                            if (attr.IsLogical.HasValue && attr.IsLogical.Value) continue;
                            if (attr.LogicalName.EndsWith("name", StringComparison.OrdinalIgnoreCase)) continue;

                            try
                            {
                                _service.Execute(new DeleteAttributeRequest
                                {
                                    EntityLogicalName = stdTable,
                                    LogicalName = attr.LogicalName
                                });
                                Log(string.Format("Deleted custom column '{0}' from standard table '{1}'.", attr.LogicalName, stdTable), LogLevel.Info);
                            }
                            catch (Exception ex)
                            {
                                Log(string.Format("Notice deleting column '{0}' from '{1}': {2}", attr.LogicalName, stdTable, ex.Message), LogLevel.Warning);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice processing standard table '{0}': {1}", stdTable, ex.Message), LogLevel.Warning);
                }
            }
        }

        private void DeleteCustomTableRelationships(string prefix, List<EntityMetadata> customEntities, HashSet<string> deletedRelationships)
        {
            string pfxUnderscore = prefix + "_";

            foreach (var tableMeta in customEntities)
            {
                string customTable = tableMeta.LogicalName;
                try
                {
                    var relMeta = tableMeta;
                    if (relMeta.OneToManyRelationships == null && relMeta.ManyToManyRelationships == null)
                    {
                        var reqRel = new RetrieveEntityRequest
                        {
                            LogicalName = customTable,
                            EntityFilters = EntityFilters.Relationships,
                            RetrieveAsIfPublished = true
                        };
                        var respRel = (RetrieveEntityResponse)_service.Execute(reqRel);
                        relMeta = respRel.EntityMetadata;
                    }

                    if (relMeta.OneToManyRelationships != null)
                    {
                        foreach (var rel in relMeta.OneToManyRelationships)
                        {
                            if (deletedRelationships.Contains(rel.SchemaName)) continue;
                            if (rel.IsCustomRelationship == true)
                            {
                                try
                                {
                                    _service.Execute(new DeleteRelationshipRequest { Name = rel.SchemaName });
                                    deletedRelationships.Add(rel.SchemaName);
                                    Log(string.Format("Severed 1:N relationship '{0}' between '{1}' and '{2}'.", rel.SchemaName, rel.ReferencedEntity, rel.ReferencingEntity), LogLevel.Info);
                                }
                                catch (Exception ex)
                                {
                                    Log(string.Format("Notice deleting relationship '{0}': {1}", rel.SchemaName, ex.Message), LogLevel.Warning);
                                }
                            }
                        }
                    }

                    if (relMeta.ManyToManyRelationships != null)
                    {
                        foreach (var rel in relMeta.ManyToManyRelationships)
                        {
                            if (deletedRelationships.Contains(rel.SchemaName)) continue;
                            if (rel.IsCustomRelationship == true)
                            {
                                try
                                {
                                    _service.Execute(new DeleteRelationshipRequest { Name = rel.SchemaName });
                                    deletedRelationships.Add(rel.SchemaName);
                                    Log(string.Format("Severed N:N relationship '{0}'.", rel.SchemaName), LogLevel.Info);
                                }
                                catch (Exception ex)
                                {
                                    Log(string.Format("Notice deleting N:N relationship '{0}': {1}", rel.SchemaName, ex.Message), LogLevel.Warning);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice retrieving relationships for '{0}': {1}", customTable, ex.Message), LogLevel.Warning);
                }
            }
        }

        private void DeleteCustomTablesLeafFirst(string prefix, List<EntityMetadata> customEntities)
        {
            var customTables = new List<EntityMetadata>(customEntities);
            var customLogicalNames = new HashSet<string>(customTables.Select(e => e.LogicalName.ToLowerInvariant().Trim()), StringComparer.OrdinalIgnoreCase);

            // Compute dependency weight: count how many OTHER custom tables point to this table (i.e. this table is referenced by other custom tables)
            // Tables referenced by others are parents and should be deleted LATER.
            // Tables with 0 incoming references from custom tables are LEAVES and should be deleted FIRST!
            var tableWeight = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var table in customTables)
            {
                string tName = table.LogicalName.ToLowerInvariant().Trim();
                int incomingCustomReferences = 0;

                if (table.OneToManyRelationships != null)
                {
                    foreach (var rel in table.OneToManyRelationships)
                    {
                        if (rel.ReferencingEntity != null && 
                            customLogicalNames.Contains(rel.ReferencingEntity) &&
                            !string.Equals(rel.ReferencingEntity, tName, StringComparison.OrdinalIgnoreCase))
                        {
                            incomingCustomReferences++;
                        }
                    }
                }

                tableWeight[tName] = incomingCustomReferences;
            }

            // Sort: lowest weight first (leaves first: e.g. tst_lot, then tst_dossier, then tst_zone)
            var sortedTables = customTables
                .OrderBy(t => tableWeight.ContainsKey(t.LogicalName.ToLowerInvariant().Trim()) ? tableWeight[t.LogicalName.ToLowerInvariant().Trim()] : 0)
                .ToList();

            var remainingTables = new List<EntityMetadata>(sortedTables);

            // Run up to 4 passes
            for (int pass = 1; pass <= 4 && remainingTables.Count > 0; pass++)
            {
                var failedThisPass = new List<EntityMetadata>();
                foreach (var tableMeta in remainingTables)
                {
                    string tableLogicalName = tableMeta.LogicalName;
                    try
                    {
                        Log(string.Format("Deleting custom table '{0}' (pass {1}/4, weight: {2})...", 
                            tableLogicalName, pass, tableWeight.ContainsKey(tableLogicalName) ? tableWeight[tableLogicalName] : 0), LogLevel.Info);
                        
                        _service.Execute(new DeleteEntityRequest { LogicalName = tableLogicalName });
                        Log(string.Format("Successfully deleted custom table '{0}'.", tableLogicalName), LogLevel.Success);
                    }
                    catch (Exception ex)
                    {
                        failedThisPass.Add(tableMeta);
                        Log(string.Format("Could not delete table '{0}' on pass {1}: {2}", tableLogicalName, pass, ex.Message), LogLevel.Warning);

                        // Call RetrieveDependenciesForDeleteRequest to identify and auto-clear whatever is blocking it!
                        if (tableMeta.MetadataId.HasValue)
                        {
                            InspectAndClearDependencies(tableMeta.MetadataId.Value, tableLogicalName);
                        }
                    }
                }

                remainingTables = failedThisPass;

                // If any deletions succeeded, publish so remaining dependencies are freed for the next pass
                if (remainingTables.Count > 0 && remainingTables.Count < sortedTables.Count)
                {
                    try { _service.Execute(new PublishAllXmlRequest()); } catch { }
                }
            }

            if (remainingTables.Count > 0)
            {
                foreach (var rem in remainingTables)
                {
                    Log(string.Format("Warning: Custom table '{0}' could not be deleted after 4 passes.", rem.LogicalName), LogLevel.Warning);
                }
            }
        }

        private void InspectAndClearDependencies(Guid objectId, string tableLogicalName)
        {
            try
            {
                var depReq = new RetrieveDependenciesForDeleteRequest
                {
                    ComponentType = 1, // 1 = Entity
                    ObjectId = objectId
                };
                var depResp = (RetrieveDependenciesForDeleteResponse)_service.Execute(depReq);

                if (depResp.EntityCollection != null && depResp.EntityCollection.Entities.Count > 0)
                {
                    Log(string.Format("Dependencies blocking deletion of table '{0}' ({1} total):", tableLogicalName, depResp.EntityCollection.Entities.Count), LogLevel.Warning);

                    foreach (var dep in depResp.EntityCollection.Entities)
                    {
                        int depType = dep.Contains("dependentcomponenttype") ? dep.GetAttributeValue<OptionSetValue>("dependentcomponenttype").Value : -1;
                        Guid depObjId = dep.Contains("dependentcomponentobjectid") ? dep.GetAttributeValue<Guid>("dependentcomponentobjectid") : Guid.Empty;
                        string typeDesc = GetComponentTypeName(depType);

                        Log(string.Format("  • Dependency: {0} (ComponentType: {1}, ObjectId: {2})", typeDesc, depType, depObjId), LogLevel.Warning);

                        // Auto-clear blocking components
                        if (depType == 26) // SavedQuery (View)
                        {
                            try
                            {
                                _service.Delete("savedquery", depObjId);
                                Log(string.Format("    Auto-deleted blocking SavedQuery '{0}'.", depObjId), LogLevel.Info);
                            }
                            catch (Exception delEx)
                            {
                                Log(string.Format("    Notice deleting savedquery: {0}", delEx.Message), LogLevel.Warning);
                            }
                        }
                        else if (depType == 83) // AppModuleComponent
                        {
                            try
                            {
                                _service.Delete("appmodulecomponent", depObjId);
                                Log(string.Format("    Auto-deleted blocking AppModuleComponent '{0}'.", depObjId), LogLevel.Info);
                            }
                            catch (Exception delEx)
                            {
                                Log(string.Format("    Notice deleting appmodulecomponent: {0}", delEx.Message), LogLevel.Warning);
                            }
                        }
                        else if (depType == 24 || depType == 60) // SystemForm
                        {
                            try
                            {
                                _service.Delete("systemform", depObjId);
                                Log(string.Format("    Auto-deleted blocking SystemForm '{0}'.", depObjId), LogLevel.Info);
                            }
                            catch (Exception delEx)
                            {
                                Log(string.Format("    Notice deleting systemform: {0}", delEx.Message), LogLevel.Warning);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice retrieving delete dependencies for '{0}': {1}", tableLogicalName, ex.Message), LogLevel.Warning);
            }
        }

        private static string GetComponentTypeName(int componentType)
        {
            switch (componentType)
            {
                case 1: return "Entity";
                case 2: return "Attribute";
                case 3: return "Relationship";
                case 9: return "OptionSet";
                case 24: return "SystemForm (Form)";
                case 26: return "SavedQuery (View)";
                case 29: return "QueryAPI";
                case 60: return "SystemForm";
                case 61: return "WebResource";
                case 62: return "SiteMap";
                case 65: return "HierarchyRule";
                case 80: return "AppModule (Model-Driven App)";
                case 83: return "AppModuleComponent";
                default: return "ComponentType_" + componentType;
            }
        }

        private void DeleteCustomWebResources(string prefix)
        {
            string pfxUnderscore = prefix + "_";
            try
            {
                var qWr = new QueryExpression("webresource")
                {
                    ColumnSet = new ColumnSet("webresourceid", "name", "displayname")
                };
                qWr.Criteria.AddCondition("name", ConditionOperator.BeginsWith, pfxUnderscore);
                var results = _service.RetrieveMultiple(qWr);

                if (results.Entities.Count == 0)
                {
                    Log(string.Format("No WebResources found starting with '{0}'.", pfxUnderscore), LogLevel.Info);
                    return;
                }

                foreach (var wr in results.Entities)
                {
                    string name = wr.GetAttributeValue<string>("name");
                    try
                    {
                        Log(string.Format("Deleting custom WebResource '{0}'...", name), LogLevel.Info);
                        _service.Delete("webresource", wr.Id);
                        Log(string.Format("Successfully deleted custom WebResource '{0}'.", name), LogLevel.Success);
                    }
                    catch (Exception ex)
                    {
                        Log(string.Format("Notice deleting WebResource '{0}': {1}", name, ex.Message), LogLevel.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice querying custom WebResources: {0}", ex.Message), LogLevel.Warning);
            }
        }

        private void DeleteUnmanagedSolutionContainer(string solutionUniqueName)
        {
            if (string.IsNullOrWhiteSpace(solutionUniqueName)) return;

            try
            {
                var qSol = new QueryExpression("solution")
                {
                    ColumnSet = new ColumnSet("solutionid", "uniquename", "friendlyname", "ismanaged")
                };
                qSol.Criteria.AddCondition("uniquename", ConditionOperator.Equal, solutionUniqueName.Trim());
                qSol.Criteria.AddCondition("ismanaged", ConditionOperator.Equal, false);
                var results = _service.RetrieveMultiple(qSol);

                if (results.Entities.Count == 0)
                {
                    Log(string.Format("Unmanaged solution '{0}' not found in Dataverse (already deleted or managed).", solutionUniqueName), LogLevel.Info);
                }
                else
                {
                    foreach (var sol in results.Entities)
                    {
                        string friendly = sol.GetAttributeValue<string>("friendlyname") ?? solutionUniqueName;
                        try
                        {
                            Log(string.Format("Deleting unmanaged solution '{0}' ({1})...", friendly, solutionUniqueName), LogLevel.Info);
                            _service.Delete("solution", sol.Id);
                            Log(string.Format("Successfully deleted unmanaged solution container '{0}'.", solutionUniqueName), LogLevel.Success);
                        }
                        catch (Exception ex)
                        {
                            Log(string.Format("Notice deleting solution '{0}': {1}", solutionUniqueName, ex.Message), LogLevel.Warning);
                        }
                    }
                }

                // Final Publish All XML
                try
                {
                    Log("Final publishing of all customizations...", LogLevel.Info);
                    _service.Execute(new PublishAllXmlRequest());
                    Log("Dataverse customizations published successfully!", LogLevel.Success);
                }
                catch (Exception pubEx)
                {
                    Log("Notice on final publish: " + pubEx.Message, LogLevel.Warning);
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice during solution container cleanup: {0}", ex.Message), LogLevel.Warning);
            }
        }

        #endregion

        #region Helpers

        private void Log(string message, LogLevel level)
        {
            if (_logAction != null)
            {
                _logAction(message, level);
            }
        }

        private void Progress(int percentage, string status)
        {
            if (_progressAction != null)
            {
                _progressAction(percentage, status);
            }
        }

        #endregion
    }
}
