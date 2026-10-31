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
                if (table.ViewColumns != null && table.ViewColumns.Count > 0)
                {
                    foreach (var vCol in table.ViewColumns)
                    {
                        if (string.IsNullOrWhiteSpace(vCol)) continue;
                        string vc = vCol.ToLowerInvariant().Trim();
                        var match = candidateCols.FirstOrDefault(c => c.LogicalName.Equals(vc, StringComparison.OrdinalIgnoreCase));
                        if (match != null && !sortedCols.Contains(match))
                        {
                            sortedCols.Add(match);
                        }
                    }
                }

                // If no explicit columns matched, rank candidate business columns automatically
                if (sortedCols.Count == 0)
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
