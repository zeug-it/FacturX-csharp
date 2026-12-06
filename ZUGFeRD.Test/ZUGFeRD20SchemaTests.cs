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

using System.Xml;

namespace ZUGFeRD.Test
{
    /// <summary>
    /// Validates ZUGFeRD 2.0 writer output against the bundled ZUGFeRD 2.0 and 2.0.1 XSDs.
    /// </summary>
    [TestClass]
    public class ZUGFeRD20SchemaTests : TestBase
    {
        private readonly InvoiceProvider _InvoiceProvider = new InvoiceProvider();

        /// <summary>
        /// ZUGFeRD 2.0 (2019-03) and its corrigendum 2.0.1 (2019-10) share the guideline IDs, so the output has to satisfy both XSD sets.
        /// </summary>
        private IEnumerable<string> _schemaPaths(Profile profile, bool only201)
        {
            foreach (string release in only201 ? new[] { @"zugferdi201\Schema" } : new[] { @"zugferd20\Schema", @"zugferdi201\Schema" })
            {
                string file;
                switch (profile)
                {
                    case Profile.Minimum:
                    case Profile.BasicWL:
                        file = (release.StartsWith("zugferd20") ? @"BASIC und MINIMUM" : @"BASICWL und MINIMUM") + @"\zugferd2p0_basicwl_minimum.xsd";
                        break;
                    case Profile.Extended:
                        file = @"EXTENDED\zugferd2p0_extended.xsd";
                        break;
                    default: // ZUGFeRD 2.0 Basic is a subset of EN 16931 and has no own XSD
                        file = @"EN16931\zugferd2p0_en16931.xsd";
                        break;
                }
                yield return _makeSurePathIsCrossPlatformCompatible(@"..\..\..\..\documentation\" + release + @"\" + file);
            }
        }


        private List<string> _saveAndValidate(InvoiceDescriptor descriptor, Profile profile, bool only201 = false)
        {
            if ((profile == Profile.Minimum) || (profile == Profile.BasicWL))
            {
                descriptor.Type = InvoiceType.InvoiceInformation; // the 2.0 Minimum/BasicWL XSD only accepts TypeCode 751
            }

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version20, profile);
            List<string> errors = new List<string>();
            foreach (string path in _schemaPaths(profile, only201))
            {
                stream.Position = 0;
                XmlDocument document = new XmlDocument(); // a document keeps its schema set, so load it once per XSD
                document.Load(stream);
                errors.AddRange(_ValidateAgainstSchema(document, path).Select(e => profile + " (" + path + "): " + e));
            }
            return errors;
        }


        private static void _applyScenario(InvoiceDescriptor d, string scenario)
        {
            switch (scenario)
            {
                case "base":
                    break;
                case "lineTotalNotSet": // BT-106 is mandatory in the XSD and has to be computed from the lines
                    d.LineTotalAmount = null;
                    break;
                case "taxRepresentativeAndDeliveryTerms":
                    d.SellerTaxRepresentative = new Party { Name = "Tax representative", Country = CountryCodes.DE };
                    d.AddSellerTaxRepresentativeTaxRegistration("DE999999999", TaxRegistrationSchemeID.VA);
                    d.ApplicableTradeDeliveryTermsCode = TradeDeliveryTermCodes.CFR;
                    break;
                case "headerAdditionalReferencedDocument":
                    d.AddAdditionalReferencedDocument("ADD-1", AdditionalReferencedDocumentTypeCode.ReferenceDocument, new DateTime(2018, 3, 1), referenceTypeCode: ReferenceTypeCodes.AAB);
                    break;
                case "headerDeliveryNote":
                    d.SetDeliveryNoteReferenceDocument("DN-1", new DateTime(2018, 3, 2));
                    break;
                case "skonto":
                    d.AddTradePaymentTerms("3% Skonto", null, PaymentTermsType.Skonto, 10, 3m, 473m);
                    break;
                case "commentLine":
                    d.AddTradeLineCommentItem("Just a comment");
                    break;
                case "invoicer":
                    d.Invoicer = new Party { Name = "Invoicer", Country = CountryCodes.DE };
                    break;
                case "lineReferences":
                    TradeLineItem line = d.TradeLineItems[0];
                    line.AddAdditionalReferencedDocument("LADD-1", AdditionalReferencedDocumentTypeCode.ReferenceDocument, ReferenceTypeCodes.AAB, new DateTime(2018, 3, 1));
                    line.SetDeliveryNoteReferencedDocument("LDN-1", new DateTime(2018, 3, 2), "1");
                    line.ActualDeliveryDate = new DateTime(2018, 3, 3);
                    break;
                case "missingBusinessTerms":
                    _addMissingBusinessTerms(d);
                    break;
                case "profileBoundaries":
                    d.BillingPeriodStart = new DateTime(2018, 3, 1);
                    d.BillingPeriodEnd = new DateTime(2018, 3, 31);
                    d.TradeLineItems[0].SetLineStatus(LineStatusCodes.DocumentationClaim, LineStatusReasonCodes.DETAIL);
                    d.TradeLineItems[0].AddIncludedReferencedProduct("Part", 1m, QuantityCodes.C62);
                    d.AddLogisticsServiceCharge(5m, "Shipping", TaxTypes.VAT, TaxCategoryCodes.S, 19m);
                    d.GetCreditorFinancialAccounts()[0].Bankleitzahl = "12030000";
                    break;
                default:
                    throw new ArgumentException(scenario);
            }
        }


