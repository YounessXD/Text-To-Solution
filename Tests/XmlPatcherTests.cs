using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using DataverseAI.TextToSolution.AppCode.Models;
using DataverseAI.TextToSolution.AppCode.Models.Modification;
using DataverseAI.TextToSolution.AppCode.Models.Modification.Contracts;
using DataverseAI.TextToSolution.AppCode.Services;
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

            Console.WriteLine(string.Format("=== XML Patcher Tests Complete: {0} Passed, {1} Failed ===", passed, failed));
            return failed;
        }
    }
}
