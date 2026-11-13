using System;
using System.Collections.Generic;
using System.Linq;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services.Modification;
using DataverseAI.TextToSolution.AppCode.Helpers;

namespace DataverseAI.TextToSolution.Tests
{
    public static class DiffEngineTests
    {
        public static void RunAllTests(Action<string> logAction)
        {
            int passed = 0;
            int failed = 0;

            Action<bool, string> assert = delegate(bool condition, string testName)
            {
                if (condition)
                {
                    passed++;
                    logAction(string.Format("  [PASS] {0}", testName));
                }
                else
                {
                    failed++;
                    logAction(string.Format("  [FAIL] {0}", testName));
                }
            };

            logAction("=== Running Diff Engine & Validator Unit Tests ===");

            // Baseline test table setup
            TablePlan testTable = CreateBaselineTable();

            // Test 1: Adding a section
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "tab_general",
                    DisplayName = "Général",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "sec_new_section",
                            DisplayName = "Nouvelle Section",
                            Columns = 2,
                            Rows = new List<List<string>>
                            {
                                new List<string> { "dxc_name" }
                            }
                        }
                    }
                });

                var valResult = ModificationValidator.ValidateMainFormResponse(desired, testTable, null);
                assert(valResult.IsValid, "Test 1a: Validator passes valid add_section response");

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                bool hasCreateSec = diff.Changes.Any(c => c.Type == ChangeType.CreateSection && c.TargetElement == "sec_new_section");
                assert(hasCreateSec, "Test 1b: Diff engine emits CreateSection for sec_new_section");
            }
            catch (Exception ex)
            {
                assert(false, "Test 1 Exception: " + ex.Message);
            }

            // Test 2: Moving a field
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "tab_general",
                    DisplayName = "Général",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "sec_details",
                            DisplayName = "Détails",
                            Columns = 1,
                            Rows = new List<List<string>>
                            {
                                new List<string> { "dxc_code" } // dxc_code was previously in sec_general
                            }
                        }
                    }
                });

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                bool hasMove = diff.Changes.Any(c => (c.Type == ChangeType.MoveField || c.Type == ChangeType.PlaceRow) && c.TargetElement.Contains("dxc_code"));
                assert(hasMove, "Test 2: Diff engine emits MoveField/PlaceRow when moving field to another section");
            }
            catch (Exception ex)
            {
                assert(false, "Test 2 Exception: " + ex.Message);
            }

            // Test 3: Placing three fields side by side
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "tab_general",
                    DisplayName = "Général",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "sec_general",
                            DisplayName = "Général",
                            Columns = 3,
                            Rows = new List<List<string>>
                            {
                                new List<string> { "dxc_code", "dxc_name", "dxc_status" } // 3 fields in row 1
                            }
                        }
                    }
                });

                var valResult = ModificationValidator.ValidateMainFormResponse(desired, testTable, null);
                assert(valResult.IsValid, "Test 3a: Validator accepts 3 fields in 3-column section");

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                bool hasColUpdate = diff.Changes.Any(c => c.Type == ChangeType.UpdateSectionColumns && (int)c.Metadata == 3);
                bool hasPlaceRow = diff.Changes.Any(c => c.Type == ChangeType.PlaceRow && c.TargetElement == "dxc_code, dxc_name, dxc_status");
                assert(hasColUpdate && hasPlaceRow, "Test 3b: Diff engine emits UpdateSectionColumns to 3 and PlaceRow with 3 fields");
            }
            catch (Exception ex)
            {
                assert(false, "Test 3 Exception: " + ex.Message);
            }

            // Test 4: Removing a field (only when explicitly declared in removedAttributes)
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.RemovedAttributes.Add("dxc_status");
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "tab_general",
                    DisplayName = "Général",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "sec_general",
                            DisplayName = "Général",
                            Columns = 1,
                            Rows = new List<List<string>>
                            {
                                new List<string> { "dxc_name" } // dxc_code is omitted here, but NOT in removedAttributes
                            }
                        }
                    }
                });

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                bool removesStatus = diff.Changes.Any(c => c.Type == ChangeType.RemoveField && c.TargetElement == "dxc_status" && c.IsDeletion);
                bool dropsCode = diff.Changes.Any(c => c.Type == ChangeType.RemoveField && c.TargetElement == "dxc_code");

                assert(removesStatus, "Test 4a: Field in removedAttributes is emitted as RemoveField (IsDeletion = true)");
                assert(!dropsCode, "Test 4b: Omitted field dxc_code is NOT dropped silently");
            }
            catch (Exception ex)
            {
                assert(false, "Test 4 Exception: " + ex.Message);
            }

            // Test 5: Adding a subgrid
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "tab_general",
                    DisplayName = "Général",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "sec_general",
                            DisplayName = "Général",
                            Columns = 1,
                            Subgrids = new List<FormSubgridContract>
                            {
                                new FormSubgridContract
                                {
                                    Name = "subgrid_contacts",
                                    Label = "Contacts",
                                    TargetEntity = "contact",
                                    RelationshipName = "dxc_account_contact"
                                }
                            }
                        }
                    }
                });

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                bool hasSubgrid = diff.Changes.Any(c => c.Type == ChangeType.CreateSubgrid && c.TargetElement == "subgrid_contacts");
                assert(hasSubgrid, "Test 5: Diff engine emits CreateSubgrid for subgrid_contacts");
            }
            catch (Exception ex)
            {
                assert(false, "Test 5 Exception: " + ex.Message);
            }

            // Test 6: Rejecting an unknown field (validator error)
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "tab_general",
                    DisplayName = "Général",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "sec_general",
                            DisplayName = "Général",
                            Columns = 1,
                            Rows = new List<List<string>>
                            {
                                new List<string> { "unknown_field_xyz" }
                            }
                        }
                    }
                });

                var valResult = ModificationValidator.ValidateMainFormResponse(desired, testTable, null);
                bool rejected = !valResult.IsValid && valResult.Errors.Any(e => e.Contains("unknown_field_xyz"));
                assert(rejected, "Test 6: Validator rejects unknown field not in table or newAttributes");
            }
            catch (Exception ex)
            {
                assert(false, "Test 6 Exception: " + ex.Message);
            }

            // Test 7: Rejecting row wider than section column count (validator error)
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "tab_general",
                    DisplayName = "Général",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "sec_general",
                            DisplayName = "Général",
                            Columns = 2, // Section has 2 columns
                            Rows = new List<List<string>>
                            {
                                new List<string> { "dxc_code", "dxc_name", "dxc_status" } // 3 fields in 2-column section!
                            }
                        }
                    }
                });

                var valResult = ModificationValidator.ValidateMainFormResponse(desired, testTable, null);
                bool rejected = !valResult.IsValid && valResult.Errors.Any(e => e.Contains("cannot exceed section columns"));
                assert(rejected, "Test 7: Validator rejects row width (3 fields) exceeding section columns (2 columns)");
            }
            catch (Exception ex)
            {
                assert(false, "Test 7 Exception: " + ex.Message);
            }

            // Test 8: No-op request (nothing changed)
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "tab_general",
                    DisplayName = "Général",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "sec_general",
                            DisplayName = "Général",
                            Columns = 1,
                            Rows = new List<List<string>>
                            {
                                new List<string> { "dxc_name" },
                                new List<string> { "dxc_code" },
                                new List<string> { "dxc_status" }
                            }
                        }
                    }
                });

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                assert(diff.Changes.Count == 0, "Test 8: Diff engine emits 0 changes for identical layout (No-op)");
            }
            catch (Exception ex)
            {
                assert(false, "Test 8 Exception: " + ex.Message);
            }

            // Test 9: Robust French diacritic matching (Général tab & Gestion section)
            try
            {
                var frenchTable = new TablePlan
                {
                    SchemaName = "dxc_parcindustriel",
                    DisplayName = "Parc Industriel",
                    PrimaryAttributeName = "dxc_name",
                    PrimaryAttributeDisplayName = "Nom"
                };
                frenchTable.Attributes = new List<AttributePlan>
                {
                    new AttributePlan { SchemaName = "dxc_name", DisplayName = "Nom", DataType = "Text" },
                    new AttributePlan { SchemaName = "dxc_capacitemaxentreprises", DisplayName = "Capacité Max", DataType = "WholeNumber" }
                };

                var frenchLayout = new FormLayoutPlan();
                var frTab = new FormTabPlan
                {
                    Name = "{11111111-1111-1111-1111-111111111111}",
                    DisplayName = "Général"
                };
                var frSec = new FormSectionPlan
                {
                    Name = "{22222222-2222-2222-2222-222222222222}",
                    DisplayName = "Gestion",
                    Columns = 1
                };
                frSec.Rows.Add(new List<string> { "dxc_name" });
                frTab.Sections.Add(frSec);
                frenchLayout.Tabs.Add(frTab);
                frenchTable.FormLayout = frenchLayout;

                // Desired state from model using English/normalized names "general" and "gestion"
                var desired = new MainFormDesiredStateResponse();
                desired.MainForm.Tabs.Add(new FormTabContract
                {
                    Name = "general",
                    DisplayName = "General",
                    Sections = new List<FormSectionContract>
                    {
                        new FormSectionContract
                        {
                            Name = "gestion",
                            DisplayName = "Gestion",
                            Columns = 2,
                            Rows = new List<List<string>>
                            {
                                new List<string> { "dxc_name", "dxc_capacitemaxentreprises" }
                            }
                        }
                    }
                });

                var diff = DiffEngine.ComputeMainFormDiff(frenchTable, desired);
                bool hasCreateTab = diff.Changes.Any(c => c.Type == ChangeType.CreateTab);
                bool hasCreateSec = diff.Changes.Any(c => c.Type == ChangeType.CreateSection);
                bool hasUpdateCols = diff.Changes.Any(c => c.Type == ChangeType.UpdateSectionColumns && c.TargetSection == "{22222222-2222-2222-2222-222222222222}");
                bool hasPlaceRow = diff.Changes.Any(c => c.Type == ChangeType.PlaceRow && c.TargetSection == "{22222222-2222-2222-2222-222222222222}");

                assert(!hasCreateTab, "Test 9a: Model tab 'general' matches live tab 'Général' (No duplicate CreateTab)");
                assert(!hasCreateSec, "Test 9b: Model section 'gestion' matches live section 'Gestion' (No duplicate CreateSection)");
                assert(hasUpdateCols, "Test 9c: Updates section columns on live GUID section {22222222-2222-2222-2222-222222222222}");
                assert(hasPlaceRow, "Test 9d: Places row in live GUID section {22222222-2222-2222-2222-222222222222}");
            }
            catch (Exception ex)
            {
                assert(false, "Test 9 Exception: " + ex.Message);
            }

            // Test 10: Multi-Action Remove Field + Rename Attribute Label (Capacité Max -> Capacité mini)
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.RemovedAttributes.Add("dxc_code");
                desired.UpdatedAttributes.Add(new UpdatedAttributeContract
                {
                    LogicalName = "dxc_name",
                    DisplayName = "Capacité mini"
                });

                var valResult = ModificationValidator.ValidateMainFormResponse(desired, testTable, null);
                assert(valResult.IsValid, "Test 10a: Validator passes multi-action remove + rename with no tabs");

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                bool hasRemove = diff.Changes.Any(c => c.Type == ChangeType.RemoveField && c.TargetElement == "dxc_code");
                bool hasRename = diff.Changes.Any(c => c.Type == ChangeType.UpdateAttribute && c.TargetElement == "dxc_name" && c.Description.Contains("Capacité mini"));
                assert(hasRemove && hasRename, "Test 10b: DiffEngine emits both RemoveField and UpdateAttribute in one ChangeSet");
            }
            catch (Exception ex)
            {
                assert(false, "Test 10 Exception: " + ex.Message);
            }

            // Test 11: Drop-and-Recreate Column Type Conversion (Note de gestion: Text -> Choice [1, 2, 4] keeping same technical name)
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.NewAttributes.Add(new NewAttributeContract
                {
                    LogicalName = "dxc_code", // Existing Text attribute on testTable
                    DisplayName = "Note de gestion",
                    DataType = "Choice",
                    ChoiceOptions = new List<string> { "1", "2", "4" }
                });

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                bool hasRecreate = diff.Changes.Any(c => c.Type == ChangeType.RecreateAttribute && c.TargetElement == "dxc_code" && c.Description.Contains("1, 2, 4"));
                assert(hasRecreate, "Test 11: DiffEngine detects existing logicalName with new DataType and emits RecreateAttribute (Drop & Recreate)");
            }
            catch (Exception ex)
            {
                assert(false, "Test 11 Exception: " + ex.Message);
            }

            // Test 12: 4 Real-World Legal Case Scenarios (Visibility + Clear, Section Hiding + Option Filter, HTML5 Dashboard + Seeding)
            try
            {
                var desired = new MainFormDesiredStateResponse();
                desired.AtomicOperations.Add(new AtomicOperationContract
                {
                    Op = "add_field_visibility_rule",
                    Target = "dxc_montantjuge",
                    TriggerField = "dxc_naturedemande",
                    TriggerValues = new List<string> { "مختلطة", "ذات طابع مالي" },
                    Visible = true,
                    ClearValueWhenHidden = true
                });
                desired.AtomicOperations.Add(new AtomicOperationContract
                {
                    Op = "add_section_or_tab_visibility_rule",
                    Fields = new List<string> { "إجراءات التحقيق", "تبليغ المقررات القضائية", "ملف التنفيذ" },
                    TriggerField = "dxc_phase",
                    TriggerValues = new List<string> { "النقض" },
                    Visible = false
                });
                desired.AtomicOperations.Add(new AtomicOperationContract
                {
                    Op = "add_dynamic_option_filter_rule",
                    Target = "dxc_action",
                    TriggerField = "dxc_phase",
                    TriggerValues = new List<string> { "النقض" },
                    Options = new List<string> { "التبليغ", "التبليغ والتنفيد", "إستئناف", "النقض" }
                });
                desired.AtomicOperations.Add(new AtomicOperationContract
                {
                    Op = "create_html_dashboard_webresource",
                    Target = "dxc_appeal_deadlines.html",
                    DisplayName = "أجال الطعن"
                });
                desired.AtomicOperations.Add(new AtomicOperationContract
                {
                    Op = "seed_sample_records",
                    RecordCount = 10
                });

                var diff = DiffEngine.ComputeMainFormDiff(testTable, desired);
                assert(diff.Changes.Count == 5, "Test 12a: DiffEngine translates all 5 multi-domain atomic operations into PlannedChanges");

                string fnVis, trigVis;
                string jsVis = DataverseAtomicArsenal.SynthesizeFieldVisibilityRuleJs(testTable, desired.AtomicOperations[0], out fnVis, out trigVis);
                assert(jsVis.Contains("setVisible(shouldShow)") && jsVis.Contains("attr.setValue(null)"), "Test 12b: Field visibility rule JS toggles visibility and clears stale value when hidden");

                string fnOpt, trigOpt;
                string jsOpt = DataverseAtomicArsenal.SynthesizeDynamicOptionFilterRuleJs(testTable, desired.AtomicOperations[2], out fnOpt, out trigOpt);
                assert(jsOpt.Contains("removeOption") && jsOpt.Contains("التبليغ"), "Test 12c: Dynamic option filter rule JS uses removeOption without deleting metadata");

                string htmlDash = DataverseAtomicArsenal.SynthesizeHtmlDashboardWebResource(testTable, desired.AtomicOperations[3], "dxc");
                assert(htmlDash.Contains("remDays <= 3") && htmlDash.Contains("setFilter('week'"), "Test 12d: HTML5 Deadline Dashboard includes date filters, day grouping, and <= 3 days urgent highlighting");
            }
            catch (Exception ex)
            {
                assert(false, "Test 12 Exception: " + ex.Message);
            }

            // Test 13: Full Business Rule & Process Lifecycle (Create -> Introspect @BR_META -> Modify/Update -> Delete)
            try
            {
                var createBrOp = new AtomicOperationContract
                {
                    Op = "upsert_business_rule",
                    RuleId = "br_statut_process",
                    RuleName = "Contrôle Statut & Code",
                    LogicalGroup = "and",
                    RuleConditions = new List<BusinessRuleConditionContract>
                    {
                        new BusinessRuleConditionContract { Field = "Statut", Operator = "eq", Value = "Validé" }
                    },
                    ThenActions = new List<BusinessRuleActionContract>
                    {
                        new BusinessRuleActionContract { ActionType = "lock_field", Target = "Code" },
                        new BusinessRuleActionContract { ActionType = "set_required", Target = "Nom" },
                        new BusinessRuleActionContract { ActionType = "hide_field", Target = "dxc_code", ClearValueWhenHidden = false }
                    }
                };

                string fnBr;
                List<string> trigsBr;
                BusinessRulePlan planBr;
                string jsBr1 = DataverseAtomicArsenal.SynthesizeBusinessRuleJs(testTable, createBrOp, out fnBr, out trigsBr, out planBr);

                assert(fnBr == "br_statut_process" && trigsBr.Contains("dxc_status"), "Test 13a: SynthesizeBusinessRuleJs resolves display names ('Statut' -> 'dxc_status', 'Code' -> 'dxc_code') and extracts trigger fields");
                assert(jsBr1.Contains("setDisabled(true)") && jsBr1.Contains("setDisabled(false)") && jsBr1.Contains("setRequiredLevel('required')") && jsBr1.Contains("setRequiredLevel('none')"),
                    "Test 13b: SynthesizeBusinessRuleJs generates IF branch (lock, require, hide) and auto-synthesizes inverse ELSE branch (unlock, optional, show)");

                // Simulate saving into ClientScripts and reverse-engineering back via ExtractBusinessRulesFromScripts
                testTable.ClientScripts = new List<ClientScriptPlan>
                {
                    new ClientScriptPlan { ScriptName = "dxc_account_scripts.js", JavaScriptCode = jsBr1 }
                };
                var extractedRules = DataverseAtomicArsenal.ExtractBusinessRulesFromScripts(testTable);
                testTable.BusinessRules = extractedRules;
                assert(extractedRules.Count == 1 && extractedRules[0].RuleId == "br_statut_process",
                    "Test 13c: ExtractBusinessRulesFromScripts reconstructs structured BusinessRulePlan from embedded @BR_META");

                string promptWithRules = ScopePromptBuilder.BuildMainFormPrompt(testTable, null, "dxc", "Modify the rule br_statut_process");
                assert(promptWithRules.Contains("CURRENT ACTIVE BUSINESS RULES") && promptWithRules.Contains("br_statut_process"),
                    "Test 13d: ScopePromptBuilder injects active Business Rules into AI prompt for modification");

                // Modify the existing rule in-place (change condition to 'Clôturé' and add set_field_value)
                var modifyBrOp = new AtomicOperationContract
                {
                    Op = "modify_business_rule",
                    RuleId = "br_statut_process",
                    RuleName = "Contrôle Statut Clôturé",
                    RuleConditions = new List<BusinessRuleConditionContract>
                    {
                        new BusinessRuleConditionContract { Field = "dxc_status", Operator = "eq", Value = "Clôturé" }
                    },
                    ThenActions = new List<BusinessRuleActionContract>
                    {
                        new BusinessRuleActionContract { ActionType = "set_field_value", Target = "dxc_code", Value = "CLOSED-01" },
                        new BusinessRuleActionContract { ActionType = "lock_field", Target = "dxc_code" }
                    }
                };
                string fnBr2;
                List<string> trigsBr2;
                BusinessRulePlan planBr2;
                string jsBr2 = DataverseAtomicArsenal.SynthesizeBusinessRuleJs(testTable, modifyBrOp, out fnBr2, out trigsBr2, out planBr2);
                string patchedJs = SchemaJsonParser.ApplyScriptPatches(jsBr1, new List<ScriptPatch>
                {
                    new ScriptPatch { Action = "update_function", FunctionName = fnBr2, NewCode = jsBr2 }
                });
                assert(patchedJs.Contains("CLOSED-01") && !patchedJs.Contains("Validé"),
                    "Test 13e: Modifying existing Business Rule replaces function in-place cleanly without stale logic");
            }
            catch (Exception ex)
            {
                assert(false, "Test 13 Exception: " + ex.Message);
            }

            logAction(string.Format("=== Unit Tests Complete: {0} Passed, {1} Failed ===", passed, failed));
            if (failed > 0)
            {
                throw new InvalidOperationException(string.Format("Unit tests failed: {0} failures encountered.", failed));
            }
        }

        private static TablePlan CreateBaselineTable()
        {
            var table = new TablePlan
            {
                SchemaName = "dxc_account",
                DisplayName = "Compte",
                PrimaryAttributeName = "dxc_name",
                PrimaryAttributeDisplayName = "Nom",
                Attributes = new List<AttributePlan>
                {
                    new AttributePlan { SchemaName = "dxc_name", DisplayName = "Nom", DataType = "Text" },
                    new AttributePlan { SchemaName = "dxc_code", DisplayName = "Code", DataType = "Text" },
                    new AttributePlan { SchemaName = "dxc_status", DisplayName = "Statut", DataType = "Choice" }
                }
            };

            var layout = new FormLayoutPlan();
            var tabGeneral = new FormTabPlan
            {
                Name = "tab_general",
                DisplayName = "Général"
            };

            var secGeneral = new FormSectionPlan
            {
                Name = "sec_general",
                DisplayName = "Général",
                Columns = 1
            };
            secGeneral.Rows.Add(new List<string> { "dxc_name" });
            secGeneral.Rows.Add(new List<string> { "dxc_code" });
            secGeneral.Rows.Add(new List<string> { "dxc_status" });

            var secDetails = new FormSectionPlan
            {
                Name = "sec_details",
                DisplayName = "Détails",
                Columns = 1
            };

            tabGeneral.Sections.Add(secGeneral);
            tabGeneral.Sections.Add(secDetails);
            layout.Tabs.Add(tabGeneral);

            table.FormLayout = layout;
            return table;
        }
    }
}