        private static void _addMissingBusinessTerms(InvoiceDescriptor d)
        {
            d.TradeLineItems[0].AddSpecifiedTradeAllowance(CurrencyCodes.EUR, 198m, 10m, "Rabatt", AllowanceReasonCodes.Discount); // BG-27
            d.SetContractReferencedDocument("C-1", new DateTime(2018, 1, 1)); // BT-12
            d.AddReceivableSpecifiedTradeAccountingAccount("4711"); // BT-19
            d.Seller.SpecifiedLegalOrganization = new LegalOrganization(GlobalIDSchemeIdentifiers.GLN, "4000001000005", "Seller AG"); // BT-30
            d.SetSellerElectronicAddress("seller@example.org", ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp); // BT-34
            d.SetBuyerElectronicAddress("buyer@example.org", ElectronicAddressSchemeIdentifiers.ElectronicMailSmtp); // BT-49
        }


        [TestMethod]
        [DataRow("base")]
        [DataRow("lineTotalNotSet")]
        [DataRow("taxRepresentativeAndDeliveryTerms")]
        [DataRow("headerAdditionalReferencedDocument")]
        [DataRow("headerDeliveryNote")]
        [DataRow("skonto")]
        [DataRow("commentLine")]
        [DataRow("invoicer")]
        [DataRow("lineReferences")]
        [DataRow("missingBusinessTerms")]
        [DataRow("profileBoundaries")]
        public void TestOutputIsSchemaValid(string scenario)
        {
            List<string> errors = new List<string>();
            foreach (Profile profile in new[] { Profile.Minimum, Profile.BasicWL, Profile.Basic, Profile.Comfort, Profile.Extended })
            {
                InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
                _applyScenario(descriptor, scenario);
                // InvoicerTradeParty (Extended) was added with 2.0.1; the 2.0 Extended XSD does not know it
                errors.AddRange(_saveAndValidate(descriptor, profile, only201: (scenario == "invoicer") && (profile == Profile.Extended)));
            }
            Assert.IsEmpty(errors, String.Join(Environment.NewLine, errors));
        } // !TestOutputIsSchemaValid()


        [TestMethod]
        public void TestWritesBusinessTermsMissingBefore()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            _addMissingBusinessTerms(descriptor);

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version20, Profile.Comfort);
            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager ns = new XmlNamespaceManager(document.NameTable);
            ns.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");

            Assert.AreEqual("10.00", document.SelectSingleNode("//ram:SpecifiedLineTradeSettlement/ram:SpecifiedTradeAllowanceCharge/ram:ActualAmount", ns)?.InnerText);
            Assert.AreEqual("C-1", document.SelectSingleNode("//ram:ApplicableHeaderTradeAgreement/ram:ContractReferencedDocument/ram:IssuerAssignedID", ns)?.InnerText);
            Assert.AreEqual("4711", document.SelectSingleNode("//ram:ApplicableHeaderTradeSettlement/ram:ReceivableSpecifiedTradeAccountingAccount/ram:ID", ns)?.InnerText);
            Assert.AreEqual("4000001000005", document.SelectSingleNode("//ram:SellerTradeParty/ram:SpecifiedLegalOrganization/ram:ID", ns)?.InnerText);
            Assert.AreEqual("seller@example.org", document.SelectSingleNode("//ram:SellerTradeParty/ram:URIUniversalCommunication/ram:URIID", ns)?.InnerText);
            Assert.AreEqual("buyer@example.org", document.SelectSingleNode("//ram:BuyerTradeParty/ram:URIUniversalCommunication/ram:URIID", ns)?.InnerText);

            stream.Position = 0;
            InvoiceDescriptor loaded = InvoiceDescriptor.Load(stream);
            Assert.AreEqual(10m, loaded.TradeLineItems[0].GetSpecifiedTradeAllowances().Single().ActualAmount);
            Assert.AreEqual("C-1", loaded.ContractReferencedDocument?.ID);
            Assert.AreEqual("4711", loaded.GetReceivableSpecifiedTradeAccountingAccounts().Single().TradeAccountID);
            Assert.AreEqual("4000001000005", loaded.Seller.SpecifiedLegalOrganization?.ID?.ID);
            Assert.AreEqual("seller@example.org", loaded.SellerElectronicAddress?.Address);
            Assert.AreEqual("buyer@example.org", loaded.BuyerElectronicAddress?.Address);
        } // !TestWritesBusinessTermsMissingBefore()


        /// <summary>
        /// Basic and Extended are read by the 2.0 reader (Comfort goes to the 2.3 reader); BT-30 must survive the round trip.
        /// </summary>
        [TestMethod]
        [DataRow(Profile.Basic)]
        [DataRow(Profile.Extended)]
        public void TestLegalOrganizationRoundTrip(Profile profile)
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            _addMissingBusinessTerms(descriptor);

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version20, profile);
            stream.Position = 0;
            InvoiceDescriptor loaded = InvoiceDescriptor.Load(stream);

            Assert.AreEqual(Profile.Extended == profile ? Profile.Extended : Profile.Basic, loaded.Profile);
            Assert.AreEqual("4000001000005", loaded.Seller.SpecifiedLegalOrganization?.ID?.ID);
            Assert.AreEqual(descriptor.Seller.SpecifiedLegalOrganization.ID.SchemeID, loaded.Seller.SpecifiedLegalOrganization?.ID?.SchemeID);
        } // !TestLegalOrganizationRoundTrip()
    }
}
