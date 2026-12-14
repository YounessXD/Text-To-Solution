using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using DataverseAI.TextToSolution.AppCode.Helpers;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services;
using DataverseAI.TextToSolution.AppCode.Services.Modification;
using DataverseAI.TextToSolution.Forms;
using XrmToolBox.Extensibility.Interfaces;

namespace DataverseAI.TextToSolution.Tests
{
    public static class UiAndEdgeCaseTests
    {
        private static int _passed;
        private static int _failed;
        private static string[] _hostAssemblyDirs = new string[0];
        private static readonly HashSet<string> _resolving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _resolverRegistered;

        public static void RegisterHostAssemblyDirs(string[] dirs)
        {
            _hostAssemblyDirs = dirs ?? new string[0];
            if (_resolverRegistered) return;
            _resolverRegistered = true;
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                try
                {
                    string shortName = new AssemblyName(args.Name).Name;
                    if (string.IsNullOrWhiteSpace(shortName) || shortName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
                        return null;

                    lock (_resolving)
                    {
                        if (!_resolving.Add(shortName)) return null;
                    }
                    try
                    {
                        foreach (var dir in _hostAssemblyDirs)
                        {
                            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                            string candidate = Path.Combine(dir, shortName + ".dll");
                            if (File.Exists(candidate))
                            {
                                return Assembly.Load(File.ReadAllBytes(candidate));
                            }
                        }
                    }
                    finally
                    {
                        lock (_resolving) { _resolving.Remove(shortName); }
                    }
                }
                catch { }
                return null;
            };
        }

        public static int RunAllTests()
        {
            _passed = 0;
            _failed = 0;

            Console.WriteLine("=================================================================");
            Console.WriteLine("  UI, DIALOGS, LIFECYCLE & EDGE-CASE QA SUITE");
            Console.WriteLine("=================================================================");

            // Run all WinForms tests on a dedicated STA thread so they work in any PowerShell host
            Exception staFatal = null;
            var thread = new Thread(() =>
            {
                try
                {
                    Application.EnableVisualStyles();
                    Run("1. PluginMetadata_IconsDecodeToValid32And80Png", Test_PluginMetadata_Icons);
                    Run("2. Control_FreshProfileInit_NoNullSettings_WelcomeShown", Test_Control_FreshProfileInit);
                    Run("3. Control_Interfaces_GitHubAndHelp", Test_Control_Interfaces);
                    Run("4. Control_NavigationAndExtremeResize_ZeroSplitterCrash", Test_Control_NavigationAndResize);
                    Run("5. Control_NewSolutionTargetBar_NoTemplates_AndWorkspaceBanner", Test_Control_NewSolutionTargetBar);
                    Run("6. Control_RenderSchemaPlan_NullPartialAndFull", Test_Control_RenderSchemaPlan);
                    Run("7. Control_PerTableAssistantChatAndClear", Test_Control_PerTableAssistantChat);
                    Run("8. Control_DisconnectedStatusAndClearChat", Test_Control_DisconnectedAndClearChat);
                    Run("9. Dialog_SettingsDialog_NullAndPopulatedSave", Test_Dialog_Settings);
                    Run("10. Dialog_DiffPreviewDialog_EmptyAndDeletions", Test_Dialog_DiffPreview);
                    Run("11. Dialog_SolutionHistoryDialog_OfflineNullAndPopulated", Test_Dialog_SolutionHistory);
                    Run("12. Dialog_CleanSolutionDialog_DefaultsAndResize", Test_Dialog_CleanSolution);
                    Run("13. Dialog_DeploySolution_AndReapplyPublisherPrefix", Test_Dialog_DeploySolution_AndReapplyPrefix);
                }
                catch (Exception ex)
                {
                    staFatal = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (staFatal != null)
            {
                _failed++;
                Console.WriteLine("[FAIL] STA Runner Fatal Error: " + staFatal);
            }

            // Non-UI functional & edge-case tests
            Run("14. SchemaJsonParser_CleanParseSanitizeAndDeltaEdgeCases", Test_SchemaJsonParser_EdgeCases);
            Run("15. ModificationValidator_NullEmptyErrorsAndValidations", Test_ModificationValidator_EdgeCases);
            Run("16. AiService_NullAndMissingApiKeyValidation", Test_AiService_Validation);
            Run("17. SolutionHistoryService_LineDiffAndPlanRoundTrip", Test_SolutionHistoryService_RoundTrip);

            Console.WriteLine("-----------------------------------------------------------------");
            Console.WriteLine(string.Format("  UI & EDGE-CASE SUMMARY: {0} Passed, {1} Failed", _passed, _failed));
            Console.WriteLine("=================================================================");

            return _failed;
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name + " -> " + ex.Message);
                if (ex.InnerException != null)
                {
                    Console.WriteLine("       Inner: " + ex.InnerException.Message);
                }
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception("Assertion failed: " + message);
        }

        private static T GetField<T>(object target, string fieldName)
        {
            var f = target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
            Assert(f != null, "Private field not found: " + fieldName);
            return (T)f.GetValue(target);
        }

        private static object InvokeMethod(object target, string methodName, params object[] args)
        {
            var m = target.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance);
            Assert(m != null, "Private method not found: " + methodName);
            try
            {
                return m.Invoke(target, args);
            }
            catch (TargetInvocationException tie)
            {
                if (tie.InnerException != null) throw tie.InnerException;
                throw;
            }
        }

        private static Form CreateOffscreenHost(Control child, int width = 1280, int height = 800)
        {
            var f = new Form
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
                Size = new Size(width, height),
                ShowInTaskbar = false
            };
            child.Dock = DockStyle.Fill;
            f.Controls.Add(child);
            f.Show();
            Application.DoEvents();
            return f;
        }

