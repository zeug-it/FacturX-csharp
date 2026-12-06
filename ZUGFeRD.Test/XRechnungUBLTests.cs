/*
 * Licensed to the Apache Software Foundation (ASF) under one
 * or more contributor license agreements.  See the NOTICE file
 * distributed with this work for additional information
 * regarding copyright ownership.  The ASF licenses this file
 * to you under the Apache License, Version 2.0 (the
 * "License"); you may not use this file except in compliance
 * with the License.  You may obtain a copy of the License at
 *
 *   http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing,
 * software distributed under the License is distributed on an
 * "AS IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY
 * KIND, either express or implied.  See the License for the
 * specific language governing permissions and limitations
 * under the License.
 */
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZUGFeRD;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace ZUGFeRD.Test
{
    [TestClass]
    public class XRechnungUBLTests : TestBase
    {
        private InvoiceProvider _InvoiceProvider = new InvoiceProvider();
        private ZUGFeRDVersion _Version = ZUGFeRDVersion.Version23;
        private static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
        private static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

        
        [TestMethod]
        public void TestUblWriterWritesOneClassificationPerCode()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems[0].AddDesignatedProductClassification(DesignatedProductClassificationClassCodes.HS, null, "1234", "First");
            desc.TradeLineItems[0].AddDesignatedProductClassification(DesignatedProductClassificationClassCodes.HS, "2023", "5678", "Second");

            XDocument document = _SaveUblDocument(desc);
            _AssertUblSchemaValid(document);
            var classifications = document.Descendants(Cac + "CommodityClassification").ToArray();
            Assert.HasCount(2, classifications);
            var codes = classifications.Select(c => c.Elements(Cbc + "ItemClassificationCode").Single()).ToArray();
            CollectionAssert.AreEqual(new[] { "1234", "5678" }, codes.Select(c => c.Value).ToArray());
            Assert.AreEqual("HS", (string?)codes[0].Attribute("listID"));
            Assert.AreEqual("2023", (string?)codes[1].Attribute("listVersionID"));
        }


        [TestMethod]
        public void TestUblWriterUsesDocumentReferenceForCreditNoteProject()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.Type = InvoiceType.CreditNote;
            desc.SpecifiedProcuringProject = new SpecifiedProcuringProject { ID = "P1", Name = "Project" };

            XDocument document = _SaveUblDocument(desc);
            _AssertUblSchemaValid(document);
            Assert.IsEmpty(document.Root!.Elements(Cac + "ProjectReference"));
            var project = document.Root!.Elements(Cac + "AdditionalDocumentReference").Single();
            Assert.AreEqual("50", (string?)project.Element(Cbc + "DocumentTypeCode"));
            Assert.AreEqual("P1", (string?)project.Element(Cbc + "ID"));
        }


        [TestMethod]
        [DataRow("no account")]
        [DataRow("no payment code")]
        [DataRow("creditor accounts")]
        [DataRow("creditor accounts without payment code")]
        [DataRow("debtor account")]
        public void TestUblWriterWritesCreditNotePaymentDueDateOnce(string payment)
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.Type = InvoiceType.CreditNote;
            desc.AddTradePaymentTerms("", new DateTime(2026, 1, 15));

            bool hasCreditorAccounts = payment is "creditor accounts" or "creditor accounts without payment code";
            bool hasNoPaymentCode = payment is "no payment code" or "creditor accounts without payment code";
            if (hasCreditorAccounts)
            {
                desc.AddCreditorFinancialAccount("DE02120300000000202051", "BYLADEM1001");
            }
            else
            {
                desc.CreditorBankAccounts.Clear();
            }
            if (hasNoPaymentCode)
            {
                desc.PaymentMeans = null;
            }
            if (payment == "debtor account")
            {
                desc.SetPaymentMeansSepaDirectDebit("DE98ZZZ09999999999", "MANDATE");
                desc.AddDebitorFinancialAccount("DE02120300000000202051", "BYLADEM1001");
            }

            XDocument document = _SaveUblDocument(desc);
            var dueDates = document.Root!.Elements(Cac + "PaymentMeans")
                .SelectMany(p => p.Elements(Cbc + "PaymentDueDate")).ToArray();
            Assert.HasCount(1, dueDates);
            Assert.AreEqual("2026-01-15", dueDates[0].Value);
            if (hasNoPaymentCode)
            {
                Assert.IsTrue(document.Root!.Elements(Cac + "PaymentMeans")
                    .All(p => (string?)p.Element(Cbc + "PaymentMeansCode") == "1"));
            }
            _AssertUblSchemaValid(document);
        }


        [TestMethod]
        public void TestUblWriterWritesAllPrecedingInvoiceReferences()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.AddInvoiceReferencedDocument("INV-1", new DateTime(2025, 12, 1));
            desc.AddInvoiceReferencedDocument("INV-2", new DateTime(2025, 12, 2));

            XDocument document = _SaveUblDocument(desc);
            var references = document.Root!.Elements(Cac + "BillingReference")
                .Select(r => r.Elements(Cac + "InvoiceDocumentReference").Single()).ToArray();
            CollectionAssert.AreEqual(new[] { "INV-1", "INV-2" }, references.Select(r => (string?)r.Element(Cbc + "ID")).ToArray());
            CollectionAssert.AreEqual(new[] { "2025-12-01", "2025-12-02" }, references.Select(r => (string?)r.Element(Cbc + "IssueDate")).ToArray());
            _AssertUblSchemaValid(document);
        }


        [TestMethod]
        public void TestUblWriterUsesDepartmentAsContactPoint()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.SetSellerContact(name: " ", orgunit: "Accounts", emailAddress: "accounts@example.com", phoneno: "+491234567");

            XDocument document = _SaveUblDocument(desc);
            Assert.AreEqual("Accounts", (string?)document.Root!.Element(Cac + "AccountingSupplierParty")?
                .Element(Cac + "Party")?.Element(Cac + "Contact")?.Element(Cbc + "Name"));
            _AssertUblSchemaValid(document);
        }


        [TestMethod]
        public void TestUblWriterUsesPartyNameAndVatIdForTaxRepresentative()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.SellerTaxRepresentative = new Party { Name = "Tax Representative", Country = CountryCodes.DE };
            desc.AddSellerTaxRepresentativeTaxRegistration("123456789", TaxRegistrationSchemeID.FC);
            desc.AddSellerTaxRepresentativeTaxRegistration("DE999999999", TaxRegistrationSchemeID.VA);

            XDocument document = _SaveUblDocument(desc);
            var representative = document.Root!.Elements(Cac + "TaxRepresentativeParty").Single();
            Assert.AreEqual("Tax Representative", (string?)representative.Element(Cac + "PartyName")?.Element(Cbc + "Name"));
            Assert.IsNull(representative.Element(Cac + "PartyLegalEntity"));
            var taxScheme = representative.Elements(Cac + "PartyTaxScheme").Single();
            Assert.AreEqual("DE999999999", (string?)taxScheme.Element(Cbc + "CompanyID"));
            Assert.AreEqual("VAT", (string?)taxScheme.Element(Cac + "TaxScheme")?.Element(Cbc + "ID"));
            _AssertUblSchemaValid(document);
        }


        [TestMethod]
        public void TestUblWriterOnlyWritesVatRegistrationForBuyer()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.AddBuyerTaxRegistration("123456789", TaxRegistrationSchemeID.FC);
            desc.AddBuyerTaxRegistration("DE999999999", TaxRegistrationSchemeID.VA);

            XDocument document = _SaveUblDocument(desc);
            var buyer = document.Root!.Element(Cac + "AccountingCustomerParty")!.Element(Cac + "Party")!;
            CollectionAssert.AreEqual(new[] { "DE999999999" }, buyer.Elements(Cac + "PartyTaxScheme")
                .Select(t => (string?)t.Element(Cbc + "CompanyID")).ToArray());
            _AssertUblSchemaValid(document);
        }


        [TestMethod]
        public void TestUblWriterOnlyWritesInvoicedObjectReferencesAtLineLevel()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems[0].AddAdditionalReferencedDocument("ignored", AdditionalReferencedDocumentTypeCode.ReferenceDocument, code: ReferenceTypeCodes.ON);
            desc.TradeLineItems[0].AddAdditionalReferencedDocument("object", AdditionalReferencedDocumentTypeCode.InvoiceDataSheet, code: ReferenceTypeCodes.ON);

            XDocument document = _SaveUblDocument(desc);
            var references = document.Root!.Elements(Cac + "InvoiceLine").First().Elements(Cac + "DocumentReference").ToArray();
            Assert.HasCount(1, references);
            Assert.AreEqual("object", (string?)references[0].Element(Cbc + "ID"));
            Assert.AreEqual("130", (string?)references[0].Element(Cbc + "DocumentTypeCode"));
            _AssertUblSchemaValid(document);
        }


        [TestMethod]
        public void TestUblWriterWritesOneMandateForFirstDebtorAccount()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.CreditorBankAccounts.Clear();
            desc.SetPaymentMeansSepaDirectDebit("DE98ZZZ09999999999", "MANDATE");
            desc.AddDebitorFinancialAccount("DE02120300000000202051", "BYLADEM1001");
            desc.AddDebitorFinancialAccount("DE89370400440532013000", "COBADEFFXXX");

            XDocument document = _SaveUblDocument(desc);
            var mandates = document.Root!.Elements(Cac + "PaymentMeans").Elements(Cac + "PaymentMandate").ToArray();
            Assert.HasCount(1, mandates);
            Assert.AreEqual("MANDATE", (string?)mandates[0].Element(Cbc + "ID"));
            Assert.AreEqual("DE02120300000000202051", (string?)mandates[0].Element(Cac + "PayerFinancialAccount")?.Element(Cbc + "ID"));
            _AssertUblSchemaValid(document);
        }


        [TestMethod]
        [DataRow(InvoiceType.Invoice)]
        [DataRow(InvoiceType.CreditNote)]
        public void TestUblWriterRoundTripsPreviouslyOmittedTerms(InvoiceType type)
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.Type = type;
            desc.Payee = new Party
            {
                Name = "Factoring AG",
                ID = new GlobalID(null, "PAYEE-1"),
                SpecifiedLegalOrganization = new LegalOrganization(GlobalIDSchemeIdentifiers.GLN, "4000001987658")
            }; // BG-10
            desc.Taxes[0].TaxPointDate = new DateTime(2018, 3, 1); // BT-7
            desc.SellerOrderReferencedDocument = new SellerOrderReferencedDocument { ID = "SO-1" }; // BT-14 without BT-13
            desc.AddAdditionalReferencedDocument("ATT-1", AdditionalReferencedDocumentTypeCode.ReferenceDocument,
                name: "Timesheet", uriID: "https://example.com/timesheet.pdf"); // BT-124
            TradeLineItem line = desc.TradeLineItems[0];
            line.SetOrderReferencedDocument(null, null, "7"); // BT-132
            line.AddReceivableSpecifiedTradeAccountingAccount("LINE-COST"); // BT-133
            line.NetUnitPrice = 9m;
            line.AddTradeAllowance(CurrencyCodes.EUR, null, 0.9m, "Rabatt", AllowanceReasonCodes.Discount); // BT-148 only on the line
            line.OriginTradeCountry = CountryCodes.CN; // BT-159

            XDocument document = _SaveUblDocument(desc);
            _AssertUblSchemaValid(document);
            Assert.AreEqual("#REG#", ((string?)document.Root!.Elements(Cbc + "Note").ElementAt(1))?.Substring(0, 5)); // BT-21/22
            Assert.AreEqual("NA", (string?)document.Root!.Element(Cac + "OrderReference")?.Element(Cbc + "ID"));

            using MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(document.ToString()));
            InvoiceDescriptor loaded = InvoiceDescriptor.Load(stream);

            Assert.AreEqual("Factoring AG", loaded.Payee?.Name);
            Assert.AreEqual("PAYEE-1", loaded.Payee?.ID?.ID);
            Assert.AreEqual("4000001987658", loaded.Payee?.SpecifiedLegalOrganization?.ID?.ID);
            Assert.AreEqual(new DateTime(2018, 3, 1), loaded.Taxes[0].TaxPointDate);
            Assert.AreEqual("SO-1", loaded.SellerOrderReferencedDocument?.ID);
            Assert.IsTrue(string.IsNullOrEmpty(loaded.OrderNo));
            Assert.AreEqual(SubjectCodes.REG, loaded.Notes[1].SubjectCode);
            Assert.AreEqual("https://example.com/timesheet.pdf", loaded.AdditionalReferencedDocuments.Single(d => d.ID == "ATT-1").URIID);
            TradeLineItem loadedLine = loaded.TradeLineItems[0];
            Assert.AreEqual("7", loadedLine.BuyerOrderReferencedDocument?.LineID);
            Assert.AreEqual("LINE-COST", loadedLine.ReceivableSpecifiedTradeAccountingAccounts.Single().TradeAccountID);
            Assert.AreEqual(9.9m, loadedLine.GrossUnitPrice);
            Assert.AreEqual("4012345001235", loadedLine.GlobalID?.ID); // BT-157
            Assert.AreEqual(GlobalIDSchemeIdentifiers.EAN, loadedLine.GlobalID?.SchemeID);
            Assert.AreEqual(CountryCodes.CN, loadedLine.OriginTradeCountry);
        }


        [TestMethod]
        [DataRow(DateTypeCodes.InvoiceDate, "3")]
        [DataRow(DateTypeCodes.DeliveryDate, "35")]
        [DataRow(DateTypeCodes.PaymentDate, "432")]
        public void TestUblWriterRoundTripsVatPointDateCode(DateTypeCodes code, string ublCode)
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.Taxes[0].DueDateTypeCode = code; // BT-8

            XDocument document = _SaveUblDocument(desc);
            _AssertUblSchemaValid(document);
            Assert.AreEqual(ublCode, (string?)document.Root!.Element(Cac + "InvoicePeriod")?.Element(Cbc + "DescriptionCode"));

            using MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(document.ToString()));
            Assert.AreEqual(code, InvoiceDescriptor.Load(stream).Taxes[0].DueDateTypeCode);
        }


        private XDocument _SaveUblDocument(InvoiceDescriptor descriptor)
        {
            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            return XDocument.Load(stream);
        }


        private static void _AssertUblSchemaValid(XDocument document)
        {
            string archivePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
                "documentation", "xRechnung", "XRechnung 3.0.1", "validator-configuration-xrechnung_3.0.1_2023-09-22.zip"));
            string documentName = document.Root!.Name.LocalName;
            string schemaName = $"UBL-{documentName}-2.1.xsd";
            const string commonPath = "resources/ubl/2.1/xsd/common/";
            string mainSchemaPath = $"resources/ubl/2.1/xsd/maindoc/{schemaName}";
            DirectoryInfo temp = Directory.CreateTempSubdirectory();
            try
            {
                using ZipArchive archive = ZipFile.OpenRead(archivePath);
                DirectoryInfo common = temp.CreateSubdirectory("common");
                DirectoryInfo maindoc = temp.CreateSubdirectory("maindoc");
                foreach (ZipArchiveEntry entry in archive.Entries.Where(e => e.FullName.StartsWith(commonPath, StringComparison.Ordinal) &&
                    e.Name.EndsWith(".xsd", StringComparison.Ordinal)))
                {
                    entry.ExtractToFile(Path.Combine(common.FullName, entry.Name));
                }

                string schemaPath = Path.Combine(maindoc.FullName, schemaName);
                archive.GetEntry(mainSchemaPath)!.ExtractToFile(schemaPath);
                XmlSchemaSet schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
                // The bundled XML Signature schema declares an internal DTD.
                using XmlReader signatureSchema = XmlReader.Create(Path.Combine(common.FullName, "UBL-xmldsig-core-schema-2.1.xsd"),
                    new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null });
                schemas.Add(null, signatureSchema);
                schemas.Add(null, schemaPath);
                List<string> errors = new List<string>();
                document.Validate(schemas, (_, args) => errors.Add(args.Message));
                Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
            }
            finally
            {
                temp.Delete(recursive: true);
            }
        }


        private static InvoiceDescriptor _LoadUbl(string content, string root = "Invoice")
        {
            string xml = $"<ubl:{root} xmlns:ubl=\"urn:oasis:names:specification:ubl:schema:xsd:{root}-2\" " +
                $"xmlns:cac=\"{Cac.NamespaceName}\" xmlns:cbc=\"{Cbc.NamespaceName}\">{content}</ubl:{root}>";
            using MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(xml));
            return InvoiceDescriptor.Load(ms);
        } // !_LoadUbl()


        /// <summary>
        /// Line data stays on its line; sub-lines do not leak into their parent (issue #38).
        /// </summary>
        [TestMethod]
        public void TestUblReaderKeepsLineDataOnItsLine()
        {
            InvoiceDescriptor desc = _LoadUbl(
                "<cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2024-01-01</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>" +
                "<cac:InvoiceLine><cbc:ID>1</cbc:ID><cbc:Note>line-1 note</cbc:Note><cbc:InvoicedQuantity unitCode=\"H87\">1</cbc:InvoicedQuantity>" +
                "<cbc:AccountingCost>LINE-COST-1</cbc:AccountingCost>" +
                "<cac:DocumentReference><cbc:ID>LINE1-OBJ</cbc:ID></cac:DocumentReference>" +
                "<cac:Delivery><cbc:ActualDeliveryDate>2024-01-10</cbc:ActualDeliveryDate><cac:DeliveryLocation><cbc:ID>LINE1-LOC</cbc:ID></cac:DeliveryLocation></cac:Delivery>" +
                "<cac:Item><cbc:Name>A</cbc:Name></cac:Item>" +
                "<cac:SubInvoiceLine><cbc:ID>1.1</cbc:ID><cbc:Note>sub-line note</cbc:Note><cbc:InvoicedQuantity unitCode=\"H87\">1</cbc:InvoicedQuantity>" +
                "<cac:Item><cbc:Description>SUB-DESC</cbc:Description><cbc:Name>S</cbc:Name>" +
                "<cac:CommodityClassification><cbc:ItemClassificationCode listID=\"HS\">SUB-CLS</cbc:ItemClassificationCode></cac:CommodityClassification>" +
                "<cac:AdditionalItemProperty><cbc:Name>p</cbc:Name><cbc:Value>sub-prop</cbc:Value></cac:AdditionalItemProperty></cac:Item>" +
                "</cac:SubInvoiceLine></cac:InvoiceLine>" +
                "<cac:InvoiceLine><cbc:ID>2</cbc:ID><cbc:InvoicedQuantity unitCode=\"H87\">1</cbc:InvoicedQuantity>" +
                "<cac:OrderLineReference><cbc:LineID>7</cbc:LineID></cac:OrderLineReference><cac:Item><cbc:Name>B</cbc:Name></cac:Item></cac:InvoiceLine>");

            TradeLineItem line1 = desc.TradeLineItems.Single(l => l.AssociatedDocument.LineID == "1");
            TradeLineItem line2 = desc.TradeLineItems.Single(l => l.AssociatedDocument.LineID == "2");

            Assert.AreEqual("LINE1-OBJ", line1.AdditionalReferencedDocuments.Single().ID);
            Assert.IsEmpty(line2.AdditionalReferencedDocuments);
            Assert.IsNull(desc.ShipTo);
            Assert.IsNull(desc.ActualDeliveryDate);
            Assert.AreEqual(new DateTime(2024, 1, 10), line1.ActualDeliveryDate);
            Assert.IsEmpty(desc.GetReceivableSpecifiedTradeAccountingAccounts());
            Assert.AreEqual("LINE-COST-1", line1.ReceivableSpecifiedTradeAccountingAccounts.Single().TradeAccountID);
            CollectionAssert.AreEqual(new[] { "line-1 note" }, line1.AssociatedDocument.Notes.Select(n => n.Content).ToArray());
            Assert.AreEqual(String.Empty, line1.Description);
            Assert.IsEmpty(line1.GetDesignatedProductClassifications());
            Assert.IsEmpty(line1.ApplicableProductCharacteristics);
            Assert.AreEqual("7", line2.BuyerOrderReferencedDocument.LineID);
        } // !TestUblReaderKeepsLineDataOnItsLine()


        /// <summary>
        /// No invented payment terms or project, profile from CustomizationID, '#' kept in notes (issue #39).
        /// </summary>
        [TestMethod]
        public void TestUblReaderDoesNotFabricateOrTruncate()
        {
            InvoiceDescriptor desc = _LoadUbl(
                "<cbc:CustomizationID>urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0</cbc:CustomizationID>" +
                "<cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2024-01-01</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>" +
                "<cbc:Note>#ADU#Pay within #3 days</cbc:Note><cbc:Note>Tel#12345</cbc:Note>");

            Assert.AreEqual(Profile.Comfort, desc.Profile);
            Assert.IsEmpty(desc.GetTradePaymentTerms());
            Assert.IsNull(desc.SpecifiedProcuringProject);
            Assert.AreEqual("Pay within #3 days", desc.Notes[0].Content);
            Assert.AreEqual(SubjectCodes.ADU, desc.Notes[0].SubjectCode);
            Assert.AreEqual("Tel#12345", desc.Notes[1].Content);
            Assert.IsNull(desc.Notes[1].SubjectCode);
        } // !TestUblReaderDoesNotFabricateOrTruncate()


        /// <summary>
        /// A Peppol UBL invoice is read as Profile.Comfort; saving it again as UBL must not throw and states EN 16931.
        /// </summary>
        [TestMethod]
        public void TestPeppolUblCanBeSavedAgainAsUbl()
        {
            XDocument document = _SaveUblDocument(this._InvoiceProvider.CreateInvoice());
            document.Root!.Element(Cbc + "CustomizationID")!.Value = "urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0";
            using MemoryStream input = new MemoryStream();
            document.Save(input);
            input.Position = 0;
            InvoiceDescriptor peppol = InvoiceDescriptor.Load(input);
            Assert.AreEqual(Profile.Comfort, peppol.Profile);

            using MemoryStream output = new MemoryStream();
            peppol.Save(output, _Version, null, ZUGFeRDFormats.UBL);
            output.Position = 0;
            XDocument saved = XDocument.Load(output);

            Assert.AreEqual("urn:cen.eu:en16931:2017", saved.Root!.Element(Cbc + "CustomizationID")!.Value);
            _AssertUblSchemaValid(saved);
            output.Position = 0;
            InvoiceDescriptor reloaded = InvoiceDescriptor.Load(output);
            Assert.AreEqual(Profile.Comfort, reloaded.Profile);
            Assert.AreEqual(peppol.InvoiceNo, reloaded.InvoiceNo);
            Assert.HasCount(peppol.TradeLineItems.Count, reloaded.TradeLineItems);
        } // !TestPeppolUblCanBeSavedAgainAsUbl()


        /// <summary>
        /// BT-3 references, BT-7, BT-9 (credit note), BT-17, BT-59, BT-62/63 and BT-124 are read (issue #40).
        /// </summary>
        [TestMethod]
        public void TestUblReaderReadsSkippedBusinessTerms()
        {
            InvoiceDescriptor desc = _LoadUbl(
                "<cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2024-01-01</cbc:IssueDate><cbc:TaxPointDate>2024-01-05</cbc:TaxPointDate>" +
                "<cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>" +
                "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>P1</cbc:ID></cac:InvoiceDocumentReference></cac:BillingReference>" +
                "<cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>P2</cbc:ID></cac:InvoiceDocumentReference></cac:BillingReference>" +
                "<cac:OriginatorDocumentReference><cbc:ID>LOT-1</cbc:ID></cac:OriginatorDocumentReference>" +
                "<cac:AdditionalDocumentReference><cbc:ID>DOC-1</cbc:ID><cac:Attachment><cac:ExternalReference><cbc:URI>https://example.com/doc</cbc:URI></cac:ExternalReference></cac:Attachment></cac:AdditionalDocumentReference>" +
                "<cac:PayeeParty><cac:PartyName><cbc:Name>Payee GmbH</cbc:Name></cac:PartyName></cac:PayeeParty>" +
                "<cac:TaxRepresentativeParty><cac:PartyName><cbc:Name>Rep GmbH</cbc:Name></cac:PartyName>" +
                "<cac:PartyTaxScheme><cbc:CompanyID>DE123456789</cbc:CompanyID><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:PartyTaxScheme></cac:TaxRepresentativeParty>" +
                "<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">19</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount currencyID=\"EUR\">100</cbc:TaxableAmount>" +
                "<cbc:TaxAmount currencyID=\"EUR\">19</cbc:TaxAmount><cac:TaxCategory><cbc:ID>S</cbc:ID><cbc:Percent>19</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>");

            CollectionAssert.AreEqual(new[] { "P1", "P2" }, desc.GetInvoiceReferencedDocuments().Select(r => r.ID).ToArray());
            Assert.AreEqual(new DateTime(2024, 1, 5), desc.Taxes.Single().TaxPointDate);
            Assert.AreEqual(AdditionalReferencedDocumentTypeCode.PriceSalesCatalogueResponse,
                desc.AdditionalReferencedDocuments.Single(d => d.ID == "LOT-1").TypeCode);
            Assert.AreEqual("https://example.com/doc", desc.AdditionalReferencedDocuments.Single(d => d.ID == "DOC-1").URIID);
            Assert.AreEqual("Payee GmbH", desc.Payee.Name);
            Assert.AreEqual("Rep GmbH", desc.SellerTaxRepresentative.Name);
            Assert.AreEqual("DE123456789", desc.SellerTaxRepresentativeTaxRegistration.Single().No);

            InvoiceDescriptor creditNote = _LoadUbl(
                "<cbc:ID>CN-1</cbc:ID><cbc:IssueDate>2024-01-01</cbc:IssueDate><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode>" +
                "<cac:PaymentMeans><cbc:PaymentMeansCode>58</cbc:PaymentMeansCode><cbc:PaymentDueDate>2024-02-15</cbc:PaymentDueDate></cac:PaymentMeans>",
                "CreditNote");

            Assert.AreEqual(new DateTime(2024, 2, 15), creditNote.GetTradePaymentTerms().Single().DueDate);
        } // !TestUblReaderReadsSkippedBusinessTerms()


        [TestMethod]
        public void TestParentLineId()
        {
            string path = @"..\..\..\..\demodata\xRechnung\xRechnung UBL.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            desc.TradeLineItems.Clear();
            desc.AdditionalReferencedDocuments.Clear();

            desc.AddTradeLineItem(
                lineID: "1",
                name: "Trennblätter A4",
                billedQuantity: 20m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 9.9m,
                grossUnitPrice: 9.9m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);

            desc.AddTradeLineItem(
                lineID: "2",
                name: "Abschlagsrechnungen",
                billedQuantity: 0m,
                unitCode: QuantityCodes.C62,
                netUnitPrice: 0m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 0m,
                taxType: TaxTypes.VAT);

            TradeLineItem subTradeLineItem1 = desc.AddTradeLineItem(
                lineID: "2.1",
                name: "Abschlagsrechnung vom 01.01.2024",
                billedQuantity: -1m,
                unitCode: QuantityCodes.C62,
                netUnitPrice: 500,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);
            subTradeLineItem1.SetParentLineId("2");

            TradeLineItem subTradeLineItem2 = desc.AddTradeLineItem(
                lineID: "2.2",
                name: "Abschlagsrechnung vom 20.01.2024",
                billedQuantity: -1m,
                unitCode: QuantityCodes.C62,
                netUnitPrice: 500,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);
            subTradeLineItem2.SetParentLineId("2");

            TradeLineItem subTradeLineItem3 = desc.AddTradeLineItem(
                lineID: "2.2.1",
                name: "Abschlagsrechnung vom 10.01.2024",
                billedQuantity: -1m,
                unitCode: QuantityCodes.C62,
                netUnitPrice: 100,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);
            subTradeLineItem3.SetParentLineId("2.2");

            desc.AddTradeLineItem(
                lineID: "3",
                name: "Joghurt Banane",
                billedQuantity: 50m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 5.5m,
                grossUnitPrice: 5.5m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 7.0m,
                taxType: TaxTypes.VAT);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.TradeLineItems.Count, 6);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].AssociatedDocument.ParentLineID, null);
            Assert.AreEqual(loadedInvoice.TradeLineItems[1].AssociatedDocument.ParentLineID, null);
            Assert.AreEqual(loadedInvoice.TradeLineItems[2].AssociatedDocument.ParentLineID, "2");
            Assert.AreEqual(loadedInvoice.TradeLineItems[3].AssociatedDocument.ParentLineID, "2");
            Assert.AreEqual(loadedInvoice.TradeLineItems[4].AssociatedDocument.ParentLineID, "2.2");
            Assert.AreEqual(loadedInvoice.TradeLineItems[5].AssociatedDocument.ParentLineID, null);
        }


        [TestMethod]
        public void TestTaxRepresentativePartyNoNestedPartyElement()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.SellerTaxRepresentative = new Party()
            {
                Name = "Tax Rep GmbH",
                Postcode = "12345",
                City = "Berlin",
                Country = CountryCodes.DE
            };
            desc.AddSellerTaxRepresentativeTaxRegistration("DE999999999", TaxRegistrationSchemeID.VA);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            // Verify XML structure: TaxRepresentativeParty must NOT contain nested cac:Party
            string content = Encoding.UTF8.GetString(ms.ToArray());
            Assert.IsTrue(content.Contains("<cac:TaxRepresentativeParty>"), "TaxRepresentativeParty element should exist");
            Assert.IsFalse(Regex.IsMatch(content, @"<cac:TaxRepresentativeParty>\s*<cac:Party>"),
                "TaxRepresentativeParty must not contain nested cac:Party element (UBL schema)");

            // Verify roundtrip
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.IsNotNull(loadedInvoice.SellerTaxRepresentative);
            Assert.AreEqual("Tax Rep GmbH", loadedInvoice.SellerTaxRepresentative.Name);
        }


        [TestMethod]
        public void TestInvoiceCreation()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(loadedInvoice.Invoicee, null);
            Assert.AreNotEqual(loadedInvoice.Seller, null);
            Assert.AreEqual(loadedInvoice.Taxes.Count, 2);
            Assert.AreEqual(loadedInvoice.SellerContact.Name, "Max Mustermann");
            Assert.IsNull(loadedInvoice.BuyerContact);
        } // !TestInvoiceCreation()


        [TestMethod]
        public void TestTradelineitemProductCharacterstics()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            desc.TradeLineItems[0].AddApplicableProductCharacteristic("Test Description", "1.5 kg");
            desc.TradeLineItems[0].AddApplicableProductCharacteristic("UBL Characterstics 2", "3 kg");

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.TradeLineItems);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].ApplicableProductCharacteristics.Count, 2);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].ApplicableProductCharacteristics[0].Description, "Test Description");
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].ApplicableProductCharacteristics[1].Value, "3 kg");
        } // !TestTradelineitemProductCharacterstics()

        [TestMethod]
        public void TestSpecialUnitCodes()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            desc.TradeLineItems[0].UnitCode = QuantityCodes._4G;
            desc.TradeLineItems[1].UnitCode = QuantityCodes.H87;

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // test the raw xml file
            string content = Encoding.UTF8.GetString(ms.ToArray());
            Assert.IsTrue(content.Contains("unitCode=\"H87\"", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(content.Contains("unitCode=\"4G\"", StringComparison.OrdinalIgnoreCase));

            Assert.IsNotNull(loadedInvoice.TradeLineItems);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].UnitCode, QuantityCodes._4G);
            Assert.AreEqual(loadedInvoice.TradeLineItems[1].UnitCode, QuantityCodes.H87);
        } // !TestSpecialUnitCodes()


        [TestMethod]
        public void TestTradelineitemAdditionalDocuments()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            desc.TradeLineItems[0].AddAdditionalReferencedDocument("testid", AdditionalReferencedDocumentTypeCode.InvoiceDataSheet, referenceTypeCode: ReferenceTypeCodes.ON);
            desc.TradeLineItems[0].AddAdditionalReferencedDocument("testid2", AdditionalReferencedDocumentTypeCode.InvoiceDataSheet, referenceTypeCode: ReferenceTypeCodes.ON);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.TradeLineItems);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].GetAdditionalReferencedDocuments().Count, 2);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].GetAdditionalReferencedDocuments()[0].ID, "testid");
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].GetAdditionalReferencedDocuments()[1].ID, "testid2");
        } // !TestTradelineitemAdditionalDocuments()


        /// <summary>
        /// https://github.com/stephanstapel/ZUGFeRD-csharp/issues/319
        /// </summary>
        [TestMethod]
        public void TestSkippingOfAllowanceChargeBasisAmount()
        {
            // actual values do not matter
            decimal basisAmount = 123.0m;
            decimal percent = 11.0m;
            decimal allowanceChargeBasisAmount = 121.0m;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.AddApplicableTradeTax(basisAmount, percent, basisAmount / 100m * percent, TaxTypes.LOC, TaxCategoryCodes.K, allowanceChargeBasisAmount);
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Tax? tax = loadedInvoice.Taxes.FirstOrDefault(t => t.TypeCode == TaxTypes.LOC);
            Assert.IsNotNull(tax);
            Assert.AreEqual(basisAmount, tax.BasisAmount);
            Assert.AreEqual(percent, tax.Percent);
            Assert.IsNull(tax.AllowanceChargeBasisAmount);
        } // !TestInvoiceCreation()


        [TestMethod]
        public void TestAllowanceChargeOnDocumentLevel()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            // Test Values            
            decimal? basisAmount = 123.45m;
            CurrencyCodes currency = CurrencyCodes.EUR;
            decimal actualAmount = 12.34m;
            string reason = "Besondere Vereinbarung";
            AllowanceReasonCodes reasonCode = AllowanceReasonCodes.SpecialAgreement;
            TaxTypes taxTypeCode = TaxTypes.VAT;
            TaxCategoryCodes taxCategoryCode = TaxCategoryCodes.AA;
            decimal taxPercent = 19.0m;

            desc.AddTradeAllowance(basisAmount, currency, actualAmount, reason, taxTypeCode, taxCategoryCode, taxPercent, reasonCode);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            TradeAllowance tradeAllowance = loadedInvoice.GetTradeAllowances().FirstOrDefault();

            Assert.IsNotNull(tradeAllowance);
            Assert.AreEqual(tradeAllowance.ChargeIndicator, false, message: "isDiscount");
            Assert.AreEqual(tradeAllowance.BasisAmount, basisAmount, message: "basisAmount");
            Assert.AreEqual(tradeAllowance.Currency, currency, message: "currency");
            Assert.AreEqual(tradeAllowance.Amount, actualAmount, message: "actualAmount");
            Assert.AreEqual(tradeAllowance.Reason, reason, message: "reason");
            Assert.AreEqual(tradeAllowance.ReasonCode, reasonCode, message: "reasonCode");
            Assert.AreEqual(tradeAllowance.Tax.TypeCode, taxTypeCode, message: "taxTypeCode");
            Assert.AreEqual(tradeAllowance.Tax.CategoryCode, taxCategoryCode, message: "taxCategoryCode");
            Assert.AreEqual(tradeAllowance.Tax.Percent, taxPercent, message: "taxPercent");





            TradeAllowance loadedAllowance = loadedInvoice.GetTradeAllowances().FirstOrDefault();

            Assert.IsNotNull(loadedAllowance);
            Assert.AreEqual(loadedAllowance.ChargeIndicator, false, message: "isDiscount");
            Assert.AreEqual(loadedAllowance.BasisAmount, basisAmount, message: "basisAmount");
            Assert.AreEqual(loadedAllowance.Currency, currency, message: "currency");
            Assert.AreEqual(loadedAllowance.Amount, actualAmount, message: "actualAmount");
            Assert.AreEqual(loadedAllowance.Reason, reason, message: "reason");
            Assert.AreEqual(loadedAllowance.ReasonCode, reasonCode, message: "reasonCode");
            Assert.AreEqual(loadedAllowance.Tax.TypeCode, taxTypeCode, message: "taxTypeCode");
            Assert.AreEqual(loadedAllowance.Tax.CategoryCode, taxCategoryCode, message: "taxCategoryCode");
            Assert.AreEqual(loadedAllowance.Tax.Percent, taxPercent, message: "taxPercent");

        } // !TestAllowanceChargeOnDocumentLevel


        [TestMethod]
        public void TestAllowanceChargePercentageOnDocumentLevel()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            // Test Values
            decimal? basisAmount = 123.45m;
            CurrencyCodes currency = CurrencyCodes.EUR;
            decimal actualAmount = 12.34m;
            decimal chargePercentage = 10.0m;
            string reason = "Besondere Vereinbarung";
            AllowanceReasonCodes reasonCode = AllowanceReasonCodes.SpecialAgreement;
            TaxTypes taxTypeCode = TaxTypes.VAT;
            TaxCategoryCodes taxCategoryCode = TaxCategoryCodes.AA;
            decimal taxPercent = 19.0m;

            desc.AddTradeAllowance(basisAmount, currency, actualAmount, chargePercentage, reason, taxTypeCode, taxCategoryCode, taxPercent, reasonCode);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            TradeAllowance loadedAllowance = loadedInvoice.GetTradeAllowances().FirstOrDefault();

            Assert.IsNotNull(loadedAllowance);
            Assert.AreEqual(basisAmount, loadedAllowance.BasisAmount, message: "basisAmount");
            Assert.AreEqual(actualAmount, loadedAllowance.Amount, message: "actualAmount");
            Assert.AreEqual(chargePercentage, loadedAllowance.ChargePercentage, message: "chargePercentage"); // BT-94
            Assert.AreEqual(reason, loadedAllowance.Reason, message: "reason");
        } // !TestAllowanceChargePercentageOnDocumentLevel


        /// <summary>
        /// BG-27, the allowance of the invoice line, which is not the discount of the item price (BT-147)
        /// </summary>
        [TestMethod]
        public void TestSpecifiedTradeAllowanceOnLineLevel()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.Clear();

            // Test Values
            CurrencyCodes currency = CurrencyCodes.EUR;
            decimal netUnitPrice = 1950.0m;
            decimal? basisAmount = 1950.0m;
            decimal actualAmount = 780.0m;
            decimal chargePercentage = 40.0m;
            string reason = "Nachlass";
            AllowanceReasonCodes reasonCode = AllowanceReasonCodes.Discount;

            TradeLineItem item = desc.AddTradeLineItem(
                lineID: "1",
                name: "Ultraschallprüfung",
                billedQuantity: 1m,
                unitCode: QuantityCodes.C62,
                netUnitPrice: netUnitPrice,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);

            item.AddSpecifiedTradeAllowance(currency, basisAmount, actualAmount, chargePercentage, reason, reasonCode);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            TradeLineItem loadedItem = loadedInvoice.GetTradeLineItems().First();
            TradeAllowance loadedAllowance = loadedItem.GetSpecifiedTradeAllowances().FirstOrDefault();

            Assert.IsNotNull(loadedAllowance);
            Assert.AreEqual(false, loadedAllowance.ChargeIndicator, message: "isDiscount");
            Assert.AreEqual(basisAmount, loadedAllowance.BasisAmount, message: "basisAmount"); // BT-137
            Assert.AreEqual(actualAmount, loadedAllowance.ActualAmount, message: "actualAmount"); // BT-136
            Assert.AreEqual(chargePercentage, loadedAllowance.ChargePercentage, message: "chargePercentage"); // BT-138
            Assert.AreEqual(reason, loadedAllowance.Reason, message: "reason");
            Assert.AreEqual(reasonCode, loadedAllowance.ReasonCode, message: "reasonCode");

            // an allowance of the invoice line says nothing about the price of the item
            Assert.HasCount(0, loadedItem.GetTradeAllowanceCharges());
            Assert.AreEqual(netUnitPrice, loadedItem.NetUnitPrice, message: "netUnitPrice");
            Assert.IsNull(loadedItem.GrossUnitPrice, message: "grossUnitPrice");
        } // !TestSpecifiedTradeAllowanceOnLineLevel


        /// <summary>
        /// BT-147 and BT-148, the discount of the item price, which is written inside cac:Price
        /// </summary>
        [TestMethod]
        public void TestPriceDiscountOnLineLevel()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.Clear();

            // Test Values
            CurrencyCodes currency = CurrencyCodes.EUR;
            decimal netUnitPrice = 9.9m;
            decimal grossUnitPrice = 11.0m;
            decimal actualAmount = 1.1m;
            string reason = "Rabatt";

            TradeLineItem item = desc.AddTradeLineItem(
                lineID: "1",
                name: "Trennblätter A4",
                billedQuantity: 20m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: netUnitPrice,
                grossUnitPrice: grossUnitPrice,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);

            item.AddTradeAllowance(currency, grossUnitPrice, actualAmount, reason, AllowanceReasonCodes.Discount);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            TradeLineItem loadedItem = loadedInvoice.GetTradeLineItems().First();

            Assert.AreEqual(netUnitPrice, loadedItem.NetUnitPrice, message: "netUnitPrice"); // BT-146
            Assert.AreEqual(grossUnitPrice, loadedItem.GrossUnitPrice, message: "grossUnitPrice"); // BT-148

            TradeAllowance loadedAllowance = loadedItem.GetTradeAllowances().FirstOrDefault();

            Assert.IsNotNull(loadedAllowance);
            Assert.AreEqual(actualAmount, loadedAllowance.ActualAmount, message: "actualAmount"); // BT-147
            Assert.AreEqual(grossUnitPrice, loadedAllowance.BasisAmount, message: "basisAmount");

            // the discount of the price is not an allowance of the invoice line
            Assert.HasCount(0, loadedItem.GetSpecifiedTradeAllowances());
        } // !TestPriceDiscountOnLineLevel


        [TestMethod]
        public void TestInvoiceWithAttachment()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            string filename = "myrandomdata.bin";
            byte[] data = new byte[32768];
            new Random().NextBytes(data);

            desc.AddAdditionalReferencedDocument(
                id: "My-File",
                typeCode: AdditionalReferencedDocumentTypeCode.ReferenceDocument,
                name: "Ausführbare Datei",
                attachmentBinaryObject: data,
                filename: filename);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, _Version, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(loadedInvoice.AdditionalReferencedDocuments.Count, 1);

            foreach (AdditionalReferencedDocument document in loadedInvoice.AdditionalReferencedDocuments)
            {
                if (document.ID == "My-File")
                {
                    CollectionAssert.AreEqual(document.AttachmentBinaryObject, data);
                    Assert.AreEqual(document.Filename, filename);
                    break;
                }
            }
        } // !TestInvoiceWithAttachment()


        [TestMethod]
        public void TestActualDeliveryDateWithoutDeliveryAddress()
        {
            DateTime timestamp = new DateTime(2024, 08, 11);
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            MemoryStream ms = new MemoryStream();

            desc.ActualDeliveryDate = timestamp;

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // test the ActualDeliveryDate
            Assert.AreEqual(timestamp, loadedInvoice.ActualDeliveryDate);
            Assert.IsNull(loadedInvoice.ShipTo);
        } // !TestActualDeliveryDateWithoutDeliveryAddress()


        [TestMethod]
        public void TestActualDeliveryDateWithDeliveryAddress()
        {
            DateTime timestamp = new DateTime(2024, 08, 11);
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            MemoryStream ms = new MemoryStream();

            desc.ActualDeliveryDate = timestamp;

            string shipToID = "1234";
            string shipToName = "Test ShipTo Name";
            CountryCodes shipToCountry = CountryCodes.DE;

            desc.ShipTo = new Party()
            {
                ID = new GlobalID()
                {
                    ID = shipToID
                },
                Name = shipToName,
                Country = shipToCountry
            };

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // test the ActualDeliveryDate
            Assert.AreEqual(timestamp, loadedInvoice.ActualDeliveryDate);
            Assert.IsNotNull(loadedInvoice.ShipTo);
            Assert.IsNotNull(loadedInvoice.ShipTo.ID);
            Assert.AreEqual(loadedInvoice.ShipTo.ID.ID, shipToID);
            Assert.AreEqual(loadedInvoice.ShipTo.Name, shipToName);
            Assert.AreEqual(loadedInvoice.ShipTo.Country, shipToCountry);
        } // !TestActualDeliveryDateWithDeliveryAddress()


        [TestMethod]
        public void TestActualDeliveryAddressWithoutDeliveryDate()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            MemoryStream ms = new MemoryStream();

            // ActualDeliveryDate is set by the _InvoiceProvider, we are resetting it to the default value
            desc.ActualDeliveryDate = null;

            string shipToID = "1234";
            string shipToName = "Test ShipTo Name";
            CountryCodes shipToCountry = CountryCodes.DE;

            desc.ShipTo = new Party()
            {
                ID = new GlobalID()
                {
                    ID = shipToID
                },
                Name = shipToName,
                Country = shipToCountry
            };

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // test the ActualDeliveryDate
            Assert.IsNull(loadedInvoice.ActualDeliveryDate);
            Assert.IsNotNull(loadedInvoice.ShipTo);
            Assert.IsNotNull(loadedInvoice.ShipTo.ID);
            Assert.AreEqual(loadedInvoice.ShipTo.ID.ID, shipToID);
            Assert.AreEqual(loadedInvoice.ShipTo.Name, shipToName);
            Assert.AreEqual(loadedInvoice.ShipTo.Country, shipToCountry);
        } // !TestActualDeliveryAddressWithoutDeliveryDate()


        [TestMethod]
        public void TestTaxTypes()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // test writing and parsing
            Assert.AreEqual(loadedInvoice.Taxes.Count, 2);
            Assert.IsTrue(loadedInvoice.Taxes.All(t => t.TypeCode == TaxTypes.VAT));

            // test the raw xml file
            string content = Encoding.UTF8.GetString(ms.ToArray());
            Assert.IsFalse(content.Contains("<cbc:ID>VA</cbc:ID>", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(content.Contains("<cbc:ID>VAT</cbc:ID>", StringComparison.OrdinalIgnoreCase));

            Assert.IsFalse(content.Contains("<cbc:ID>FC</cbc:ID>", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(content.Contains("<cbc:ID>ID</cbc:ID>", StringComparison.OrdinalIgnoreCase));
        } // !TestInvoiceCreation()


        /// <summary>
        /// We expect this format:
        ///   <cac:PaymentTerms>
        ///     <cbc:Note>
        ///       #SKONTO#TAGE#14#PROZENT=0.00#BASISBETRAG=123.45#
        ///     </cbc:Note>
        ///   </cac:PaymentTerms>
        /// </summary>
        [TestMethod]
        public void TestSingleSkontoForCorrectIndention()
        {
            var desc = _InvoiceProvider.CreateInvoice();

            desc.ClearTradePaymentTerms();
            desc.AddTradePaymentTerms("#SKONTO#TAGE#14#PROZENT=0.00#BASISBETRAG=123.45#");

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            var lines = new StreamReader(ms).ReadToEnd().Split(new[] { "\n" }, StringSplitOptions.None).ToList();

            bool insidePaymentTerms = false;
            bool insideCbcNote = false;
            int noteIndentation = -1;

            foreach (var line in lines)
            {
                // Trim the line to remove leading/trailing whitespace
                var trimmedLine = line.Trim();

                if (trimmedLine.StartsWith("<cac:PaymentTerms>", StringComparison.OrdinalIgnoreCase))
                {
                    insidePaymentTerms = true;
                    continue;
                }
                else if (!insidePaymentTerms)
                {
                    continue;
                }

                // Check if we found the opening <cbc:Note>
                if (!insideCbcNote && trimmedLine.StartsWith("<cbc:Note>", StringComparison.OrdinalIgnoreCase))
                {
                    insideCbcNote = true;
                    noteIndentation = line.TakeWhile(char.IsWhiteSpace).Count();
                    Assert.IsGreaterThanOrEqualTo(0, noteIndentation, "Indentation for <cbc:Note> should be non-negative.");
                    continue;
                }

                // Check if we found the closing </cbc:Note>
                if (insideCbcNote && trimmedLine.StartsWith("</cbc:Note>", StringComparison.OrdinalIgnoreCase))
                {
                    int endNoteIndentation = line.TakeWhile(char.IsWhiteSpace).Count();
                    Assert.AreEqual(noteIndentation, endNoteIndentation); // Ensure closing tag matches indentation
                    insideCbcNote = false;
                    break;
                }

                // After finding <cbc:Note>, check for indentation of the next line
                if (insideCbcNote)
                {
                    int indention = line.TakeWhile(char.IsWhiteSpace).Count();
                    Assert.AreEqual(noteIndentation + 2, indention); // Ensure next line is indented one more
                    continue;
                }
            }

            // Assert that we entered and exited the <cbc:Note> block
            Assert.IsFalse(insideCbcNote, "We should have exited the <cbc:Note> block.");
        } // !TestSingleSkontoForCorrectIndention()


        /// <summary>
        /// We expect this format:
        ///   <cac:PaymentTerms>
        ///     <cbc:Note>
        ///       #SKONTO#TAGE#14#PROZENT=5.00#BASISBETRAG=123.45#
        ///       #SKONTO#TAGE#21#PROZENT=1.00#BASISBETRAG=123.45#
        ///     </cbc:Note>
        ///   </cac:PaymentTerms>
        /// </summary>
        [TestMethod]
        public void TestMultiSkontoForCorrectIndention()
        {
            var desc = _InvoiceProvider.CreateInvoice();

            desc.ClearTradePaymentTerms();
            desc.AddTradePaymentTerms("#SKONTO#TAGE#14#PROZENT=5.00#BASISBETRAG=123.45#");
            desc.AddTradePaymentTerms("#SKONTO#TAGE#21#PROZENT=1.00#BASISBETRAG=123.45#");

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            var lines = new StreamReader(ms).ReadToEnd().Split(new[] { "\n" }, StringSplitOptions.None).ToList();

            bool insidePaymentTerms = false;
            bool insideCbcNote = false;
            int noteIndentation = -1;

            foreach (var line in lines)
            {
                // Trim the line to remove leading/trailing whitespace
                var trimmedLine = line.Trim();

                if (trimmedLine.StartsWith("<cac:PaymentTerms>", StringComparison.OrdinalIgnoreCase))
                {
                    insidePaymentTerms = true;
                    continue;
                }
                else if (!insidePaymentTerms)
                {
                    continue;
                }

                // Check if we found the opening <cbc:Note>
                if (!insideCbcNote && trimmedLine.StartsWith("<cbc:Note>", StringComparison.OrdinalIgnoreCase))
                {
                    insideCbcNote = true;
                    noteIndentation = line.TakeWhile(char.IsWhiteSpace).Count();
                    Assert.IsGreaterThanOrEqualTo(0, noteIndentation, "Indentation for <cbc:Note> should be non-negative.");
                    continue;
                }

                // Check if we found the closing </cbc:Note>
                if (insideCbcNote && trimmedLine.StartsWith("</cbc:Note>", StringComparison.OrdinalIgnoreCase))
                {
                    int endNoteIndentation = line.TakeWhile(char.IsWhiteSpace).Count();
                    Assert.AreEqual(noteIndentation, endNoteIndentation); // Ensure closing tag matches indentation
                    insideCbcNote = false;
                    break;
                }

                // After finding <cbc:Note>, check for indentation of the next line
                if (insideCbcNote)
                {
                    int indention = line.TakeWhile(char.IsWhiteSpace).Count();
                    Assert.AreEqual(noteIndentation + 2, indention); // Ensure next line is indented one more
                    continue;
                }
            }

            // Assert that we entered and exited the <cbc:Note> block
            Assert.IsFalse(insideCbcNote, "We should have exited the <cbc:Note> block.");
        } // !TestMultiSkontoForCorrectIndention()

        [TestMethod]
        public void TestBuyerOrderReferenceLineId()
        {
            string path = @"..\..\..\..\demodata\xRechnung\xRechnung with LineId.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.TradeLineItems[0].BuyerOrderReferencedDocument.LineID, "6171175.1");
        }

        [TestMethod]
        public void TestMultipleCreditorBankAccounts()
        {
            string iban1 = "DE901213213312311231";
            string iban2 = "DE911213213312311231";
            string bic1 = "BIC-Test";
            string bic2 = "BIC-Test2";

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            MemoryStream ms = new MemoryStream();

            desc.CreditorBankAccounts.Clear();

            desc.CreditorBankAccounts.Add(new BankAccount()
            {
                IBAN = iban1,
                BIC = bic1
            });
            desc.CreditorBankAccounts.Add(new BankAccount()
            {
                IBAN = iban2,
                BIC = bic2
            });

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // test the BankAccounts
            Assert.AreEqual(iban1, loadedInvoice.CreditorBankAccounts[0].IBAN);
            Assert.AreEqual(bic1, loadedInvoice.CreditorBankAccounts[0].BIC);
            Assert.AreEqual(iban2, loadedInvoice.CreditorBankAccounts[1].IBAN);
            Assert.AreEqual(bic2, loadedInvoice.CreditorBankAccounts[1].BIC);
        } // !TestMultipleCreditorBankAccounts()

        [TestMethod]
        public void TestBuyerPartyIdwithoutGloablID()
        {
            var d = new InvoiceDescriptor();
            d.Type = InvoiceType.Invoice;
            d.InvoiceNo = "471102";
            d.Currency = CurrencyCodes.EUR;
            d.InvoiceDate = new DateTime(2018, 3, 5);
            d.SetBuyer(
                id: "GE2020211",
                globalID: null,
                name: "Kunden AG Mitte",
                postcode: "69876",
                city: "Frankfurt",
                street: "Kundenstraße 15",
                country: CountryCodes.DE);

            using (var stream = new MemoryStream())
            {
                d.Save(stream, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
                stream.Seek(0, SeekOrigin.Begin);
                InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);

                Assert.AreEqual(loadedInvoice.Buyer.ID.ID, "GE2020211");
            }
        } // !TestInDebitInvoiceTheFinancialAccountNameShouldNotExist()


        [TestMethod]
        public void TestPartyIdentificationForSeller()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            loadedInvoice.SetPaymentMeans(PaymentMeansTypeCodes.SEPACreditTransfer, "Hier sind Informationen", "DE75512108001245126199", "[Mandate reference identifier]");
            MemoryStream resultStream = new MemoryStream();
            loadedInvoice.Save(resultStream, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            // test the raw xml file
            XmlDocument doc = new XmlDocument();
            doc.Load(resultStream);
            XmlNamespaceManager nsmgr = new XmlNamespaceManager(doc.NameTable);
            nsmgr.AddNamespace("ubl", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            nsmgr.AddNamespace("cac", "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2");
            nsmgr.AddNamespace("cbc", "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2");

            // PartyIdentification may only exist once
            Assert.AreEqual(doc.SelectNodes("//cac:AccountingSupplierParty//cac:PartyIdentification", nsmgr).Count, 1);

            // PartyIdentification may only exist once
            Assert.AreEqual(doc.SelectNodes("//cac:AccountingCustomerParty//cac:PartyIdentification", nsmgr).Count, 1);
        } // !TestPartyIdentificationForSeller()


        [TestMethod]
        public void TestPartyIdentificationShouldExistOneTime()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            MemoryStream resultStream = new MemoryStream();
            loadedInvoice.Save(resultStream, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            // test the raw xml file
            XmlDocument doc = new XmlDocument();
            doc.Load(resultStream);
            XmlNamespaceManager nsmgr = new XmlNamespaceManager(doc.NameTable);
            nsmgr.AddNamespace("ubl", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            nsmgr.AddNamespace("cac", "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2");
            nsmgr.AddNamespace("cbc", "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2");

            Assert.AreEqual(doc.SelectNodes("//cac:PartyIdentification", nsmgr).Count, 1);
        } // !TestPartyIdentificationShouldNotExist()


        [TestMethod]
        public void TestInDebitInvoiceTheFinancialAccountNameAndFinancialInstitutionBranchShouldNotExist()
        {
            var d = new InvoiceDescriptor();
            d.Type = InvoiceType.Invoice;
            d.InvoiceNo = "471102";
            d.Currency = CurrencyCodes.EUR;
            d.InvoiceDate = new DateTime(2018, 3, 5);
            d.AddTradeLineItem(
                lineID: "1",
                id: new GlobalID(GlobalIDSchemeIdentifiers.EAN, "4012345001235"),
                sellerAssignedID: "TB100A4",
                name: "Trennblätter A4",
                billedQuantity: 20m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 9.9m,
                grossUnitPrice: 11.781m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);
            d.SetSeller(
                id: null,
                globalID: new GlobalID(GlobalIDSchemeIdentifiers.GLN, "4000001123452"),
                name: "Lieferant GmbH",
                postcode: "80333",
                city: "München",
                street: "Lieferantenstraße 20",
                country: CountryCodes.DE,
                legalOrganization: new LegalOrganization(GlobalIDSchemeIdentifiers.GLN, "4000001123452", "Lieferant GmbH"));
            d.SetSellerContact(name: "Max Mustermann", emailAddress: "max@example.com", phoneno: "+49891234567"); // BR-DE-2, BR-DE-5..7
            d.SetBuyer(
                id: "GE2020211",
                globalID: new GlobalID(GlobalIDSchemeIdentifiers.GLN, "4000001987658"),
                name: "Kunden AG Mitte",
                postcode: "69876",
                city: "Frankfurt",
                street: "Kundenstraße 15",
                country: CountryCodes.DE);
            d.SetPaymentMeansSepaDirectDebit(
                "DE98ZZZ09999999999",
                "REF A-123");
            d.AddDebitorFinancialAccount(
                "DE21860000000086001055",
                null);
            d.AddTradePaymentTerms(
                "Der Betrag in Höhe von EUR 235,62 wird am 20.03.2018 von Ihrem Konto per SEPA-Lastschrift eingezogen.");
            d.SetTotals(
                198.00m,
                0.00m,
                0.00m,
                198.00m,
                37.62m,
                235.62m,
                0.00m,
                235.62m);
            d.SellerTaxRegistration.Add(
                new TaxRegistration
                {
                    SchemeID = TaxRegistrationSchemeID.FC,
                    No = "201/113/40209"
                });
            d.SellerTaxRegistration.Add(
                new TaxRegistration
                {
                    SchemeID = TaxRegistrationSchemeID.VA,
                    No = "DE123456789"
                });
            d.AddApplicableTradeTax(
                198.00m,
                19.00m,
                198.00m / 100m * 19.00m,
                TaxTypes.VAT,
                TaxCategoryCodes.S);

            using (var stream = new MemoryStream())
            {
                d.Save(stream, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
                stream.Seek(0, SeekOrigin.Begin);

                // test the raw xml file
                string content = Encoding.UTF8.GetString(stream.ToArray());

                Assert.IsFalse(Regex.IsMatch(content, @"<cac:PaymentMandate.*>.*<cbc:Name.*>.*</cac:PaymentMandate>", RegexOptions.Singleline));
                Assert.IsFalse(Regex.IsMatch(content, "<cac:PaymentMandate.*>.*<cac:FinancialInstitutionBranch.*></cac:PaymentMandate>", RegexOptions.Singleline));
            }
        } // !TestInDebitInvoiceTheFinancialAccountNameShouldNotExist()

        [TestMethod]
        public void TestInDebitInvoiceThePaymentMandateIdShouldExist()
        {
            var d = new InvoiceDescriptor();
            d.Type = InvoiceType.Invoice;
            d.InvoiceNo = "471102";
            d.Currency = CurrencyCodes.EUR;
            d.InvoiceDate = new DateTime(2018, 3, 5);
            d.AddTradeLineItem(
                lineID: "1",
                id: new GlobalID(GlobalIDSchemeIdentifiers.EAN, "4012345001235"),
                sellerAssignedID: "TB100A4",
                name: "Trennblätter A4",
                billedQuantity: 20m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 9.9m,
                grossUnitPrice: 11.781m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);
            d.SetSeller(
                id: null,
                globalID: new GlobalID(GlobalIDSchemeIdentifiers.GLN, "4000001123452"),
                name: "Lieferant GmbH",
                postcode: "80333",
                city: "München",
                street: "Lieferantenstraße 20",
                country: CountryCodes.DE,
                legalOrganization: new LegalOrganization(GlobalIDSchemeIdentifiers.GLN, "4000001123452", "Lieferant GmbH"));
            d.SetSellerContact(name: "Max Mustermann", emailAddress: "max@example.com", phoneno: "+49891234567"); // BR-DE-2, BR-DE-5..7
            d.SetBuyer(
                id: "GE2020211",
                globalID: new GlobalID(GlobalIDSchemeIdentifiers.GLN, "4000001987658"),
                name: "Kunden AG Mitte",
                postcode: "69876",
                city: "Frankfurt",
                street: "Kundenstraße 15",
                country: CountryCodes.DE);
            d.SetPaymentMeansSepaDirectDebit(
                "DE98ZZZ09999999999",
                "REF A-123");
            d.AddDebitorFinancialAccount(
                "DE21860000000086001055",
                null);
            d.AddTradePaymentTerms(
                "Der Betrag in Höhe von EUR 235,62 wird am 20.03.2018 von Ihrem Konto per SEPA-Lastschrift eingezogen.");
            d.SetTotals(
                198.00m,
                0.00m,
                0.00m,
                198.00m,
                37.62m,
                235.62m,
                0.00m,
                235.62m);
            d.SellerTaxRegistration.Add(
                new TaxRegistration
                {
                    SchemeID = TaxRegistrationSchemeID.FC,
                    No = "201/113/40209"
                });
            d.SellerTaxRegistration.Add(
                new TaxRegistration
                {
                    SchemeID = TaxRegistrationSchemeID.VA,
                    No = "DE123456789"
                });
            d.AddApplicableTradeTax(
                198.00m,
                19.00m,
                198.00m / 100m * 19.00m,
                TaxTypes.VAT,
                TaxCategoryCodes.S);

            using (var stream = new MemoryStream())
            {
                d.Save(stream, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
                stream.Seek(0, SeekOrigin.Begin);

                // test the raw xml file
                string content = Encoding.UTF8.GetString(stream.ToArray());

                Assert.IsTrue(Regex.IsMatch(content, @"<cac:PaymentMeans.*>.*<cac:PaymentMandate.*>.*<cbc:ID.*>REF A-123</cbc:ID.*>.*</cac:PaymentMandate>", RegexOptions.Singleline));
            }
        } // !TestInDebitInvoiceThePaymentMandateIdShouldExist()

        [TestMethod]
        public void TestInvoiceWithoutOrderReferenceShouldNotWriteEmptyOrderReferenceElement()
        {
            var d = new InvoiceDescriptor();
            d.Type = InvoiceType.Invoice;
            d.InvoiceNo = "471102";
            d.Currency = CurrencyCodes.EUR;
            d.InvoiceDate = new DateTime(2018, 3, 5);
            d.AddTradeLineItem(
                lineID: "1",
                id: new GlobalID(GlobalIDSchemeIdentifiers.EAN, "4012345001235"),
                sellerAssignedID: "TB100A4",
                name: "Trennblätter A4",
                billedQuantity: 20m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 9.9m,
                grossUnitPrice: 11.781m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);
            d.SetSeller(
                id: null,
                globalID: new GlobalID(GlobalIDSchemeIdentifiers.GLN, "4000001123452"),
                name: "Lieferant GmbH",
                postcode: "80333",
                city: "München",
                street: "Lieferantenstraße 20",
                country: CountryCodes.DE,
                legalOrganization: new LegalOrganization(GlobalIDSchemeIdentifiers.GLN, "4000001123452", "Lieferant GmbH"));
            d.SetSellerContact(name: "Max Mustermann", emailAddress: "max@example.com", phoneno: "+49891234567"); // BR-DE-2, BR-DE-5..7
            d.SetBuyer(
                id: "GE2020211",
                globalID: new GlobalID(GlobalIDSchemeIdentifiers.GLN, "4000001987658"),
                name: "Kunden AG Mitte",
                postcode: "69876",
                city: "Frankfurt",
                street: "Kundenstraße 15",
                country: CountryCodes.DE);
            d.SetPaymentMeansSepaDirectDebit(
                "DE98ZZZ09999999999",
                "REF A-123");
            d.AddDebitorFinancialAccount(
                "DE21860000000086001055",
                null);
            d.AddTradePaymentTerms(
                "Der Betrag in Höhe von EUR 235,62 wird am 20.03.2018 von Ihrem Konto per SEPA-Lastschrift eingezogen.");
            d.SetTotals(
                198.00m,
                0.00m,
                0.00m,
                198.00m,
                37.62m,
                235.62m,
                0.00m,
                235.62m);
            d.SellerTaxRegistration.Add(
                new TaxRegistration
                {
                    SchemeID = TaxRegistrationSchemeID.FC,
                    No = "201/113/40209"
                });
            d.SellerTaxRegistration.Add(
                new TaxRegistration
                {
                    SchemeID = TaxRegistrationSchemeID.VA,
                    No = "DE123456789"
                });
            d.AddApplicableTradeTax(
                198.00m,
                19.00m,
                198.00m / 100m * 19.00m,
                TaxTypes.VAT,
                TaxCategoryCodes.S);

            using (var stream = new MemoryStream())
            {
                d.Save(stream, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
                stream.Seek(0, SeekOrigin.Begin);

                // test the raw xml file
                string content = Encoding.UTF8.GetString(stream.ToArray());

                Assert.IsFalse(content.Contains("OrderReference"));
            }
        } // !TestInvoiceWithoutOrderReferenceShouldNotWriteEmptyOrderReferenceElement()


        [TestMethod]
        public void TestApplicableTradeTaxWithExemption()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            int taxCount = descriptor.Taxes.Count;
            descriptor.AddApplicableTradeTax(123.00m, 0m, 0m, TaxTypes.VAT, TaxCategoryCodes.E, exemptionReasonCode: TaxExemptionReasonCodes.VATEX_EU_132, exemptionReason: "Tax exemption reason");

            MemoryStream ms = new MemoryStream();
            descriptor.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.IsNotNull(loadedInvoice);

            Assert.AreEqual(loadedInvoice.Taxes.Count, taxCount + 1);
            Assert.AreEqual(loadedInvoice.Taxes.Last().ExemptionReason, "Tax exemption reason");
            Assert.AreEqual(loadedInvoice.Taxes.Last().ExemptionReasonCode, TaxExemptionReasonCodes.VATEX_EU_132);
        } // !TestApplicableTradeTaxWithExemption()


        [TestMethod]
        public void TestNote()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            String note = System.Guid.NewGuid().ToString();
            descriptor.AddNote(note);

            MemoryStream ms = new MemoryStream();
            descriptor.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.IsNotNull(loadedInvoice);

            Assert.AreEqual(loadedInvoice.Notes.Count, 3); // 2 notes are already added by the _InvoiceProvider
            Assert.AreEqual(loadedInvoice.Notes.Last().Content, note);
        } // !TestNote()


        [TestMethod]
        public void TestDespatchDocumentReference()
        {
            String reference = System.Guid.NewGuid().ToString();
            DateTime adviseDate = DateTime.Today;

            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            descriptor.SetDespatchAdviceReferencedDocument(reference, adviseDate);

            MemoryStream ms = new MemoryStream();
            descriptor.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.IsNotNull(loadedInvoice);

            Assert.IsNotNull(loadedInvoice.DespatchAdviceReferencedDocument);
            Assert.AreEqual(loadedInvoice.DespatchAdviceReferencedDocument.ID, reference);
            Assert.IsNull(loadedInvoice.DespatchAdviceReferencedDocument.IssueDateTime); // not defined in Peppol standard!
        } // !TestNote()


        [TestMethod]
        public void TestReceivingAdviceReferencedDocumentRoundtrip()
        {
            string reference = Guid.NewGuid().ToString();
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            descriptor.SetReceivingAdviceReferencedDocument(reference, DateTime.Today);

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            Assert.IsNotNull(document.DocumentElement);
            namespaceManager.AddNamespace("cac", document.DocumentElement.GetNamespaceOfPrefix("cac"));
            namespaceManager.AddNamespace("cbc", document.DocumentElement.GetNamespaceOfPrefix("cbc"));
            Assert.AreEqual(reference, document.SelectSingleNode("/*/cac:ReceiptDocumentReference/cbc:ID", namespaceManager)?.InnerText);
            Assert.IsNull(document.SelectSingleNode("/*/cac:ReceiptDocumentReference/cbc:IssueDate", namespaceManager));

            stream.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            Assert.IsNotNull(loadedInvoice.ReceivingAdviceReferencedDocument);
            Assert.AreEqual(reference, loadedInvoice.ReceivingAdviceReferencedDocument.ID);
            Assert.IsNull(loadedInvoice.ReceivingAdviceReferencedDocument.IssueDateTime);
        } // !TestReceivingAdviceReferencedDocumentRoundtrip()


        [TestMethod]
        public void TestSampleCreditNote326()
        {
            string path = @"..\..\..\..\demodata\xRechnung\ubl-cn-br-de-17-test-557-code-326.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Type, InvoiceType.PartialInvoice);
            Assert.AreEqual(desc.Notes.Count, 1);
            Assert.AreEqual(desc.Notes.First().Content, "Invoice Note Description");
            Assert.AreEqual(desc.TradeLineItems.Count, 2);
            Assert.AreEqual(desc.TradeLineItems.First().Name, "Beratung");
            Assert.AreEqual(desc.TradeLineItems.First().Description, "Anforderungmanagament");
            Assert.AreEqual(desc.TradeLineItems.Last().Name, "Beratung");
            Assert.AreEqual(desc.TradeLineItems.Last().Description, String.Empty);
        } // !TestSampleCreditNote326()
        

        [TestMethod]
        public void TestSampleCreditNote384()
        {
            string path = @"..\..\..\..\demodata\xRechnung\ubl-cn-br-de-17-test-559-code-384.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Type, InvoiceType.Correction);
            Assert.AreEqual(desc.Notes.Count, 1);
            Assert.AreEqual(desc.Notes.First().Content, "Invoice Note Description");
            Assert.AreEqual(desc.TradeLineItems.Count, 2);
            Assert.AreEqual(desc.TradeLineItems.First().Name, "Beratung");
            Assert.AreEqual(desc.TradeLineItems.First().Description, "Anforderungmanagament");
            Assert.AreEqual(desc.TradeLineItems.Last().Name, "Beratung");
            Assert.AreEqual(desc.TradeLineItems.Last().Description, String.Empty);
        } // !TestSampleCreditNote326()


        [TestMethod]
        public void TestReferenceXRechnung21UBL()
        {
            string path = @"..\..\..\..\demodata\xRechnung\xRechnung UBL.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(Profile.XRechnung1, desc.Profile); // CustomizationID of the sample is xrechnung_1.2
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);

            Assert.AreEqual(desc.InvoiceNo, "0815-99-1-a");
            Assert.AreEqual(desc.InvoiceDate, new DateTime(2020, 6, 21));
            Assert.AreEqual(desc.PaymentReference, "0815-99-1-a");
            Assert.AreEqual(desc.OrderNo, "0815-99-1");
            Assert.AreEqual(desc.Currency, CurrencyCodes.EUR);

            Assert.AreEqual(desc.Buyer.Name, "Rechnungs Roulette GmbH & Co KG");
            Assert.AreEqual(desc.Buyer.City, "Klein Schlappstadt a.d. Lusche");
            Assert.AreEqual(desc.Buyer.Postcode, "12345");
            Assert.AreEqual(desc.Buyer.Country, CountryCodes.DE);
            Assert.AreEqual(desc.Buyer.Street, "Beispielgasse 17b");
            Assert.IsEmpty(desc.Buyer.SpecifiedLegalOrganization.TradingBusinessName);

            Assert.AreEqual(desc.BuyerContact.Name, "Manfred Mustermann");
            Assert.AreEqual(desc.BuyerContact.EmailAddress, "manfred.mustermann@rr.de");
            Assert.AreEqual(desc.BuyerContact.PhoneNo, "012345 98 765 - 44");

            Assert.AreEqual(desc.Seller.Name, "Harry Hirsch Holz- und Trockenbau");
            Assert.AreEqual(desc.Seller.City, "Klein Schlappstadt a.d. Lusche");
            Assert.AreEqual(desc.Seller.Postcode, "12345");
            Assert.AreEqual(desc.Seller.Country, CountryCodes.DE);
            Assert.AreEqual(desc.Seller.Street, "Beispielgasse 17a");
            Assert.IsEmpty(desc.Seller.SpecifiedLegalOrganization.TradingBusinessName);

            Assert.AreEqual(desc.SellerContact.Name, "Harry Hirsch");
            Assert.AreEqual(desc.SellerContact.EmailAddress, "harry.hirsch@hhhtb.de");
            Assert.AreEqual(desc.SellerContact.PhoneNo, "012345 78 657 - 8");

            Assert.AreEqual(desc.TradeLineItems.Count, 2);

            Assert.AreEqual(desc.TradeLineItems[0].SellerAssignedID, "0815");
            Assert.AreEqual(desc.TradeLineItems[0].Name, "Leimbinder");
            Assert.AreEqual(desc.TradeLineItems[0].Description, "Leimbinder 2x18m; Birke");
            Assert.AreEqual(desc.TradeLineItems[0].BilledQuantity, 1);
            Assert.AreEqual(desc.TradeLineItems[0].LineTotalAmount, 1245.98m);
            Assert.AreEqual(desc.TradeLineItems[0].TaxPercent, 19);

            Assert.AreEqual(desc.TradeLineItems[1].SellerAssignedID, "MON");
            Assert.AreEqual(desc.TradeLineItems[1].Name, "Montage");
            Assert.AreEqual(desc.TradeLineItems[1].Description, "Montage durch Fachpersonal");
            Assert.AreEqual(desc.TradeLineItems[1].BilledQuantity, 1);
            Assert.AreEqual(desc.TradeLineItems[1].LineTotalAmount, 200.00m);
            Assert.AreEqual(desc.TradeLineItems[1].TaxPercent, 7);

            Assert.AreEqual(desc.LineTotalAmount, 1445.98m);
            Assert.AreEqual(desc.TaxTotalAmount, 250.74m);
            Assert.AreEqual(desc.GrandTotalAmount, 1696.72m);
            Assert.AreEqual(desc.DuePayableAmount, 1696.72m);

            Assert.AreEqual(desc.Taxes[0].TaxAmount, 236.74m);
            Assert.AreEqual(desc.Taxes[0].BasisAmount, 1245.98m);
            Assert.AreEqual(desc.Taxes[0].Percent, 19);
            Assert.AreEqual(desc.Taxes[0].TypeCode, TaxTypes.VAT);
            Assert.AreEqual(desc.Taxes[0].CategoryCode, TaxCategoryCodes.S);

            Assert.AreEqual(desc.Taxes[1].TaxAmount, 14.0000m);
            Assert.AreEqual(desc.Taxes[1].BasisAmount, 200.00m);
            Assert.AreEqual(desc.Taxes[1].Percent, 7);
            Assert.AreEqual(desc.Taxes[1].TypeCode, TaxTypes.VAT);
            Assert.AreEqual(desc.Taxes[1].CategoryCode, TaxCategoryCodes.S);

            Assert.AreEqual(desc.GetTradePaymentTerms().FirstOrDefault().DueDate, new DateTime(2020, 6, 21));

            Assert.AreEqual(desc.CreditorBankAccounts[0].IBAN, "DE12500105170648489890");
            Assert.AreEqual(desc.CreditorBankAccounts[0].BIC, "INGDDEFFXXX");
            Assert.AreEqual(desc.CreditorBankAccounts[0].Name, "Harry Hirsch");

            Assert.AreEqual(desc.PaymentMeans.TypeCode, PaymentMeansTypeCodes.CreditTransferNonSEPA);
        } // !TestReferenceXRechnung21UBL()


        [TestMethod]
        public void TestDecimals()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.Clear();

            decimal netUnitPrice = 9.123456789m;
            decimal lineTotalTotalAmount = 123.456789m;
            decimal taxBasisAmount = 123.456789m;
            decimal grandTotalAmount = 123.456789m;
            decimal duePayableAmount = 123.456789m;

            desc.LineTotalAmount = lineTotalTotalAmount;
            desc.TaxBasisAmount = taxBasisAmount;
            desc.GrandTotalAmount = grandTotalAmount;
            desc.DuePayableAmount = duePayableAmount;

            desc.AddTradeLineItem(
                lineID: "1",
                id: new GlobalID(GlobalIDSchemeIdentifiers.EAN, "4012345001235"),
                sellerAssignedID: "TB100A4",
                name: "Trennblätter A4",
                billedQuantity: 20,
                unitCode: QuantityCodes.H87,
                netUnitPrice: netUnitPrice,
                grossUnitPrice: null, // isn't written in UBL format
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19m,
                taxType: TaxTypes.VAT);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);
            desc = InvoiceDescriptor.Load(ms);

            string invoiceAsString = Encoding.UTF8.GetString(ms.ToArray());

            // PriceAmount might have 4 decimals
            Assert.DoesNotContain($">{Math.Round(netUnitPrice, 2, MidpointRounding.AwayFromZero).ToString("F2", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.Contains($">{Math.Round(netUnitPrice, 4, MidpointRounding.AwayFromZero).ToString("F4", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.AreEqual(desc.TradeLineItems.First().NetUnitPrice, Math.Round(netUnitPrice, 4, MidpointRounding.AwayFromZero));

            // Grand total, due payable etc. must have two decimals max
            Assert.Contains($">{Math.Round(lineTotalTotalAmount, 2, MidpointRounding.AwayFromZero).ToString("F2", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.DoesNotContain($">{Math.Round(lineTotalTotalAmount, 4, MidpointRounding.AwayFromZero).ToString("F4", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.AreEqual(desc.LineTotalAmount, Math.Round(lineTotalTotalAmount, 2, MidpointRounding.AwayFromZero));

            Assert.Contains($">{Math.Round(taxBasisAmount, 2, MidpointRounding.AwayFromZero).ToString("F2", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.DoesNotContain($">{Math.Round(taxBasisAmount, 4, MidpointRounding.AwayFromZero).ToString("F4", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.AreEqual(desc.TaxBasisAmount, Math.Round(taxBasisAmount, 2, MidpointRounding.AwayFromZero));

            Assert.Contains($">{Math.Round(grandTotalAmount, 2, MidpointRounding.AwayFromZero).ToString("F2", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.DoesNotContain($">{Math.Round(grandTotalAmount, 4, MidpointRounding.AwayFromZero).ToString("F4", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.AreEqual(desc.GrandTotalAmount, Math.Round(grandTotalAmount, 2, MidpointRounding.AwayFromZero));

            Assert.Contains($">{Math.Round(duePayableAmount, 2, MidpointRounding.AwayFromZero).ToString("F2", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.DoesNotContain($">{Math.Round(duePayableAmount, 4, MidpointRounding.AwayFromZero).ToString("F4", CultureInfo.InvariantCulture)}<", invoiceAsString);
            Assert.AreEqual(desc.DuePayableAmount, Math.Round(duePayableAmount, 2, MidpointRounding.AwayFromZero));
        } // !TestDecimals()


        [TestMethod]
        public void TestDesignatedProductClassificationWithFullClassification()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.First().AddDesignatedProductClassification(
                DesignatedProductClassificationClassCodes.HS,
                "List Version ID Value",
                "Class Code",
                "Class Name");

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            string tempPath = Path.Combine(Path.GetTempPath(), "output.xml");
            Console.WriteLine($"Saving testfile for {nameof(TestDesignatedProductClassificationWithFullClassification)} to \"{tempPath}\"");
            desc.Save(tempPath, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            
            // string comparison
            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string content = reader.ReadToEnd();
            Assert.Contains("<cac:CommodityClassification>", content);
            Assert.Contains("<cbc:ItemClassificationCode listID=\"HS\" listVersionID=\"List Version ID Value\">Class Code</cbc:ItemClassificationCode>", content);
            Assert.Contains("</cac:CommodityClassification>", content);

            // structure comparison
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(DesignatedProductClassificationClassCodes.HS, loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ListID);
            Assert.AreEqual("List Version ID Value", loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ListVersionID);
            Assert.AreEqual("Class Code", loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassCode);
            Assert.AreEqual(String.Empty, loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassName);
        } // !TestDesignatedProductClassificationWithFullClassification()


        /// <summary>
        /// UBL credit notes contain tag names different from invoices for the document, the trade line items and the billed quantity.
        /// </summary>
        [TestMethod]
        public void TestBasicCreditNote()
        {
            string path = @"..\..\..\..\demodata\xRechnung\ubl-cn-br-de-17-test-559-code-384.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);
            
            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);
            Assert.AreEqual(desc.Type, InvoiceType.Correction);
            Assert.AreEqual(desc.GetTradeLineItems().Count, 2);
            Assert.AreEqual(desc.GetTradeLineItems().First().BilledQuantity, 33);
            Assert.AreEqual(desc.GetTradeLineItems().First().UnitCode, QuantityCodes.XPP);
            Assert.AreEqual(desc.GetTradeLineItems().Last().BilledQuantity, 42);
            Assert.AreEqual(desc.GetTradeLineItems().Last().UnitCode, QuantityCodes.XPP);
        } // !TestBasicCreditNote()


        /// <summary>
        /// UBL credit notes could have the tag "ns0"
        /// </summary>
        [TestMethod]
        public void TestCreaditNoteTagNS0()
        {
            string path = @"..\..\..\..\demodata\xRechnung\maxRechnung_creditnote.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(desc.Profile, Profile.XRechnung);
            Assert.AreEqual(desc.InvoiceNo, "1234567890");
            Assert.AreEqual(desc.InvoiceDate, new DateTime(2018, 10, 15));
        }

        /// <summary>
        /// Test DateTime format "yyyy-mm-dd+hh:mm" / "yyyy-MM-ddXXX"
        /// </summary>
        [TestMethod]
        public void TestNonStandardDateTimeFormat()
        {
            string path = @"..\..\..\..\demodata\xRechnung\01.01a-INVOICE_ubl.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(desc.InvoiceDate, new DateTime(2016, 04, 04));
        } // !TestNonStandardDateTimeFormat()


        /// <summary>
        /// Test that InvoicePeriod is not read TradeLineItem -> InvoicePeriod
        /// </summary>
        [TestMethod]
        public void TestDontMixInvoicePeriodWithTradeLineItem()
        {
            string path = @"..\..\..\..\demodata\xRechnung\01.01a-INVOICE_ubl.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.IsNull(desc.BillingPeriodStart);
            Assert.IsNull(desc.BillingPeriodEnd);
        } // !TestDontMixInvoicePeriodWithTradeLineItem()

        [TestMethod]
        public void TestSellerPartyDescription()
        {
            string path = @"..\..\..\..\demodata\xRechnung\maxRechnung_creditnote.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(desc.Seller.Description, $"Weitere rechtliche" + Environment.NewLine + "\t\t\t\t\tInformationen");
        } // !TestSellerPartyDescription()


        [TestMethod]
        public void TestBuyerSellerSchemeIds()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.Buyer.ID = new GlobalID(GlobalIDSchemeIdentifiers.DUNS, "123456789");
            desc.Seller.ID = new GlobalID(GlobalIDSchemeIdentifiers.AbnScheme, "987654321");
            desc.Buyer.SpecifiedLegalOrganization = new LegalOrganization(
                GlobalIDSchemeIdentifiers.DUNS,
                "123456789",
                "Buyer Company Ltd.");
            desc.Seller.SpecifiedLegalOrganization = new LegalOrganization(
                GlobalIDSchemeIdentifiers.AbnScheme,
                "987654321",
                "Seller Company Ltd.");
            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            
            Assert.AreEqual(loadedInvoice.Buyer.ID.SchemeID, GlobalIDSchemeIdentifiers.DUNS);
            Assert.AreEqual(loadedInvoice.Buyer.ID.ID, "123456789");            
            Assert.AreEqual(loadedInvoice.Seller.ID.SchemeID, GlobalIDSchemeIdentifiers.AbnScheme);
            Assert.AreEqual(loadedInvoice.Seller.ID.ID, "987654321");
            
            Assert.AreEqual(loadedInvoice.Buyer.SpecifiedLegalOrganization.ID.SchemeID, GlobalIDSchemeIdentifiers.DUNS);
            Assert.AreEqual(loadedInvoice.Buyer.SpecifiedLegalOrganization.ID.ID, "123456789");
            Assert.AreEqual(loadedInvoice.Seller.SpecifiedLegalOrganization.ID.SchemeID, GlobalIDSchemeIdentifiers.AbnScheme);
            Assert.AreEqual(loadedInvoice.Seller.SpecifiedLegalOrganization.ID.ID, "987654321");
        } // !TestBuyerSellerSchemeId()


        [TestMethod]
        public void DebitorAccountWithoutPaymentMeansIsWritten()
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            desc.PaymentMeans = null;
            desc.AddDebitorFinancialAccount("DE02120300000000202051", null);
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            Assert.Contains("DE02120300000000202051", Encoding.UTF8.GetString(ms.ToArray()));
        } // !DebitorAccountWithoutPaymentMeansIsWritten()


        [TestMethod]
        public void DocumentAllowanceWithoutTaxIsWritten()
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            desc.AddTradeAllowance(null, CurrencyCodes.EUR, 5m, "No tax", TaxTypes.VAT, TaxCategoryCodes.S, 19m);
            desc.GetTradeAllowances().Last().Tax = null;
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

            Assert.Contains("No tax", Encoding.UTF8.GetString(ms.ToArray()));
        } // !DocumentAllowanceWithoutTaxIsWritten()

        /// <summary>
        /// Invoice and credit note are told apart by the parsed root element, not by text in the first kilobyte (issue #48).
        /// </summary>
        [TestMethod]
        [DataRow(InvoiceType.CreditNote, "cn", 2048)] // root after a 2 KB comment
        [DataRow(InvoiceType.Invoice, "inv", 0)] // comment mentions <CreditNote> before the root
        public void TestUblRootDetectedByElementNotText(InvoiceType type, string prefix, int padding)
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.Type = type;
            XDocument document = _SaveUblDocument(desc);
            XElement root = document.Root!;
            string rootNamespace = root.Name.NamespaceName;
            root.Attributes().Where(a => a.IsNamespaceDeclaration && a.Value == rootNamespace).Remove();
            root.Add(new XAttribute(XNamespace.Xmlns + prefix, rootNamespace));
            document.AddFirst(new XComment(new string('x', padding) + " generated from <CreditNote> template "));

            using MemoryStream ms = new MemoryStream();
            document.Save(ms);
            ms.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(type, loadedInvoice.Type);
            Assert.AreEqual(desc.InvoiceNo, loadedInvoice.InvoiceNo);
            Assert.HasCount(desc.TradeLineItems.Count, loadedInvoice.TradeLineItems);
        } // !TestUblRootDetectedByElementNotText()


        [TestMethod]
        public void TestUblUnrelatedRootThrowsUnsupportedException()
        {
            string xml = $"<Order xmlns:cbc=\"{Cbc.NamespaceName}\"><cbc:ID>1</cbc:ID></Order>";
            using MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(xml));

            Assert.ThrowsExactly<UnsupportedException>(() => InvoiceDescriptor.Load(ms));
        } // !TestUblUnrelatedRootThrowsUnsupportedException()
    }
}
