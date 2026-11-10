using System;
using System.Collections.Generic;
using System.Linq;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services.Modification;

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
