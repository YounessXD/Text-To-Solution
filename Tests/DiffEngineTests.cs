using System;
using System.Collections.Generic;
using System.Linq;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services;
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

            // Test 14: Git-Style Version History, Unified Diff & Full State Rollback Engine
            try
            {
                string testSolName = "UnitTest_GitHistory_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                SolutionHistoryService.ClearHistory(testSolName);

                var histTable = CreateBaselineTable();
                histTable.ViewColumns = new List<string> { "dxc_name", "dxc_code" };

                var solPlan = new SolutionPlan
                {
                    Solution = new SolutionMetadataPlan { UniqueName = testSolName, DisplayName = "Unit Test History", PublisherPrefix = "dxc" },
                    Tables = new List<TablePlan> { histTable }
                };

                // 1. Capture BEFORE snapshot
                string beforePlanJson = SolutionHistoryService.SerializeSolutionPlan(solPlan);
                var beforeSnap = SolutionHistoryService.CaptureTableSnapshot(null, histTable, "dxc");

                // 2. Simulate modifying the table (messing up layout, renaming attribute, changing view columns)
                histTable.Attributes[1].DisplayName = "Code Modifié";
                histTable.FormLayout.Tabs[0].Sections[0].Columns = 3;
                histTable.FormLayout.Tabs[0].Sections[0].Rows = new List<List<string>>
                {
                    new List<string> { "dxc_name", "dxc_code", "dxc_status" }
                };
                histTable.ViewColumns = new List<string> { "dxc_status" };

                string afterPlanJson = SolutionHistoryService.SerializeSolutionPlan(solPlan);
                var afterSnap = SolutionHistoryService.CaptureTableSnapshot(null, histTable, "dxc");

                // 3. Record commit
                var commit = SolutionHistoryService.RecordCommit(
                    testSolName,
                    "Unit Test History",
                    histTable.SchemaName,
                    histTable.DisplayName,
                    "AI Assistant Patch",
                    "Make section 3 columns and rename Code",
                    new List<string> { "Renamed dxc_code", "Changed sec_general to 3 columns", "Updated ViewColumns" },
                    beforeSnap,
                    afterSnap,
                    beforePlanJson,
                    afterPlanJson
                );

                var loadedCommits = SolutionHistoryService.GetCommits(testSolName);
                assert(loadedCommits.Count == 1 && loadedCommits[0].CommitId == commit.CommitId,
                    "Test 14a: SolutionHistoryService persists and retrieves commits by solution unique name");

                // 4. Compute unified line diff between BEFORE and AFTER architecture summaries
                var diffLines = SolutionHistoryService.ComputeLineDiff(beforeSnap.FormattedFormLayoutSummary, afterSnap.FormattedFormLayoutSummary);
                bool hasRemoved = diffLines.Any(d => d.Type == DiffLineType.Removed && d.Text.Contains("columns=1"));
                bool hasAdded = diffLines.Any(d => d.Type == DiffLineType.Added && d.Text.Contains("columns=3"));
                assert(hasRemoved && hasAdded,
                    "Test 14b: ComputeLineDiff produces accurate Git-style Removed (-) and Added (+) lines between Before and After states");

                // 5. Rollback to BEFORE state (Undo Commit)
                var restoredPlan = SolutionHistoryService.RestoreCommitState(
                    null,
                    solPlan,
                    histTable,
                    commit,
                    restoreBeforeState: true,
                    logAction: (msg, lvl) => { }
                );

                assert(histTable.FormLayout.Tabs[0].Sections[0].Columns == 1 &&
                       histTable.FormLayout.Tabs[0].Sections[0].Rows.Count == 3 &&
                       histTable.Attributes[1].DisplayName == "Code" &&
                       histTable.ViewColumns.Count == 2 && histTable.ViewColumns[1] == "dxc_code",
                    "Test 14c: RestoreCommitState (Undo Commit) restores FormLayout, Attribute labels, and ViewColumns to exact BEFORE state");

                var commitsAfterRollback = SolutionHistoryService.GetCommits(testSolName);
                assert(commitsAfterRollback.Count == 2 && commitsAfterRollback[0].OperationType.Contains("Rollback"),
                    "Test 14d: RestoreCommitState records a reversible Rollback commit in history");

                SolutionHistoryService.ClearHistory(testSolName);
            }
            catch (Exception ex)
            {
                assert(false, "Test 14 Exception: " + ex.Message);
            }

            // =========================================================================
            // TEST 15: Native Dataverse Business Rule WF4 XAML Synthesis & Round-Trip Parsing
            // =========================================================================
            try
            {
                var parcTable = new TablePlan
                {
                    SchemaName = "dxc_parcindustriel",
                    DisplayName = "Parc Industriel",
                    PrimaryAttributeName = "dxc_name",
                    Attributes = new List<AttributePlan>
                    {
                        new AttributePlan { SchemaName = "dxc_name", DisplayName = "Nom du Parc Industriel", DataType = "Text" },
                        new AttributePlan { SchemaName = "dxc_capacitemaxentreprises", DisplayName = "Capacité mini", DataType = "WholeNumber" },
                        new AttributePlan { SchemaName = "dxc_notedegestion", DisplayName = "Note de gestion", DataType = "Text" },
                        new AttributePlan { SchemaName = "dxc_budgetamenagement", DisplayName = "Budget d'Aménagement Alloué (MAD)", DataType = "Money" }
                    }
                };

                var brOp = new AtomicOperationContract
                {
                    Op = "upsert_business_rule",
                    RuleId = "br_capacite_note_gestion",
                    RuleName = "Afficher Note de gestion si Capacité mini >= 120",
                    LogicalGroup = "and",
                    RuleConditions = new List<BusinessRuleConditionContract>
                    {
                        new BusinessRuleConditionContract
                        {
                            Field = "Capacité mini",
                            Operator = "ge",
                            Value = "120"
                        }
                    },
                    ThenActions = new List<BusinessRuleActionContract>
                    {
                        new BusinessRuleActionContract
                        {
                            ActionType = "show_field",
                            Target = "Note de gestion"
                        }
                    }
                };

                string fnName;
                List<string> trigFields;
                BusinessRulePlan brPlan;
                string jsCode = DataverseAtomicArsenal.SynthesizeBusinessRuleJs(parcTable, brOp, out fnName, out trigFields, out brPlan);

                assert(brPlan != null && brPlan.IsNativeWorkflow && !string.IsNullOrWhiteSpace(brPlan.RawXaml),
                    "Test 15a: SynthesizeBusinessRuleJs produces a BusinessRulePlan marked IsNativeWorkflow=true with non-empty RawXaml");

                System.Xml.Linq.XDocument xamlDoc = System.Xml.Linq.XDocument.Parse(brPlan.RawXaml);
                assert(xamlDoc.Root != null && xamlDoc.Root.Name.LocalName == "Activity",
                    "Test 15b: Synthesized Business Rule WF4 XAML is well-formed XML with root <Activity>");

                bool hasGetProp = brPlan.RawXaml.Contains("Attribute=\"dxc_capacitemaxentreprises\"") &&
                                  brPlan.RawXaml.Contains("EntityName=\"dxc_parcindustriel\"");
                bool hasGreaterEqual = brPlan.RawXaml.Contains(">GreaterEqual</InArgument>") &&
                                       brPlan.RawXaml.Contains("WorkflowPropertyType.Integer, \"120\"");
                bool hasShowAndHideMcwc = brPlan.RawXaml.Contains("<mcwc:SetVisibility ControlId=\"dxc_notedegestion\" ControlType=\"standard\" Entity=\"[InputEntities(&quot;primaryEntity&quot;)]\" EntityName=\"dxc_parcindustriel\" IsVisible=\"True\" />") &&
                                          brPlan.RawXaml.Contains("<mcwc:SetVisibility ControlId=\"dxc_notedegestion\" ControlType=\"standard\" Entity=\"[InputEntities(&quot;primaryEntity&quot;)]\" EntityName=\"dxc_parcindustriel\" IsVisible=\"False\" />");

                assert(hasGetProp && hasGreaterEqual && hasShowAndHideMcwc,
                    "Test 15c: Native WF4 XAML contains GetEntityProperty(dxc_capacitemaxentreprises), GreaterEqual 120, and mcwc:SetVisibility True/False branches for dxc_notedegestion");

                // Test parsing pure XAML back into BusinessRulePlan (simulating a rule created in Dynamics 365 designer without @BR_META)
                Guid fakeWfId = Guid.NewGuid();
                var parsedFromPureXaml = DataverseAtomicArsenal.ParseBusinessRuleFromWorkflowEntity(
                    parcTable,
                    "Afficher Note de gestion si Capacité mini >= 120",
                    "",
                    brPlan.RawXaml,
                    fakeWfId,
                    2);

                assert(parsedFromPureXaml != null &&
                       parsedFromPureXaml.IsNativeWorkflow &&
                       parsedFromPureXaml.WorkflowId == fakeWfId &&
                       parsedFromPureXaml.TriggerFields.Contains("dxc_capacitemaxentreprises") &&
                       parsedFromPureXaml.ThenActionsSummary.Contains("show_field(dxc_notedegestion)") &&
                       parsedFromPureXaml.ElseActionsSummary.Contains("hide_field(dxc_notedegestion)"),
                    "Test 15d: ParseBusinessRuleFromWorkflowEntity reverse-engineers trigger fields, conditions, and THEN/ELSE actions directly from native WF4 XAML");

                // Test composite multi-action XAML (lock_field, set_required, set_field_value, show_error)
                var multiActOp = new AtomicOperationContract
                {
                    Op = "upsert_business_rule",
                    RuleId = "br_multi_test",
                    RuleName = "Multi Action Rule",
                    LogicalGroup = "and",
                    RuleConditions = new List<BusinessRuleConditionContract>
                    {
                        new BusinessRuleConditionContract { Field = "dxc_capacitemaxentreprises", Operator = "gt", Value = "50" },
                        new BusinessRuleConditionContract { Field = "dxc_notedegestion", Operator = "not-null" }
                    },
                    ThenActions = new List<BusinessRuleActionContract>
                    {
                        new BusinessRuleActionContract { ActionType = "lock_field", Target = "dxc_notedegestion" },
                        new BusinessRuleActionContract { ActionType = "set_required", Target = "dxc_budgetamenagement" },
                        new BusinessRuleActionContract { ActionType = "set_field_value", Target = "dxc_budgetamenagement", Value = "500000" },
                        new BusinessRuleActionContract { ActionType = "show_error", Target = "dxc_capacitemaxentreprises", Value = "Capacité dépassée" }
                    }
                };

                string multiXaml = DataverseAtomicArsenal.SynthesizeNativeBusinessRuleXaml(parcTable, multiActOp, "9.0.0.0", true);
                System.Xml.Linq.XDocument multiDoc = System.Xml.Linq.XDocument.Parse(multiXaml);
                assert(multiDoc.Root != null &&
                       multiXaml.Contains("EvaluateLogicalCondition") &&
                       multiXaml.Contains("mcwc:SetDisplayMode") &&
                       multiXaml.Contains("mcwc:SetFieldRequiredLevel") &&
                       multiXaml.Contains("mcwc:SetAttributeValue") &&
                       multiXaml.Contains("mcwc:SetMessage.StepLabels") &&
                       multiXaml.Contains("mxswa:ReferenceLiteral") &&
                       !multiXaml.Contains("[GetType(") &&
                       brPlan.RawXaml.Contains("Name=\"True\"") &&
                       brPlan.RawXaml.Contains("x:Key=\"ContainsElseBranch\">False<"),
                    "Test 15e: SynthesizeNativeBusinessRuleXaml generates valid Dynamics 365 v9 PBL Designer XAML (ReferenceLiteral, SetMessage.StepLabels, native Else pattern)");

                var brDesired = new MainFormDesiredStateResponse
                {
                    AtomicOperations = new List<AtomicOperationContract> { brOp }
                };
                var brDiff = DiffEngine.ComputeMainFormDiff(parcTable, brDesired);
                bool isPureNativeBr = !DataverseAtomicArsenal.RequiresClientJavaScriptFallback(parcTable, brOp);
                assert(brDiff.Changes.Count == 1 &&
                       brDiff.Changes[0].Scope == ModificationScope.BusinessRules &&
                       isPureNativeBr,
                    "Test 15f: DiffEngine classifies Business Rules under ModificationScope.BusinessRules (not JavaScript) and RequiresClientJavaScriptFallback is false for native rules");

                Guid sampleWfId = Guid.NewGuid();
                string nativeDesignerXaml = DataverseAtomicArsenal.SynthesizeNativeBusinessRuleXaml(parcTable, brOp, "9.0.0.0", true, null, false, 1036, sampleWfId);
                string noLabelXaml = nativeDesignerXaml;
                assert(nativeDesignerXaml.Contains("x:Class=\"XrmWorkflow" + sampleWfId.ToString("N") + "\"") &&
                       nativeDesignerXaml.Contains("<x:Null />") &&
                       nativeDesignerXaml.Contains("Value=\"x:Int32\"") &&
                       nativeDesignerXaml.Contains("WorkflowPropertyType.Integer, \"120\" }") &&
                       !nativeDesignerXaml.Contains("x:Key=\"StepLabels\"") &&
                       nativeDesignerXaml.Contains("mcwc:SetVisibility"),
                    "Test 15g: SynthesizeNativeBusinessRuleXaml matches Dynamics 365 v9 PBL Editor schema (XrmWorkflow<id>, 2-arg Integer CreateCrmType, ReferenceLiteral TargetTypes, no ConditionBranch StepLabels)");

                Guid parsedWfId = Guid.NewGuid();
                var parsedBr = DataverseAtomicArsenal.ParseBusinessRuleFromWorkflowEntity(
                    parcTable,
                    brPlan.Name,
                    "Auto visibility rule [" + brPlan.RuleId + "]",
                    noLabelXaml,
                    parsedWfId,
                    2);
                assert(parsedBr != null &&
                       string.Equals(parsedBr.RuleId, brPlan.RuleId, StringComparison.OrdinalIgnoreCase) &&
                       parsedBr.WorkflowId == parsedWfId &&
                       parsedBr.TriggerFields != null &&
                       parsedBr.TriggerFields.Contains("dxc_capacitemaxentreprises"),
                    "Test 15h: ParseBusinessRuleFromWorkflowEntity preserves [br_*] RuleId from workflow description and extracts TriggerFields from XAML");

                var roundTripFromMeta = DataverseAtomicArsenal.BuildContractFromBusinessRulePlan(parcTable, brPlan);
                var roundTripFromXaml = DataverseAtomicArsenal.BuildContractFromBusinessRulePlan(parcTable, new BusinessRulePlan
                {
                    RuleId = parsedBr.RuleId,
                    Name = parsedBr.Name,
                    RawXaml = noLabelXaml
                });
                assert(roundTripFromMeta != null &&
                       roundTripFromMeta.RuleConditions != null && roundTripFromMeta.RuleConditions.Count > 0 &&
                       roundTripFromMeta.ThenActions != null && roundTripFromMeta.ThenActions.Count > 0 &&
                       roundTripFromXaml != null &&
                       roundTripFromXaml.RuleConditions != null && roundTripFromXaml.RuleConditions.Count > 0 &&
                       roundTripFromXaml.ThenActions != null && roundTripFromXaml.ThenActions.Count > 0,
                    "Test 15i: BuildContractFromBusinessRulePlan round-trips both RawMetaJson and pure RawXaml into AtomicOperationContract");
            }
            catch (Exception ex)
            {
                assert(false, "Test 15 Exception: " + ex.Message);
            }

            // =========================================================================
            // Test 16: Client JS Visibility in Prompt, JS Function Deletion & Event Unbinding
            // =========================================================================
            try
            {
                var jsTable = CreateBaselineTable();
                jsTable.ClientScripts = new List<ClientScriptPlan>
                {
                    new ClientScriptPlan
                    {
                        ScriptName = "dxc_account_scripts.js",
                        JavaScriptCode = "function dxc_account_onLoad(executionContext) { console.log('loaded'); }\r\nfunction br_capacite_note_gestion(executionContext) { if (true) { console.log('show'); } }",
                        EventHandlers = new List<ScriptEventHandlerPlan>
                        {
                            new ScriptEventHandlerPlan { EventType = "onload", FunctionName = "br_capacite_note_gestion", FieldTarget = "", PassExecutionContext = true },
                            new ScriptEventHandlerPlan { EventType = "onchange", FunctionName = "br_capacite_note_gestion", FieldTarget = "dxc_code", PassExecutionContext = true }
                        }
                    }
                };
                jsTable.BusinessRules = new List<BusinessRulePlan>
                {
                    new BusinessRulePlan
                    {
                        RuleId = "br_capacite_note_gestion",
                        Name = "Afficher Note de gestion",
                        IsNativeWorkflow = true,
                        Description = "Native workflow rule"
                    }
                };

                string jsPrompt = ScopePromptBuilder.BuildMainFormPrompt(
                    jsTable, null, "dxc", "remove that logic from js and from onload onchange", new[] { "JavaScript" });
                assert(jsPrompt.Contains("CURRENT CLIENT JAVASCRIPT LIBRARIES & FORM EVENT HANDLERS") &&
                       jsPrompt.Contains("dxc_account_scripts.js") &&
                       jsPrompt.Contains("br_capacite_note_gestion") &&
                       jsPrompt.Contains("dxc_account_onLoad") &&
                       jsPrompt.Contains("Active UI Scopes Selected by User: [JavaScript]"),
                    "Test 16a: ScopePromptBuilder exposes live JS code, function names, Form Event Handlers, and selected UI scopes");

                string afterDeleteJs = SchemaJsonParser.ApplyScriptPatches(
                    jsTable.ClientScripts[0].JavaScriptCode,
                    new List<ScriptPatch>
                    {
                        new ScriptPatch { Action = "delete_function", FunctionName = "br_capacite_note_gestion" }
                    });
                assert(!afterDeleteJs.Contains("br_capacite_note_gestion") &&
                       afterDeleteJs.Contains("dxc_account_onLoad"),
                    "Test 16b: ApplyScriptPatches removes deleted JS function cleanly while preserving sibling functions");

                var jsRemovalDesired = new MainFormDesiredStateResponse
                {
                    AtomicOperations = new List<AtomicOperationContract>
                    {
                        new AtomicOperationContract { Op = "delete_js_function", FunctionName = "br_capacite_note_gestion" },
                        new AtomicOperationContract { Op = "unbind_form_event", FunctionName = "br_capacite_note_gestion", EventType = "onload" },
                        new AtomicOperationContract { Op = "unbind_form_event", FunctionName = "br_capacite_note_gestion", EventType = "onchange", Target = "dxc_code" }
                    }
                };
                var jsDiff = DiffEngine.ComputeMainFormDiff(jsTable, jsRemovalDesired);
                assert(jsDiff.Changes.Count == 3 &&
                       jsDiff.Changes[0].Type == ChangeType.RemoveScriptFunction &&
                       jsDiff.Changes[0].Scope == ModificationScope.JavaScript &&
                       jsDiff.Changes[1].Type == ChangeType.UnbindFormEvent &&
                       jsDiff.Changes[2].Type == ChangeType.UnbindFormEvent &&
                       jsDiff.Changes.All(c => c.Type != ChangeType.DeleteBusinessRule),
                    "Test 16c: DiffEngine plans RemoveScriptFunction + UnbindFormEvent cleanly without touching Native Business Rules");
            }
            catch (Exception ex)
            {
                assert(false, "Test 16 Exception: " + ex.Message);
            }

            // =========================================================================
            // Test 17: Portable Version Snapshot Export, Import & 1-Click Deploy/Rollback
            // =========================================================================
            string expTestSol = "DXC_ExportImportTest_" + Guid.NewGuid().ToString("N").Substring(0, 6);
            string tempSnapFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), expTestSol + ".dvsnap.json");
            try
            {
                var goodTable = CreateBaselineTable();
                goodTable.BaselineFormXml = "<form><tabs><tab name=\"tab_general\"><sections><section name=\"sec_general\" /></sections></tab></tabs></form>";
                goodTable.ViewColumns = new List<string> { "dxc_name", "dxc_code", "dxc_status" };
                goodTable.BusinessRules = new List<BusinessRulePlan>
                {
                    new BusinessRulePlan { RuleId = "br_good_rule", Name = "Good Rule", Description = "Keep intact", IsNativeWorkflow = true }
                };

                var goodPlan = new SolutionPlan
                {
                    Solution = new SolutionMetadataPlan { UniqueName = expTestSol, DisplayName = "Export Test", PublisherPrefix = "dxc", Version = "1.0.0.0" },
                    Tables = new List<TablePlan> { goodTable }
                };

                var goodSnap = SolutionHistoryService.CaptureTableSnapshot(null, goodTable, "dxc");
                string goodPlanJson = SolutionHistoryService.SerializeSolutionPlan(goodPlan);

                var goodCommit = SolutionHistoryService.RecordCommit(
                    expTestSol, "Export Test", goodTable.SchemaName, goodTable.DisplayName,
                    "Manual Checkpoint", "Known good v1 layout", new[] { "Clean baseline" },
                    goodSnap, goodSnap, goodPlanJson, goodPlanJson);

                var exportedPkg = SolutionHistoryService.ExportCommitToFile(goodCommit, true, tempSnapFile, "dxc");
                assert(System.IO.File.Exists(tempSnapFile) &&
                       exportedPkg != null &&
                       exportedPkg.FormatVersion == ExportedVersionPackage.CurrentFormatVersion &&
                       exportedPkg.Snapshot != null &&
                       exportedPkg.Snapshot.RawFormXml.Contains("tab_general") &&
                       exportedPkg.Snapshot.BusinessRules.Count == 1,
                    "Test 17a: ExportCommitToFile writes portable *.dvsnap.json package with full Form XML, Views, BusinessRules, and Plan");

                // Simulate a bad prompt wrecking the layout in memory
                goodTable.BaselineFormXml = "<form><tabs><tab name=\"tab_broken\" /></tabs></form>";
                goodTable.ViewColumns = new List<string> { "dxc_name" };
                goodTable.BusinessRules.Clear();

                string rawFileJson = System.IO.File.ReadAllText(tempSnapFile);
                ExportedVersionPackage parsedPkg;
                bool detected = SolutionHistoryService.TryReadExportedVersionPackage(rawFileJson, out parsedPkg);
                var importedCommit = SolutionHistoryService.ImportVersionFromFile(
                    tempSnapFile, expTestSol, "Export Test", null, goodPlan, "dxc");
                var timelineAfterImport = SolutionHistoryService.GetCommits(expTestSol, goodTable.SchemaName);
                assert(detected &&
                       parsedPkg != null &&
                       importedCommit != null &&
                       importedCommit.OperationType == "Imported Version" &&
                       timelineAfterImport.Any(c => c.CommitId == importedCommit.CommitId),
                    "Test 17b: TryReadExportedVersionPackage & ImportVersionFromFile import exported *.dvsnap.json into History timeline");

                // Deploy the imported version (restoreBeforeState: false) to recover from the wrecked state
                var recoveredPlan = SolutionHistoryService.RestoreCommitState(
                    null, goodPlan, goodTable, importedCommit, false, null, null);
                var recoveredTable = recoveredPlan.Tables.First(t => t.SchemaName == goodTable.SchemaName);
                assert(recoveredTable.BaselineFormXml.Contains("tab_general") &&
                       recoveredTable.ViewColumns.Count == 3 &&
                       recoveredTable.BusinessRules.Any(r => r.RuleId == "br_good_rule"),
                    "Test 17c: Deploying an Imported Version restores wrecked Form XML, ViewColumns, and BusinessRules cleanly");
            }
            catch (Exception ex)
            {
                assert(false, "Test 17 Exception: " + ex.Message);
            }
            finally
            {
                SolutionHistoryService.ClearHistory(expTestSol);
                try { if (System.IO.File.Exists(tempSnapFile)) System.IO.File.Delete(tempSnapFile); } catch { }
            }

            // Test 18: Multi-Turn Conversational AI Assistant History & AssistantMessage Contract
            try
            {
                var convTable = CreateBaselineTable();
                var convPlan = new SolutionPlan { Tables = new List<TablePlan> { convTable } };
                var history = new List<AssistantChatTurn>
                {
                    new AssistantChatTurn
                    {
                        Role = "user",
                        Message = "Put Code and Statut side by side in Général"
                    },
                    new AssistantChatTurn
                    {
                        Role = "assistant",
                        Message = "I placed Code on the left and Statut on the right in Général.",
                        OutcomeSummary = "Deployed 1 change(s) [Commit #12]: Update section sec_general to 2 columns"
                    }
                };

                string convPrompt = ScopePromptBuilder.BuildMainFormPrompt(
                    convTable,
                    convPlan.Tables,
                    "dxc",
                    "now move Statut to the left instead",
                    new[] { "Main Form" },
                    history);
                string convSchema = ScopePromptBuilder.GetMainFormJsonSchema();

                assert(convPrompt.Contains("CONVERSATION HISTORY FOR THIS TABLE") &&
                       convPrompt.Contains("Put Code and Statut side by side") &&
                       convPrompt.Contains("Commit #12") &&
                       convPrompt.Contains("now move Statut to the left instead") &&
                       convSchema.Contains("\"assistantMessage\""),
                    "Test 18a: ScopePromptBuilder injects multi-turn conversation history, outcome annotations, and assistantMessage schema");

                string qaJson = "{ \"targetTable\": \"dxc_account\", \"assistantMessage\": \"Currently sec_general has Nom, Code, and Statut in 1 column.\", \"mainForm\": { \"tabs\": [] }, \"atomicOperations\": [], \"clarifications\": [] }";
                var parsedQa = Newtonsoft.Json.JsonConvert.DeserializeObject<MainFormDesiredStateResponse>(qaJson);
                var qaDiff = DiffEngine.ComputeMainFormDiff(convTable, parsedQa);
                assert(parsedQa != null &&
                       parsedQa.AssistantMessage.Contains("sec_general") &&
                       qaDiff.Count == 0,
                    "Test 18b: Pure Q&A conversational turn deserializes assistantMessage and produces 0 Dataverse diffs");
            }
            catch (Exception ex)
            {
                assert(false, "Test 18 Exception: " + ex.Message);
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
