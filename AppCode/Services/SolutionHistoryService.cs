using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using Newtonsoft.Json;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Services.Modification;

namespace DataverseAI.TextToSolution.AppCode.Services
{
    public enum DiffLineType
    {
        Unchanged = 0,
        Removed = 1,
        Added = 2,
        Header = 3
    }

    public class DiffLine
    {
        public DiffLineType Type { get; set; }
        public int? OldLineNumber { get; set; }
        public int? NewLineNumber { get; set; }
        public string Text { get; set; }
    }

    public class SavedQueryViewSnapshot
    {
        public Guid SavedQueryId { get; set; }
        public string Name { get; set; }
        public int QueryType { get; set; }
        public bool IsDefault { get; set; }
        public string LayoutXml { get; set; }
        public string FetchXml { get; set; }
        public List<string> Columns { get; set; }

        public SavedQueryViewSnapshot()
        {
            Name = string.Empty;
            LayoutXml = string.Empty;
            FetchXml = string.Empty;
            Columns = new List<string>();
        }
    }

    public class WebResourceSnapshot
    {
        public Guid WebResourceId { get; set; }
        public string Name { get; set; }
        public string DisplayName { get; set; }
        public int WebResourceType { get; set; }
        public string Content { get; set; }

        public WebResourceSnapshot()
        {
            Name = string.Empty;
            DisplayName = string.Empty;
            WebResourceType = 3; // JS
            Content = string.Empty;
        }
    }

    public class TableStateSnapshot
    {
        public string TableLogicalName { get; set; }
        public string TableDisplayName { get; set; }
        public Guid? MainFormId { get; set; }
        public string MainFormName { get; set; }
        public string RawFormXml { get; set; }
        public FormLayoutPlan FormLayout { get; set; }
        public string FormattedFormLayoutSummary { get; set; }
        public List<string> ViewColumns { get; set; }
        public List<SavedQueryViewSnapshot> Views { get; set; }
        public List<WebResourceSnapshot> WebResources { get; set; }
        public List<AttributePlan> Attributes { get; set; }
        public List<BusinessRulePlan> BusinessRules { get; set; }

        public TableStateSnapshot()
        {
            TableLogicalName = string.Empty;
            TableDisplayName = string.Empty;
            MainFormName = string.Empty;
            RawFormXml = string.Empty;
            FormattedFormLayoutSummary = string.Empty;
            ViewColumns = new List<string>();
            Views = new List<SavedQueryViewSnapshot>();
            WebResources = new List<WebResourceSnapshot>();
            Attributes = new List<AttributePlan>();
            BusinessRules = new List<BusinessRulePlan>();
        }
    }

    public class SolutionHistoryCommit
    {
        public string CommitId { get; set; }
        public DateTime TimestampUtc { get; set; }
        public string SolutionUniqueName { get; set; }
        public string SolutionDisplayName { get; set; }
        public string TargetTableLogicalName { get; set; }
        public string TargetTableDisplayName { get; set; }
        public string OperationType { get; set; } // "Baseline Load", "AI Copilot Deploy", "Solution Deploy", "Manual Checkpoint", "Rollback / Restore"
        public string UserPrompt { get; set; }
        public List<string> ChangeDescriptions { get; set; }
        public TableStateSnapshot BeforeState { get; set; }
        public TableStateSnapshot AfterState { get; set; }
        public string FullPlanBeforeJson { get; set; }
        public string FullPlanAfterJson { get; set; }

        public SolutionHistoryCommit()
        {
            CommitId = GenerateShortCommitId();
            TimestampUtc = DateTime.UtcNow;
            SolutionUniqueName = string.Empty;
            SolutionDisplayName = string.Empty;
            TargetTableLogicalName = string.Empty;
            TargetTableDisplayName = string.Empty;
            OperationType = "AI Copilot Deploy";
            UserPrompt = string.Empty;
            ChangeDescriptions = new List<string>();
            BeforeState = new TableStateSnapshot();
            AfterState = new TableStateSnapshot();
            FullPlanBeforeJson = string.Empty;
            FullPlanAfterJson = string.Empty;
        }

        public static string GenerateShortCommitId()
        {
            byte[] bytes = Guid.NewGuid().ToByteArray();
            using (var sha = SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var sb = new StringBuilder(8);
                for (int i = 0; i < 4; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }
    }

    /// <summary>
    /// Git-style Version Control, Before/After Diff, and Live Dataverse Rollback Service.
    /// Captures exact pre-deployment and post-deployment snapshots (Form XML, Views Layout/FetchXML,
    /// JavaScript WebResources, Business Rules, and Table Attribute Metadata) and persists commit history to disk.
    /// </summary>
    public static class SolutionHistoryService
    {
        private static readonly object _syncLock = new object();
        private static readonly Dictionary<string, List<SolutionHistoryCommit>> _memoryStore =
            new Dictionary<string, List<SolutionHistoryCommit>>(StringComparer.OrdinalIgnoreCase);

        public static string GetHistoryRootDirectory()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = Path.Combine(appData, "MscrmTools", "XrmToolBox", "Settings", "DataverseAI.History");
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            }
            catch { }
            return dir;
        }

        private static string GetSolutionHistoryFilePath(string solutionUniqueName)
        {
            string safeName = SanitizeFileName(string.IsNullOrWhiteSpace(solutionUniqueName) ? "DefaultSolution" : solutionUniqueName);
            return Path.Combine(GetHistoryRootDirectory(), safeName + ".commits.json");
        }