        private static SolutionPlan BuildSamplePlan()
        {
            var tblAccount = new TablePlan
            {
                SchemaName = "ai_vehicle",
                DisplayName = "Vehicle",
                PluralName = "Vehicles",
                Description = "Fleet vehicles",
                PrimaryAttributeName = "ai_name",
                PrimaryAttributeDisplayName = "Vehicle Name",
                IsSelected = true,
                Action = ComponentAction.Create,
                ViewColumns = new List<string> { "ai_name", "ai_plate", "ai_status" }
            };
            tblAccount.Attributes.Add(new AttributePlan { SchemaName = "ai_name", DisplayName = "Vehicle Name", DataType = "Text", IsRequired = true, MaxLength = 100 });
            tblAccount.Attributes.Add(new AttributePlan { SchemaName = "ai_plate", DisplayName = "License Plate", DataType = "Text", IsRequired = true, MaxLength = 30 });
            tblAccount.Attributes.Add(new AttributePlan { SchemaName = "ai_status", DisplayName = "Status", DataType = "Choice", ChoiceOptions = new List<string> { "Available", "In Maintenance", "Retired" } });
            tblAccount.ClientScripts.Add(new ClientScriptPlan
            {
                ScriptName = "ai_vehicle_scripts.js",
                DisplayName = "Vehicle Scripts",
                TargetTable = "ai_vehicle",
                JavaScriptCode = "function ai_vehicle_onLoad(ctx) { console.log('loaded'); }"
            });

            var tblTrip = new TablePlan
            {
                SchemaName = "ai_trip",
                DisplayName = "Trip Log",
                PluralName = "Trip Logs",
                Description = "Vehicle trip records",
                PrimaryAttributeName = "ai_tripname",
                PrimaryAttributeDisplayName = "Trip Name",
                IsSelected = true,
                Action = ComponentAction.Update
            };
            tblTrip.Attributes.Add(new AttributePlan { SchemaName = "ai_tripname", DisplayName = "Trip Name", DataType = "Text", IsRequired = true });
            tblTrip.Attributes.Add(new AttributePlan { SchemaName = "ai_vehicleid", DisplayName = "Vehicle", DataType = "Lookup", LookupTargetTable = "ai_vehicle" });
            tblTrip.Relationships.Add(new RelationshipPlan
            {
                ParentTable = "ai_vehicle",
                ChildTable = "ai_trip",
                LookupAttributeSchemaName = "ai_vehicleid",
                LookupAttributeDisplayName = "Vehicle"
            });

            var plan = new SolutionPlan
            {
                Solution = new SolutionMetadataPlan
                {
                    DisplayName = "Fleet Management",
                    UniqueName = "FleetManagement",
                    PublisherPrefix = "ai",
                    PublisherName = "AI Architect",
                    Version = "1.0.0.0"
                },
                Summary = "Fleet tracking solution with vehicles and trip logs.",
                Tables = new List<TablePlan> { tblAccount, tblTrip }
            };
            return plan;
        }

        private static void Test_PluginMetadata_Icons()
        {
            var attrs = typeof(TextToSolutionPlugin).GetCustomAttributes(typeof(ExportMetadataAttribute), false)
                .Cast<ExportMetadataAttribute>()
                .ToDictionary(a => a.Name, a => a.Value != null ? a.Value.ToString() : string.Empty, StringComparer.OrdinalIgnoreCase);

            Assert(attrs.ContainsKey("SmallImageBase64") && !string.IsNullOrWhiteSpace(attrs["SmallImageBase64"]), "SmallImageBase64 metadata must not be empty");
            Assert(attrs.ContainsKey("BigImageBase64") && !string.IsNullOrWhiteSpace(attrs["BigImageBase64"]), "BigImageBase64 metadata must not be empty");

            using (var msSmall = new MemoryStream(Convert.FromBase64String(attrs["SmallImageBase64"])))
            using (var bmpSmall = new Bitmap(msSmall))
            {
                Assert(bmpSmall.Width == 32 && bmpSmall.Height == 32,
                    string.Format("Small icon must be 32x32, got {0}x{1}", bmpSmall.Width, bmpSmall.Height));
            }

            using (var msBig = new MemoryStream(Convert.FromBase64String(attrs["BigImageBase64"])))
            using (var bmpBig = new Bitmap(msBig))
            {
                Assert(bmpBig.Width == 80 && bmpBig.Height == 80,
                    string.Format("Big icon must be 80x80, got {0}x{1}", bmpBig.Width, bmpBig.Height));
            }
        }

