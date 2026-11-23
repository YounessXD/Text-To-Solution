using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services;
using DataverseAI.TextToSolution.AppCode.Services.Modification;
using ChangeType = DataverseAI.TextToSolution.AppCode.Models.Modification.ChangeType;

namespace DataverseAI.TextToSolution.Tests
{
    public static class XmlPatcherTests
    {
        private const string RealisticFormXml = @"<form>
  <tabs>
    <tab name=""tab_general"" verticallayout=""true"" id=""{11111111-1111-1111-1111-111111111111}"" IsUserDefined=""0"">
      <labels>
        <label description=""General"" languagecode=""1033"" />
        <label description=""Général"" languagecode=""1036"" />
      </labels>
      <columns>
        <column width=""100%"">
          <sections>
            <section name=""sec_main"" showlabel=""true"" showbar=""false"" columns=""3"" id=""{22222222-2222-2222-2222-222222222222}"" IsUserDefined=""0"">
              <labels>
                <label description=""Main Information"" languagecode=""1033"" />
              </labels>
              <rows>
                <row>
                  <cell id=""{33333333-3333-3333-3333-333333333331}"" showlabel=""true"">
                    <labels>
                      <label description=""Account Name"" languagecode=""1033"" />
                    </labels>
                    <control id=""name"" classid=""{4273EDBD-AC1D-40d3-9FB2-095C621B552D}"" datafieldname=""name"" />
                  </cell>
                  <cell id=""{33333333-3333-3333-3333-333333333332}"" showlabel=""true"">
                    <labels>
                      <label description=""Account Number"" languagecode=""1033"" />
                    </labels>
                    <control id=""accountnumber"" classid=""{4273EDBD-AC1D-40d3-9FB2-095C621B552D}"" datafieldname=""accountnumber"" />
                  </cell>
                  <cell id=""{33333333-3333-3333-3333-333333333333}"" showlabel=""false"" userspacer=""true"">
                    <labels>
                      <label description="""" languagecode=""1033"" />
                    </labels>
                  </cell>
                </row>
                <row>
                  <cell id=""{33333333-3333-3333-3333-333333333334}"" showlabel=""true"">
                    <labels>
                      <label description=""Email"" languagecode=""1033"" />
                    </labels>
                    <control id=""emailaddress1"" classid=""{ADA2203E-B4CD-49be-9DDF-234642B43B52}"" datafieldname=""emailaddress1"" />
                  </cell>
                  <cell id=""{33333333-3333-3333-3333-333333333335}"" showlabel=""false"" userspacer=""true"">
                    <labels>
                      <label description="""" languagecode=""1033"" />
                    </labels>
                  </cell>
                  <cell id=""{33333333-3333-3333-3333-333333333336}"" showlabel=""false"" userspacer=""true"">
                    <labels>
                      <label description="""" languagecode=""1033"" />
                    </labels>
                  </cell>
                </row>
              </rows>
            </section>
            <section name=""sec_details"" showlabel=""true"" showbar=""false"" columns=""1"" id=""{22222222-2222-2222-2222-222222222223}"" IsUserDefined=""0"">
              <labels>
                <label description=""Details"" languagecode=""1033"" />
              </labels>
              <rows>
                <row>
                  <cell id=""{33333333-3333-3333-3333-333333333337}"" showlabel=""true"">
                    <labels>
                      <label description=""Description"" languagecode=""1033"" />
                    </labels>
                    <control id=""description"" classid=""{E0DECE4B-6FC8-4a8f-A065-082708572369}"" datafieldname=""description"" />
                  </cell>
                </row>
                <row>
                  <cell id=""{33333333-3333-3333-3333-333333333338}"" showlabel=""true"" colspan=""1"" rowspan=""6"">
                    <labels>
                      <label description=""Contacts"" languagecode=""1033"" />
                    </labels>
                    <control id=""subgrid_contacts"" classid=""{E7A81278-8635-4d06-9730-E4E39BD7D8B0}"" indicationOfWebResource=""true"">
                      <parameters>
                        <TargetEntityType>contact</TargetEntityType>
                        <ViewId>{00000000-0000-0000-00aa-000010001004}</ViewId>
                        <RelationshipName>contact_customer_accounts</RelationshipName>
                      </parameters>
                    </control>
                  </cell>
                </row>
              </rows>
            </section>
          </sections>
        </column>
      </columns>
    </tab>
  </tabs>
  <header id=""{44444444-4444-4444-4444-444444444444}"" columns=""1111"">
    <rows>
      <row>
        <cell id=""{55555555-5555-5555-5555-555555555551}"" showlabel=""true"">
          <labels>
            <label description=""Status"" languagecode=""1033"" />
          </labels>
          <control id=""header_statuscode"" classid=""{5D686742-AB42-42b1-AC80-5F3E0338F0B8}"" datafieldname=""statuscode"" />
        </cell>
      </row>
    </rows>
  </header>
  <footer id=""{66666666-6666-6666-6666-666666666666}"">
    <rows>
      <row>
        <cell id=""{77777777-7777-7777-7777-777777777771}"">
          <labels>
            <label description=""Record Status"" languagecode=""1033"" />
          </labels>
          <control id=""footer_statecode"" classid=""{3EF39988-22BB-4f0b-BBBE-64B5A3748AEE}"" datafieldname=""statecode"" />
        </cell>
      </row>
    </rows>
  </footer>
  <formLibraries>
    <Library name=""dxc_custom_scripts.js"" libraryUniqueId=""{88888888-8888-8888-8888-888888888888}"" />
  </formLibraries>
  <events>
    <event name=""onload"" application=""true"" active=""true"">
      <Handlers>
        <Handler functionName=""onFormLoad"" libraryName=""dxc_custom_scripts.js"" handlerUniqueId=""{99999999-9999-9999-9999-999999999999}"" enabled=""true"" passExecutionContext=""true"" />
      </Handlers>
    </event>
  </events>
  <Navigation>
    <NavBar>
      <NavBarByRelationshipItem RelationshipName=""contact_customer_accounts"" Id=""navContacts"" Sequence=""10"" Area=""Info"" />
    </NavBar>
  </Navigation>
</form>";

        public static int RunAllTests()
        {
            int passed = 0;
            int failed = 0;

            Action<bool, string> assert = delegate(bool condition, string testName)
            {
                if (condition)
                {
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine("  [PASS] " + testName);
                    passed++;
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("  [FAIL] " + testName);
                    failed++;
                }
                Console.ResetColor();
            };

            Console.WriteLine("=== Running Surgical XML Patcher Round-Trip Tests ===");

            var deployer = new DataverseDeploymentService(null, (m, l) => { }, (p, s) => { });
            var table = new TablePlan
            {
                SchemaName = "account",
                DisplayName = "Account",
                Attributes = new List<AttributePlan>
                {
                    new AttributePlan { SchemaName = "name", DisplayName = "Account Name", DataType = "Text" },
                    new AttributePlan { SchemaName = "accountnumber", DisplayName = "Account Number", DataType = "Text" },
                    new AttributePlan { SchemaName = "emailaddress1", DisplayName = "Email", DataType = "Text" },
                    new AttributePlan { SchemaName = "description", DisplayName = "Description", DataType = "Text" }
                }
            };
            var plan = new SolutionPlan();

            // -------------------------------------------------------------
            // TEST 1: Identity / No-op Patch preserves entire XML document
            // -------------------------------------------------------------
            var doc1 = XDocument.Parse(RealisticFormXml);
            string baselineXml1 = doc1.ToString(SaveOptions.DisableFormatting);

            var emptyChangeSet = new ChangeSet { TableLogicalName = "account" };
            bool modified1 = deployer.ApplyMainFormChangeSetToXml(doc1, emptyChangeSet, table, plan);

            assert(!modified1, "Test 1a: Identity patch reports modified == false");
            assert(doc1.ToString(SaveOptions.DisableFormatting) == baselineXml1, "Test 1b: Identity patch leaves XML 100% byte-identical");

            // -------------------------------------------------------------
            // TEST 2: Single Move (emailaddress1 to sec_details)
            // Header, footer, events, formLibraries, Navigation must remain 100% identical!
            // -------------------------------------------------------------
            var doc2 = XDocument.Parse(RealisticFormXml);
            var headerBefore = doc2.Descendants("header").FirstOrDefault() != null ? doc2.Descendants("header").First().ToString() : "";
            var footerBefore = doc2.Descendants("footer").FirstOrDefault() != null ? doc2.Descendants("footer").First().ToString() : "";
            var librariesBefore = doc2.Descendants("formLibraries").FirstOrDefault() != null ? doc2.Descendants("formLibraries").First().ToString() : "";
            var eventsBefore = doc2.Descendants("events").FirstOrDefault() != null ? doc2.Descendants("events").First().ToString() : "";
            var navBefore = doc2.Descendants("Navigation").FirstOrDefault() != null ? doc2.Descendants("Navigation").First().ToString() : "";

            var moveChangeSet = new ChangeSet
            {
                TableLogicalName = "account",
                Changes = new List<PlannedChange>
                {
                    new PlannedChange
                    {
                        Type = ChangeType.PlaceRow,
                        Scope = ModificationScope.MainForm,
                        TargetElement = "emailaddress1",
                        Description = "Place row [emailaddress1] in section 'sec_details'",
                        Metadata = new List<string> { "emailaddress1" }
                    }
                }
            };

            bool modified2 = deployer.ApplyMainFormChangeSetToXml(doc2, moveChangeSet, table, plan);
            assert(modified2, "Test 2a: Move field reports modified == true");

            // Verify unmodeled sections preserved
            var headerAfter = doc2.Descendants("header").FirstOrDefault() != null ? doc2.Descendants("header").First().ToString() : "";
            var footerAfter = doc2.Descendants("footer").FirstOrDefault() != null ? doc2.Descendants("footer").First().ToString() : "";
            var librariesAfter = doc2.Descendants("formLibraries").FirstOrDefault() != null ? doc2.Descendants("formLibraries").First().ToString() : "";
            var eventsAfter = doc2.Descendants("events").FirstOrDefault() != null ? doc2.Descendants("events").First().ToString() : "";
            var navAfter = doc2.Descendants("Navigation").FirstOrDefault() != null ? doc2.Descendants("Navigation").First().ToString() : "";

            assert(headerBefore == headerAfter, "Test 2b: <header> is 100% byte-identical after surgical move");
            assert(footerBefore == footerAfter, "Test 2c: <footer> is 100% byte-identical after surgical move");
            assert(librariesBefore == librariesAfter, "Test 2d: <formLibraries> is 100% byte-identical after surgical move");
            assert(eventsBefore == eventsAfter, "Test 2e: <events> (handlers & parameters) is 100% byte-identical after surgical move");
            assert(navBefore == navAfter, "Test 2f: <Navigation> is 100% byte-identical after surgical move");

            // Verify cell arrived in sec_details
            var secDetails2 = doc2.Descendants("section").FirstOrDefault(s => (string)s.Attribute("name") == "sec_details");
            bool emailInDetails = secDetails2 != null && secDetails2.Descendants("control").Any(c => (string)c.Attribute("datafieldname") == "emailaddress1");
            assert(emailInDetails, "Test 2g: emailaddress1 exists in sec_details");

            // Verify cell removed from sec_main
            var secMain2 = doc2.Descendants("section").FirstOrDefault(s => (string)s.Attribute("name") == "sec_main");
            bool emailInMain = secMain2 != null && secMain2.Descendants("control").Any(c => (string)c.Attribute("datafieldname") == "emailaddress1");
            assert(!emailInMain, "Test 2h: emailaddress1 was detached from sec_main");

            // -------------------------------------------------------------
            // TEST 3: Row Cell Ordering with Empty Spacer Cells
            // In a 3-column section, placing 2 fields must pad exactly 1 spacer cell
            // -------------------------------------------------------------
            var doc3 = XDocument.Parse(RealisticFormXml);
            var padChangeSet = new ChangeSet
            {
                TableLogicalName = "account",
                Changes = new List<PlannedChange>
                {
                    new PlannedChange
                    {
                        Type = ChangeType.PlaceRow,
                        Scope = ModificationScope.MainForm,
                        TargetElement = "name, accountnumber",
                        Description = "Place row [name, accountnumber] in section 'sec_main'",
                        Metadata = new List<string> { "name", "accountnumber" }
                    }
                }
            };
            deployer.ApplyMainFormChangeSetToXml(doc3, padChangeSet, table, plan);

            var secMain3 = doc3.Descendants("section").FirstOrDefault(s => (string)s.Attribute("name") == "sec_main");
            var placedRow = secMain3 != null ? secMain3.Descendants("row").LastOrDefault() : null;
            var cells = placedRow != null ? placedRow.Elements("cell").ToList() : new List<XElement>();

            assert(cells.Count == 3, "Test 3a: Row in 3-column section contains exactly 3 cells");
            assert(cells.Count == 3 && (string)cells[2].Attribute("userspacer") == "true", "Test 3b: Third cell in 2-field row is padded with userspacer='true'");

            // -------------------------------------------------------------
            // TEST 4: Subgrid Placement as Full Dedicated Row
            // Subgrid must occupy a dedicated <row> with colspan matching section columns
            // -------------------------------------------------------------
            var doc4 = XDocument.Parse(RealisticFormXml);
            var subgridChangeSet = new ChangeSet
            {
                TableLogicalName = "account",
                Changes = new List<PlannedChange>
                {
                    new PlannedChange
                    {
                        Type = ChangeType.CreateSubgrid,
                        Scope = ModificationScope.MainForm,
                        TargetElement = "subgrid_invoices",
                        Description = "Add subgrid 'Invoices' in section 'sec_main' for entity 'invoice'",
                        Metadata = new FormSubgridContract
                        {
                            Name = "subgrid_invoices",
                            Label = "Invoices",
                            TargetEntity = "invoice",
                            RelationshipName = "account_invoices"
                        }
                    }
                }
            };
            deployer.ApplyMainFormChangeSetToXml(doc4, subgridChangeSet, table, plan);

            var secMain4 = doc4.Descendants("section").FirstOrDefault(s => (string)s.Attribute("name") == "sec_main");
            var subgridRow = secMain4 != null ? secMain4.Descendants("row")
                .FirstOrDefault(r => r.Descendants("control").Any(c => (string)c.Attribute("id") == "subgrid_invoices")) : null;

            assert(subgridRow != null, "Test 4a: Subgrid exists inside target section sec_main");
            assert(subgridRow != null && subgridRow.Elements("cell").Count() == 1, "Test 4b: Subgrid occupies its own dedicated row (1 cell)");
            var subCell = subgridRow != null ? subgridRow.Element("cell") : null;
            assert(subCell != null && (string)subCell.Attribute("colspan") == "3", "Test 4c: Subgrid cell has colspan='3' matching section columns");

            // -------------------------------------------------------------
            // TEST 5: Attribute Rename, Type Conversion (Choice ClassID), & HTML5 Dashboard Embedding
            // -------------------------------------------------------------
            var doc5 = XDocument.Parse(RealisticFormXml);
            var multiChangeSet = new ChangeSet
            {
                TableLogicalName = "account",
                Changes = new List<PlannedChange>
                {
                    new PlannedChange
                    {
                        Type = ChangeType.UpdateAttribute,
                        Scope = ModificationScope.Metadata,
                        TargetElement = "name",
                        Description = "Rename Account Name to شعبة الملف",
                        Metadata = new UpdatedAttributeContract { LogicalName = "name", DisplayName = "شعبة الملف" }
                    },
                    new PlannedChange
                    {
                        Type = ChangeType.RecreateAttribute,
                        Scope = ModificationScope.Metadata,
                        TargetElement = "accountnumber",
                        Description = "Convert accountnumber to Choice [1, 2, 4]",
                        Metadata = new NewAttributeContract { LogicalName = "accountnumber", DisplayName = "Note de gestion", DataType = "Choice", ChoiceOptions = new List<string> { "1", "2", "4" } }
                    },
                    new PlannedChange
                    {
                        Type = ChangeType.CreateHtmlDashboard,
                        Scope = ModificationScope.MainForm,
                        TargetElement = "dxc_deadline_dashboard.html",
                        TargetSection = "sec_details",
                        Description = "Embed HTML5 Appeal Deadline Dashboard",
                        Metadata = new AtomicOperationContract { Op = "create_html_dashboard_webresource", Target = "dxc_deadline_dashboard.html", DisplayName = "أجال الطعن" }
                    }
                }
            };
            bool mod5 = deployer.ApplyMainFormChangeSetToXml(doc5, multiChangeSet, table, plan);
            assert(mod5, "Test 5a: Multi-action XML patch reports modified == true");

            var nameCell5 = doc5.Descendants("cell").FirstOrDefault(c => c.Descendants("control").Any(ctrl => (string)ctrl.Attribute("datafieldname") == "name"));
            string nameLabel5 = nameCell5 != null ? (string)nameCell5.Descendants("label").First().Attribute("description") : "";
            assert(nameLabel5 == "شعبة الملف", "Test 5b: UpdateAttribute updates cell label description to 'شعبة الملف' in form XML");

            var accNumCtrl5 = doc5.Descendants("control").FirstOrDefault(ctrl => (string)ctrl.Attribute("datafieldname") == "accountnumber");
            assert(accNumCtrl5 != null && (string)accNumCtrl5.Attribute("classid") == "{3EF39988-22BB-4f0b-BBBE-64B5A3748AEE}", "Test 5c: RecreateAttribute updates control classid to Choice Picklist ClassID");

            var dashCtrl5 = doc5.Descendants("control").FirstOrDefault(ctrl => (string)ctrl.Attribute("classid") == "{9FDF5F91-88B1-47f4-AD53-C11EFC01A01D}");
            assert(dashCtrl5 != null && dashCtrl5.Descendants("Url").Any(u => u.Value == "dxc_deadline_dashboard.html"), "Test 5d: CreateHtmlDashboard embeds HTML5 WebResource control in section");

            // -------------------------------------------------------------
            // TEST 6: Surgical View Column Positioning (2nd Column Preserving All Existing Columns + Auto-Heal)
            // -------------------------------------------------------------
            var parcTable = new TablePlan
            {
                SchemaName = "dxc_parcindustriel",
                DisplayName = "Parc Industriel",
                PrimaryAttributeName = "dxc_name",
                Attributes = new List<AttributePlan>
                {
                    new AttributePlan { SchemaName = "dxc_name", DisplayName = "Nom du Parc Industriel", DataType = "Text" },
                    new AttributePlan { SchemaName = "dxc_codeparc", DisplayName = "Code Unique du Parc", DataType = "Text" },
                    new AttributePlan { SchemaName = "dxc_region", DisplayName = "Région", DataType = "Choice", ChoiceOptions = new List<string> { "Casablanca-Settat", "Rabat-Salé-Kénitra" } },
                    new AttributePlan { SchemaName = "dxc_superficietotale", DisplayName = "Superficie Totale (ha)", DataType = "Decimal" },
                    new AttributePlan { SchemaName = "dxc_budgetamenagement", DisplayName = "Budget d'Aménagement Alloué (MAD)", DataType = "Money" },
                    new AttributePlan { SchemaName = "dxc_capacitemaxentreprises", DisplayName = "Capacité mini", DataType = "WholeNumber" },
                    new AttributePlan { SchemaName = "dxc_dateinauguration", DisplayName = "Date d'Inauguration", DataType = "DateTime" }
                }
            };

            string viewLayout6 = @"<grid name=""resultset"" jump=""dxc_name"" select=""1"" icon=""1"" preview=""1"">
  <row name=""result"" id=""dxc_parcindustrielid"">
    <cell name=""dxc_name"" width=""200"" />
    <cell name=""dxc_codeparc"" width=""140"" />
    <cell name=""dxc_region"" width=""140"" />
    <cell name=""dxc_superficietotale"" width=""120"" />
    <cell name=""dxc_budgetamenagement"" width=""130"" />
    <cell name=""dxc_capacitemaxentreprises"" width=""115"" />
    <cell name=""createdon"" width=""125"" />
  </row>
</grid>";
            string viewFetch6 = @"<fetch version=""1.0"" output-format=""xml-platform"" mapping=""logical"">
  <entity name=""dxc_parcindustriel"">
    <attribute name=""dxc_parcindustrielid"" />
    <attribute name=""dxc_name"" />
    <attribute name=""dxc_codeparc"" />
    <attribute name=""dxc_region"" />
    <attribute name=""dxc_superficietotale"" />
    <attribute name=""dxc_budgetamenagement"" />
    <attribute name=""dxc_capacitemaxentreprises"" />
    <attribute name=""createdon"" />
    <filter type=""and"">
      <condition attribute=""statecode"" operator=""eq"" value=""0"" />
    </filter>
  </entity>
</fetch>";

            var move2ndOp = new AtomicOperationContract
            {
                Op = "view_insert_or_move_column_at_position",
                Target = "Capacité mini",
                ColumnPosition = 2
            };
            DataverseAtomicArsenal.ApplySurgicalViewPatch(parcTable, move2ndOp, ref viewLayout6, ref viewFetch6, null);

            var cells6 = XDocument.Parse(viewLayout6).Descendants("cell").Select(c => (string)c.Attribute("name")).ToList();
            assert(cells6.Count == 7, "Test 6a: Moving 'Capacité mini' to 2nd column preserves all 7 existing columns without wiping");
            assert(cells6[0] == "dxc_name" && cells6[1] == "dxc_capacitemaxentreprises" && cells6[2] == "dxc_codeparc", "Test 6b: 'Capacité mini' (dxc_capacitemaxentreprises) is placed at index 1 (2nd column) right after dxc_name");

            // Test 6c: Auto-healing a custom view that was previously wiped down to only 2 business columns
            string wipedLayout = @"<grid name=""resultset"" jump=""dxc_name"" select=""1"" icon=""1"" preview=""1"">
  <row name=""result"" id=""dxc_parcindustrielid"">
    <cell name=""dxc_name"" width=""200"" />
    <cell name=""dxc_capacitemaxentreprises"" width=""115"" />
    <cell name=""createdon"" width=""125"" />
  </row>
</grid>";
            string wipedFetch = viewFetch6;
            DataverseAtomicArsenal.ApplySurgicalViewPatch(parcTable, move2ndOp, ref wipedLayout, ref wipedFetch, null);
            var healedCells = XDocument.Parse(wipedLayout).Descendants("cell").Select(c => (string)c.Attribute("name")).ToList();
            assert(healedCells.Count >= 6 && healedCells[1] == "dxc_capacitemaxentreprises", "Test 6c: Auto-heals previously wiped custom view and keeps 'Capacité mini' at 2nd column");

            // -------------------------------------------------------------
            // TEST 7: View FetchXML Filtering (Date Range, Choice Option Resolution & OR Group)
            // -------------------------------------------------------------
            var dateFilterOp = new AtomicOperationContract
            {
                Op = "view_add_date_range_filter",
                Target = "Date d'Inauguration",
                StartDate = "2026-01-01",
                EndDate = "2026-12-31"
            };
            DataverseAtomicArsenal.ApplySurgicalViewPatch(parcTable, dateFilterOp, ref viewLayout6, ref viewFetch6, null);

            var choiceFilterOp = new AtomicOperationContract
            {
                Op = "view_add_filter_condition",
                Target = "Région",
                FilterOperator = "eq",
                FilterValue = "Rabat-Salé-Kénitra"
            };
            DataverseAtomicArsenal.ApplySurgicalViewPatch(parcTable, choiceFilterOp, ref viewLayout6, ref viewFetch6, null);

            var fDoc7 = XDocument.Parse(viewFetch6);
            var conds7 = fDoc7.Descendants("condition").ToList();
            bool hasStartDate = conds7.Any(c => (string)c.Attribute("attribute") == "dxc_dateinauguration" && (string)c.Attribute("operator") == "on-or-after" && (string)c.Attribute("value") == "2026-01-01");
            bool hasEndDate = conds7.Any(c => (string)c.Attribute("attribute") == "dxc_dateinauguration" && (string)c.Attribute("operator") == "on-or-before" && (string)c.Attribute("value") == "2026-12-31");
            bool hasChoiceInt = conds7.Any(c => (string)c.Attribute("attribute") == "dxc_region" && (string)c.Attribute("operator") == "eq" && (string)c.Attribute("value") == "100000001");
            assert(hasStartDate && hasEndDate, "Test 7a: view_add_date_range_filter adds on-or-after and on-or-before conditions to FetchXML");
            assert(hasChoiceInt, "Test 7b: view_add_filter_condition resolves Choice label 'Rabat-Salé-Kénitra' to OptionSet integer value 100000001");

            // -------------------------------------------------------------
            // TEST 8: Unbinding last Form Event Handler removes empty <event> AND <events> (FormXML XSD compliance)
            // -------------------------------------------------------------
            var doc8 = XDocument.Parse(@"<form>
  <tabs><tab name=""tab_general""><columns><column width=""100%""><sections><section name=""sec_main""><rows /></section></sections></column></columns></tab></tabs>
  <formLibraries><Library name=""dxc_parcindustriel_scripts.js"" libraryUniqueId=""{11111111-1111-1111-1111-111111111111}"" /></formLibraries>
  <events>
    <event name=""onload"" application=""false"" active=""true"">
      <Handlers>
        <Handler functionName=""dxc_parcindustriel_onLoad"" libraryName=""dxc_parcindustriel_scripts.js"" handlerUniqueId=""{22222222-2222-2222-2222-222222222222}"" enabled=""true"" parameters="""" passExecutionContext=""true"" />
      </Handlers>
    </event>
  </events>
</form>");
            var unbindCs8 = new ChangeSet { TableLogicalName = "dxc_parcindustriel" };
            unbindCs8.Changes.Add(new PlannedChange
            {
                Type = ChangeType.UnbindFormEvent,
                Scope = ModificationScope.MainForm,
                TargetElement = "dxc_parcindustriel_onLoad",
                IsDeletion = true,
                Metadata = new AtomicOperationContract { Op = "unbind_form_event", FunctionName = "dxc_parcindustriel_onLoad", EventType = "onload" }
            });
            bool mod8 = deployer.ApplyMainFormChangeSetToXml(doc8, unbindCs8, parcTable, plan);
            assert(mod8 && !doc8.Descendants("Handler").Any() && !doc8.Descendants("event").Any() && !doc8.Descendants("events").Any(),
                "Test 8a: Unbinding the last form handler removes empty <event> and empty <events> container to satisfy Dataverse FormXML XSD");

            Console.WriteLine(string.Format("=== XML Patcher Tests Complete: {0} Passed, {1} Failed ===", passed, failed));
            return failed;
        }
    }
}