        private static string SanitizeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (char c in name)
            {
                if (Array.IndexOf(invalid, c) < 0) sb.Append(c);
                else sb.Append('_');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Captures a complete, self-contained snapshot of a table's state (both in-memory and live from Dataverse if connected).
        /// </summary>
        public static TableStateSnapshot CaptureTableSnapshot(
            IOrganizationService service,
            TablePlan table,
            string publisherPrefix = "dxc")
        {
            var snap = new TableStateSnapshot();
            if (table == null) return snap;

            snap.TableLogicalName = table.SchemaName ?? string.Empty;
            snap.TableDisplayName = table.DisplayName ?? table.SchemaName ?? string.Empty;
            snap.RawFormXml = table.BaselineFormXml ?? string.Empty;
            if (table.FormLayout != null)
            {
                string layoutJson = JsonConvert.SerializeObject(table.FormLayout);
                snap.FormLayout = JsonConvert.DeserializeObject<FormLayoutPlan>(layoutJson);
            }
            snap.FormattedFormLayoutSummary = FormatTableLayoutAndRulesText(table);
            snap.ViewColumns = table.ViewColumns != null ? new List<string>(table.ViewColumns) : new List<string>();

            // Deep clone Attributes
            if (table.Attributes != null)
            {
                string attrsJson = JsonConvert.SerializeObject(table.Attributes);
                snap.Attributes = JsonConvert.DeserializeObject<List<AttributePlan>>(attrsJson) ?? new List<AttributePlan>();
            }

            // Deep clone BusinessRules
            var rules = (table.BusinessRules != null && table.BusinessRules.Count > 0)
                ? table.BusinessRules
                : DataverseAtomicArsenal.ExtractBusinessRulesFromScripts(table);
            if (rules != null)
            {
                string rulesJson = JsonConvert.SerializeObject(rules);
                snap.BusinessRules = JsonConvert.DeserializeObject<List<BusinessRulePlan>>(rulesJson) ?? new List<BusinessRulePlan>();
            }

            // Seed WebResources from in-memory ClientScripts first
            if (table.ClientScripts != null)
            {
                foreach (var cs in table.ClientScripts)
                {
                    if (cs == null || string.IsNullOrWhiteSpace(cs.ScriptName)) continue;
                    snap.WebResources.Add(new WebResourceSnapshot
                    {
                        Name = cs.ScriptName,
                        DisplayName = cs.DisplayName ?? cs.ScriptName,
                        WebResourceType = 3,
                        Content = cs.JavaScriptCode ?? string.Empty
                    });
                }
            }

            // If connected to live Dataverse, capture the exact live Form XML, SavedQuery Views, and WebResources
            if (service != null && !string.IsNullOrWhiteSpace(table.SchemaName))
            {
                string logical = table.SchemaName.ToLowerInvariant().Trim();

                // 1. Live Main Form XML
                try
                {
                    var fq = new QueryExpression("systemform")
                    {
                        ColumnSet = new ColumnSet("formid", "name", "formxml", "type")
                    };
                    fq.Criteria.AddCondition("objecttypecode", ConditionOperator.Equal, logical);
                    var fRes = service.RetrieveMultiple(fq);
                    Entity mainForm = fRes.Entities.FirstOrDefault(e => e.Contains("type") && ((OptionSetValue)e["type"]).Value == 2)
                                   ?? fRes.Entities.FirstOrDefault();
                    if (mainForm != null)
                    {
                        snap.MainFormId = mainForm.Id;
                        snap.MainFormName = mainForm.GetAttributeValue<string>("name") ?? "Information";
                        string liveFormXml = mainForm.GetAttributeValue<string>("formxml");
                        if (!string.IsNullOrWhiteSpace(liveFormXml))
                        {
                            snap.RawFormXml = FormatXmlPretty(liveFormXml);
                        }
                    }
                }
                catch { }

                // 2. Live SavedQuery Public & Associated Views
                try
                {
                    var vq = new QueryExpression("savedquery")
                    {
                        ColumnSet = new ColumnSet("savedqueryid", "name", "querytype", "isdefault", "layoutxml", "fetchxml")
                    };
                    vq.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, logical);
                    vq.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0);
                    var typeFilter = new FilterExpression(LogicalOperator.Or);
                    typeFilter.AddCondition("querytype", ConditionOperator.Equal, 0);
                    typeFilter.AddCondition("querytype", ConditionOperator.Equal, 2);
                    vq.Criteria.AddFilter(typeFilter);
                    vq.AddOrder("querytype", OrderType.Ascending);
                    vq.AddOrder("isdefault", OrderType.Descending);

                    var vRes = service.RetrieveMultiple(vq);
                    foreach (var v in vRes.Entities)
                    {
                        string lXml = v.GetAttributeValue<string>("layoutxml") ?? string.Empty;
                        string fXml = v.GetAttributeValue<string>("fetchxml") ?? string.Empty;
                        var cols = new List<string>();
                        if (!string.IsNullOrWhiteSpace(lXml))
                        {
                            try
                            {
                                var lDoc = XDocument.Parse(lXml);
                                cols = lDoc.Descendants("cell")
                                    .Select(c => (string)c.Attribute("name"))
                                    .Where(n => !string.IsNullOrWhiteSpace(n))
                                    .ToList();
                            }
                            catch { }
                        }

                        snap.Views.Add(new SavedQueryViewSnapshot
                        {
                            SavedQueryId = v.Id,
                            Name = v.GetAttributeValue<string>("name") ?? "View",
                            QueryType = v.GetAttributeValue<int>("querytype"),
                            IsDefault = v.GetAttributeValue<bool>("isdefault"),
                            LayoutXml = FormatXmlPretty(lXml),
                            FetchXml = FormatXmlPretty(fXml),
                            Columns = cols
                        });
                    }

                    var defaultPub = snap.Views.FirstOrDefault(v => v.QueryType == 0 && v.IsDefault)
                                  ?? snap.Views.FirstOrDefault(v => v.QueryType == 0);
                    if (defaultPub != null && defaultPub.Columns.Count > 0)
                    {
                        snap.ViewColumns = new List<string>(defaultPub.Columns);
                    }
                }
                catch { }

                // 3. Live Linked WebResources
                try
                {
                    var wrNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var wr in snap.WebResources)
                    {
                        if (!string.IsNullOrWhiteSpace(wr.Name)) wrNames.Add(wr.Name);
                    }
                    if (!string.IsNullOrWhiteSpace(snap.RawFormXml))
                    {
                        try
                        {
                            var fDoc = XDocument.Parse(snap.RawFormXml);
                            foreach (var lib in fDoc.Descendants().Where(e => e.Name.LocalName.Equals("Library", StringComparison.OrdinalIgnoreCase)))
                            {
                                string ln = (string)lib.Attribute("name");
                                if (!string.IsNullOrWhiteSpace(ln)) wrNames.Add(ln);
                            }
                        }
                        catch { }
                    }

                    if (wrNames.Count > 0)
                    {
                        var wq = new QueryExpression("webresource")
                        {
                            ColumnSet = new ColumnSet("webresourceid", "name", "displayname", "webresourcetype", "content")
                        };
                        wq.Criteria.AddCondition("name", ConditionOperator.In, wrNames.Cast<object>().ToArray());
                        var wRes = service.RetrieveMultiple(wq);
                        snap.WebResources.Clear();
                        foreach (var w in wRes.Entities)
                        {
                            string b64 = w.GetAttributeValue<string>("content");
                            string decoded = string.Empty;
                            if (!string.IsNullOrEmpty(b64))
                            {
                                try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(b64)); } catch { }
                            }
                            snap.WebResources.Add(new WebResourceSnapshot
                            {
                                WebResourceId = w.Id,
                                Name = w.GetAttributeValue<string>("name") ?? string.Empty,
                                DisplayName = w.GetAttributeValue<string>("displayname") ?? string.Empty,
                                WebResourceType = w.Contains("webresourcetype") ? ((OptionSetValue)w["webresourcetype"]).Value : 3,
                                Content = decoded
                            });
                        }
                    }
                }
                catch { }

                // 4. Live Native Dataverse Business Rules (workflow category = 2)
                try
                {
                    var wfQ = new QueryExpression("workflow")
                    {
                        ColumnSet = new ColumnSet("workflowid", "name", "description", "xaml", "category", "statecode")
                    };
                    wfQ.Criteria.AddCondition("primaryentity", ConditionOperator.Equal, logical);
                    wfQ.Criteria.AddCondition("type", ConditionOperator.Equal, 1); // 1 = Definition
                    wfQ.Criteria.AddCondition("category", ConditionOperator.Equal, 2); // 2 = Business Rule
                    var wfRes = service.RetrieveMultiple(wfQ);
                    foreach (var wf in wfRes.Entities)
                    {
                        string wfName = wf.GetAttributeValue<string>("name") ?? "Business Rule";
                        string wfDesc = wf.GetAttributeValue<string>("description") ?? "";
                        string wfXaml = wf.GetAttributeValue<string>("xaml") ?? "";
                        var parsedRule = DataverseAtomicArsenal.ParseBusinessRuleFromWorkflowEntity(
                            table, wfName, wfDesc, wfXaml, wf.Id, 2);

                        var existing = snap.BusinessRules.FirstOrDefault(r =>
                            string.Equals(r.Name, wfName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(r.RuleId, parsedRule.RuleId, StringComparison.OrdinalIgnoreCase));

                        if (existing != null)
                        {
                            existing.IsNativeWorkflow = true;
                            existing.WorkflowId = wf.Id;
                            if (!string.IsNullOrWhiteSpace(wfXaml)) existing.RawXaml = wfXaml;
                        }
                        else
                        {
                            snap.BusinessRules.Add(parsedRule);
                        }
                    }
                }
                catch { }
            }
            else if (!string.IsNullOrWhiteSpace(snap.RawFormXml))
            {
                snap.RawFormXml = FormatXmlPretty(snap.RawFormXml);
            }

            return snap;
        }

        public static string SerializeSolutionPlan(SolutionPlan plan)
        {
            if (plan == null) return string.Empty;
            try
            {
                return JsonConvert.SerializeObject(plan, Formatting.Indented);
            }
            catch
            {
                return string.Empty;
            }
        }

        public static SolutionHistoryCommit RecordCommit(
            string solutionUniqueName,
            string solutionDisplayName,
            string targetTableLogicalName,
            string targetTableDisplayName,
            string operationType,
            string userPrompt,
            IEnumerable<string> changeDescriptions,
            TableStateSnapshot beforeState,
            TableStateSnapshot afterState,
            string fullPlanBeforeJson = null,
            string fullPlanAfterJson = null)
        {
            string solKey = !string.IsNullOrWhiteSpace(solutionUniqueName) ? solutionUniqueName.Trim() : "DefaultSolution";

            var commit = new SolutionHistoryCommit
            {
                CommitId = SolutionHistoryCommit.GenerateShortCommitId(),
                TimestampUtc = DateTime.UtcNow,
                SolutionUniqueName = solKey,
                SolutionDisplayName = !string.IsNullOrWhiteSpace(solutionDisplayName) ? solutionDisplayName : solKey,
                TargetTableLogicalName = targetTableLogicalName ?? string.Empty,
                TargetTableDisplayName = !string.IsNullOrWhiteSpace(targetTableDisplayName) ? targetTableDisplayName : (targetTableLogicalName ?? string.Empty),
                OperationType = !string.IsNullOrWhiteSpace(operationType) ? operationType : "AI Copilot Deploy",
                UserPrompt = userPrompt ?? string.Empty,
                ChangeDescriptions = changeDescriptions != null ? changeDescriptions.ToList() : new List<string>(),
                BeforeState = beforeState ?? new TableStateSnapshot(),
                AfterState = afterState ?? new TableStateSnapshot(),
                FullPlanBeforeJson = fullPlanBeforeJson ?? string.Empty,
                FullPlanAfterJson = fullPlanAfterJson ?? string.Empty
            };

            lock (_syncLock)
            {
                List<SolutionHistoryCommit> list = LoadCommitsInternal(solKey);
                list.Insert(0, commit); // Newest first
                if (list.Count > 80)
                {
                    list.RemoveRange(80, list.Count - 80);
                }
                _memoryStore[solKey] = list;
                SaveCommitsInternal(solKey, list);
            }

            return commit;
        }

        public static List<SolutionHistoryCommit> GetCommits(string solutionUniqueName, string tableLogicalFilter = null)
        {
            string solKey = !string.IsNullOrWhiteSpace(solutionUniqueName) ? solutionUniqueName.Trim() : "DefaultSolution";
            lock (_syncLock)
            {
                var list = LoadCommitsInternal(solKey);
                if (!string.IsNullOrWhiteSpace(tableLogicalFilter) &&
                    !string.Equals(tableLogicalFilter, "*", StringComparison.OrdinalIgnoreCase))
                {
                    return list.Where(c =>
                        string.IsNullOrWhiteSpace(c.TargetTableLogicalName) ||
                        string.Equals(c.TargetTableLogicalName, "*", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c.TargetTableLogicalName, tableLogicalFilter, StringComparison.OrdinalIgnoreCase))
                        .ToList();
                }
                return new List<SolutionHistoryCommit>(list);
            }
        }

        public static void ClearHistory(string solutionUniqueName)
        {
            string solKey = !string.IsNullOrWhiteSpace(solutionUniqueName) ? solutionUniqueName.Trim() : "DefaultSolution";
            lock (_syncLock)
            {
                _memoryStore[solKey] = new List<SolutionHistoryCommit>();
                string path = GetSolutionHistoryFilePath(solKey);
                try { if (File.Exists(path)) File.Delete(path); } catch { }
            }
        }

        private static List<SolutionHistoryCommit> LoadCommitsInternal(string solKey)
        {
            List<SolutionHistoryCommit> cached;
            if (_memoryStore.TryGetValue(solKey, out cached) && cached != null)
            {
                return cached;
            }

            string path = GetSolutionHistoryFilePath(solKey);
            if (File.Exists(path))
            {
                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    var loaded = JsonConvert.DeserializeObject<List<SolutionHistoryCommit>>(json);
                    if (loaded != null)
                    {
                        _memoryStore[solKey] = loaded;
                        return loaded;
                    }
                }
                catch { }
            }

            var empty = new List<SolutionHistoryCommit>();
            _memoryStore[solKey] = empty;
            return empty;
        }

        private static void SaveCommitsInternal(string solKey, List<SolutionHistoryCommit> commits)
        {
            try
            {
                string path = GetSolutionHistoryFilePath(solKey);
                string json = JsonConvert.SerializeObject(commits, Formatting.Indented);
                File.WriteAllText(path, json, Encoding.UTF8);
            }
            catch { }
        }

        /// <summary>
        /// Restores either the BEFORE state (undoing a commit) or the AFTER state (checking out a commit)
        /// both in-memory AND directly to live Dataverse (Form XML, SavedQuery Views, WebResources, and Attribute Labels),
        /// then records a new Rollback commit so the history remains complete and reversible.
        /// </summary>
        public static SolutionPlan RestoreCommitState(
            IOrganizationService service,
            SolutionPlan currentPlan,
            TablePlan focusedTable,
            SolutionHistoryCommit commit,
            bool restoreBeforeState,
            Action<string, LogLevel> logAction = null,
            Action<string> statusCallback = null)
        {
            if (commit == null) throw new ArgumentNullException("commit");

            Action<string, LogLevel> log = (msg, lvl) =>
            {
                if (logAction != null) logAction(msg, lvl);
            };

            TableStateSnapshot targetSnap = restoreBeforeState ? commit.BeforeState : commit.AfterState;
            string targetPlanJson = restoreBeforeState ? commit.FullPlanBeforeJson : commit.FullPlanAfterJson;
            string stateLabel = restoreBeforeState ? "BEFORE (Pre-Change)" : "AFTER (Post-Change)";

            if (targetSnap == null)
            {
                throw new InvalidOperationException("The selected commit does not contain a valid snapshot for " + stateLabel + ".");
            }

            string tableLogical = !string.IsNullOrWhiteSpace(targetSnap.TableLogicalName)
                ? targetSnap.TableLogicalName.ToLowerInvariant().Trim()
                : (focusedTable != null ? focusedTable.SchemaName : string.Empty);

            TablePlan liveTable = null;
            if (currentPlan != null && currentPlan.Tables != null && !string.IsNullOrWhiteSpace(tableLogical))
            {
                liveTable = currentPlan.Tables.FirstOrDefault(t => string.Equals(t.SchemaName, tableLogical, StringComparison.OrdinalIgnoreCase));
            }
            if (liveTable == null) liveTable = focusedTable;

            // 1. Capture pre-rollback state so this rollback is itself recorded as a commit
            string preRollbackPlanJson = SerializeSolutionPlan(currentPlan);
            TableStateSnapshot preRollbackSnap = liveTable != null
                ? CaptureTableSnapshot(service, liveTable, currentPlan != null && currentPlan.Solution != null ? currentPlan.Solution.PublisherPrefix : "dxc")
                : new TableStateSnapshot();

            // 2. If connected to Dataverse, restore live Dataverse components to exact snapshot state
            if (service != null && !string.IsNullOrWhiteSpace(tableLogical))
            {
                // 2a. Reconcile Attribute DisplayNames & Requirement Levels
                if (targetSnap.Attributes != null && targetSnap.Attributes.Count > 0)
                {
                    if (statusCallback != null) statusCallback(string.Format("Restoring attribute metadata on '{0}'...", tableLogical));
                    try
                    {
                        var entReq = new RetrieveEntityRequest
                        {
                            LogicalName = tableLogical,
                            EntityFilters = EntityFilters.Attributes,
                            RetrieveAsIfPublished = true
                        };
                        var entResp = (RetrieveEntityResponse)service.Execute(entReq);
                        var liveAttrs = entResp.EntityMetadata != null && entResp.EntityMetadata.Attributes != null
                            ? entResp.EntityMetadata.Attributes.ToDictionary(a => a.LogicalName.ToLowerInvariant(), a => a, StringComparer.OrdinalIgnoreCase)
                            : new Dictionary<string, AttributeMetadata>(StringComparer.OrdinalIgnoreCase);

                        foreach (var snapAttr in targetSnap.Attributes)
                        {
                            if (snapAttr == null || string.IsNullOrWhiteSpace(snapAttr.SchemaName)) continue;
                            string attrLogical = snapAttr.SchemaName.ToLowerInvariant().Trim();
                            AttributeMetadata liveMeta;
                            if (liveAttrs.TryGetValue(attrLogical, out liveMeta) && liveMeta != null)
                            {
                                string liveLabel = (liveMeta.DisplayName != null && liveMeta.DisplayName.UserLocalizedLabel != null)
                                    ? liveMeta.DisplayName.UserLocalizedLabel.Label
                                    : string.Empty;
                                int langCode = (liveMeta.DisplayName != null && liveMeta.DisplayName.UserLocalizedLabel != null && liveMeta.DisplayName.UserLocalizedLabel.LanguageCode > 0)
                                    ? liveMeta.DisplayName.UserLocalizedLabel.LanguageCode
                                    : 1036;

                                if (!string.IsNullOrWhiteSpace(snapAttr.DisplayName) &&
                                    !string.Equals(liveLabel, snapAttr.DisplayName, StringComparison.Ordinal))
                                {
                                    liveMeta.DisplayName = new Label(new LocalizedLabel(snapAttr.DisplayName, langCode), new[]
                                    {
                                        new LocalizedLabel(snapAttr.DisplayName, 1033),
                                        new LocalizedLabel(snapAttr.DisplayName, 1036)
                                    });
                                    service.Execute(new UpdateAttributeRequest
                                    {
                                        EntityName = tableLogical,
                                        Attribute = liveMeta,
                                        MergeLabels = false
                                    });
                                    log(string.Format("Restored column '{0}' display label to '{1}'.", attrLogical, snapAttr.DisplayName), LogLevel.Success);
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        log("Notice reconciling attribute labels during rollback: " + ex.Message, LogLevel.Warning);
                    }
                }

                // 2b. Restore exact Main Form XML (systemform.formxml)
                if (!string.IsNullOrWhiteSpace(targetSnap.RawFormXml))
                {
                    if (statusCallback != null) statusCallback(string.Format("Restoring Main Form XML on '{0}'...", tableLogical));
                    try
                    {
                        Guid formId = targetSnap.MainFormId ?? Guid.Empty;
                        if (formId == Guid.Empty)
                        {
                            var fq = new QueryExpression("systemform")
                            {
                                ColumnSet = new ColumnSet("formid", "type")
                            };
                            fq.Criteria.AddCondition("objecttypecode", ConditionOperator.Equal, tableLogical);
                            var fRes = service.RetrieveMultiple(fq);
                            var mf = fRes.Entities.FirstOrDefault(e => e.Contains("type") && ((OptionSetValue)e["type"]).Value == 2)
                                  ?? fRes.Entities.FirstOrDefault();
                            if (mf != null) formId = mf.Id;
                        }

                        if (formId != Guid.Empty)
                        {
                            var updForm = new Entity("systemform") { Id = formId };
                            updForm["formxml"] = targetSnap.RawFormXml;
                            service.Update(updForm);
                            log(string.Format("Restored exact Main Form XML ({0}) on '{1}'.", formId, tableLogical), LogLevel.Success);
                        }
                    }
                    catch (Exception ex)
                    {
                        log("Error restoring Main Form XML: " + ex.Message, LogLevel.Error);
                    }
                }

                // 2c. Restore exact Public & Associated Views (savedquery layoutxml & fetchxml)
                if (targetSnap.Views != null && targetSnap.Views.Count > 0)
                {
                    if (statusCallback != null) statusCallback(string.Format("Restoring {0} view(s) on '{1}'...", targetSnap.Views.Count, tableLogical));
                    foreach (var vSnap in targetSnap.Views)
                    {
                        if (vSnap == null || vSnap.SavedQueryId == Guid.Empty) continue;
                        try
                        {
                            var updView = new Entity("savedquery") { Id = vSnap.SavedQueryId };
                            if (!string.IsNullOrWhiteSpace(vSnap.LayoutXml)) updView["layoutxml"] = vSnap.LayoutXml;
                            if (!string.IsNullOrWhiteSpace(vSnap.FetchXml)) updView["fetchxml"] = vSnap.FetchXml;
                            if (!string.IsNullOrWhiteSpace(vSnap.Name)) updView["name"] = vSnap.Name;
                            service.Update(updView);
                            log(string.Format("Restored view '{0}' ({1}) layout & FetchXML.", vSnap.Name, vSnap.SavedQueryId), LogLevel.Success);
                        }
                        catch (Exception ex)
                        {
                            log(string.Format("Notice restoring view '{0}': {1}", vSnap.Name, ex.Message), LogLevel.Warning);
                        }
                    }
                }

                // 2d. Restore exact JavaScript / HTML WebResources
                if (targetSnap.WebResources != null && targetSnap.WebResources.Count > 0)
                {
                    if (statusCallback != null) statusCallback("Restoring JavaScript & HTML WebResources...");
                    foreach (var wrSnap in targetSnap.WebResources)
                    {
                        if (wrSnap == null || string.IsNullOrWhiteSpace(wrSnap.Name)) continue;
                        try
                        {
                            Guid wrId = wrSnap.WebResourceId;
                            if (wrId == Guid.Empty)
                            {
                                var wq = new QueryExpression("webresource") { ColumnSet = new ColumnSet("webresourceid") };
                                wq.Criteria.AddCondition("name", ConditionOperator.Equal, wrSnap.Name);
                                var wRes = service.RetrieveMultiple(wq);
                                if (wRes.Entities.Count > 0) wrId = wRes.Entities[0].Id;
                            }

                            if (wrId != Guid.Empty)
                            {
                                var updWr = new Entity("webresource") { Id = wrId };
                                updWr["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(wrSnap.Content ?? string.Empty));
                                service.Update(updWr);
                                log(string.Format("Restored WebResource '{0}' content.", wrSnap.Name), LogLevel.Success);
                            }
                        }
                        catch (Exception ex)
                        {
                            log(string.Format("Notice restoring WebResource '{0}': {1}", wrSnap.Name, ex.Message), LogLevel.Warning);
                        }
                    }
                }

                // 2d-bis. Synchronize & Restore Native Dataverse Business Rules (workflow category = 2)
                try
                {
                    var targetRules = targetSnap.BusinessRules ?? new List<BusinessRulePlan>();
                    var wfQ = new QueryExpression("workflow")
                    {
                        ColumnSet = new ColumnSet("workflowid", "name", "description", "statecode")
                    };
                    wfQ.Criteria.AddCondition("primaryentity", ConditionOperator.Equal, tableLogical);
                    wfQ.Criteria.AddCondition("type", ConditionOperator.Equal, 1);     // 1 = Definition
                    wfQ.Criteria.AddCondition("category", ConditionOperator.Equal, 2); // 2 = Business Rule
                    var liveWfs = service.RetrieveMultiple(wfQ);

                    foreach (var lw in liveWfs.Entities)
                    {
                        string lwName = lw.GetAttributeValue<string>("name") ?? "";
                        string lwDesc = lw.GetAttributeValue<string>("description") ?? "";
                        bool inTarget = targetRules.Any(tr =>
                            (tr.WorkflowId.HasValue && tr.WorkflowId.Value == lw.Id) ||
                            string.Equals(tr.Name, lwName, StringComparison.OrdinalIgnoreCase) ||
                            (!string.IsNullOrWhiteSpace(tr.RuleId) && lwDesc.IndexOf(tr.RuleId, StringComparison.OrdinalIgnoreCase) >= 0));

                        if (!inTarget)
                        {
                            try
                            {
                                var sc = lw.GetAttributeValue<OptionSetValue>("statecode");
                                if (sc != null && sc.Value != 0)
                                {
                                    var deact = new OrganizationRequest("SetState");
                                    deact["EntityMoniker"] = new EntityReference("workflow", lw.Id);
                                    deact["State"] = new OptionSetValue(0);
                                    deact["Status"] = new OptionSetValue(1);
                                    service.Execute(deact);
                                }
                                DataverseDeploymentService.DeleteProcessTriggersForWorkflow(service, lw.Id);
                                service.Delete("workflow", lw.Id);
                                log(string.Format("Removed post-snapshot Business Rule '{0}' ({1}).", lwName, lw.Id), LogLevel.Info);
                            }
                            catch { }
                        }
                    }

                    Guid restoreFormId = (targetSnap.MainFormId.HasValue && targetSnap.MainFormId.Value != Guid.Empty)
                        ? targetSnap.MainFormId.Value
                        : DataverseDeploymentService.FindMainFormId(service, tableLogical);

                    foreach (var tr in targetRules)
                    {
                        if (tr == null || string.IsNullOrWhiteSpace(tr.RawXaml)) continue;
                        try
                        {
                            var matchWf = liveWfs.Entities.FirstOrDefault(lw =>
                                (tr.WorkflowId.HasValue && lw.Id == tr.WorkflowId.Value) ||
                                string.Equals(lw.GetAttributeValue<string>("name") ?? "", tr.Name, StringComparison.OrdinalIgnoreCase));

                            Guid wfId = Guid.Empty;
                            if (matchWf != null)
                            {
                                wfId = matchWf.Id;
                                var sc = matchWf.GetAttributeValue<OptionSetValue>("statecode");
                                if (sc != null && sc.Value != 0)
                                {
                                    var deact = new OrganizationRequest("SetState");
                                    deact["EntityMoniker"] = new EntityReference("workflow", wfId);
                                    deact["State"] = new OptionSetValue(0);
                                    deact["Status"] = new OptionSetValue(1);
                                    service.Execute(deact);
                                }
                                var updWf = new Entity("workflow") { Id = wfId };
                                updWf["name"] = tr.Name;
                                updWf["xaml"] = tr.RawXaml;
                                service.Update(updWf);
                            }
                            else
                            {
                                var newWf = new Entity("workflow");
                                newWf["name"] = tr.Name;
                                newWf["category"] = new OptionSetValue(2);
                                newWf["type"] = new OptionSetValue(1);
                                newWf["primaryentity"] = tableLogical;
                                newWf["scope"] = new OptionSetValue(4);
                                newWf["mode"] = new OptionSetValue(0);
                                newWf["ondemand"] = false;
                                newWf["subprocess"] = false;
                                newWf["triggeroncreate"] = false;
                                newWf["description"] = tr.Description ?? tr.Name;
                                newWf["xaml"] = tr.RawXaml;
                                wfId = service.Create(newWf);
                            }

                            if (wfId != Guid.Empty)
                            {
                                var restoreTriggers = new List<string>();
                                if (tr.TriggerFields != null) restoreTriggers.AddRange(tr.TriggerFields);
                                foreach (System.Text.RegularExpressions.Match pm in System.Text.RegularExpressions.Regex.Matches(
                                    tr.RawXaml, @"<mxswa:GetEntityProperty[^>]*Attribute=""([^""]+)""", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                                {
                                    string attr = pm.Groups[1].Value;
                                    if (!string.IsNullOrWhiteSpace(attr) && !restoreTriggers.Contains(attr, StringComparer.OrdinalIgnoreCase))
                                        restoreTriggers.Add(attr);
                                }

                                DataverseDeploymentService.DeleteProcessTriggersForWorkflow(service, wfId);
                                int ptCount = DataverseDeploymentService.CreateProcessTriggersForBusinessRule(
                                    service, wfId, tableLogical, restoreFormId, restoreTriggers, log);

                                var act = new OrganizationRequest("SetState");
                                act["EntityMoniker"] = new EntityReference("workflow", wfId);
                                act["State"] = new OptionSetValue(1);
                                act["Status"] = new OptionSetValue(2);
                                service.Execute(act);
                                log(string.Format("Restored & activated Business Rule '{0}' ({1}) with {2} ProcessTrigger(s).", tr.Name, wfId, ptCount), LogLevel.Success);
                            }
                        }
                        catch (Exception brEx)
                        {
                            log(string.Format("Notice restoring Business Rule '{0}': {1}", tr.Name, DataverseDeploymentService.GetFullExceptionMessage(brEx)), LogLevel.Warning);
                        }
                    }
                }
                catch { }

                // 2e. Publish restored entity & webresources
                if (statusCallback != null) statusCallback(string.Format("Publishing restored customizations for '{0}'...", tableLogical));
                try
                {
                    service.Execute(new PublishXmlRequest
                    {
                        ParameterXml = string.Format("<importexportxml><entities><entity>{0}</entity></entities></importexportxml>", tableLogical)
                    });
                    log(string.Format("Published restored state for '{0}' in Dataverse.", tableLogical), LogLevel.Success);
                }
                catch (Exception ex)
                {
                    log("Notice publishing restored entity: " + ex.Message, LogLevel.Warning);
                }
            }

            // 3. Restore in-memory SolutionPlan & TablePlan
            SolutionPlan restoredPlan = currentPlan;
            if (!string.IsNullOrWhiteSpace(targetPlanJson))
            {
                try
                {
                    var parsed = JsonConvert.DeserializeObject<SolutionPlan>(targetPlanJson);
                    if (parsed != null && parsed.Tables != null && parsed.Tables.Count > 0)
                    {
                        restoredPlan = parsed;
                    }
                }
                catch { }
            }

            if (restoredPlan != null && restoredPlan.Tables != null && !string.IsNullOrWhiteSpace(tableLogical))
            {
                var targetTableInPlan = restoredPlan.Tables.FirstOrDefault(t => string.Equals(t.SchemaName, tableLogical, StringComparison.OrdinalIgnoreCase));
                if (targetTableInPlan != null)
                {
                    ApplySnapshotToInMemoryTable(targetTableInPlan, targetSnap);
                    if (service != null)
                    {
                        try
                        {
                            var loader = new DataverseSolutionLoader(service, (m, l) => { });
                            loader.RefreshMainForm(targetTableInPlan);
                        }
                        catch { }
                    }
                }
            }
            if (liveTable != null)
            {
                ApplySnapshotToInMemoryTable(liveTable, targetSnap);
            }

            // 4. Record this rollback as a new commit in history
            string postRollbackPlanJson = SerializeSolutionPlan(restoredPlan);
            RecordCommit(
                commit.SolutionUniqueName,
                commit.SolutionDisplayName,
                tableLogical,
                targetSnap.TableDisplayName,
                "Rollback / Restore",
                string.Format("Restored {0} state of commit [{1}] (\"{2}\")", stateLabel, commit.CommitId, commit.UserPrompt),
                new[] { string.Format("Rolled back '{0}' to {1} snapshot of commit {2}", tableLogical, stateLabel, commit.CommitId) },
                preRollbackSnap,
                targetSnap,
                preRollbackPlanJson,
                postRollbackPlanJson);

            return restoredPlan;
        }

        public static void ApplySnapshotToInMemoryTable(TablePlan table, TableStateSnapshot snap)
        {
            if (table == null || snap == null) return;

            if (snap.FormLayout != null && snap.FormLayout.Tabs != null && snap.FormLayout.Tabs.Count > 0)
            {
                string layoutJson = JsonConvert.SerializeObject(snap.FormLayout);
                table.FormLayout = JsonConvert.DeserializeObject<FormLayoutPlan>(layoutJson);
            }

            if (!string.IsNullOrWhiteSpace(snap.RawFormXml))
            {
                table.BaselineFormXml = snap.RawFormXml;
                var parsedLayout = ParseFormLayoutFromRawXml(snap.RawFormXml);
                if (parsedLayout != null && parsedLayout.Tabs != null && parsedLayout.Tabs.Count > 0)
                {
                    table.FormLayout = parsedLayout;
                }
            }

            if (snap.ViewColumns != null && snap.ViewColumns.Count > 0)
            {
                table.ViewColumns = new List<string>(snap.ViewColumns);
            }

            if (snap.Attributes != null && snap.Attributes.Count > 0)
            {
                string attrsJson = JsonConvert.SerializeObject(snap.Attributes);
                table.Attributes = JsonConvert.DeserializeObject<List<AttributePlan>>(attrsJson) ?? new List<AttributePlan>();
            }

            if (snap.WebResources != null && snap.WebResources.Count > 0)
            {
                table.ClientScripts = snap.WebResources
                    .Where(w => w.WebResourceType == 3)
                    .Select(w => new ClientScriptPlan
                    {
                        ScriptName = w.Name,
                        DisplayName = w.DisplayName,
                        TargetTable = table.SchemaName,
                        JavaScriptCode = w.Content,
                        BaselineJavaScriptCode = w.Content,
                        Action = ComponentAction.Unchanged
                    })
                    .ToList();
            }

            if (snap.BusinessRules != null)
            {
                string rulesJson = JsonConvert.SerializeObject(snap.BusinessRules);
                table.BusinessRules = JsonConvert.DeserializeObject<List<BusinessRulePlan>>(rulesJson) ?? new List<BusinessRulePlan>();
            }
        }

        public static FormLayoutPlan ParseFormLayoutFromRawXml(string formXml)
        {
            if (string.IsNullOrWhiteSpace(formXml)) return null;
            try
            {
                var doc = XDocument.Parse(formXml);
                var layout = new FormLayoutPlan();
                var tabElements = doc.Descendants().Where(e => e.Name.LocalName.Equals("tab", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var tElem in tabElements)
                {
                    string tabName = (string)tElem.Attribute("name") ?? "tab_general";
                    var lblElem = tElem.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("label", StringComparison.OrdinalIgnoreCase));
                    string tabLabel = (lblElem != null && !string.IsNullOrEmpty((string)lblElem.Attribute("description")))
                        ? (string)lblElem.Attribute("description")
                        : tabName;

                    var tabPlan = new FormTabPlan
                    {
                        Name = tabName,
                        DisplayName = tabLabel,
                        Expanded = !string.Equals((string)tElem.Attribute("expanded"), "false", StringComparison.OrdinalIgnoreCase),
                        Visible = !string.Equals((string)tElem.Attribute("visible"), "false", StringComparison.OrdinalIgnoreCase)
                    };

                    var secElements = tElem.Descendants().Where(e => e.Name.LocalName.Equals("section", StringComparison.OrdinalIgnoreCase)).ToList();
                    foreach (var sElem in secElements)
                    {
                        string secName = (string)sElem.Attribute("name") ?? "section_general";
                        var sLblElem = sElem.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("label", StringComparison.OrdinalIgnoreCase));
                        string secLabel = (sLblElem != null && !string.IsNullOrEmpty((string)sLblElem.Attribute("description")))
                            ? (string)sLblElem.Attribute("description")
                            : secName;
                        int cols = 1;
                        int.TryParse((string)sElem.Attribute("columns"), out cols);
                        if (cols < 1) cols = 1;

                        var secPlan = new FormSectionPlan
                        {
                            Name = secName,
                            DisplayName = secLabel,
                            Columns = cols,
                            Visible = !string.Equals((string)sElem.Attribute("visible"), "false", StringComparison.OrdinalIgnoreCase),
                            ShowLabel = !string.Equals((string)sElem.Attribute("showlabel"), "false", StringComparison.OrdinalIgnoreCase)
                        };

                        var rowsContainer = sElem.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("rows", StringComparison.OrdinalIgnoreCase));
                        if (rowsContainer != null)
                        {
                            foreach (var rElem in rowsContainer.Elements().Where(e => e.Name.LocalName.Equals("row", StringComparison.OrdinalIgnoreCase)))
                            {
                                var rowFields = new List<string>();
                                foreach (var cell in rElem.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)))
                                {
                                    var ctrl = cell.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("control", StringComparison.OrdinalIgnoreCase));
                                    if (ctrl != null)
                                    {
                                        string fn = (string)ctrl.Attribute("datafieldname");
                                        if (!string.IsNullOrWhiteSpace(fn))
                                        {
                                            rowFields.Add(fn.ToLowerInvariant().Trim());
                                        }
                                    }
                                }
                                if (rowFields.Count > 0) secPlan.Rows.Add(rowFields);
                            }
                        }
                        tabPlan.Sections.Add(secPlan);
                    }
                    layout.Tabs.Add(tabPlan);
                }
                return layout;
            }
            catch
            {
                return null;
            }
        }

        public static string FormatTableLayoutAndRulesText(TablePlan table)
        {
            if (table == null) return string.Empty;
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("Table: {0} [{1}]", table.DisplayName, table.SchemaName));
            sb.AppendLine(new string('=', 60));

            if (table.FormLayout != null && table.FormLayout.Tabs != null)
            {
                foreach (var tab in table.FormLayout.Tabs)
                {
                    sb.AppendLine(string.Format("\n[TAB] {0} (name=\"{1}\", visible={2})", tab.DisplayName, tab.Name, tab.Visible));
                    if (tab.Sections != null)
                    {
                        foreach (var sec in tab.Sections)
                        {
                            sb.AppendLine(string.Format("  [SECTION] {0} (name=\"{1}\", columns={2}, visible={3})",
                                sec.DisplayName, sec.Name, sec.Columns, sec.Visible));
                            if (sec.Rows != null && sec.Rows.Count > 0)
                            {
                                for (int r = 0; r < sec.Rows.Count; r++)
                                {
                                    sb.AppendLine(string.Format("    Row {0}: [ {1} ]", r + 1, string.Join(" | ", sec.Rows[r])));
                                }
                            }
                            else if (sec.Fields != null && sec.Fields.Count > 0)
                            {
                                sb.AppendLine("    Fields: " + string.Join(", ", sec.Fields));
                            }
                            if (sec.Subgrids != null && sec.Subgrids.Count > 0)
                            {
                                foreach (var sg in sec.Subgrids)
                                {
                                    sb.AppendLine(string.Format("    Subgrid: {0} -> {1} ({2})", sg.Name, sg.TargetEntity, sg.RelationshipName));
                                }
                            }
                        }
                    }
                }
            }

            if (table.ViewColumns != null && table.ViewColumns.Count > 0)
            {
                sb.AppendLine("\n[ACTIVE PUBLIC VIEW COLUMNS]");
                for (int i = 0; i < table.ViewColumns.Count; i++)
                {
                    sb.AppendLine(string.Format("  #{0}: {1}", i + 1, table.ViewColumns[i]));
                }
            }

            var rules = (table.BusinessRules != null && table.BusinessRules.Count > 0)
                ? table.BusinessRules
                : DataverseAtomicArsenal.ExtractBusinessRulesFromScripts(table);
            if (rules != null && rules.Count > 0)
            {
                sb.AppendLine("\n[BUSINESS RULES & PROCESS LOGIC]");
                foreach (var br in rules)
                {
                    sb.AppendLine(string.Format("  • [{0}] {1}: {2}", br.RuleId, br.Name, br.Description));
                }
            }

            if (table.Attributes != null && table.Attributes.Count > 0)
            {
                sb.AppendLine("\n[TABLE ATTRIBUTES / COLUMNS]");
                foreach (var a in table.Attributes.OrderBy(x => x.SchemaName))
                {
                    string opts = (a.ChoiceOptions != null && a.ChoiceOptions.Count > 0)
                        ? (" [" + string.Join(", ", a.ChoiceOptions) + "]")
                        : "";
                    sb.AppendLine(string.Format("  • {0}: \"{1}\" ({2}{3}{4})",
                        a.SchemaName,
                        a.DisplayName,
                        a.DataType,
                        a.IsRequired ? ", Required" : "",
                        opts));
                }
            }

            return sb.ToString();
        }

        public static string FormatXmlPretty(string rawXml)
        {
            if (string.IsNullOrWhiteSpace(rawXml)) return string.Empty;
            try
            {
                return XDocument.Parse(rawXml).ToString();
            }
            catch
            {
                return rawXml;
            }
        }

        /// <summary>
        /// Computes a Git-style line-by-line unified diff between two text snapshots using LCS dynamic programming.
        /// </summary>
        public static List<DiffLine> ComputeLineDiff(string beforeText, string afterText)
        {
            var result = new List<DiffLine>();
            string[] oldLines = (beforeText ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            string[] newLines = (afterText ?? string.Empty).Replace("\r\n", "\n").Split('\n');

            // Guard against huge files for O(N*M) LCS by trimming common prefix/suffix first
            int start = 0;
            while (start < oldLines.Length && start < newLines.Length &&
                   string.Equals(oldLines[start], newLines[start], StringComparison.Ordinal))
            {
                result.Add(new DiffLine
                {
                    Type = DiffLineType.Unchanged,
                    OldLineNumber = start + 1,
                    NewLineNumber = start + 1,
                    Text = oldLines[start]
                });
                start++;
            }

            int oldEnd = oldLines.Length - 1;
            int newEnd = newLines.Length - 1;
            var suffix = new List<DiffLine>();
            while (oldEnd >= start && newEnd >= start &&
                   string.Equals(oldLines[oldEnd], newLines[newEnd], StringComparison.Ordinal))
            {
                suffix.Add(new DiffLine
                {
                    Type = DiffLineType.Unchanged,
                    OldLineNumber = oldEnd + 1,
                    NewLineNumber = newEnd + 1,
                    Text = oldLines[oldEnd]
                });
                oldEnd--;
                newEnd--;
            }
            suffix.Reverse();

            int n = oldEnd - start + 1;
            int m = newEnd - start + 1;

            if (n > 0 || m > 0)
            {
                if (n * m <= 250000) // Standard exact LCS
                {
                    int[,] dp = new int[n + 1, m + 1];
                    for (int i = n - 1; i >= 0; i--)
                    {
                        for (int j = m - 1; j >= 0; j--)
                        {
                            if (string.Equals(oldLines[start + i], newLines[start + j], StringComparison.Ordinal))
                                dp[i, j] = 1 + dp[i + 1, j + 1];
                            else
                                dp[i, j] = Math.Max(dp[i + 1, j], dp[i, j + 1]);
                        }
                    }

                    int x = 0, y = 0;
                    while (x < n && y < m)
                    {
                        if (string.Equals(oldLines[start + x], newLines[start + y], StringComparison.Ordinal))
                        {
                            result.Add(new DiffLine
                            {
                                Type = DiffLineType.Unchanged,
                                OldLineNumber = start + x + 1,
                                NewLineNumber = start + y + 1,
                                Text = oldLines[start + x]
                            });
                            x++;
                            y++;
                        }
                        else if (dp[x + 1, y] >= dp[x, y + 1])
                        {
                            result.Add(new DiffLine
                            {
                                Type = DiffLineType.Removed,
                                OldLineNumber = start + x + 1,
                                NewLineNumber = null,
                                Text = oldLines[start + x]
                            });
                            x++;
                        }
                        else
                        {
                            result.Add(new DiffLine
                            {
                                Type = DiffLineType.Added,
                                OldLineNumber = null,
                                NewLineNumber = start + y + 1,
                                Text = newLines[start + y]
                            });
                            y++;
                        }
                    }
                    while (x < n)
                    {
                        result.Add(new DiffLine
                        {
                            Type = DiffLineType.Removed,
                            OldLineNumber = start + x + 1,
                            NewLineNumber = null,
                            Text = oldLines[start + x]
                        });
                        x++;
                    }
                    while (y < m)
                    {
                        result.Add(new DiffLine
                        {
                            Type = DiffLineType.Added,
                            OldLineNumber = null,
                            NewLineNumber = start + y + 1,
                            Text = newLines[start + y]
                        });
                        y++;
                    }
                }
                else
                {
                    for (int i = 0; i < n; i++)
                    {
                        result.Add(new DiffLine
                        {
                            Type = DiffLineType.Removed,
                            OldLineNumber = start + i + 1,
                            Text = oldLines[start + i]
                        });
                    }
                    for (int j = 0; j < m; j++)
                    {
                        result.Add(new DiffLine
                        {
                            Type = DiffLineType.Added,
                            NewLineNumber = start + j + 1,
                            Text = newLines[start + j]
                        });
                    }
                }
            }

            result.AddRange(suffix);
            return result;
        }
    }
}
