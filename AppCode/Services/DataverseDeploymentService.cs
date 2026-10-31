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
using DataverseAI.TextToSolution.AppCode.Models;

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
                int pct = 75 + (int)((tableIndex / (double)Math.Max(1, totalTables)) * 10);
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

            // 7. Optional: Update Working SiteMap Navigation
            if (plan.Solution.AddToSiteMap)
            {
                Progress(88, "Updating SiteMap navigation menu...");
                UpdateSiteMapNavigation(plan);
            }

            // 8. Publish All Customizations
            Progress(92, "Publishing customizations across Dataverse...");
            Log("Publishing all customizations (tables, columns, forms, scripts, sitemap)...", LogLevel.Info);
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
            Log("Deployment finished! All tables, 3-column form layouts, scripts, and navigation are now live in Dataverse.", LogLevel.Success);
        }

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

            foreach (var rel in table.Relationships.Where(r => r.IsSelected))
            {
                string parent = rel.ParentTable.ToLowerInvariant().Trim();
                string child = (string.IsNullOrWhiteSpace(rel.ChildTable) ? table.SchemaName : rel.ChildTable).ToLowerInvariant().Trim();
                string lookupSchemaName = rel.LookupAttributeSchemaName.ToLowerInvariant().Trim();

                if (nonChildableEntities.Contains(child))
                {
                    Log(string.Format("Skipping relationship: Entity '{0}' cannot be the child in a custom relationship.", child), LogLevel.Info);
                    continue;
                }

                if (systemLookupFields.Contains(lookupSchemaName))
                {
                    Log(string.Format("Skipping relationship with native system lookup attribute '{0}'.", lookupSchemaName), LogLevel.Info);
                    continue;
                }

                if (!lookupSchemaName.Contains("_"))
                {
                    Log(string.Format("Skipping lookup '{0}' because custom attributes must contain a publisher prefix.", lookupSchemaName), LogLevel.Warning);
                    continue;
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

                // Clear existing tabs to rebuild a pristine enterprise form
                tabsContainer.Elements().Remove();

                string langCode = _baseLanguageCode.ToString();
                bool isFr = (_baseLanguageCode == 1036);

                string primaryName = string.IsNullOrWhiteSpace(table.PrimaryAttributeName) ? (table.SchemaName + "name") : table.PrimaryAttributeName;
                string primaryDisplay = string.IsNullOrWhiteSpace(table.PrimaryAttributeDisplayName) ? "Nom" : table.PrimaryAttributeDisplayName;

                var selectedAttrs = table.Attributes.Where(a => a.IsSelected).ToList();
                var memoAttrs = selectedAttrs.Where(a => string.Equals(a.DataType, "MultilineText", StringComparison.OrdinalIgnoreCase)).ToList();
                var regularAttrs = selectedAttrs.Where(a => !string.Equals(a.DataType, "MultilineText", StringComparison.OrdinalIgnoreCase)).ToList();

                // Segregate Header/Key attributes (Status, Code, Reference, Date, Lookup) for the 2-column section
                var headerAttrs = new List<AttributePlan>();
                var detailsAttrs = new List<AttributePlan>();

                foreach (var attr in regularAttrs)
                {
                    if (string.Equals(attr.SchemaName, primaryName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string lower = attr.SchemaName.ToLowerInvariant();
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
                int detailsCols = 3;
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
                                    BuildSubgridCellXml(subgridId, subgridTitle, currentTableSchema, childTable.SchemaName, rel.LookupAttributeSchemaName, viewId)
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

                            gridCells.Add(BuildSubgridCellXml(subgridId, subgridTitle, currentTableSchema, childTable.SchemaName, rel.LookupAttributeSchemaName, viewId));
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
                    var formElem = doc.Root;
                    if (formElem != null)
                    {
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

                        // Determine event handlers from ClientScriptPlan or fallback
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
                }

                var updateForm = new Entity("systemform");
                updateForm.Id = formEntity.Id;
                updateForm["formxml"] = doc.ToString(SaveOptions.DisableFormatting);
                _service.Update(updateForm);

                Log(string.Format("Arranged Main Form for '{0}' into multi-tab layout (Header Tiles, Summary 2-col, Details {1}-col, {2} Business Subgrids).", 
                    table.DisplayName, detailsCols, validChildren.Count), LogLevel.Success);
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice configuring form layout for '{0}': {1}", table.DisplayName, ex.Message), LogLevel.Warning);
            }
        }

        private string GetDefaultViewIdForEntity(string entityLogicalName)
        {
            if (string.IsNullOrWhiteSpace(entityLogicalName)) return null;
            string key = entityLogicalName.ToLowerInvariant().Trim();

            if (_viewIdCache.ContainsKey(key))
            {
                return _viewIdCache[key];
            }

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
            }
            catch (Exception ex)
            {
                Log(string.Format("Notice retrieving public view for '{0}': {1}", entityLogicalName, ex.Message), LogLevel.Warning);
            }

            _viewIdCache[key] = null;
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
            // ClassID for native Dataverse Subgrid Control
            string subgridClassId = "{E7A81278-8635-4D9E-8D4D-59480B391C5B}";

            // Matches the exact OneToMany relationship SchemaName format created in CreateRelationshipsForTable
            string relationshipName = string.Format("{0}_{1}_{2}", parentTable.ToLowerInvariant(), childTargetEntity.ToLowerInvariant(), lookupSchemaName.ToLowerInvariant());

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

                // Use custom AI-generated script code if available from Phase 4
                string jsCode = null;
                var customScript = table.ClientScripts != null ? table.ClientScripts.FirstOrDefault() : null;
                if (customScript != null && !string.IsNullOrWhiteSpace(customScript.JavaScriptCode))
                {
                    jsCode = customScript.JavaScriptCode;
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
                    ColumnSet = new ColumnSet("webresourceid", "name"),
                    Criteria = new FilterExpression()
                };
                q.Criteria.AddCondition("name", ConditionOperator.Equal, scriptName);
                var existing = _service.RetrieveMultiple(q);

                Guid wrId;
                if (existing.Entities.Count > 0)
                {
                    wrId = existing.Entities[0].Id;
                    var updateWr = new Entity("webresource");
                    updateWr.Id = wrId;
                    updateWr["content"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(jsCode));
                    _service.Update(updateWr);
                    Log(string.Format("Updated JavaScript WebResource '{0}' ({1} lines of client logic).", 
                        scriptName, jsCode.Split('\n').Length), LogLevel.Success);
                    return scriptName;
                }

                var wr = new Entity("webresource");
                wr["name"] = scriptName;
                wr["displayname"] = scriptDisplayName;
                wr["webresourcetype"] = new OptionSetValue(3); // 3 = JavaScript
                wr["content"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(jsCode));

                wrId = _service.Create(wr);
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

        #region SiteMap Navigation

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
                var area = doc.Descendants("Area").FirstOrDefault();
                if (area == null)
                {
                    Log("Could not find <Area> in SiteMap XML.", LogLevel.Warning);
                    return;
                }

                // 1. Clean up legacy single-dump group if it exists
                string legacyGroupId = "grp_" + (plan.Solution.UniqueName ?? "ai").ToLowerInvariant();
                var legacyGroup = area.Elements("Group").FirstOrDefault(g => (string)g.Attribute("Id") == legacyGroupId);
                if (legacyGroup != null)
                {
                    legacyGroup.Remove();
                }

                // 2. Define organized functional groups for enterprise navigation
                string pfx = (plan.Solution.PublisherPrefix ?? "dxc").ToLowerInvariant().Trim();
                var domainDefs = new List<Tuple<string, string, string>>
                {
                    Tuple.Create("demarchage", "grp_" + pfx + "_demarchage", "Projets & Démarchage"),
                    Tuple.Create("commissions", "grp_" + pfx + "_commissions", "Commissions & Décisions"),
                    Tuple.Create("actions_events", "grp_" + pfx + "_events", "Actions Business & Salons"),
                    Tuple.Create("foncier", "grp_" + pfx + "_foncier", "Foncier & Territoire"),
                    Tuple.Create("aftercare", "grp_" + pfx + "_aftercare", "Aftercare & Conventions"),
                    Tuple.Create("referentiels", "grp_" + pfx + "_referentiels", "Référentiels")
                };

                // Only include primary business tables in main navigation (never internal/tracking/bpf child tables)
                var primaryTables = plan.Tables
                    .Where(t => t.IsSelected && !IsInternalChildTable(t.SchemaName))
                    .ToList();

                int addedCount = 0;
                int groupCount = 0;

                foreach (var def in domainDefs)
                {
                    string domainKey = def.Item1;
                    string groupId = def.Item2;
                    string groupTitle = def.Item3;

                    var tablesInDomain = primaryTables
                        .Where(t => GetTableSiteMapDomain(t.SchemaName) == domainKey)
                        .ToList();

                    if (tablesInDomain.Count == 0) continue;

                    var groupElem = area.Elements("Group").FirstOrDefault(g => (string)g.Attribute("Id") == groupId);
                    if (groupElem == null)
                    {
                        groupElem = new XElement("Group",
                            new XAttribute("Id", groupId),
                            new XAttribute("Title", groupTitle)
                        );
                        area.Add(groupElem);
                        groupCount++;
                    }

                    foreach (var table in tablesInDomain)
                    {
                        string subAreaId = "nav_" + table.SchemaName.ToLowerInvariant();
                        var existingSubArea = groupElem.Elements("SubArea").FirstOrDefault(s =>
                            string.Equals((string)s.Attribute("Id"), subAreaId, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals((string)s.Attribute("Entity"), table.SchemaName, StringComparison.OrdinalIgnoreCase));

                        if (existingSubArea == null)
                        {
                            groupElem.Add(new XElement("SubArea",
                                new XAttribute("Id", subAreaId),
                                new XAttribute("Entity", table.SchemaName.ToLowerInvariant()),
                                new XAttribute("Title", table.DisplayName)
                            ));
                            addedCount++;
                        }
                    }
                }

                var sitemapUpdate = new Entity("sitemap");
                sitemapUpdate.Id = sitemapRecord.Id;
                sitemapUpdate["sitemapxml"] = doc.ToString(SaveOptions.DisableFormatting);
                _service.Update(sitemapUpdate);

                Log(string.Format("Successfully updated SiteMap: organized {0} primary tables across {1} functional modules (cleaned up internal tracking tables).", 
                    addedCount, groupCount), LogLevel.Success);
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
            string s = (schemaName ?? "").ToLowerInvariant().Trim();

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