        private static void Test_Control_FreshProfileInit()
        {
            using (var ctrl = new TextToSolutionControl())
            using (var host = CreateOffscreenHost(ctrl))
            {
                // Regression test for Tanguy's exact NullReferenceException report:
                // Even if TextToSolutionControl.Load never fires, _settings must be non-null
                // and the welcome message must be rendered.
                var settings = GetField<PluginSettings>(ctrl, "_settings");
                Assert(settings != null, "_settings was null on freshly instantiated TextToSolutionControl!");
                Assert(!string.IsNullOrWhiteSpace(settings.AiProvider), "Default AiProvider must not be empty");
                Assert(!string.IsNullOrWhiteSpace(settings.GeminiModel), "Default GeminiModel must not be empty");
                Assert(!string.IsNullOrWhiteSpace(settings.ClaudeModel), "Default ClaudeModel must not be empty");

                var rtbChat = GetField<RichTextBox>(ctrl, "_rtbChat");
                Assert(rtbChat != null && rtbChat.TextLength > 0, "Welcome chat banner was not initialized!");

                var btnSend = GetField<Button>(ctrl, "_btnSend");
                Assert(btnSend != null && btnSend.Enabled, "Generate Solution Schema button should be enabled");

                var tsbDeploy = GetField<ToolStripButton>(ctrl, "_tsbDeploy");
                Assert(tsbDeploy != null && !tsbDeploy.Enabled, "Deploy button must be disabled before a schema is loaded");
            }
        }

        private static void Test_Control_Interfaces()
        {
            using (var ctrl = new TextToSolutionControl())
            {
                var gh = ctrl as IGitHubPlugin;
                Assert(gh != null, "Control must implement IGitHubPlugin");
                Assert(gh.UserName == "YounessXD", "Unexpected GitHub UserName: " + gh.UserName);
                Assert(gh.RepositoryName == "Text-To-Solution", "Unexpected GitHub RepositoryName: " + gh.RepositoryName);

                var help = ctrl as IHelpPlugin;
                Assert(help != null, "Control must implement IHelpPlugin");
                Assert(help.HelpUrl != null && help.HelpUrl.StartsWith("https://github.com/YounessXD/Text-To-Solution"),
                    "Unexpected HelpUrl: " + help.HelpUrl);

                var about = ctrl as IAboutPlugin;
                Assert(about != null, "Control must implement IAboutPlugin");
            }
        }

        private static void Test_Control_NavigationAndResize()
        {
            using (var ctrl = new TextToSolutionControl())
            using (var host = CreateOffscreenHost(ctrl, 1280, 800))
            {
                var navButtons = GetField<Dictionary<string, Button>>(ctrl, "_navButtons");
                Assert(navButtons != null && navButtons.Count >= 4, "Expected at least 4 nav rail buttons");

                var sizes = new[]
                {
                    new Size(420, 320),
                    new Size(1920, 1080),
                    new Size(800, 600),
                    new Size(1366, 768),
                    new Size(520, 420),
                    new Size(1280, 800)
                };

                foreach (var sz in sizes)
                {
                    host.Size = sz;
                    Application.DoEvents();
                    foreach (var kv in navButtons)
                    {
                        kv.Value.PerformClick();
                        Application.DoEvents();
                    }
                }
            }
        }

        private static void Test_Control_NewSolutionTargetBar()
        {
            using (var ctrl = new TextToSolutionControl())
            using (var host = CreateOffscreenHost(ctrl))
            {
                var pnlChat = GetField<Panel>(ctrl, "_pnlViewChat");
                var btnSend = GetField<Button>(ctrl, "_btnSend");
                var txtName = GetField<TextBox>(ctrl, "_txtNewSolName");
                var txtPrefix = GetField<TextBox>(ctrl, "_txtNewSolPrefix");
                var txtVer = GetField<TextBox>(ctrl, "_txtNewSolVersion");

                // Confirm childish starter template buttons are completely removed
                var extraButtons = FindControls<Button>(pnlChat).Where(b => b != btnSend).ToList();
                Assert(extraButtons.Count == 0, "Expected 0 template buttons in New Solution view, found " + extraButtons.Count);

                Assert(txtName != null && txtPrefix != null && txtVer != null, "Target Solution Identity inputs must exist");
                Assert(!string.IsNullOrWhiteSpace(txtPrefix.Text), "Default publisher prefix must be populated");
                Assert(txtVer.Text == "1.0.0.0", "Default version should be 1.0.0.0");

                // Verify Workspace banner reflects rendered plan & enables Review & Deploy CTA
                var btnWsDeploy = GetField<Button>(ctrl, "_btnWorkspaceDeploy");
                var lblWsTitle = GetField<Label>(ctrl, "_lblWorkspaceSolTitle");
                var lblWsMeta = GetField<Label>(ctrl, "_lblWorkspaceSolMeta");
                Assert(!btnWsDeploy.Enabled, "Workspace Deploy button must be disabled before a plan is loaded");

                var plan = BuildSamplePlan();
                InvokeMethod(ctrl, "RenderSchemaPlan", new object[] { plan });
                Application.DoEvents();

                Assert(btnWsDeploy.Enabled, "Workspace Deploy button must be enabled after RenderSchemaPlan");
                Assert(lblWsTitle.Text.Contains("Fleet Management (FleetManagement)"), "Workspace banner title mismatch: " + lblWsTitle.Text);
                Assert(lblWsMeta.Text.Contains("ai_"), "Workspace banner meta should show publisher prefix: " + lblWsMeta.Text);
            }
        }

