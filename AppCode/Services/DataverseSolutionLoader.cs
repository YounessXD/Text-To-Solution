using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Services.Modification;

namespace DataverseAI.TextToSolution.AppCode.Services
{
    public class DataverseSolutionLoader
    {
        private readonly IOrganizationService _service;
        private readonly Action<string, LogLevel> _logAction;
        private readonly Action<int, string> _progressAction;

        public DataverseSolutionLoader(
            IOrganizationService service,
            Action<string, LogLevel> logAction,
            Action<int, string> progressAction = null)
        {
            _service = service;
            _logAction = logAction;
            _progressAction = progressAction;
        }

        private void Log(string message, LogLevel level)
        {
            if (_logAction != null) _logAction(message, level);
        }

        private void Progress(int percentage, string message)
        {
            if (_progressAction != null) _progressAction(percentage, message);
        }

        /// <summary>
        /// Retrieves all visible unmanaged solutions from the connected Dataverse environment.
        /// </summary>
        public List<SolutionSummary> GetUnmanagedSolutions()
        {
            var solutions = new List<SolutionSummary>();
            if (_service == null) return solutions;

            try
            {
                var q = new QueryExpression("solution")
                {
                    ColumnSet = new ColumnSet("solutionid", "uniquename", "friendlyname", "version", "description", "publisherid", "ismanaged", "isvisible"),
                    Criteria = new FilterExpression
                    {
                        FilterOperator = LogicalOperator.And,
                        Conditions =
                        {
                            new ConditionExpression("ismanaged", ConditionOperator.Equal, false),
                            new ConditionExpression("isvisible", ConditionOperator.Equal, true)
                        }
                    },
                    Orders =
                    {
                        new OrderExpression("friendlyname", OrderType.Ascending)
                    }
                };

                var results = _service.RetrieveMultiple(q);
                var publisherIds = new HashSet<Guid>();

                foreach (var entity in results.Entities)
                {
                    string uniqueName = entity.GetAttributeValue<string>("uniquename") ?? string.Empty;
                    if (string.Equals(uniqueName, "Default", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(uniqueName, "Basic", StringComparison.OrdinalIgnoreCase))
                    {
                        continue; // Skip default system containers
                    }

                    var summary = new SolutionSummary
                    {
                        SolutionId = entity.Id,
                        UniqueName = uniqueName,
                        FriendlyName = entity.GetAttributeValue<string>("friendlyname") ?? uniqueName,
                        Version = entity.GetAttributeValue<string>("version") ?? "1.0.0.0",
                        Description = entity.GetAttributeValue<string>("description") ?? string.Empty
                    };

                    var pubRef = entity.GetAttributeValue<EntityReference>("publisherid");
                    if (pubRef != null)
                    {
                        summary.PublisherName = pubRef.Name;
                        publisherIds.Add(pubRef.Id);
                    }

                    solutions.Add(summary);
                }

                // Batch retrieve publisher prefixes
                if (publisherIds.Count > 0)
                {
                    var pubQ = new QueryExpression("publisher")
                    {
                        ColumnSet = new ColumnSet("publisherid", "uniquename", "friendlyname", "customizationprefix")
                    };
                    pubQ.Criteria.AddCondition("publisherid", ConditionOperator.In, publisherIds.Cast<object>().ToArray());

                    var pubResults = _service.RetrieveMultiple(pubQ);
                    var pubMap = new Dictionary<Guid, Entity>();
                    foreach (var p in pubResults.Entities) pubMap[p.Id] = p;

                    foreach (var sol in solutions)
                    {
                        foreach (var entity in results.Entities)
                        {
                            if (entity.Id == sol.SolutionId)
                            {
                                var pRef = entity.GetAttributeValue<EntityReference>("publisherid");
                                if (pRef != null && pubMap.ContainsKey(pRef.Id))
                                {
                                    var pub = pubMap[pRef.Id];
                                    sol.PublisherPrefix = pub.GetAttributeValue<string>("customizationprefix") ?? "ai";
                                    sol.PublisherName = pub.GetAttributeValue<string>("friendlyname") ?? sol.PublisherName;
                                }
                                break;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Error querying unmanaged solutions: " + ex.Message, LogLevel.Error);
            }

            return solutions;
        }

        /// <summary>
        /// Reverse-engineers a complete live unmanaged solution from Dataverse into a SolutionPlan model.
        /// </summary>
        public SolutionPlan LoadSolution(string solutionUniqueName)
        {
            if (string.IsNullOrWhiteSpace(solutionUniqueName))
                throw new ArgumentNullException("solutionUniqueName");

            Progress(5, string.Format("Querying solution '{0}'...", solutionUniqueName));
            Log(string.Format("Starting reverse-engineering of live solution '{0}'...", solutionUniqueName), LogLevel.Info);

            // 1. Retrieve solution record
            var solQ = new QueryExpression("solution")
            {
                ColumnSet = new ColumnSet("solutionid", "uniquename", "friendlyname", "version", "description", "publisherid"),
                Criteria = new FilterExpression
                {
                    Conditions = { new ConditionExpression("uniquename", ConditionOperator.Equal, solutionUniqueName) }
                }
            };

            var solResults = _service.RetrieveMultiple(solQ);
            if (solResults.Entities.Count == 0)
            {
                throw new InvalidOperationException(string.Format("Solution '{0}' was not found in Dataverse.", solutionUniqueName));
            }

            var solEntity = solResults.Entities[0];
            var plan = new SolutionPlan();
            plan.Solution.UniqueName = solEntity.GetAttributeValue<string>("uniquename");
            plan.Solution.DisplayName = solEntity.GetAttributeValue<string>("friendlyname") ?? plan.Solution.UniqueName;
            plan.Solution.Version = solEntity.GetAttributeValue<string>("version") ?? "1.0.0.0";
            plan.Solution.Description = solEntity.GetAttributeValue<string>("description") ?? string.Empty;

            // Retrieve publisher
            var pubRef = solEntity.GetAttributeValue<EntityReference>("publisherid");
            if (pubRef != null)
            {
                try
                {
                    var pub = _service.Retrieve("publisher", pubRef.Id, new ColumnSet("customizationprefix", "friendlyname"));
                    plan.Solution.PublisherPrefix = pub.GetAttributeValue<string>("customizationprefix") ?? "ai";
                    plan.Solution.PublisherName = pub.GetAttributeValue<string>("friendlyname") ?? pubRef.Name;
                }
                catch
                {
                    plan.Solution.PublisherPrefix = "ai";
                }
            }

            string pfx = (plan.Solution.PublisherPrefix ?? "ai").ToLowerInvariant();

            // 2. Query solution components
            Progress(15, "Reading solution components...");
            var compQ = new QueryExpression("solutioncomponent")
            {
                ColumnSet = new ColumnSet("componenttype", "objectid"),
                Criteria = new FilterExpression
                {
                    Conditions =
                    {
                        new ConditionExpression("solutionid", ConditionOperator.Equal, solEntity.Id)
                    }
                }
            };

            var compResults = _service.RetrieveMultiple(compQ);
            var entityComponentIds = new HashSet<Guid>();
            var webResourceComponentIds = new HashSet<Guid>();

            foreach (var comp in compResults.Entities)
            {
                int type = GetOptionSetValue(comp, "componenttype");
                Guid objId = GetGuidValue(comp, "objectid");

                if (objId == Guid.Empty) continue;

                if (type == 1) // 1 = Entity
                {
                    entityComponentIds.Add(objId);
                }
                else if (type == 61) // 61 = WebResource
                {
                    webResourceComponentIds.Add(objId);
                }
            }

            Log(string.Format("Found {0} table(s) and {1} web resource(s) in solution components.",
                entityComponentIds.Count, webResourceComponentIds.Count), LogLevel.Info);

            // 3. Pre-load Web Resources (JavaScript files)
            Progress(25, "Loading JavaScript web resources...");
            var webResourcesMap = new Dictionary<string, ClientScriptPlan>(StringComparer.OrdinalIgnoreCase);

            var wrQ = new QueryExpression("webresource")
            {
                ColumnSet = new ColumnSet("webresourceid", "name", "displayname", "description", "content", "webresourcetype")
            };
            wrQ.Criteria.AddCondition("webresourcetype", ConditionOperator.Equal, 3); // 3 = JavaScript

            if (webResourceComponentIds.Count > 0)
            {
                wrQ.Criteria.AddCondition("webresourceid", ConditionOperator.In, webResourceComponentIds.Cast<object>().ToArray());
            }
            else if (!string.IsNullOrEmpty(pfx))
            {
                wrQ.Criteria.AddCondition("name", ConditionOperator.BeginsWith, pfx + "_");
            }

            try
            {
                var wrResults = _service.RetrieveMultiple(wrQ);
                foreach (var wr in wrResults.Entities)
                {
                    string wrName = wr.GetAttributeValue<string>("name") ?? string.Empty;
                    string base64Content = wr.GetAttributeValue<string>("content");
                    string jsCode = string.Empty;

                    if (!string.IsNullOrEmpty(base64Content))
                    {
                        try
                        {
                            byte[] bytes = Convert.FromBase64String(base64Content);
                            jsCode = Encoding.UTF8.GetString(bytes);
                        }
                        catch
                        {
                            jsCode = string.Empty;
                        }
                    }

                    var scriptPlan = new ClientScriptPlan
                    {
                        ScriptName = wrName,
                        DisplayName = wr.GetAttributeValue<string>("displayname") ?? wrName,
                        Description = wr.GetAttributeValue<string>("description") ?? string.Empty,
                        JavaScriptCode = jsCode,
                        BaselineJavaScriptCode = jsCode,
                        Action = ComponentAction.Unchanged
                    };

                    webResourcesMap[wrName] = scriptPlan;
                }
            }
            catch (Exception ex)
            {
                Log("Notice reading solution web resources: " + ex.Message, LogLevel.Warning);
            }

            // 4. Retrieve Entities
            int totalEntities = entityComponentIds.Count;
            int entityIndex = 0;

            foreach (var entityMetadataId in entityComponentIds)
            {
                entityIndex++;
                int pct = 30 + (int)((entityIndex / (double)Math.Max(1, totalEntities)) * 60);
                Progress(pct, string.Format("Reverse-engineering table {0}/{1}...", entityIndex, totalEntities));

                try
                {
                    var req = new RetrieveEntityRequest
                    {
                        MetadataId = entityMetadataId,
                        EntityFilters = EntityFilters.Entity | EntityFilters.Attributes | EntityFilters.Relationships,
                        RetrieveAsIfPublished = true
                    };

                    var resp = (RetrieveEntityResponse)_service.Execute(req);
                    if (resp == null || resp.EntityMetadata == null) continue;

                    var meta = resp.EntityMetadata;
                    var table = ReverseEngineerTable(meta, pfx, webResourcesMap);
                    plan.Tables.Add(table);
                }
                catch (Exception ex)
                {
                    Log(string.Format("Notice loading table (MetadataId {0}): {1}", entityMetadataId, ex.Message), LogLevel.Warning);
                }
            }

            Progress(95, "Finalizing loaded solution schema...");
            plan.Summary = string.Format("Successfully loaded solution '{0}' ({1} tables, {2} JavaScript scripts).",
                plan.Solution.DisplayName, plan.Tables.Count, webResourcesMap.Count);

            Log(plan.Summary, LogLevel.Success);
            Progress(100, "Solution loaded.");

            return plan;
        }

        private TablePlan ReverseEngineerTable(
            EntityMetadata meta, 
            string pfx, 
            Dictionary<string, ClientScriptPlan> webResourcesMap)
        {
            string entityLogicalName = meta.LogicalName.ToLowerInvariant();
            var table = new TablePlan
            {
                SchemaName = entityLogicalName,
                DisplayName = GetLabel(meta.DisplayName, meta.LogicalName),
                PluralName = GetLabel(meta.DisplayCollectionName, meta.LogicalName + "s"),
                Description = GetLabel(meta.Description, string.Empty),
                PrimaryAttributeName = meta.PrimaryNameAttribute ?? (entityLogicalName + "name"),
                Action = ComponentAction.Unchanged,
                IsSelected = true
            };

            string primaryKey = meta.PrimaryIdAttribute ?? (entityLogicalName + "id");

            // 1. Attributes
            if (meta.Attributes != null)
            {
                foreach (var attr in meta.Attributes)
                {
                    if (attr == null || string.IsNullOrWhiteSpace(attr.LogicalName)) continue;
                    string colName = attr.LogicalName.ToLowerInvariant().Trim();

                    // Skip virtual child attributes
                    if (attr.AttributeOf != null) continue;

                    // Skip primary key GUID attribute (we keep primary name attribute and custom business attributes)
                    if (!string.IsNullOrEmpty(primaryKey) && string.Equals(colName, primaryKey.ToLowerInvariant().Trim(), StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Skip currency base calculation attributes (*_base)
                    if (colName.EndsWith("_base", StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Skip internal system/audit/state/currency metadata attributes not belonging to customizable solution fields
                    if (colName == "createdon" || colName == "createdby" || colName == "createdonbehalfby" ||
                        colName == "modifiedon" || colName == "modifiedby" || colName == "modifiedonbehalfby" ||
                        colName == "transactioncurrencyid" || colName == "exchangerate" ||
                        colName == "statecode" || colName == "statuscode" ||
                        colName == "ownerid" || colName == "owningbusinessunit" || colName == "owninguser" || colName == "owningteam" ||
                        colName == "versionnumber" || colName == "importsequencenumber" || colName == "overriddencreatedon" ||
                        colName == "timezoneruleversionnumber" || colName == "utcconversiontimezonecode" ||
                        colName == "organizationid" || colName == "processid" || colName == "stageid" || colName == "traversedpath")
                        continue;

                    var attrPlan = new AttributePlan
                    {
                        SchemaName = colName,
                        DisplayName = GetLabel(attr.DisplayName, colName),
                        Description = GetLabel(attr.Description, string.Empty),
                        DataType = MapAttributeType(attr),
                        IsRequired = (attr.RequiredLevel != null && attr.RequiredLevel.Value == AttributeRequiredLevel.ApplicationRequired),
                        Action = ComponentAction.Unchanged,
                        IsSelected = true
                    };

                    if (attr is StringAttributeMetadata)
                    {
                        attrPlan.MaxLength = ((StringAttributeMetadata)attr).MaxLength;
                    }

                    if (attr is EnumAttributeMetadata)
                    {
                        var enumMeta = (EnumAttributeMetadata)attr;
                        if (enumMeta.OptionSet != null && enumMeta.OptionSet.Options != null)
                        {
                            foreach (var opt in enumMeta.OptionSet.Options)
                            {
                                string optLabel = GetLabel(opt.Label, opt.Value.HasValue ? opt.Value.Value.ToString() : string.Empty);
                                if (!string.IsNullOrEmpty(optLabel))
                                {
                                    attrPlan.ChoiceOptions.Add(optLabel);
                                }
                            }
                        }
                    }

                    if (attr is LookupAttributeMetadata)
                    {
                        var lookupMeta = (LookupAttributeMetadata)attr;
                        if (lookupMeta.Targets != null && lookupMeta.Targets.Length > 0)
                        {
                            attrPlan.LookupTargetTable = lookupMeta.Targets[0];
                        }
                    }

                    table.Attributes.Add(attrPlan);
                }
            }

            // 2. ManyToOne Relationships
            if (meta.ManyToOneRelationships != null)
            {
                foreach (var rel in meta.ManyToOneRelationships)
                {
                    if (rel == null || string.IsNullOrWhiteSpace(rel.SchemaName)) continue;

                    bool isCustomRel = rel.IsCustomRelationship.HasValue && rel.IsCustomRelationship.Value;
                    bool startsWithPrefix = !string.IsNullOrEmpty(pfx) && rel.SchemaName.ToLowerInvariant().StartsWith(pfx + "_");

                    if (isCustomRel || startsWithPrefix)
                    {
                        var relPlan = new RelationshipPlan
                        {
                            RelationshipType = "ManyToOne",
                            ParentTable = rel.ReferencedEntity,
                            ChildTable = rel.ReferencingEntity,
                            LookupAttributeSchemaName = rel.ReferencingAttribute,
                            LookupAttributeDisplayName = rel.ReferencingAttribute,
                            Description = rel.SchemaName,
                            Action = ComponentAction.Unchanged,
                            IsSelected = true
                        };

                        table.Relationships.Add(relPlan);
                    }
                }
            }

            // 3. Main Form XML & Client Scripts
            QueryAndParseMainForm(table, webResourcesMap);

            // 4. SavedQuery Public Views (List View Columns)
            QueryAndParseViews(table);

            // 5. Active Business Rules & Process Flows
            QueryAndParseBusinessRules(table);

            return table;
        }

        public void RefreshMainForm(TablePlan table)
        {
            if (table == null) return;
            QueryAndParseMainForm(table, null);
            QueryAndParseViews(table);
            QueryAndParseBusinessRules(table);
        }

        private void QueryAndParseMainForm(
            TablePlan table, 
            Dictionary<string, ClientScriptPlan> webResourcesMap)
        {
            try
            {
                var formQ = new QueryExpression("systemform")
                {
                    ColumnSet = new ColumnSet("formid", "name", "formxml", "type", "versionnumber"),
                    Criteria = new FilterExpression
                    {
                        Conditions =
                        {
                            new ConditionExpression("objecttypecode", ConditionOperator.Equal, table.SchemaName)
                        }
                    }
                };

                var formResults = _service.RetrieveMultiple(formQ);
                if (formResults.Entities.Count == 0) return;

                // Prefer main form (type == 2)
                Entity form = null;
                foreach (var f in formResults.Entities)
                {
                    if (GetOptionSetValue(f, "type") == 2)
                    {
                        form = f;
                        break;
                    }
                }
                if (form == null) form = formResults.Entities[0];

                string formXml = form.GetAttributeValue<string>("formxml");
                if (string.IsNullOrWhiteSpace(formXml)) return;

                table.BaselineFormXml = formXml;
                table.BaselineFormVersion = form.Contains("versionnumber") ? (long?)form.GetAttributeValue<long>("versionnumber") : null;

                var doc = XDocument.Parse(formXml);
                var formLayout = new FormLayoutPlan();

                // Parse Tabs and Sections
                var tabElements = doc.Descendants().Where(e => e.Name.LocalName.Equals("tab", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var tElem in tabElements)
                {
                    string tabName = (string)tElem.Attribute("name") ?? "tab_general";
                    string tabLabel = GetElementLabelDescription(tElem, tabName);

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
                        string secLabel = GetElementLabelDescription(sElem, secName);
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

                        // Extract rows, cells, and controls preserving exact row structure
                        var rowsContainer = sElem.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("rows", StringComparison.OrdinalIgnoreCase));
                        if (rowsContainer != null)
                        {
                            var rowElements = rowsContainer.Elements().Where(e => e.Name.LocalName.Equals("row", StringComparison.OrdinalIgnoreCase)).ToList();
                            foreach (var rElem in rowElements)
                            {
                                var rowFields = new List<string>();
                                var cellElements = rElem.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)).ToList();
                                foreach (var cell in cellElements)
                                {
                                    var ctrl = cell.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("control", StringComparison.OrdinalIgnoreCase));
                                    if (ctrl != null)
                                    {
                                        string fieldName = (string)ctrl.Attribute("datafieldname");
                                        string ctrlId = (string)ctrl.Attribute("id");
                                        string classId = (string)ctrl.Attribute("classid");

                                        if (!string.IsNullOrEmpty(fieldName))
                                        {
                                            string fnLower = fieldName.ToLowerInvariant().Trim();
                                            if (!rowFields.Contains(fnLower))
                                            {
                                                rowFields.Add(fnLower);
                                            }
                                        }
                                        else if (!string.IsNullOrEmpty(classId) && 
                                                 (classId.IndexOf("E7A81278", StringComparison.OrdinalIgnoreCase) >= 0 || 
                                                  string.Equals((string)ctrl.Attribute("indicationfirst"), "subgrid", StringComparison.OrdinalIgnoreCase)))
                                        {
                                            var subgridPlan = new SubgridPlan
                                            {
                                                Name = ctrlId ?? "subgrid",
                                                Label = GetElementLabelDescription(cell, ctrlId ?? "Subgrid")
                                            };

                                            var paramElem = ctrl.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("parameters", StringComparison.OrdinalIgnoreCase));
                                            if (paramElem != null)
                                            {
                                                var tgtElem = paramElem.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("TargetEntityType", StringComparison.OrdinalIgnoreCase));
                                                if (tgtElem != null) subgridPlan.TargetEntity = tgtElem.Value;

                                                var relElem = paramElem.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("RelationshipName", StringComparison.OrdinalIgnoreCase));
                                                if (relElem != null) subgridPlan.RelationshipName = relElem.Value;

                                                var viewElem = paramElem.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("ViewId", StringComparison.OrdinalIgnoreCase));
                                                if (viewElem != null) subgridPlan.DefaultViewId = viewElem.Value;
                                            }

                                            secPlan.Subgrids.Add(subgridPlan);
                                        }
                                    }
                                }
                                if (rowFields.Count > 0)
                                {
                                    secPlan.Rows.Add(rowFields);
                                }
                            }
                        }
                        else
                        {
                            // Fallback if section has no <rows> container
                            var ctrlElements = sElem.Descendants().Where(e => e.Name.LocalName.Equals("control", StringComparison.OrdinalIgnoreCase)).ToList();
                            foreach (var cElem in ctrlElements)
                            {
                                string fieldName = (string)cElem.Attribute("datafieldname");
                                if (!string.IsNullOrEmpty(fieldName))
                                {
                                    secPlan.Fields.Add(fieldName.ToLowerInvariant());
                                }
                            }
                        }

                        tabPlan.Sections.Add(secPlan);
                    }

                    formLayout.Tabs.Add(tabPlan);
                }

                table.FormLayout = formLayout;

                // Parse Events & Form Libraries
                var linkedLibraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var libElements = doc.Descendants().Where(e => e.Name.LocalName.Equals("Library", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var lElem in libElements)
                {
                    string libName = (string)lElem.Attribute("name");
                    if (!string.IsNullOrEmpty(libName)) linkedLibraries.Add(libName);
                }

                var eventElements = doc.Descendants().Where(e => e.Name.LocalName.Equals("event", StringComparison.OrdinalIgnoreCase)).ToList();
                var eventHandlers = new List<ScriptEventHandlerPlan>();

                foreach (var evElem in eventElements)
                {
                    string evName = (string)evElem.Attribute("name");
                    string fieldTarget = (string)evElem.Attribute("attribute");

                    var hElements = evElem.Descendants().Where(e => e.Name.LocalName.Equals("Handler", StringComparison.OrdinalIgnoreCase)).ToList();
                    foreach (var hElem in hElements)
                    {
                        string fn = (string)hElem.Attribute("functionName");
                        string lib = (string)hElem.Attribute("libraryName");
                        bool passContext = string.Equals((string)hElem.Attribute("passExecutionContext"), "true", StringComparison.OrdinalIgnoreCase);

                        if (!string.IsNullOrWhiteSpace(lib)) linkedLibraries.Add(lib.Trim());

                        if (!string.IsNullOrEmpty(fn))
                        {
                            eventHandlers.Add(new ScriptEventHandlerPlan
                            {
                                EventType = evName,
                                FunctionName = fn,
                                FieldTarget = fieldTarget ?? string.Empty,
                                PassExecutionContext = passContext,
                                Description = "Wired to " + (lib ?? "Script")
                            });
                        }
                    }
                }

                // Clear stale scripts if no libraries are linked during RefreshMainForm
                if (webResourcesMap == null && linkedLibraries.Count == 0)
                {
                    table.ClientScripts = new List<ClientScriptPlan>();
                }

                // Associate scripts with table (fetch live if webResourcesMap was not pre-loaded, e.g. during RefreshMainForm)
                if (webResourcesMap == null && linkedLibraries.Count > 0 && _service != null)
                {
                    webResourcesMap = new Dictionary<string, ClientScriptPlan>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        var wrQ = new QueryExpression("webresource")
                        {
                            ColumnSet = new ColumnSet("webresourceid", "name", "displayname", "description", "content", "webresourcetype")
                        };
                        wrQ.Criteria.AddCondition("name", ConditionOperator.In, linkedLibraries.Cast<object>().ToArray());
                        var wrRes = _service.RetrieveMultiple(wrQ);
                        foreach (var wr in wrRes.Entities)
                        {
                            string wrName = wr.GetAttributeValue<string>("name") ?? string.Empty;
                            string b64 = wr.GetAttributeValue<string>("content");
                            string js = string.Empty;
                            if (!string.IsNullOrEmpty(b64))
                            {
                                try { js = Encoding.UTF8.GetString(Convert.FromBase64String(b64)); } catch { }
                            }
                            webResourcesMap[wrName] = new ClientScriptPlan
                            {
                                ScriptName = wrName,
                                DisplayName = wr.GetAttributeValue<string>("displayname") ?? wrName,
                                Description = wr.GetAttributeValue<string>("description") ?? string.Empty,
                                JavaScriptCode = js,
                                BaselineJavaScriptCode = js,
                                Action = ComponentAction.Unchanged
                            };
                        }
                    }
                    catch { }
                }

                if (webResourcesMap != null)
                {
                    table.ClientScripts = new List<ClientScriptPlan>();
                    foreach (var libName in linkedLibraries)
                    {
                        if (webResourcesMap.ContainsKey(libName))
                        {
                            var matchedScript = webResourcesMap[libName];
                            var copy = new ClientScriptPlan
                            {
                                ScriptName = matchedScript.ScriptName,
                                DisplayName = matchedScript.DisplayName,
                                Description = matchedScript.Description,
                                TargetTable = table.SchemaName,
                                JavaScriptCode = matchedScript.JavaScriptCode,
                                BaselineJavaScriptCode = matchedScript.BaselineJavaScriptCode ?? matchedScript.JavaScriptCode,
                                Action = ComponentAction.Unchanged
                            };

                            copy.EventHandlers.AddRange(eventHandlers);
                            table.ClientScripts.Add(copy);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice parsing form XML for table '{0}': {1}", table.DisplayName, ex.Message), LogLevel.Warning);
            }
        }

        private void QueryAndParseBusinessRules(TablePlan table)
        {
            if (table == null) return;
            try
            {
                var rules = DataverseAtomicArsenal.ExtractBusinessRulesFromScripts(table);

                if (_service != null && !string.IsNullOrWhiteSpace(table.SchemaName))
                {
                    try
                    {
                        var wfQ = new QueryExpression("workflow")
                        {
                            ColumnSet = new ColumnSet("workflowid", "name", "description", "xaml", "category", "statecode", "primaryentity")
                        };
                        wfQ.Criteria.AddCondition("primaryentity", ConditionOperator.Equal, table.SchemaName.ToLowerInvariant().Trim());
                        wfQ.Criteria.AddCondition("type", ConditionOperator.Equal, 1); // 1 = Definition
                        var catFilter = new FilterExpression(LogicalOperator.Or);
                        catFilter.AddCondition("category", ConditionOperator.Equal, 2); // 2 = Business Rule (PBL)
                        catFilter.AddCondition("category", ConditionOperator.Equal, 4); // 4 = Business Process Flow
                        wfQ.Criteria.AddFilter(catFilter);

                        EntityCollection wfResults = null;
                        try
                        {
                            var wfQFull = new QueryExpression("workflow")
                            {
                                ColumnSet = new ColumnSet("workflowid", "name", "description", "xaml", "clientdata", "uidata", "category", "statecode", "statuscode", "scope", "mode", "businessprocesstype", "rendererobjecttypecode", "primaryentity")
                            };
                            wfQFull.Criteria = wfQ.Criteria;
                            wfResults = _service.RetrieveMultiple(wfQFull);
                        }
                        catch
                        {
                            wfResults = _service.RetrieveMultiple(wfQ);
                        }

                        var diagEntries = new List<object>();
                        foreach (var wf in wfResults.Entities)
                        {
                            string wfName = wf.GetAttributeValue<string>("name") ?? "Business Rule";
                            string wfDesc = wf.GetAttributeValue<string>("description") ?? "";
                            string wfXaml = wf.GetAttributeValue<string>("xaml") ?? "";
                            int cat = GetOptionSetValue(wf, "category");

                            if (cat == 2)
                            {
                                try
                                {
                                    var ptList = new List<object>();
                                    var ptQ = new QueryExpression("processtrigger")
                                    {
                                        ColumnSet = new ColumnSet(true)
                                    };
                                    ptQ.Criteria.AddCondition("processid", ConditionOperator.Equal, wf.Id);
                                    foreach (var pt in _service.RetrieveMultiple(ptQ).Entities)
                                    {
                                        var fRef = pt.GetAttributeValue<EntityReference>("formid");
                                        var pSc = pt.GetAttributeValue<OptionSetValue>("scope");
                                        var cType = pt.GetAttributeValue<OptionSetValue>("controltype");
                                        ptList.Add(new
                                        {
                                            Id = pt.Id,
                                            Event = pt.GetAttributeValue<string>("event"),
                                            ControlName = pt.GetAttributeValue<string>("controlname"),
                                            ControlType = cType != null ? (int?)cType.Value : null,
                                            Scope = pSc != null ? (int?)pSc.Value : null,
                                            FormId = fRef != null ? (Guid?)fRef.Id : null,
                                            PrimaryEntityTypeCode = pt.GetAttributeValue<string>("primaryentitytypecode"),
                                            MethodId = pt.Contains("methodid") ? pt["methodid"] : null
                                        });
                                    }
                                    diagEntries.Add(new
                                    {
                                        WorkflowId = wf.Id,
                                        Name = wfName,
                                        Description = wfDesc,
                                        Category = cat,
                                        StateCode = GetOptionSetValue(wf, "statecode"),
                                        StatusCode = GetOptionSetValue(wf, "statuscode"),
                                        Scope = GetOptionSetValue(wf, "scope"),
                                        Mode = GetOptionSetValue(wf, "mode"),
                                        BusinessProcessType = GetOptionSetValue(wf, "businessprocesstype"),
                                        RendererObjectTypeCode = wf.GetAttributeValue<string>("rendererobjecttypecode"),
                                        ClientData = wf.GetAttributeValue<string>("clientdata"),
                                        UiData = wf.GetAttributeValue<string>("uidata"),
                                        Xaml = wfXaml,
                                        ProcessTriggers = ptList
                                    });
                                }
                                catch { }
                            }

                            var parsedWfRule = DataverseAtomicArsenal.ParseBusinessRuleFromWorkflowEntity(
                                table, wfName, wfDesc, wfXaml, wf.Id, cat);

                            var existingMatch = rules.FirstOrDefault(r =>
                                string.Equals(r.Name, wfName, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(r.RuleId, parsedWfRule.RuleId, StringComparison.OrdinalIgnoreCase));

                            if (existingMatch != null)
                            {
                                existingMatch.IsNativeWorkflow = true;
                                existingMatch.WorkflowId = wf.Id;
                                if (!string.IsNullOrWhiteSpace(wfXaml))
                                {
                                    existingMatch.RawXaml = wfXaml;
                                }
                            }
                            else
                            {
                                rules.Add(parsedWfRule);
                            }
                        }

                        if (diagEntries.Count > 0)
                        {
                            try
                            {
                                string diagPath = System.IO.Path.Combine(
                                    SolutionHistoryService.GetHistoryRootDirectory(),
                                    "br_diagnostics_" + table.SchemaName.ToLowerInvariant().Trim() + ".json");
                                System.IO.File.WriteAllText(
                                    diagPath,
                                    Newtonsoft.Json.JsonConvert.SerializeObject(diagEntries, Newtonsoft.Json.Formatting.Indented));
                            }
                            catch { }
                        }
                    }
                    catch { }
                }

                table.BusinessRules = rules;
            }
            catch { }
        }

        private void QueryAndParseViews(TablePlan table)
        {
            if (table == null || string.IsNullOrWhiteSpace(table.SchemaName)) return;

            try
            {
                var q = new QueryExpression("savedquery")
                {
                    ColumnSet = new ColumnSet("savedqueryid", "name", "querytype", "isdefault", "layoutxml", "returnedtypecode")
                };
                q.Criteria.AddCondition("returnedtypecode", ConditionOperator.Equal, table.SchemaName.ToLowerInvariant().Trim());
                q.Criteria.AddCondition("statecode", ConditionOperator.Equal, 0); // Active views only
                q.Criteria.AddCondition("querytype", ConditionOperator.Equal, 0); // Main public grid views
                q.AddOrder("isdefault", OrderType.Descending);

                var viewResults = _service.RetrieveMultiple(q);
                if (viewResults.Entities.Count == 0) return;

                // Pick default public view, or first active public view
                Entity primaryView = viewResults.Entities[0];
                string layoutXml = primaryView.GetAttributeValue<string>("layoutxml");
                if (string.IsNullOrWhiteSpace(layoutXml)) return;

                var doc = XDocument.Parse(layoutXml);
                var rowElem = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("row", StringComparison.OrdinalIgnoreCase));
                if (rowElem == null) return;

                string primaryKey = (table.SchemaName + "id").ToLowerInvariant();
                string primaryName = (!string.IsNullOrEmpty(table.PrimaryAttributeName) ? table.PrimaryAttributeName : (table.SchemaName + "name")).ToLowerInvariant();

                var cols = new List<string>();
                var cellElements = rowElem.Elements().Where(e => e.Name.LocalName.Equals("cell", StringComparison.OrdinalIgnoreCase)).ToList();

                foreach (var cell in cellElements)
                {
                    string colName = (string)cell.Attribute("name");
                    if (string.IsNullOrWhiteSpace(colName)) continue;
                    colName = colName.ToLowerInvariant().Trim();

                    // Skip the primary key GUID and audit createdon column so ViewColumns focuses on visible business columns
                    if (colName == primaryKey || colName == "createdon") continue;

                    if (!cols.Contains(colName))
                    {
                        cols.Add(colName);
                    }
                }

                if (cols.Count > 0)
                {
                    table.ViewColumns = cols;
                    Log(string.Format("Loaded {0} list view column(s) for '{1}': [{2}].", 
                        cols.Count, table.DisplayName, string.Join(", ", cols.ToArray())), LogLevel.Info);
                }
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice reading views for table '{0}': {1}", table.DisplayName, ex.Message), LogLevel.Warning);
            }
        }

        private static string GetElementLabelDescription(XElement elem, string fallback)
        {
            if (elem == null) return fallback;
            var labelElem = elem.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("label", StringComparison.OrdinalIgnoreCase));
            if (labelElem != null)
            {
                string desc = (string)labelElem.Attribute("description");
                if (!string.IsNullOrEmpty(desc)) return desc;
            }
            return fallback;
        }

        private static string GetLabel(Label label, string fallback)
        {
            if (label != null && label.UserLocalizedLabel != null && !string.IsNullOrEmpty(label.UserLocalizedLabel.Label))
            {
                return label.UserLocalizedLabel.Label;
            }
            return fallback;
        }

        private static string MapAttributeType(AttributeMetadata attr)
        {
            if (attr == null || !attr.AttributeType.HasValue) return "Text";

            switch (attr.AttributeType.Value)
            {
                case AttributeTypeCode.Picklist:
                case AttributeTypeCode.State:
                case AttributeTypeCode.Status:
                    return "Choice";

                case AttributeTypeCode.Lookup:
                case AttributeTypeCode.Customer:
                case AttributeTypeCode.Owner:
                    return "Lookup";

                case AttributeTypeCode.Money:
                    return "Money";

                case AttributeTypeCode.Integer:
                case AttributeTypeCode.BigInt:
                    return "WholeNumber";

                case AttributeTypeCode.Decimal:
                case AttributeTypeCode.Double:
                    return "Decimal";

                case AttributeTypeCode.DateTime:
                    return "DateTime";

                case AttributeTypeCode.Boolean:
                    return "Boolean";

                case AttributeTypeCode.Memo:
                    return "MultilineText";

                case AttributeTypeCode.String:
                default:
                    return "Text";
            }
        }

        private static int GetOptionSetValue(Entity entity, string attributeName)
        {
            if (entity == null || !entity.Contains(attributeName) || entity[attributeName] == null)
                return 0;

            object val = entity[attributeName];
            if (val is OptionSetValue)
                return ((OptionSetValue)val).Value;
            if (val is int)
                return (int)val;

            int res;
            if (int.TryParse(val.ToString(), out res))
                return res;

            return 0;
        }

        private static Guid GetGuidValue(Entity entity, string attributeName)
        {
            if (entity == null || !entity.Contains(attributeName) || entity[attributeName] == null)
                return Guid.Empty;

            object val = entity[attributeName];
            if (val is Guid)
                return (Guid)val;
            if (val is EntityReference)
                return ((EntityReference)val).Id;

            Guid g;
            if (Guid.TryParse(val.ToString(), out g))
                return g;

            return Guid.Empty;
        }
    }
}
