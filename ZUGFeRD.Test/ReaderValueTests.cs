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
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ZUGFeRD.Test
{
    /// <summary>
    /// Readers return null for absent or malformed values instead of inventing them
    /// (https://github.com/zeug-it/zugferd-dotnet/issues/33, https://github.com/zeug-it/zugferd-dotnet/issues/34).
    /// </summary>
    [TestClass]
    public class ReaderValueTests : TestBase
    {
        private const string Allowance = "<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>false</udt:Indicator></ram:ChargeIndicator>" +
            "<ram:ActualAmount>5.00</ram:ActualAmount><ram:Reason>Discount</ram:Reason></ram:SpecifiedTradeAllowanceCharge>";


        private static InvoiceDescriptor _LoadCii(string settlement = "", string agreement = "", string line = "", string exchangedDocument = "<ram:ID>INV-1</ram:ID><ram:TypeCode>380</ram:TypeCode>")
        {
            string lineItem = line.Length == 0 ? "" :
                "<ram:IncludedSupplyChainTradeLineItem><ram:AssociatedDocumentLineDocument><ram:LineID>1</ram:LineID></ram:AssociatedDocumentLineDocument>" +
                "<ram:SpecifiedTradeProduct><ram:Name>A</ram:Name></ram:SpecifiedTradeProduct>" + line + "</ram:IncludedSupplyChainTradeLineItem>";
            return _LoadFromString(_MinimalCii(exchangedDocument,
                lineItem +
                "<ram:ApplicableHeaderTradeAgreement>" + agreement + "</ram:ApplicableHeaderTradeAgreement>" +
                "<ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode>" + settlement + "</ram:ApplicableHeaderTradeSettlement>"));
        }


        private string _ReadDemo(string relativePath)
        {
            return File.ReadAllText(_makeSurePathIsCrossPlatformCompatible(@"..\..\..\..\demodata\" + relativePath));
        }


        [TestMethod]
        public void HeaderAllowanceWithoutReasonCodeRoundTripsWithoutReasonCode()
        {
            InvoiceDescriptor desc = _LoadCii(Allowance);

            Assert.IsNull(desc.GetTradeAllowances().Single().ReasonCode);
            desc.GrandTotalAmount = 0m; // BT-112 is mandatory for writing
            using MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            Assert.DoesNotContain("ReasonCode", Encoding.UTF8.GetString(ms.ToArray()));
        }


        [TestMethod]
        public void TaxCurrencyAedIsNotDropped()
        {
            Assert.AreEqual(CurrencyCodes.AED, _LoadCii("<ram:TaxCurrencyCode>AED</ram:TaxCurrencyCode>").TaxCurrency);
        }


        [TestMethod]
        public void AllowanceChargeWithoutChargeIndicatorIsNeitherAllowanceNorCharge()
        {
            string noIndicator = "<ram:SpecifiedTradeAllowanceCharge><ram:ActualAmount>5.00</ram:ActualAmount></ram:SpecifiedTradeAllowanceCharge>";
            InvoiceDescriptor desc = _LoadCii(noIndicator,
                line: "<ram:SpecifiedLineTradeSettlement>" + noIndicator + "</ram:SpecifiedLineTradeSettlement>");

            Assert.IsEmpty(desc.GetTradeCharges());
            Assert.IsEmpty(desc.GetTradeAllowances());
            Assert.IsEmpty(desc.TradeLineItems.Single().GetSpecifiedTradeCharges());
            Assert.IsEmpty(desc.TradeLineItems.Single().GetSpecifiedTradeAllowances());
        }


        [TestMethod]
        public void LineAllowanceWithoutBasisAmountUsesInvoiceCurrency()
        {
            InvoiceDescriptor desc = _LoadCii(line: "<ram:SpecifiedLineTradeSettlement>" + Allowance + "</ram:SpecifiedLineTradeSettlement>");

            TradeAllowance allowance = desc.TradeLineItems.Single().GetSpecifiedTradeAllowances().Single();
            Assert.AreEqual(CurrencyCodes.EUR, allowance.Currency);
            Assert.IsNull(allowance.BasisAmount);
            Assert.IsNull(allowance.ReasonCode);
        }


        [TestMethod]
        public void TaxRegistrationWithoutSchemeIsUnknown()
        {
            InvoiceDescriptor desc = _LoadCii(agreement: "<ram:SellerTradeParty><ram:Name>S</ram:Name><ram:SpecifiedTaxRegistration><ram:ID>DE123</ram:ID></ram:SpecifiedTaxRegistration></ram:SellerTradeParty>");

            Assert.AreEqual(TaxRegistrationSchemeID.Unknown, desc.SellerTaxRegistration.Single().SchemeID);
        }


        [TestMethod]
        public void ReferencedDocumentWithoutTypeCodeHasNoTypeCode()
        {
            InvoiceDescriptor desc = _LoadCii(agreement: "<ram:AdditionalReferencedDocument><ram:IssuerAssignedID>D-1</ram:IssuerAssignedID></ram:AdditionalReferencedDocument>");

            Assert.IsNull(desc.AdditionalReferencedDocuments.Single().TypeCode);
        }


        [TestMethod]
        public void AccountingAccountWithoutTypeCodeHasNoTypeCode()
        {
            InvoiceDescriptor desc = _LoadCii("<ram:ReceivableSpecifiedTradeAccountingAccount><ram:ID>4711</ram:ID></ram:ReceivableSpecifiedTradeAccountingAccount>");

            Assert.IsNull(desc.GetReceivableSpecifiedTradeAccountingAccounts().Single().TradeAccountTypeCode);
        }


        [TestMethod]
        public void UblTaxSubtotalAndAllowanceWithoutCodesStayEmpty()
        {
            InvoiceDescriptor desc = _LoadFromString("<ubl:Invoice xmlns:ubl=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" " +
                "xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" " +
                "xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\">" +
                "<cbc:ID>INV-1</cbc:ID><cbc:IssueDate>2024-01-01</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode>" +
                "<cac:AllowanceCharge><cbc:ChargeIndicator>false</cbc:ChargeIndicator><cbc:Amount currencyID=\"EUR\">5.00</cbc:Amount></cac:AllowanceCharge>" +
                "<cac:TaxTotal><cbc:TaxAmount currencyID=\"EUR\">19.00</cbc:TaxAmount><cac:TaxSubtotal><cbc:TaxableAmount currencyID=\"EUR\">100.00</cbc:TaxableAmount>" +
                "<cbc:TaxAmount currencyID=\"EUR\">19.00</cbc:TaxAmount><cac:TaxCategory><cbc:Percent>19</cbc:Percent></cac:TaxCategory></cac:TaxSubtotal></cac:TaxTotal>" +
                "</ubl:Invoice>");

            Tax tax = desc.GetApplicableTradeTaxes().Single();
            Assert.IsNull(tax.CategoryCode);
            Assert.IsNull(tax.TypeCode);
            TradeAllowance allowance = desc.GetTradeAllowances().Single();
            Assert.IsNull(allowance.BasisAmount);
            Assert.IsNull(allowance.ReasonCode);
        }


        [TestMethod]
        public void ZUGFeRD1MissingTotalsAndSubjectCodeAreNull()
        {
            string xml = _ReadDemo(@"ZUGFeRD-invoice-1.0.xml");
            xml = Regex.Replace(xml, "<ram:SubjectCode>[^<]*</ram:SubjectCode>", "", RegexOptions.None, TimeSpan.FromSeconds(1));
            int start = xml.IndexOf("<ram:SpecifiedTradeSettlementMonetarySummation>", StringComparison.Ordinal);
            int end = xml.IndexOf("</ram:SpecifiedTradeSettlementMonetarySummation>", start, StringComparison.Ordinal) + "</ram:SpecifiedTradeSettlementMonetarySummation>".Length;
            InvoiceDescriptor desc = _LoadFromString(xml.Remove(start, end - start));

            Assert.IsNull(desc.TaxTotalAmount);
            Assert.IsNull(desc.GrandTotalAmount);
            Assert.IsNull(desc.DuePayableAmount);
            Assert.IsTrue(desc.Notes.All(n => n.SubjectCode == null));
        }


        [TestMethod]
        public void ZUGFeRD20AllowanceWithoutReasonCodeHasNoReasonCode()
        {
            InvoiceDescriptor desc = _LoadFromString(_ReadDemo(@"zugferd20\zugferd_2p0_EXTENDED_Warenrechnung.xml"));

            Assert.IsNotEmpty(desc.GetTradeAllowances());
            Assert.IsTrue(desc.GetTradeAllowances().All(a => a.ReasonCode == null));
        }


        [TestMethod]
        [DataRow("1,5", null)]
        [DataRow("(12)", null)]
        [DataRow("1e3", null)]
        [DataRow("$5", null)]
        [DataRow("12.50", "12.50")]
        [DataRow("-3", "-3")]
        [DataRow(" 7.1 ", "7.1")]
        public void AmountsAcceptOnlyXsdDecimals(string raw, string? expected)
        {
            InvoiceDescriptor desc = _LoadCii("<ram:SpecifiedTradeSettlementHeaderMonetarySummation><ram:LineTotalAmount>" + raw +
                "</ram:LineTotalAmount></ram:SpecifiedTradeSettlementHeaderMonetarySummation>");

            Assert.AreEqual(expected == null ? null : decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), desc.LineTotalAmount);
        }


        [TestMethod]
        public void CodesResolveOnlyMappedValues()
        {
            Assert.IsNull(_LoadCii("<ram:TaxCurrencyCode>5</ram:TaxCurrencyCode>").TaxCurrency);
            Assert.AreEqual(InvoiceType.Invoice, _LoadCii(exchangedDocument: "<ram:ID>INV-1</ram:ID><ram:TypeCode> 380 </ram:TypeCode>").Type);
            foreach (string unknownType in new[] { "2", "999" })
            {
                InvoiceType type = _LoadCii(exchangedDocument: "<ram:ID>INV-1</ram:ID><ram:TypeCode>" + unknownType + "</ram:TypeCode>").Type;
                Assert.IsTrue(Enum.IsDefined(type), unknownType);
                Assert.AreNotEqual(InvoiceType.CreditNoteRelatedToGoodsOrServices, type, unknownType);
            }

            InvoiceDescriptor desc = _LoadCii("<ram:SpecifiedTradeAllowanceCharge><ram:ChargeIndicator><udt:Indicator>true</udt:Indicator></ram:ChargeIndicator>" +
                "<ram:ActualAmount>5.00</ram:ActualAmount><ram:ReasonCode> FC </ram:ReasonCode></ram:SpecifiedTradeAllowanceCharge>");
            Assert.AreEqual(ChargeReasonCodes.FreightService, desc.GetTradeCharges().Single().ReasonCode);
        }


        [TestMethod]
        public void IdentifiersAreTrimmed()
        {
            Assert.AreEqual("INV-1", _LoadCii(exchangedDocument: "<ram:ID>\n  INV-1\n</ram:ID><ram:TypeCode>380</ram:TypeCode>").InvoiceNo);
        }


        /// <summary>
        /// Integers are read as xs:integer, not with the current culture (e.g. ar-SA has a different negative sign).
        /// </summary>
        [TestMethod]
        public void IntegersAreParsedIndependentOfCurrentCulture()
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("ar-SA");

                InvoiceDescriptor structured = _LoadCii("<ram:SpecifiedTradePaymentTerms><ram:ApplicableTradePaymentDiscountTerms>" +
                    "<ram:BasisPeriodMeasure unitCode=\"DAY\">-5</ram:BasisPeriodMeasure><ram:CalculationPercent>2</ram:CalculationPercent>" +
                    "</ram:ApplicableTradePaymentDiscountTerms></ram:SpecifiedTradePaymentTerms>");
                Assert.AreEqual(-5, structured.GetTradePaymentTerms().Single().DueDays);

                InvoiceDescriptor xrechnung = _LoadCii("<ram:SpecifiedTradePaymentTerms><ram:Description>#SKONTO#TAGE=-5#PROZENT=2.00#\n</ram:Description></ram:SpecifiedTradePaymentTerms>");
                Assert.AreEqual(-5, xrechnung.GetTradePaymentTerms().Single().DueDays);
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }


        [TestMethod]
        public void LoadOfMissingFileNamesThePath()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xml");

            FileNotFoundException ex = Assert.ThrowsExactly<FileNotFoundException>(() => InvoiceDescriptor.Load(path));

            Assert.AreEqual(path, ex.FileName);
            Assert.Contains(path, ex.Message);
        }
    }
}
