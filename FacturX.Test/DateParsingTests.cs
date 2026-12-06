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
namespace ZUGFeRD.Test
{
    [TestClass]
    public class DateParsingTests : TestBase
    {
        private static InvoiceDescriptor _LoadUblIssueDate(string issueDate)
        {
            return _LoadFromString("<ubl:Invoice xmlns:ubl=\"urn:oasis:names:specification:ubl:schema:xsd:Invoice-2\" " +
                "xmlns:cac=\"urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2\" " +
                "xmlns:cbc=\"urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2\">" +
                "<cbc:ID>INV-1</cbc:ID><cbc:IssueDate>" + issueDate + "</cbc:IssueDate><cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode></ubl:Invoice>");
        }


        private static InvoiceDescriptor _LoadCiiDates(string issueDate, string deliveryDate, string referencedDocumentDate)
        {
            return _LoadFromString(_MinimalCii(
                "<ram:ID>INV-1</ram:ID><ram:TypeCode>380</ram:TypeCode>" +
                "<ram:IssueDateTime><udt:DateTimeString format=\"102\">" + issueDate + "</udt:DateTimeString></ram:IssueDateTime>",
                "<ram:ApplicableHeaderTradeAgreement><ram:ContractReferencedDocument><ram:IssuerAssignedID>C-1</ram:IssuerAssignedID>" +
                "<ram:FormattedIssueDateTime><qdt:DateTimeString format=\"610\">" + referencedDocumentDate + "</qdt:DateTimeString></ram:FormattedIssueDateTime>" +
                "</ram:ContractReferencedDocument></ram:ApplicableHeaderTradeAgreement>" +
                "<ram:ApplicableHeaderTradeDelivery><ram:ActualDeliverySupplyChainEvent><ram:OccurrenceDateTime>" +
                "<udt:DateTimeString format=\"102\">" + deliveryDate + "</udt:DateTimeString></ram:OccurrenceDateTime></ram:ActualDeliverySupplyChainEvent></ram:ApplicableHeaderTradeDelivery>" +
                "<ram:ApplicableHeaderTradeSettlement><ram:InvoiceCurrencyCode>EUR</ram:InvoiceCurrencyCode>" +
                "<ram:InvoiceReferencedDocument><ram:IssuerAssignedID>R-1</ram:IssuerAssignedID>" +
                "<ram:FormattedIssueDateTime><qdt:DateTimeString format=\"610\">" + referencedDocumentDate + "</qdt:DateTimeString></ram:FormattedIssueDateTime>" +
                "</ram:InvoiceReferencedDocument></ram:ApplicableHeaderTradeSettlement>"));
        }


        /// <summary>
        /// xs:date and xs:dateTime with time zone or fraction no longer abort Load (https://github.com/zeug-it/FacturX-csharp/issues/35).
        /// </summary>
        [TestMethod]
        [DataRow("2024-01-15")]
        [DataRow("2024-01-15Z")]
        [DataRow("2024-01-15+01:00")]
        [DataRow("2024-01-15-05:00")]
        [DataRow("2024-01-15T10:00:00Z")]
        [DataRow("2024-01-15T10:00:00+01:00")]
        [DataRow("2024-01-15T10:00:00.123+01:00")]
        public void UblIssueDateAcceptsXsdDateVariants(string issueDate)
        {
            DateTime? invoiceDate = _LoadUblIssueDate(issueDate).InvoiceDate;

            Assert.AreEqual(new DateTime(2024, 1, 15), invoiceDate?.Date);
        }


        /// <summary>
        /// Readers that select ram:FormattedIssueDateTime see the format attribute of its DateTimeString child (https://github.com/zeug-it/FacturX-csharp/issues/35).
        /// </summary>
        [TestMethod]
        public void CiiFormattedIssueDateTimeHonoursFormat610()
        {
            InvoiceDescriptor desc = _LoadCiiDates("20240115", "20240116", "202401");

            Assert.AreEqual(new DateTime(2024, 1, 15), desc.InvoiceDate);
            Assert.AreEqual(new DateTime(2024, 1, 16), desc.ActualDeliveryDate);
            Assert.AreEqual(new DateTime(2024, 1, 1), desc.ContractReferencedDocument.IssueDateTime);
            Assert.AreEqual(new DateTime(2024, 1, 1), desc.GetInvoiceReferencedDocuments().Single().IssueDateTime);
        }


        /// <summary>
        /// An invalid date is null in every field instead of aborting Load in some (https://github.com/zeug-it/FacturX-csharp/issues/35).
        /// </summary>
        [TestMethod]
        [DataRow("20241315", "20241315", "2024ab")]
        [DataRow("2024115", "2024115", "20241")]
        public void InvalidDatesAreNullInEveryField(string issueDate, string deliveryDate, string referencedDocumentDate)
        {
            InvoiceDescriptor desc = _LoadCiiDates(issueDate, deliveryDate, referencedDocumentDate);

            Assert.IsNull(desc.InvoiceDate);
            Assert.IsNull(desc.ActualDeliveryDate);
            Assert.IsNull(desc.ContractReferencedDocument.IssueDateTime);
            Assert.IsNull(desc.GetInvoiceReferencedDocuments().Single().IssueDateTime);
        }
    }
}