        private static void Test_Dialog_DeploySolution_AndReapplyPrefix()
        {
            var plan = BuildSamplePlan();
            // Add a standard table to ensure ReapplyPublisherPrefix never touches standard Dataverse names
            plan.Tables.Add(new TablePlan
            {
                SchemaName = "account",
                DisplayName = "Account",
                PrimaryAttributeName = "name",
                Attributes = new List<AttributePlan>
                {
                    new AttributePlan { SchemaName = "name", DisplayName = "Name", DataType = "Text" },
                    new AttributePlan { SchemaName = "ai_rating", DisplayName = "Rating", DataType = "Text" }
                }
            });

            using (var dlg = new DeploySolutionDialog(plan, "DEV Sandbox", false))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-32000, -32000);
                dlg.Show();
                Application.DoEvents();

                var txtDisp = GetField<TextBox>(dlg, "_txtDisplayName");
                var txtUniq = GetField<TextBox>(dlg, "_txtUniqueName");
                var txtPfx = GetField<TextBox>(dlg, "_txtPrefix");
                var btnDeploy = GetField<Button>(dlg, "_btnDeploy");

                // Verify Deploy button is inside visible client area
                var pt = dlg.PointToClient(btnDeploy.PointToScreen(Point.Empty));
                Assert(pt.X >= 0 && pt.X + btnDeploy.Width <= dlg.ClientSize.Width && pt.Y >= 0 && pt.Y + btnDeploy.Height <= dlg.ClientSize.Height,
                    "DeploySolutionDialog deploy button must be fully visible inside client bounds");

                // Edit DisplayName -> UniqueName auto-syncs; change Prefix to 'acme'
                txtDisp.Text = "Acme Fleet Pro";
                txtPfx.Text = "acme";
                Application.DoEvents();
                Assert(txtUniq.Text == "AcmeFleetPro", "UniqueName should auto-sync to AcmeFleetPro, got " + txtUniq.Text);

                InvokeMethod(dlg, "BtnDeploy_Click", new object[] { dlg, EventArgs.Empty });
                Assert(dlg.SolutionDisplayName == "Acme Fleet Pro", "DisplayName not captured");
                Assert(dlg.SolutionUniqueName == "AcmeFleetPro", "UniqueName not captured");
                Assert(dlg.PublisherPrefix == "acme", "Prefix not captured");
            }

            // Test ReapplyPublisherPrefix across custom tables, lookups, scripts, views, and standard tables
            SchemaJsonParser.ReapplyPublisherPrefix(plan, "ai", "acme");
            Assert(plan.Solution.PublisherPrefix == "acme", "Solution prefix should be acme");
            Assert(plan.Tables[0].SchemaName == "acme_vehicle", "Custom table prefix not updated: " + plan.Tables[0].SchemaName);
            Assert(plan.Tables[0].PrimaryAttributeName == "acme_name", "Primary attr prefix not updated");
            Assert(plan.Tables[0].Attributes[1].SchemaName == "acme_plate", "Custom attribute prefix not updated");
            Assert(plan.Tables[0].ViewColumns[0] == "acme_name", "View column prefix not updated");
            Assert(plan.Tables[0].ClientScripts[0].ScriptName == "acme_vehicle_scripts.js", "ScriptName prefix not updated");
            Assert(plan.Tables[1].Relationships[0].ParentTable == "acme_vehicle", "Relationship ParentTable not updated");
            Assert(plan.Tables[1].Relationships[0].LookupAttributeSchemaName == "acme_vehicleid", "Relationship lookup attr not updated");
            Assert(plan.Tables[2].SchemaName == "account", "Standard table 'account' must NOT be prefixed!");
            Assert(plan.Tables[2].Attributes[0].SchemaName == "name", "Standard attr 'name' must NOT be prefixed!");
            Assert(plan.Tables[2].Attributes[1].SchemaName == "acme_rating", "Custom attr on standard table must be re-prefixed!");
        }

        private static void Test_Control_RenderSchemaPlan()
        {
            using (var ctrl = new TextToSolutionControl())
            using (var host = CreateOffscreenHost(ctrl))
            {
                // 1. Null plan must not crash
                InvokeMethod(ctrl, "RenderSchemaPlan", new object[] { null });
                InvokeMethod(ctrl, "UpdateDiffSummary");

                // 2. Partial plan with null Solution & null Tables must not crash
                InvokeMethod(ctrl, "RenderSchemaPlan", new object[] { new SolutionPlan { Solution = null, Tables = null } });
                InvokeMethod(ctrl, "UpdateDiffSummary");

                // 3. Full multi-table plan
                var plan = BuildSamplePlan();
                InvokeMethod(ctrl, "RenderSchemaPlan", new object[] { plan });
                Application.DoEvents();

                var tree = GetField<TreeView>(ctrl, "_treeSchema");
                Assert(tree.Nodes.Count > 0, "Schema TreeView should be populated");

                var clbTargets = GetField<CheckedListBox>(ctrl, "_clbTargetTables");
                Assert(clbTargets.Items.Count >= 2, "Target tables list should include both sample tables");

                var txtDisp = GetField<TextBox>(ctrl, "_txtSolDisplayName");
                Assert(txtDisp.Text == "Fleet Management", "Solution display name mismatch: " + txtDisp.Text);

                // Select every node in tree to test inspector rendering
                SelectAllTreeNodes(tree, tree.Nodes);
                InvokeMethod(ctrl, "UpdateDiffSummary");
            }
        }

        private static void SelectAllTreeNodes(TreeView tv, TreeNodeCollection nodes)
        {
            foreach (TreeNode node in nodes)
            {
                tv.SelectedNode = node;
                Application.DoEvents();
                if (node.Nodes.Count > 0)
                {
                    SelectAllTreeNodes(tv, node.Nodes);
                }
            }
        }

        private static void Test_Control_PerTableAssistantChat()
        {
            using (var ctrl = new TextToSolutionControl())
            using (var host = CreateOffscreenHost(ctrl))
            {
                var plan = BuildSamplePlan();
                InvokeMethod(ctrl, "RenderSchemaPlan", new object[] { plan });
                Application.DoEvents();

                var convs = GetField<Dictionary<string, List<AssistantChatTurn>>>(ctrl, "_assistantConversations");
                convs["ai_vehicle"] = new List<AssistantChatTurn>
                {
                    new AssistantChatTurn { Role = "user", Message = "Move plate to 2 columns" },
                    new AssistantChatTurn { Role = "assistant", Message = "Updated section layout to 2 columns." }
                };

                var btnNewChat = GetField<Button>(ctrl, "_btnNewAssistantChat");
                Assert(btnNewChat != null, "New Chat button should exist");
                btnNewChat.PerformClick();
                Application.DoEvents();

                var rtbAssistant = GetField<RichTextBox>(ctrl, "_rtbAssistantChat");
                Assert(rtbAssistant != null, "Assistant chat RichTextBox should exist");
            }
        }

        private static void Test_Control_DisconnectedAndClearChat()
        {
            using (var ctrl = new TextToSolutionControl())
            using (var host = CreateOffscreenHost(ctrl))
            {
                InvokeMethod(ctrl, "UpdateConnectionStatus");
                var tslStatus = GetField<ToolStripLabel>(ctrl, "_tslConnectionStatus");
                Assert(tslStatus != null && tslStatus.Text.IndexOf("Not Connected", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Expected 'Not Connected' status label when disconnected, got: " + (tslStatus != null ? tslStatus.Text : "null"));

                InvokeMethod(ctrl, "TsbClearChat_Click", new object[] { ctrl, EventArgs.Empty });
                var rtbChat = GetField<RichTextBox>(ctrl, "_rtbChat");
                Assert(rtbChat.TextLength > 0, "Clear Chat should reset with welcome message");
            }
        }

        private static void Test_Dialog_Settings()
        {
            // 1. Null settings -> defaults
            using (var dlg = new SettingsDialog(null))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-32000, -32000);
                dlg.Show();
                Application.DoEvents();

                Assert(dlg.CurrentSettings != null, "SettingsDialog.CurrentSettings must never be null");
                Assert(dlg.CurrentSettings.AiProvider == "Gemini", "Default provider should be Gemini");
                Assert(dlg.CurrentSettings.GeminiModel == "gemini-3.5-flash-lite", "Default Gemini model mismatch");
                Assert(dlg.CurrentSettings.ClaudeModel == "claude-sonnet-5-5", "Default Claude model mismatch");
                Assert(dlg.CurrentSettings.DefaultPublisherPrefix == "ai", "Default prefix should be 'ai'");

                foreach (var chk in FindControls<CheckBox>(dlg))
                {
                    chk.Checked = true;
                    chk.Checked = false;
                }
                dlg.Close();
            }

            // 2. Populated Claude settings + Save click
            var initial = new PluginSettings
            {
                AiProvider = "Claude",
                GeminiApiKey = "  gem-test  ",
                GeminiModel = "gemini-3.8-flash",
                GeminiThinkingLevel = "LOW",
                ClaudeApiKey = "  sk-ant-test  ",
                ClaudeModel = "claude-opus-5-5",
                DefaultPublisherPrefix = "  ACME  ",
                DefaultPublisherName = "  Acme Corp  "
            };
            using (var dlg = new SettingsDialog(initial))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-32000, -32000);
                dlg.Show();
                Application.DoEvents();

                InvokeMethod(dlg, "BtnSave_Click", new object[] { dlg, EventArgs.Empty });
                Assert(dlg.CurrentSettings.AiProvider == "Claude", "Saved provider should be Claude");
                Assert(dlg.CurrentSettings.ClaudeApiKey == "sk-ant-test", "Claude API key should be trimmed");
                Assert(dlg.CurrentSettings.DefaultPublisherPrefix == "acme", "Prefix should be trimmed & lowercased");
                Assert(dlg.CurrentSettings.DefaultPublisherName == "Acme Corp", "Publisher name should be trimmed");
            }
        }

        private static void Test_Dialog_DiffPreview()
        {
            // 1. Null ChangeSet -> No-Op, Confirm disabled
            using (var dlg = new DiffPreviewDialog(null, null))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-32000, -32000);
                dlg.Show();
                Application.DoEvents();

                var btnConfirm = GetField<Button>(dlg, "_btnConfirm");
                Assert(!btnConfirm.Enabled, "Confirm button must be disabled when ChangeSet has 0 changes");
                dlg.Close();
            }

            // 2. ChangeSet with deletion + null entry + clarifications
            var cs = new ChangeSet { TableLogicalName = "ai_vehicle" };
            cs.Changes.Add(null);
            cs.Changes.Add(new PlannedChange
            {
                Type = ChangeType.RemoveField,
                Scope = ModificationScope.MainForm,
                TargetElement = "ai_plate",
                Description = "Remove ai_plate from Main Form",
                IsDeletion = true
            });
            cs.Changes.Add(new PlannedChange
            {
                Type = ChangeType.UpsertBusinessRule,
                Scope = ModificationScope.BusinessRules,
                TargetElement = "br_lock_plate",
                Description = "Lock plate when status is Retired"
            });

            using (var dlg = new DiffPreviewDialog(cs, new List<string> { "Assuming active status is 100000000" }))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-32000, -32000);
                dlg.Show();
                Application.DoEvents();

                var btnConfirm = GetField<Button>(dlg, "_btnConfirm");
                var lv = GetField<ListView>(dlg, "_lvChanges");
                Assert(btnConfirm.Enabled, "Confirm button should be enabled when valid changes exist");
                Assert(lv.Items.Count == 2, "Expected 2 ListView items (null entry skipped), got " + lv.Items.Count);
                dlg.Size = new Size(1000, 700);
                Application.DoEvents();
                dlg.Close();
            }
        }

        private static void Test_Dialog_SolutionHistory()
        {
            // 1. Completely null / offline state
            using (var dlg = new SolutionHistoryDialog(null, null, null, null))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-32000, -32000);
                dlg.Show();
                Application.DoEvents();
                dlg.Size = new Size(1100, 720);
                Application.DoEvents();
                dlg.Close();
            }

            // 2. With populated plan & table
            var plan = BuildSamplePlan();
            using (var dlg = new SolutionHistoryDialog(null, plan, plan.Tables[0], null))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-32000, -32000);
                dlg.Show();
                Application.DoEvents();

                var cmb = GetField<ComboBox>(dlg, "_cmbTableFilter");
                Assert(cmb.Items.Count >= 3, "Table filter should contain All + 2 tables");
                for (int i = 0; i < cmb.Items.Count; i++)
                {
                    cmb.SelectedIndex = i;
                    Application.DoEvents();
                }
                dlg.Close();
            }
        }

        private static void Test_Dialog_CleanSolution()
        {
            using (var dlg = new CleanSolutionDialog(null, null))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-32000, -32000);
                dlg.Show();
                Application.DoEvents();

                var txtSol = GetField<TextBox>(dlg, "_txtSolutionUniqueName");
                var txtPfx = GetField<TextBox>(dlg, "_txtPrefix");
                Assert(txtSol.Text == "MyCustomSolution", "CleanSolutionDialog default solution mismatch: " + txtSol.Text);
                Assert(txtPfx.Text == "ai", "CleanSolutionDialog default prefix mismatch: " + txtPfx.Text);
                dlg.Close();
            }
        }

        private static void Test_SchemaJsonParser_EdgeCases()
        {
            Assert(SchemaJsonParser.CleanJsonString(null) == string.Empty, "CleanJsonString(null) should return empty");
            Assert(SchemaJsonParser.CleanJsonString("   ") == string.Empty, "CleanJsonString(whitespace) should return empty");
            Assert(SchemaJsonParser.CleanJsonString("Here is JSON:\n```json\n{\"a\":1}\n```\nThanks!") == "{\"a\":1}",
                "CleanJsonString should strip fences and prose");

            bool threwOnEmpty = false;
            try { SchemaJsonParser.Parse("   "); }
            catch (InvalidOperationException) { threwOnEmpty = true; }
            Assert(threwOnEmpty, "Parse(empty) must throw InvalidOperationException");

            // ParseTable with null attribute schema name & .js file
            var parsedTable = SchemaJsonParser.ParseTable(
                "{\"schemaName\":\"ai_Événement!\",\"primaryAttributeName\":\"ai_Nom\",\"attributes\":[{\"displayName\":\"NoSchema\"},{\"schemaName\":\"bad.js\"},{\"schemaName\":\"ai_Montant\",\"dataType\":\"Money\"}],\"relationships\":[null]}");
            Assert(parsedTable != null, "ParseTable returned null");
            Assert(parsedTable.SchemaName == "ai_evenement", "SanitizeSchemaName failed: " + parsedTable.SchemaName);
            Assert(parsedTable.Attributes.Count == 1 && parsedTable.Attributes[0].SchemaName == "ai_montant",
                "ParseTable should strip null-schema & .js attributes safely");

            // SanitizePlan with null Solution & null list items
            var messyPlan = new SolutionPlan
            {
                Solution = null,
                Tables = new List<TablePlan>
                {
                    null,
                    new TablePlan
                    {
                        SchemaName = "ai_Order",
                        Attributes = new List<AttributePlan>
                        {
                            null,
                            new AttributePlan { SchemaName = null },
                            new AttributePlan { SchemaName = "ai_Total", DataType = "Money" }
                        },
                        Relationships = new List<RelationshipPlan> { null }
                    }
                }
            };
            SchemaJsonParser.SanitizePlan(messyPlan);
            Assert(messyPlan.Tables.Count == 1 && messyPlan.Tables[0].SchemaName == "ai_order",
                "SanitizePlan should handle nulls gracefully");

            // ApplyAssistantDelta on null plan
            var updated = SchemaJsonParser.ApplyAssistantDelta(
                "{\"summary\":\"Added table\",\"tables\":[{\"schemaName\":\"ai_item\",\"action\":\"Create\",\"displayName\":\"Item\",\"attributes\":[{\"schemaName\":\"ai_title\",\"action\":\"Create\",\"displayName\":\"Title\",\"dataType\":\"Text\"}]}]}",
                null);
            Assert(updated != null && updated.Tables != null && updated.Tables.Count == 1,
                "ApplyAssistantDelta(null plan) should initialize plan and add table");
        }

        private static void Test_ModificationValidator_EdgeCases()
        {
            // 1. Null response
            var r1 = ModificationValidator.ValidateMainFormResponse(null, null, null);
            Assert(r1.HasErrors, "Null response must produce validation error");

            // 2. Missing MainForm
            var r2 = ModificationValidator.ValidateMainFormResponse(new MainFormDesiredStateResponse { MainForm = null }, null, null);
            Assert(r2.HasErrors, "Missing MainForm must produce validation error");

            // 3. Unknown field + row wider than section columns
            var plan = BuildSamplePlan();
            var badResp = new MainFormDesiredStateResponse
            {
                MainForm = new MainFormContract
                {
                    Tabs = new List<FormTabContract>
                    {
                        new FormTabContract
                        {
                            Name = "tab_general",
                            Sections = new List<FormSectionContract>
                            {
                                new FormSectionContract
                                {
                                    Name = "sec_info",
                                    Columns = 1,
                                    Rows = new List<List<string>>
                                    {
                                        new List<string> { "ai_name", "nonexistent_col" }
                                    }
                                }
                            }
                        }
                    }
                }
            };
            var r3 = ModificationValidator.ValidateMainFormResponse(badResp, plan.Tables[0], plan.Tables);
            Assert(r3.Errors.Count == 2, "Expected 2 errors (width + unknown field), got " + r3.Errors.Count);

            // 4. Valid response referencing declared newAttribute
            var goodResp = new MainFormDesiredStateResponse
            {
                NewAttributes = new List<NewAttributeContract>
                {
                    new NewAttributeContract { LogicalName = "ai_vin", DisplayName = "VIN", DataType = "Text" }
                },
                MainForm = new MainFormContract
                {
                    Tabs = new List<FormTabContract>
                    {
                        new FormTabContract
                        {
                            Name = "tab_general",
                            Sections = new List<FormSectionContract>
                            {
                                new FormSectionContract
                                {
                                    Name = "sec_info",
                                    Columns = 2,
                                    Rows = new List<List<string>>
                                    {
                                        new List<string> { "ai_name", "ai_vin" }
                                    }
                                }
                            }
                        }
                    }
                }
            };
            var r4 = ModificationValidator.ValidateMainFormResponse(goodResp, plan.Tables[0], plan.Tables);
            Assert(r4.IsValid, "Valid response with newAttribute failed validation: " + string.Join("; ", r4.Errors));
        }

        private static void Test_AiService_Validation()
        {
            var svc = new AiService();

            ExpectAsyncException<ArgumentNullException>(() => svc.GenerateSolutionAsync("Build CRM", null), "GenerateSolutionAsync(null settings)");
            ExpectAsyncException<ArgumentException>(() => svc.GenerateSolutionAsync("   ", new PluginSettings()), "GenerateSolutionAsync(empty prompt)");
            ExpectAsyncException<InvalidOperationException>(() => svc.GenerateSolutionAsync("Build CRM", new PluginSettings { AiProvider = "Gemini", GeminiApiKey = "" }), "GenerateSolutionAsync(missing Gemini key)");
            ExpectAsyncException<InvalidOperationException>(() => svc.GenerateSolutionAsync("Build CRM", new PluginSettings { AiProvider = "Claude", ClaudeApiKey = "" }), "GenerateSolutionAsync(missing Claude key)");

            ExpectAsyncException<ArgumentNullException>(() => svc.TestConnectionAsync(null), "TestConnectionAsync(null)");
            ExpectAsyncException<ArgumentException>(() => svc.TestConnectionAsync(new PluginSettings { AiProvider = "Gemini", GeminiApiKey = "" }), "TestConnectionAsync(empty Gemini key)");
            ExpectAsyncException<ArgumentException>(() => svc.TestConnectionAsync(new PluginSettings { AiProvider = "Claude", ClaudeApiKey = "" }), "TestConnectionAsync(empty Claude key)");

            ExpectAsyncException<ArgumentException>(() => svc.FetchAvailableGeminiModelsAsync("  "), "FetchAvailableGeminiModelsAsync(empty)");
            ExpectAsyncException<ArgumentException>(() => svc.FetchAvailableClaudeModelsAsync("  "), "FetchAvailableClaudeModelsAsync(empty)");

            ExpectAsyncException<ArgumentNullException>(() => svc.ModifySolutionPlanWithAiAsync(null, null, "x", new PluginSettings()), "ModifySolutionPlanWithAiAsync(null plan)");
            ExpectAsyncException<ArgumentNullException>(() => svc.ModifySolutionPlanWithAiAsync(new SolutionPlan(), null, "x", null), "ModifySolutionPlanWithAiAsync(null settings)");
            ExpectAsyncException<InvalidOperationException>(() => svc.ModifySolutionPlanWithAiAsync(new SolutionPlan { Solution = null }, null, "Add field", new PluginSettings { AiProvider = "Gemini", GeminiApiKey = "" }), "ModifySolutionPlanWithAiAsync(null Solution + missing key)");

            ExpectAsyncException<ArgumentNullException>(() => svc.PlanMainFormModificationAsync(null, null, "x", new PluginSettings()), "PlanMainFormModificationAsync(null table)");
            ExpectAsyncException<ArgumentNullException>(() => svc.PlanMainFormModificationAsync(new TablePlan(), null, "x", null), "PlanMainFormModificationAsync(null settings)");
        }

        private static void ExpectAsyncException<TEx>(Func<Task> action, string label) where TEx : Exception
        {
            try
            {
                action().GetAwaiter().GetResult();
            }
            catch (TEx)
            {
                return;
            }
            catch (Exception ex)
            {
                throw new Exception(string.Format("{0}: expected {1} but got {2}: {3}", label, typeof(TEx).Name, ex.GetType().Name, ex.Message));
            }
            throw new Exception(string.Format("{0}: expected {1} but no exception was thrown", label, typeof(TEx).Name));
        }

        private static void Test_SolutionHistoryService_RoundTrip()
        {
            var emptyDiff = SolutionHistoryService.ComputeLineDiff(null, null);
            Assert(emptyDiff != null, "ComputeLineDiff(null, null) returned null");

            var diff = SolutionHistoryService.ComputeLineDiff("Line1\nLine2\nLine3", "Line1\nLine2Modified\nLine3\nLine4");
            Assert(diff.Any(d => d.Type == DiffLineType.Removed && d.Text == "Line2"), "Expected Removed Line2");
            Assert(diff.Any(d => d.Type == DiffLineType.Added && d.Text == "Line2Modified"), "Expected Added Line2Modified");
            Assert(diff.Any(d => d.Type == DiffLineType.Added && d.Text == "Line4"), "Expected Added Line4");

            var plan = BuildSamplePlan();
            string json = SolutionHistoryService.SerializeSolutionPlan(plan);
            var restored = SchemaJsonParser.Parse(json);
            Assert(restored != null && restored.Solution != null && restored.Solution.UniqueName == "FleetManagement",
                "Plan JSON round-trip failed");
            Assert(restored.Tables != null && restored.Tables.Count == 2,
                "Plan JSON round-trip table count mismatch");
        }

        private static IEnumerable<T> FindControls<T>(Control root) where T : Control
        {
            if (root == null) yield break;
            foreach (Control c in root.Controls)
            {
                if (c is T) yield return (T)c;
                foreach (var child in FindControls<T>(c))
                {
                    yield return child;
                }
            }
        }
    }
}
