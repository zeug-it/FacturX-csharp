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
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace ZUGFeRD.Test
{
    [TestClass]
    public class ZUGFeRD22Tests : TestBase
    {
        private InvoiceProvider _InvoiceProvider = new InvoiceProvider();

        [TestMethod]
        [DataRow(false, true)]
        [DataRow(true, true)]
        [DataRow(true, false)]
        public void TestMinimumOutputValidatesAgainstSchema(bool addOptionalFields, bool hasDeliveryDate)
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            if (addOptionalFields)
            {
                descriptor.Seller.ID = new GlobalID(null, "SELLER-23");
                descriptor.Seller.Street2 = "Building A";
                descriptor.Seller.AddressLine3 = "Third address line";
                descriptor.Seller.CountrySubdivisionName = "Bavaria";
                descriptor.SellerTaxRepresentative = new Party { Name = "Tax representative" };
                descriptor.SetContractReferencedDocument("CONTRACT-23", descriptor.InvoiceDate);
                descriptor.TotalPrepaidAmount = 10m;
                descriptor.DuePayableAmount -= 10m;
            }

            if (!hasDeliveryDate)
            {
                descriptor.ActualDeliveryDate = null;
                descriptor.Buyer.Country = null;
            }

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Minimum);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            string schemaPath = _makeSurePathIsCrossPlatformCompatible(@"..\..\..\..\documentation\zugferd23de\Schema\0. Factur-X_1.07.2_MINIMUM\Factur-X_1.07.2_MINIMUM.xsd");
            List<string> validationErrors = _ValidateAgainstSchema(document, schemaPath);
            Assert.IsEmpty(validationErrors, String.Join(Environment.NewLine, validationErrors));

            stream.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.Seller.Country);
            CountryCodes? expectedBuyerCountry = hasDeliveryDate ? CountryCodes.DE : null;
            Assert.AreEqual(expectedBuyerCountry, loadedInvoice.Buyer.Country);
            Assert.AreEqual(descriptor.DuePayableAmount, loadedInvoice.DuePayableAmount);
        }

        [TestMethod]
        [DataRow(Profile.Minimum, false)]
        [DataRow(Profile.BasicWL, false)]
        [DataRow(Profile.Basic, false)]
        [DataRow(Profile.Comfort, true)]
        [DataRow(Profile.Extended, true)]
        [DataRow(Profile.XRechnung1, true)]
        [DataRow(Profile.XRechnung, true)]
        public void TestReceivingAdviceReferencedDocumentProfileBoundaries(Profile profile, bool expected)
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            descriptor.SetReceivingAdviceReferencedDocument("RECEIPT-23", new DateTime(2026, 8, 15));

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, profile);
            stream.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            Assert.AreEqual(expected, loadedInvoice.ReceivingAdviceReferencedDocument != null);
            if (expected)
            {
                DateTime? expectedDate = profile == Profile.Extended ? new DateTime(2026, 8, 15) : (DateTime?)null;
                ReceivingAdviceReferencedDocument receivingAdvice = loadedInvoice.ReceivingAdviceReferencedDocument;
                Assert.IsNotNull(receivingAdvice);
                Assert.AreEqual("RECEIPT-23", receivingAdvice.ID);
                Assert.AreEqual(expectedDate, receivingAdvice.IssueDateTime);
            }
        } // !TestReceivingAdviceReferencedDocumentProfileBoundaries()


        [TestMethod]
        public void TestReceivingAdviceReferencedDocumentOrder()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            descriptor.SetDespatchAdviceReferencedDocument("DESPATCH-23");
            descriptor.SetReceivingAdviceReferencedDocument("RECEIPT-23");
            descriptor.SetDeliveryNoteReferenceDocument("DELIVERY-23");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", document.DocumentElement.GetNamespaceOfPrefix("ram"));
            XmlNode? despatchAdviceNode = document.SelectSingleNode("//ram:ApplicableHeaderTradeDelivery/ram:DespatchAdviceReferencedDocument", namespaceManager);
            XmlNode? receivingAdviceNode = document.SelectSingleNode("//ram:ApplicableHeaderTradeDelivery/ram:ReceivingAdviceReferencedDocument", namespaceManager);
            XmlNode? deliveryNoteNode = document.SelectSingleNode("//ram:ApplicableHeaderTradeDelivery/ram:DeliveryNoteReferencedDocument", namespaceManager);

            Assert.IsNotNull(despatchAdviceNode);
            Assert.IsNotNull(receivingAdviceNode);
            Assert.IsNotNull(deliveryNoteNode);
            Assert.IsNotNull(receivingAdviceNode.ParentNode);
            List<XmlNode> deliveryChildren = receivingAdviceNode.ParentNode.ChildNodes.Cast<XmlNode>().ToList();
            Assert.IsTrue(deliveryChildren.IndexOf(despatchAdviceNode) < deliveryChildren.IndexOf(receivingAdviceNode));
            Assert.IsTrue(deliveryChildren.IndexOf(receivingAdviceNode) < deliveryChildren.IndexOf(deliveryNoteNode));
        } // !TestReceivingAdviceReferencedDocumentOrder()


        [TestMethod]
        public void TestLineDespatchAdviceReferencedDocumentRoundtripExtended()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.SetDespatchAdviceReferencedDocument("DESPATCH-LINE-23", new DateTime(2026, 8, 14), "10");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            TradeLineItem loadedLineItem = loadedInvoice.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            Assert.IsNotNull(loadedLineItem.DespatchAdviceReferencedDocument);
            Assert.AreEqual("DESPATCH-LINE-23", loadedLineItem.DespatchAdviceReferencedDocument.ID);
            Assert.AreEqual("10", loadedLineItem.DespatchAdviceReferencedDocument.LineID);
            Assert.AreEqual(new DateTime(2026, 8, 14), loadedLineItem.DespatchAdviceReferencedDocument.IssueDateTime);
            Assert.IsNull(loadedLineItem.ReceivingAdviceReferencedDocument);

            // the line level reference must neither leak into the document level nor into the other lines
            Assert.IsNull(loadedInvoice.DespatchAdviceReferencedDocument);
            Assert.IsTrue(loadedInvoice.TradeLineItems.Where(i => i != loadedLineItem).All(i => i.DespatchAdviceReferencedDocument == null));
        } // !TestLineDespatchAdviceReferencedDocumentRoundtripExtended()


        [TestMethod]
        public void TestLineReceivingAdviceReferencedDocumentRoundtripExtended()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.SetReceivingAdviceReferencedDocument("RECEIPT-LINE-23", new DateTime(2026, 8, 16), "20");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            TradeLineItem loadedLineItem = loadedInvoice.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            Assert.IsNotNull(loadedLineItem.ReceivingAdviceReferencedDocument);
            Assert.AreEqual("RECEIPT-LINE-23", loadedLineItem.ReceivingAdviceReferencedDocument.ID);
            Assert.AreEqual("20", loadedLineItem.ReceivingAdviceReferencedDocument.LineID);
            Assert.AreEqual(new DateTime(2026, 8, 16), loadedLineItem.ReceivingAdviceReferencedDocument.IssueDateTime);
            Assert.IsNull(loadedLineItem.DespatchAdviceReferencedDocument);

            // the line level reference must neither leak into the document level nor into the other lines
            Assert.IsNull(loadedInvoice.ReceivingAdviceReferencedDocument);
            Assert.IsTrue(loadedInvoice.TradeLineItems.Where(i => i != loadedLineItem).All(i => i.ReceivingAdviceReferencedDocument == null));
        } // !TestLineReceivingAdviceReferencedDocumentRoundtripExtended()


        [TestMethod]
        public void TestLineDespatchAndReceivingAdviceReferencedDocumentWithoutDateAndLineId()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.SetDespatchAdviceReferencedDocument("DESPATCH-LINE-23");
            lineItem.SetReceivingAdviceReferencedDocument("RECEIPT-LINE-23");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            TradeLineItem loadedLineItem = loadedInvoice.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            Assert.IsNotNull(loadedLineItem.DespatchAdviceReferencedDocument);
            Assert.AreEqual("DESPATCH-LINE-23", loadedLineItem.DespatchAdviceReferencedDocument.ID);
            Assert.IsTrue(string.IsNullOrEmpty(loadedLineItem.DespatchAdviceReferencedDocument.LineID)); // missing elements are read as empty strings
            Assert.IsNull(loadedLineItem.DespatchAdviceReferencedDocument.IssueDateTime);
            Assert.IsNotNull(loadedLineItem.ReceivingAdviceReferencedDocument);
            Assert.AreEqual("RECEIPT-LINE-23", loadedLineItem.ReceivingAdviceReferencedDocument.ID);
            Assert.IsTrue(string.IsNullOrEmpty(loadedLineItem.ReceivingAdviceReferencedDocument.LineID));
            Assert.IsNull(loadedLineItem.ReceivingAdviceReferencedDocument.IssueDateTime);
        } // !TestLineDespatchAndReceivingAdviceReferencedDocumentWithoutDateAndLineId()


        [TestMethod]
        public void TestLineDespatchAndReceivingAdviceReferencedDocumentOrder()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.ActualDeliveryDate = new DateTime(2026, 8, 13);
            lineItem.SetDeliveryNoteReferencedDocument("DELIVERY-LINE-23", new DateTime(2026, 8, 13), "30");
            lineItem.SetReceivingAdviceReferencedDocument("RECEIPT-LINE-23", new DateTime(2026, 8, 16), "20");
            lineItem.SetDespatchAdviceReferencedDocument("DESPATCH-LINE-23", new DateTime(2026, 8, 14), "10");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", document.DocumentElement.GetNamespaceOfPrefix("ram"));
            XmlNode? lineDeliveryNode = document.SelectSingleNode("//ram:IncludedSupplyChainTradeLineItem[ram:SpecifiedTradeProduct/ram:SellerAssignedID='TB100A4']/ram:SpecifiedLineTradeDelivery", namespaceManager);
            Assert.IsNotNull(lineDeliveryNode);

            List<string> deliveryChildren = lineDeliveryNode.ChildNodes.Cast<XmlNode>().Select(n => n.LocalName).ToList();
            int actualDeliveryIndex = deliveryChildren.IndexOf("ActualDeliverySupplyChainEvent");
            int despatchAdviceIndex = deliveryChildren.IndexOf("DespatchAdviceReferencedDocument");
            int receivingAdviceIndex = deliveryChildren.IndexOf("ReceivingAdviceReferencedDocument");
            int deliveryNoteIndex = deliveryChildren.IndexOf("DeliveryNoteReferencedDocument");
            Assert.IsTrue(actualDeliveryIndex >= 0);
            Assert.IsTrue(actualDeliveryIndex < despatchAdviceIndex);
            Assert.IsTrue(despatchAdviceIndex < receivingAdviceIndex);
            Assert.IsTrue(receivingAdviceIndex < deliveryNoteIndex);

            // content order defined by ram:ReferencedDocumentType
            List<string> expectedContent = new List<string>() { "IssuerAssignedID", "LineID", "FormattedIssueDateTime" };
            foreach (string elementName in new[] { "DespatchAdviceReferencedDocument", "ReceivingAdviceReferencedDocument" })
            {
                XmlNode? referencedDocumentNode = lineDeliveryNode.SelectSingleNode($"ram:{elementName}", namespaceManager);
                Assert.IsNotNull(referencedDocumentNode);
                CollectionAssert.AreEqual(expectedContent, referencedDocumentNode.ChildNodes.Cast<XmlNode>().Select(n => n.LocalName).ToList());
            }
        } // !TestLineDespatchAndReceivingAdviceReferencedDocumentOrder()


        [TestMethod]
        [DataRow(Profile.Basic)]
        [DataRow(Profile.Comfort)]
        [DataRow(Profile.XRechnung1)]
        [DataRow(Profile.XRechnung)]
        public void TestLineDespatchAndReceivingAdviceReferencedDocumentOnlyInExtended(Profile profile)
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.SetDespatchAdviceReferencedDocument("DESPATCH-LINE-23", new DateTime(2026, 8, 14), "10");
            lineItem.SetReceivingAdviceReferencedDocument("RECEIPT-LINE-23", new DateTime(2026, 8, 16), "20");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, profile);
            stream.Position = 0;

            string xml = new StreamReader(stream).ReadToEnd();
            Assert.IsFalse(xml.Contains("DespatchAdviceReferencedDocument"));
            Assert.IsFalse(xml.Contains("ReceivingAdviceReferencedDocument"));

            stream.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            Assert.IsTrue(loadedInvoice.TradeLineItems.Count > 0);
            Assert.IsTrue(loadedInvoice.TradeLineItems.All(i => i.DespatchAdviceReferencedDocument == null && i.ReceivingAdviceReferencedDocument == null));
        } // !TestLineDespatchAndReceivingAdviceReferencedDocumentOnlyInExtended()


        [TestMethod]
        public void TestLineDespatchAndReceivingAdviceReferencedDocumentNotWrittenWhenNull()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            string xml = new StreamReader(stream).ReadToEnd();
            Assert.IsFalse(xml.Contains("DespatchAdviceReferencedDocument"));
            Assert.IsFalse(xml.Contains("ReceivingAdviceReferencedDocument"));

            stream.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            Assert.IsTrue(loadedInvoice.TradeLineItems.All(i => i.DespatchAdviceReferencedDocument == null && i.ReceivingAdviceReferencedDocument == null));
        } // !TestLineDespatchAndReceivingAdviceReferencedDocumentNotWrittenWhenNull()


        [TestMethod]
        public void TestDocumentLevelDespatchAndReceivingAdviceReferencedDocumentIgnoreLineId()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            descriptor.SetDespatchAdviceReferencedDocument("DESPATCH-23", new DateTime(2026, 8, 14));
            descriptor.SetReceivingAdviceReferencedDocument("RECEIPT-23", new DateTime(2026, 8, 16));
            descriptor.DespatchAdviceReferencedDocument.LineID = "10";
            descriptor.ReceivingAdviceReferencedDocument.LineID = "20";

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", document.DocumentElement.GetNamespaceOfPrefix("ram"));
            Assert.IsNotNull(document.SelectSingleNode("//ram:ApplicableHeaderTradeDelivery/ram:DespatchAdviceReferencedDocument", namespaceManager));
            Assert.IsNotNull(document.SelectSingleNode("//ram:ApplicableHeaderTradeDelivery/ram:ReceivingAdviceReferencedDocument", namespaceManager));
            Assert.IsNull(document.SelectSingleNode("//ram:ApplicableHeaderTradeDelivery/ram:DespatchAdviceReferencedDocument/ram:LineID", namespaceManager));
            Assert.IsNull(document.SelectSingleNode("//ram:ApplicableHeaderTradeDelivery/ram:ReceivingAdviceReferencedDocument/ram:LineID", namespaceManager));

            stream.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            Assert.AreEqual("DESPATCH-23", loadedInvoice.DespatchAdviceReferencedDocument.ID);
            Assert.IsNull(loadedInvoice.DespatchAdviceReferencedDocument.LineID);
            Assert.AreEqual("RECEIPT-23", loadedInvoice.ReceivingAdviceReferencedDocument.ID);
            Assert.IsNull(loadedInvoice.ReceivingAdviceReferencedDocument.LineID);
            Assert.IsTrue(loadedInvoice.TradeLineItems.All(i => i.DespatchAdviceReferencedDocument == null && i.ReceivingAdviceReferencedDocument == null));
        } // !TestDocumentLevelDespatchAndReceivingAdviceReferencedDocumentIgnoreLineId()


        [TestMethod]
        public void TestLineSellerOrderReferencedDocumentLineIdRoundtripExtended()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.SetSellerOrderReferencedDocument("SELLER-ORDER-23", new DateTime(2026, 8, 12), "40");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            TradeLineItem loadedLineItem = loadedInvoice.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            Assert.IsNotNull(loadedLineItem.SellerOrderReferencedDocument);
            Assert.AreEqual("SELLER-ORDER-23", loadedLineItem.SellerOrderReferencedDocument.ID);
            Assert.AreEqual("40", loadedLineItem.SellerOrderReferencedDocument.LineID);
            Assert.AreEqual(new DateTime(2026, 8, 12), loadedLineItem.SellerOrderReferencedDocument.IssueDateTime);

            // the line level reference must not leak into the other lines
            Assert.IsTrue(loadedInvoice.TradeLineItems.Where(i => i != loadedLineItem).All(i => i.SellerOrderReferencedDocument == null));
        } // !TestLineSellerOrderReferencedDocumentLineIdRoundtripExtended()


        [TestMethod]
        public void TestLineSellerOrderReferencedDocumentWithoutLineId()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.SetSellerOrderReferencedDocument("SELLER-ORDER-23", new DateTime(2026, 8, 12));

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", document.DocumentElement.GetNamespaceOfPrefix("ram"));
            Assert.IsNotNull(document.SelectSingleNode("//ram:SpecifiedLineTradeAgreement/ram:SellerOrderReferencedDocument", namespaceManager));
            Assert.IsNull(document.SelectSingleNode("//ram:SpecifiedLineTradeAgreement/ram:SellerOrderReferencedDocument/ram:LineID", namespaceManager));

            stream.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            TradeLineItem loadedLineItem = loadedInvoice.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            Assert.IsNotNull(loadedLineItem.SellerOrderReferencedDocument);
            Assert.AreEqual("SELLER-ORDER-23", loadedLineItem.SellerOrderReferencedDocument.ID);
            Assert.IsTrue(string.IsNullOrEmpty(loadedLineItem.SellerOrderReferencedDocument.LineID)); // missing elements are read as empty strings
            Assert.AreEqual(new DateTime(2026, 8, 12), loadedLineItem.SellerOrderReferencedDocument.IssueDateTime);
        } // !TestLineSellerOrderReferencedDocumentWithoutLineId()


        [TestMethod]
        public void TestLineSellerOrderReferencedDocumentOrder()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.SetSellerOrderReferencedDocument("SELLER-ORDER-23", new DateTime(2026, 8, 12), "40");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", document.DocumentElement.GetNamespaceOfPrefix("ram"));
            XmlNode? sellerOrderNode = document.SelectSingleNode("//ram:IncludedSupplyChainTradeLineItem[ram:SpecifiedTradeProduct/ram:SellerAssignedID='TB100A4']/ram:SpecifiedLineTradeAgreement/ram:SellerOrderReferencedDocument", namespaceManager);
            Assert.IsNotNull(sellerOrderNode);

            // content order defined by ram:ReferencedDocumentType
            List<string> expectedContent = new List<string>() { "IssuerAssignedID", "LineID", "FormattedIssueDateTime" };
            CollectionAssert.AreEqual(expectedContent, sellerOrderNode.ChildNodes.Cast<XmlNode>().Select(n => n.LocalName).ToList());
        } // !TestLineSellerOrderReferencedDocumentOrder()


        [TestMethod]
        [DataRow(Profile.Basic)]
        [DataRow(Profile.Comfort)]
        [DataRow(Profile.XRechnung1)]
        [DataRow(Profile.XRechnung)]
        public void TestLineSellerOrderReferencedDocumentOnlyInExtended(Profile profile)
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            TradeLineItem lineItem = descriptor.TradeLineItems.First(i => i.SellerAssignedID == "TB100A4");
            lineItem.SetSellerOrderReferencedDocument("SELLER-ORDER-23", new DateTime(2026, 8, 12), "40");

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, profile);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", document.DocumentElement.GetNamespaceOfPrefix("ram"));
            Assert.IsNull(document.SelectSingleNode("//ram:SpecifiedLineTradeAgreement/ram:SellerOrderReferencedDocument", namespaceManager));
        } // !TestLineSellerOrderReferencedDocumentOnlyInExtended()


        [TestMethod]
        public void TestDocumentLevelSellerOrderReferencedDocumentIgnoresLineId()
        {
            InvoiceDescriptor descriptor = _InvoiceProvider.CreateInvoice();
            descriptor.SellerOrderReferencedDocument = new SellerOrderReferencedDocument()
            {
                ID = "SELLER-ORDER-23",
                IssueDateTime = new DateTime(2026, 8, 12),
                LineID = "40"
            };

            using MemoryStream stream = new MemoryStream();
            descriptor.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", document.DocumentElement.GetNamespaceOfPrefix("ram"));
            Assert.IsNotNull(document.SelectSingleNode("//ram:ApplicableHeaderTradeAgreement/ram:SellerOrderReferencedDocument", namespaceManager));
            Assert.IsNull(document.SelectSingleNode("//ram:ApplicableHeaderTradeAgreement/ram:SellerOrderReferencedDocument/ram:LineID", namespaceManager));

            stream.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            Assert.AreEqual("SELLER-ORDER-23", loadedInvoice.SellerOrderReferencedDocument.ID);
            Assert.IsNull(loadedInvoice.SellerOrderReferencedDocument.LineID);
            Assert.IsTrue(loadedInvoice.TradeLineItems.All(i => i.SellerOrderReferencedDocument == null));
        } // !TestDocumentLevelSellerOrderReferencedDocumentIgnoresLineId()




        [TestMethod]
        public void TestComment()
        {
            InvoiceDescriptor desc = new InvoiceProvider().CreateInvoice();
            desc.TradeLineItems.Clear();
            desc.AddTradeLineItem(
                name: "Trennblätter A4",
                billedQuantity: 1m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 9.9m,
                grossUnitPrice: 9.9m,
                lineTotalAmount: 9.9m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);

            desc.AddTradeLineCommentItem(comment: "Dies ist ein Kommentar", name: "Note");

            desc.Taxes.Clear();
            desc.AddApplicableTradeTax(9.9m, 19, 9.9m * 0.19m, TaxTypes.VAT, TaxCategoryCodes.S);

            desc.LineTotalAmount = 9.9m;
            desc.TaxBasisAmount = 9.9m;
            desc.TaxTotalAmount = 9.9m * 0.19m;
            desc.GrandTotalAmount = 9.9m * 1.19m;
            desc.DuePayableAmount = 9.9m * 1.19m;
        }



        [TestMethod]
        public void TestLineStatusCode()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            desc.TradeLineItems.Clear();

            desc.AddTradeLineItem(
                name: "Trennblätter A4",
                billedQuantity: 20m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 9.9m,
                grossUnitPrice: 9.9m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT)
            .SetLineStatus(LineStatusCodes.New, LineStatusReasonCodes.DETAIL);

            desc.AddTradeLineItem(
                name: "Joghurt Banane",
                billedQuantity: 50m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 5.5m,
                grossUnitPrice: 5.5m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 7.0m,
                taxType: TaxTypes.VAT);

            desc.AddTradeLineItem(
                name: "Abschlagsrechnung vom 01.01.2024",
                billedQuantity: -1m,
                unitCode: QuantityCodes.C62,
                netUnitPrice: 500,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT)
            .SetLineStatus(LineStatusCodes.DocumentationClaim, LineStatusReasonCodes.INFORMATION);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.TradeLineItems.Count, 3);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].AssociatedDocument.LineStatusCode, LineStatusCodes.New);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].AssociatedDocument.LineStatusReasonCode, LineStatusReasonCodes.DETAIL);
            Assert.AreEqual(loadedInvoice.TradeLineItems[1].AssociatedDocument.LineStatusCode, null);
            Assert.AreEqual(loadedInvoice.TradeLineItems[1].AssociatedDocument.LineStatusReasonCode, null);
            Assert.AreEqual(loadedInvoice.TradeLineItems[2].AssociatedDocument.LineStatusCode, LineStatusCodes.DocumentationClaim);
            Assert.AreEqual(loadedInvoice.TradeLineItems[2].AssociatedDocument.LineStatusReasonCode, LineStatusReasonCodes.INFORMATION);
        } // !TestLineStatusCode()


        [TestMethod]
        public void TestTotalAllowanceChargeAmountWriterProfiles()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems[0].TotalAllowanceChargeAmount = 12.5m;

            using MemoryStream extendedStream = new();
            desc.Save(extendedStream, ZUGFeRDVersion.Version23, Profile.Extended);
            extendedStream.Position = 0;

            XmlDocument extendedDocument = new();
            extendedDocument.Load(extendedStream);
            XmlNamespaceManager extendedNamespaceManager = new(extendedDocument.NameTable);
            extendedNamespaceManager.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            XmlNode? extendedAmountNode = extendedDocument.SelectSingleNode("//ram:SpecifiedTradeSettlementLineMonetarySummation/ram:TotalAllowanceChargeAmount", extendedNamespaceManager);

            Assert.IsNotNull(extendedAmountNode);
            Assert.AreEqual("12.50", extendedAmountNode.InnerText);

            using MemoryStream comfortStream = new();
            desc.Save(comfortStream, ZUGFeRDVersion.Version23, Profile.Comfort);
            comfortStream.Position = 0;

            XmlDocument comfortDocument = new();
            comfortDocument.Load(comfortStream);
            XmlNamespaceManager comfortNamespaceManager = new(comfortDocument.NameTable);
            comfortNamespaceManager.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            XmlNode? comfortAmountNode = comfortDocument.SelectSingleNode("//ram:SpecifiedTradeSettlementLineMonetarySummation/ram:TotalAllowanceChargeAmount", comfortNamespaceManager);

            Assert.IsNull(comfortAmountNode);
        } // !TestTotalAllowanceChargeAmountWriterProfiles()


        [TestMethod]
        public void TestTotalAllowanceChargeAmountReader()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            using MemoryStream invoiceStream = new();
            desc.Save(invoiceStream, ZUGFeRDVersion.Version23, Profile.Extended);
            invoiceStream.Position = 0;

            XmlDocument invoiceDocument = new();
            invoiceDocument.Load(invoiceStream);
            const string ramNamespace = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";
            XmlNamespaceManager namespaceManager = new(invoiceDocument.NameTable);
            namespaceManager.AddNamespace("ram", ramNamespace);
            XmlNode? monetarySummationNode = invoiceDocument.SelectSingleNode("//ram:SpecifiedTradeSettlementLineMonetarySummation", namespaceManager);
            Assert.IsNotNull(monetarySummationNode);

            XmlElement totalAllowanceChargeAmountElement = invoiceDocument.CreateElement("ram", "TotalAllowanceChargeAmount", ramNamespace);
            totalAllowanceChargeAmountElement.InnerText = "12.50";
            monetarySummationNode.AppendChild(totalAllowanceChargeAmountElement);

            using MemoryStream modifiedInvoiceStream = new();
            invoiceDocument.Save(modifiedInvoiceStream);
            modifiedInvoiceStream.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(modifiedInvoiceStream);
            Assert.AreEqual(12.5m, loadedInvoice.TradeLineItems[0].TotalAllowanceChargeAmount);
        } // !TestTotalAllowanceChargeAmountReader()


        [TestMethod]
        public void TestAdvancePayment()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            AdvancePayment advancePayment = desc.AddAdvancePayment(2975m, new DateTime(2025, 6, 7));
            advancePayment.AddIncludedTradeTax(new Tax
            {
                TaxAmount = 1900m,
                TypeCode = TaxTypes.VAT,
                CategoryCode = TaxCategoryCodes.S,
                Percent = 19m
            });
            advancePayment.SetInvoiceReferencedDocument("R202506-01", new DateTime(2025, 6, 1), InvoiceType.PartialInvoice);

            using MemoryStream stream = new MemoryStream();
            desc.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Seek(0, SeekOrigin.Begin);

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            namespaceManager.AddNamespace("qdt", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");

            XmlNode? advancePaymentNode = document.SelectSingleNode("//ram:ApplicableHeaderTradeSettlement/ram:SpecifiedAdvancePayment", namespaceManager);
            Assert.IsNotNull(advancePaymentNode);
            Assert.AreEqual("2975.00", advancePaymentNode.SelectSingleNode("./ram:PaidAmount", namespaceManager)?.InnerText);
            Assert.AreEqual("20250607", advancePaymentNode.SelectSingleNode("./ram:FormattedReceivedDateTime/qdt:DateTimeString", namespaceManager)?.InnerText);
            Assert.AreEqual("102", advancePaymentNode.SelectSingleNode("./ram:FormattedReceivedDateTime/qdt:DateTimeString", namespaceManager)?.Attributes?["format"]?.Value);
            Assert.AreEqual("1900.00", advancePaymentNode.SelectSingleNode("./ram:IncludedTradeTax/ram:CalculatedAmount", namespaceManager)?.InnerText);
            Assert.AreEqual("VAT", advancePaymentNode.SelectSingleNode("./ram:IncludedTradeTax/ram:TypeCode", namespaceManager)?.InnerText);
            Assert.AreEqual("S", advancePaymentNode.SelectSingleNode("./ram:IncludedTradeTax/ram:CategoryCode", namespaceManager)?.InnerText);
            Assert.AreEqual("19.00", advancePaymentNode.SelectSingleNode("./ram:IncludedTradeTax/ram:RateApplicablePercent", namespaceManager)?.InnerText);
            Assert.AreEqual("R202506-01", advancePaymentNode.SelectSingleNode("./ram:InvoiceSpecifiedReferencedDocument/ram:IssuerAssignedID", namespaceManager)?.InnerText);
            Assert.AreEqual("326", advancePaymentNode.SelectSingleNode("./ram:InvoiceSpecifiedReferencedDocument/ram:TypeCode", namespaceManager)?.InnerText);
            Assert.AreEqual("20250601", advancePaymentNode.SelectSingleNode("./ram:InvoiceSpecifiedReferencedDocument/ram:FormattedIssueDateTime/qdt:DateTimeString", namespaceManager)?.InnerText);

            string schemaPath = _makeSurePathIsCrossPlatformCompatible(@"..\..\..\..\documentation\zugferd23de\Schema\4. Factur-X_1.07.2_EXTENDED\Factur-X_1.07.2_EXTENDED.xsd");
            List<string> validationErrors = _ValidateAgainstSchema(document, schemaPath);
            Assert.IsEmpty(validationErrors, String.Join(Environment.NewLine, validationErrors));

            stream.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(stream);
            Assert.HasCount(1, loadedInvoice.AdvancePayments);
            AdvancePayment loadedAdvancePayment = loadedInvoice.AdvancePayments[0];
            Assert.AreEqual(2975m, loadedAdvancePayment.PaidAmount);
            Assert.AreEqual(new DateTime(2025, 6, 7), loadedAdvancePayment.FormattedReceivedDateTime);
            Assert.HasCount(1, loadedAdvancePayment.IncludedTradeTaxes);
            Assert.AreEqual(1900m, loadedAdvancePayment.IncludedTradeTaxes[0].TaxAmount);
            Assert.AreEqual(TaxTypes.VAT, loadedAdvancePayment.IncludedTradeTaxes[0].TypeCode);
            Assert.AreEqual(TaxCategoryCodes.S, loadedAdvancePayment.IncludedTradeTaxes[0].CategoryCode);
            Assert.AreEqual(19m, loadedAdvancePayment.IncludedTradeTaxes[0].Percent);
            Assert.IsNotNull(loadedAdvancePayment.InvoiceSpecifiedReferencedDocument);
            Assert.AreEqual("R202506-01", loadedAdvancePayment.InvoiceSpecifiedReferencedDocument.ID);
            Assert.AreEqual(InvoiceType.PartialInvoice, loadedAdvancePayment.InvoiceSpecifiedReferencedDocument.TypeCode);
            Assert.AreEqual(new DateTime(2025, 6, 1), loadedAdvancePayment.InvoiceSpecifiedReferencedDocument.IssueDateTime);
        } // !TestAdvancePayment()


        [TestMethod]
        public void TestAdvancePaymentRequiresIncludedTradeTax()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.AddAdvancePayment(2975m, new DateTime(2025, 6, 7));

            using MemoryStream stream = new MemoryStream();
            MissingDataException exception = Assert.ThrowsExactly<MissingDataException>(
                () => desc.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended));

            StringAssert.Contains(exception.Message, "included trade tax");
        } // !TestAdvancePaymentRequiresIncludedTradeTax()


        /// <summary>
        /// Missing mandatory values raise MissingDataException naming the business term (issue 20).
        /// </summary>
        [TestMethod]
        [DataRow("BT-112")]
        [DataRow("BT-151")]
        [DataRow("BT-91")]
        public void TestMissingMandatoryValueThrows(string businessTerm)
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            switch (businessTerm)
            {
                case "BT-112": desc.GrandTotalAmount = null; break;
                case "BT-151": desc.TradeLineItems[0].TaxCategoryCode = null; break;
                case "BT-91": desc.AddDebitorFinancialAccount(null, null); break;
            }

            using MemoryStream stream = new MemoryStream();
            MissingDataException exception = Assert.ThrowsExactly<MissingDataException>(() => desc.Save(stream, ZUGFeRDVersion.Version23, Profile.Comfort));
            StringAssert.Contains(exception.Message, businessTerm);
        } // !TestMissingMandatoryValueThrows()


        /// <summary>
        /// Optional references without a value are skipped instead of producing empty tags (issue 20).
        /// </summary>
        [TestMethod]
        public void TestEmptyOptionalReferencesAreNotWritten()
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            desc.ContractReferencedDocument = new ContractReferencedDocument { ID = null };
            desc.GetCreditorFinancialAccounts().Clear();
            desc.AddCreditorFinancialAccount(iban: null, bic: null, id: "PROP-1");

            using MemoryStream stream = new MemoryStream();
            desc.Save(stream, ZUGFeRDVersion.Version23, Profile.Comfort);
            stream.Position = 0;
            XmlDocument document = new XmlDocument();
            document.Load(stream);

            List<string> validationErrors = _ValidateAgainstSchema(document, _makeSurePathIsCrossPlatformCompatible(@"..\..\..\..\documentation\zugferd23de\Schema\3. Factur-X_1.07.2_EN16931\Factur-X_1.07.2_EN16931.xsd"));
            Assert.IsEmpty(validationErrors, String.Join(Environment.NewLine, validationErrors));
            Assert.DoesNotContain("ContractReferencedDocument", document.OuterXml);
            Assert.DoesNotContain("IBANID", document.OuterXml);
            StringAssert.Contains(document.OuterXml, "<ram:ProprietaryID>PROP-1</ram:ProprietaryID>");
        } // !TestEmptyOptionalReferencesAreNotWritten()


        /// <summary>
        /// An incomplete BG-X-45 is read as far as present and reported by the validator instead of aborting Load (issue 36).
        /// </summary>
        [TestMethod]
        public void TestAdvancePaymentReaderKeepsIncompleteData()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            AdvancePayment advancePayment = desc.AddAdvancePayment(2975m, new DateTime(2025, 6, 7));
            advancePayment.AddIncludedTradeTax(new Tax
            {
                TaxAmount = 1900m,
                TypeCode = TaxTypes.VAT,
                CategoryCode = TaxCategoryCodes.S,
                Percent = 19m
            });
            advancePayment.SetInvoiceReferencedDocument("R202506-01", new DateTime(2025, 6, 1));

            using MemoryStream stream = new MemoryStream();
            desc.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Seek(0, SeekOrigin.Begin);

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");

            // Only PaidAmount and an empty invoice reference remain.
            XmlNode? includedTradeTaxNode = document.SelectSingleNode("//ram:SpecifiedAdvancePayment/ram:IncludedTradeTax", namespaceManager);
            includedTradeTaxNode!.ParentNode!.RemoveChild(includedTradeTaxNode);
            XmlNode? referenceIdNode = document.SelectSingleNode("//ram:SpecifiedAdvancePayment/ram:InvoiceSpecifiedReferencedDocument/ram:IssuerAssignedID", namespaceManager);
            referenceIdNode!.ParentNode!.RemoveChild(referenceIdNode);

            using MemoryStream invalidStream = new MemoryStream();
            document.Save(invalidStream);
            invalidStream.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(invalidStream);

            Assert.HasCount(1, loadedInvoice.AdvancePayments);
            Assert.AreEqual(2975m, loadedInvoice.AdvancePayments[0].PaidAmount);
            Assert.IsEmpty(loadedInvoice.AdvancePayments[0].IncludedTradeTaxes);
            Assert.IsNotNull(loadedInvoice.AdvancePayments[0].InvoiceSpecifiedReferencedDocument);

            ValidationResult result = InvoiceValidator.Validate(loadedInvoice, ZUGFeRDVersion.Version23);
            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Messages.Any(m => m.Contains("included trade tax")), String.Join(Environment.NewLine, result.Messages));
            Assert.IsTrue(result.Messages.Any(m => m.Contains("reference ID")), String.Join(Environment.NewLine, result.Messages));
        } // !TestAdvancePaymentReaderKeepsIncompleteData()


        [TestMethod]
        public void TestAdvancePaymentIsNotWrittenOutsideExtendedProfile()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            AdvancePayment advancePayment = desc.AddAdvancePayment(2975m, new DateTime(2025, 6, 7));
            advancePayment.AddIncludedTradeTax(new Tax
            {
                TaxAmount = 1900m,
                TypeCode = TaxTypes.VAT,
                CategoryCode = TaxCategoryCodes.S,
                Percent = 19m
            });

            using MemoryStream stream = new MemoryStream();
            desc.Save(stream, ZUGFeRDVersion.Version23, Profile.Comfort);
            stream.Seek(0, SeekOrigin.Begin);

            XmlDocument document = new XmlDocument();
            document.Load(stream);
            XmlNamespaceManager namespaceManager = new XmlNamespaceManager(document.NameTable);
            namespaceManager.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");

            Assert.IsNull(document.SelectSingleNode("//ram:SpecifiedAdvancePayment", namespaceManager));
        } // !TestAdvancePaymentIsNotWrittenOutsideExtendedProfile()


        [TestMethod]
        public void TestExtendedInvoiceWithIncludedItems()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            desc.TradeLineItems.Clear();

            desc.AddTradeLineItem(
                lineID: "1",
                name: "Trennblätter A4",
                billedQuantity: 20m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 9.9m,
                grossUnitPrice: 9.9m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT)
            .AddIncludedReferencedProduct("Test", 1, QuantityCodes.C62)
            .AddIncludedReferencedProduct("Test2");

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(loadedInvoice.TradeLineItems.Count, 1);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].IncludedReferencedProducts.Count, 2);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].IncludedReferencedProducts[0].Name, "Test");
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].IncludedReferencedProducts[0].UnitQuantity, 1);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].IncludedReferencedProducts[0].UnitCode, QuantityCodes.C62);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].IncludedReferencedProducts[1].Name, "Test2");
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].IncludedReferencedProducts[1].UnitQuantity.HasValue, false);
            Assert.AreEqual(loadedInvoice.TradeLineItems[0].IncludedReferencedProducts[1].UnitCode, null);
        } // !TestExtendedInvoiceWithIncludedItems()


        /// <summary>
        /// Roundtrip test for TradeLineItem product identification fields added in PR #863:
        /// IndustryAssignedID, ModelID, BatchID, BrandName, ModelName
        /// These fields are Extended profile only (CII 2.3).
        /// </summary>
        [TestMethod]
        public void TestTradeLineItemProductFieldsRoundtrip()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            desc.TradeLineItems.Clear();

            var lineItem = desc.AddTradeLineItem(
                lineID: "1",
                name: "Test Product",
                billedQuantity: 10m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 5.0m,
                grossUnitPrice: 5.0m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);

            lineItem.SellerAssignedID = "SELLER-001";
            lineItem.BuyerAssignedID = "BUYER-001";
            lineItem.IndustryAssignedID = "IND-12345";
            lineItem.ModelID = "MDL-67890";
            lineItem.BatchID = "BATCH-2025-001";
            lineItem.BrandName = "TestBrand";
            lineItem.ModelName = "TestModel Pro";

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(1, loadedInvoice.TradeLineItems.Count);
            var loadedLineItem = loadedInvoice.TradeLineItems[0];
            Assert.AreEqual("Test Product", loadedLineItem.Name);
            Assert.AreEqual("SELLER-001", loadedLineItem.SellerAssignedID);
            Assert.AreEqual("BUYER-001", loadedLineItem.BuyerAssignedID);
            Assert.AreEqual("IND-12345", loadedLineItem.IndustryAssignedID);
            Assert.AreEqual("MDL-67890", loadedLineItem.ModelID);
            Assert.AreEqual("BATCH-2025-001", loadedLineItem.BatchID);
            Assert.AreEqual("TestBrand", loadedLineItem.BrandName);
            Assert.AreEqual("TestModel Pro", loadedLineItem.ModelName);
        } // !TestTradeLineItemProductFieldsRoundtrip()


        /// <summary>
        /// Roundtrip test for IncludedReferencedProduct fields added in PR #863:
        /// GlobalID, SellerAssignedID, BuyerAssignedID, IndustryAssignedID, Description
        /// </summary>
        [TestMethod]
        public void TestIncludedReferencedProductFieldsRoundtrip()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            desc.TradeLineItems.Clear();

            var lineItem = desc.AddTradeLineItem(
                lineID: "1",
                name: "Main Product",
                billedQuantity: 5m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 20.0m,
                grossUnitPrice: 20.0m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);

            // Add included product with all new fields set
            lineItem.IncludedReferencedProducts.Add(new IncludedReferencedProduct()
            {
                GlobalID = new GlobalID(GlobalIDSchemeIdentifiers.EAN, "4012345999999"),
                SellerAssignedID = "SEL-REF-001",
                BuyerAssignedID = "BUY-REF-001",
                IndustryAssignedID = "IND-REF-001",
                Name = "Included Part A",
                Description = "Description of included part A",
                UnitQuantity = 2,
                UnitCode = QuantityCodes.C62
            });

            // Add a second included product with minimal fields
            lineItem.IncludedReferencedProducts.Add(new IncludedReferencedProduct()
            {
                Name = "Included Part B",
                Description = "Description of included part B"
            });

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(1, loadedInvoice.TradeLineItems.Count);
            var loadedLineItem = loadedInvoice.TradeLineItems[0];
            Assert.AreEqual(2, loadedLineItem.IncludedReferencedProducts.Count);

            // Verify first included product (all fields)
            var product1 = loadedLineItem.IncludedReferencedProducts[0];
            Assert.AreEqual(GlobalIDSchemeIdentifiers.EAN, product1.GlobalID.SchemeID);
            Assert.AreEqual("4012345999999", product1.GlobalID.ID);
            Assert.AreEqual("SEL-REF-001", product1.SellerAssignedID);
            Assert.AreEqual("BUY-REF-001", product1.BuyerAssignedID);
            Assert.AreEqual("IND-REF-001", product1.IndustryAssignedID);
            Assert.AreEqual("Included Part A", product1.Name);
            Assert.AreEqual("Description of included part A", product1.Description);
            Assert.AreEqual(2m, product1.UnitQuantity);
            Assert.AreEqual(QuantityCodes.C62, product1.UnitCode);

            // Verify second included product (minimal fields)
            var product2 = loadedLineItem.IncludedReferencedProducts[1];
            Assert.AreEqual("Included Part B", product2.Name);
            Assert.AreEqual("Description of included part B", product2.Description);
            Assert.AreEqual("", product2.SellerAssignedID);
            Assert.AreEqual("", product2.BuyerAssignedID);
            Assert.AreEqual("", product2.IndustryAssignedID);
            Assert.AreEqual(false, product2.UnitQuantity.HasValue);
            Assert.IsNull(product2.UnitCode);
        } // !TestIncludedReferencedProductFieldsRoundtrip()


        [TestMethod]
        public void TestReferenceEReportingFacturXInvoice()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EREPORTING-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Profile, Profile.EReporting);
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);
            Assert.AreEqual(desc.InvoiceNo, "471102");
            Assert.AreEqual(desc.TradeLineItems.Count, 0);
            Assert.IsNull(desc.LineTotalAmount); // not present in file
            Assert.AreEqual(desc.TaxBasisAmount, 198.0m);
            Assert.AreEqual(desc.IsTest, false); // not present in file
        } // !TestReferenceEReportingFacturXInvoice()


        [TestMethod]
        public void TestReferenceBasicFacturXInvoice()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_BASIC_Einfach-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Profile, Profile.Basic);
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);
            Assert.AreEqual(desc.InvoiceNo, "471102");
            Assert.AreEqual(desc.TradeLineItems.Count, 1);
            Assert.AreEqual(desc.LineTotalAmount, 198.0m);
        } // !TestReferenceBasicFacturXInvoice()


        [TestMethod]
        public void TestStoringReferenceBasicFacturXInvoice()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_BASIC_Einfach-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor originalDesc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(originalDesc.Profile, Profile.Basic);
            Assert.AreEqual(originalDesc.Type, InvoiceType.Invoice);
            Assert.AreEqual(originalDesc.InvoiceNo, "471102");
            Assert.AreEqual(originalDesc.TradeLineItems.Count, 1);
            Assert.IsTrue(originalDesc.TradeLineItems.TrueForAll(x => x.BillingPeriodStart == null));
            Assert.IsTrue(originalDesc.TradeLineItems.TrueForAll(x => x.BillingPeriodEnd == null));
            Assert.IsTrue(originalDesc.TradeLineItems.TrueForAll(x => x.ApplicableProductCharacteristics.Count == 0));
            Assert.AreEqual(originalDesc.LineTotalAmount, 198.0m);
            Assert.AreEqual(originalDesc.Taxes[0].TaxAmount, 37.62m);
            Assert.AreEqual(originalDesc.Taxes[0].Percent, 19.0m);
            originalDesc.IsTest = false;

            Stream ms = new MemoryStream();
            originalDesc.Save(ms, ZUGFeRDVersion.Version23, Profile.Basic);
            originalDesc.Save(@"zugferd_2p1_BASIC_Einfach-factur-x_Result.xml", ZUGFeRDVersion.Version23);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(desc.Profile, Profile.Basic);
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);
            Assert.AreEqual(desc.InvoiceNo, "471102");
            Assert.AreEqual(desc.TradeLineItems.Count, 1);
            Assert.IsTrue(desc.TradeLineItems.TrueForAll(x => x.BillingPeriodStart == null));
            Assert.IsTrue(desc.TradeLineItems.TrueForAll(x => x.BillingPeriodEnd == null));
            Assert.IsTrue(desc.TradeLineItems.TrueForAll(x => x.ApplicableProductCharacteristics.Count == 0));
            Assert.AreEqual(desc.LineTotalAmount, 198.0m);
            Assert.AreEqual(desc.Taxes[0].TaxAmount, 37.62m);
            Assert.AreEqual(desc.Taxes[0].Percent, 19.0m);
        } // !TestStoringReferenceBasicFacturXInvoice()


        [TestMethod]
        public void TestReferenceBasicWLInvoice()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_BASIC-WL_Einfach-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Profile, Profile.BasicWL);
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);
            Assert.AreEqual(desc.InvoiceNo, "471102");
            Assert.AreEqual(desc.TradeLineItems.Count, 0);
            Assert.AreEqual(desc.LineTotalAmount, 624.90m);
        } // !TestReferenceBasicWLInvoice()


        [TestMethod]
        public void TestReferenceExtendedInvoice()
        {
            string path = @"..\..\..\..\documentation\zugferd240en\Examples\4. EXTENDED\EXTENDED_Warenrechnung\EXTENDED_Warenrechnung.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Profile, Profile.Extended);
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);
            Assert.AreEqual(desc.InvoiceNo, "R87654321012345");
            Assert.AreEqual(desc.TradeLineItems.Count, 6);
            Assert.AreEqual(desc.LineTotalAmount, 457.20m);

            IList<TradeAllowance> tradeAllowances = desc.GetTradeAllowances();
            foreach (TradeAllowance allowance in tradeAllowances)
            {
                Assert.AreEqual(allowance.Tax.TypeCode, TaxTypes.VAT);
                Assert.AreEqual(allowance.Tax.CategoryCode, TaxCategoryCodes.S);
            }

            Assert.AreEqual(tradeAllowances.Count, 4);
            Assert.AreEqual(tradeAllowances[0].Tax.Percent, 19m);
            Assert.AreEqual(tradeAllowances[1].Tax.Percent, 7m);
            Assert.AreEqual(tradeAllowances[2].Tax.Percent, 19m);
            Assert.AreEqual(tradeAllowances[3].Tax.Percent, 7m);

            Assert.AreEqual(desc.GetLogisticsServiceCharges().Count, 1);
            Assert.AreEqual(desc.GetLogisticsServiceCharges()[0].Tax.TypeCode, TaxTypes.VAT);
            Assert.AreEqual(desc.GetLogisticsServiceCharges()[0].Tax.CategoryCode, TaxCategoryCodes.S);
            Assert.AreEqual(desc.GetLogisticsServiceCharges()[0].Tax.Percent, 19m);
        } // !TestReferenceExtendedInvoice()


        [TestMethod]
        public void TestReferenceMinimumInvoice()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_MINIMUM_Rechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Profile, Profile.Minimum);
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);
            Assert.AreEqual(desc.InvoiceNo, "471102");
            Assert.AreEqual(desc.TradeLineItems.Count, 0);
            Assert.IsNull(desc.LineTotalAmount); // not present in file
            Assert.AreEqual(desc.TaxBasisAmount, 198.0m);
        } // !TestReferenceMinimumInvoice()


        [TestMethod]
        public void TestReferenceXRechnung1CII()
        {
            string path = @"..\..\..\..\demodata\xRechnung\xRechnung CII.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(desc.Profile, Profile.XRechnung1);
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);
            Assert.AreEqual(desc.InvoiceNo, "0815-99-1-a");
            Assert.AreEqual(desc.TradeLineItems.Count, 2);
            Assert.AreEqual(desc.LineTotalAmount, 1445.98m);
        } // !TestReferenceXRechnung1CII()

        [TestMethod]
        public void TestElectronicAddress()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.SetSellerElectronicAddress("DE123456789", ElectronicAddressSchemeIdentifiers.GermanyVatNumber);
            desc.SetBuyerElectronicAddress("LU987654321", ElectronicAddressSchemeIdentifiers.LuxemburgVatNumber);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(desc.SellerElectronicAddress.Address, "DE123456789");
            Assert.AreEqual(desc.SellerElectronicAddress.ElectronicAddressSchemeID, ElectronicAddressSchemeIdentifiers.GermanyVatNumber);
            Assert.AreEqual(desc.BuyerElectronicAddress.Address, "LU987654321");
            Assert.AreEqual(desc.BuyerElectronicAddress.ElectronicAddressSchemeID, ElectronicAddressSchemeIdentifiers.LuxemburgVatNumber);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.SellerElectronicAddress.Address, "DE123456789");
            Assert.AreEqual(loadedInvoice.SellerElectronicAddress.ElectronicAddressSchemeID, ElectronicAddressSchemeIdentifiers.GermanyVatNumber);
            Assert.AreEqual(loadedInvoice.BuyerElectronicAddress.Address, "LU987654321");
            Assert.AreEqual(loadedInvoice.BuyerElectronicAddress.ElectronicAddressSchemeID, ElectronicAddressSchemeIdentifiers.LuxemburgVatNumber);
        } // !TestElectronicAddress()


        [TestMethod]
        public void TestMinimumInvoice()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.Invoicee = new Party() // this information will not be stored in the output file since it is available in Extended profile only
            {
                Name = "Invoicee"
            };
            desc.Seller = new Party()
            {
                Name = "Seller",
                SpecifiedLegalOrganization = new LegalOrganization()
                {
                    TradingBusinessName = "Trading business name for seller party"
                }
            };
            desc.TaxBasisAmount = 73; // this information will not be stored in the output file since it is available in Extended profile only
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Minimum);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.IsNull(loadedInvoice.Invoicee);
            Assert.IsNotNull(loadedInvoice.Seller);
            Assert.IsNull(loadedInvoice.Seller.SpecifiedLegalOrganization);
        } // !TestMinimumInvoice()


        /// <summary>
        /// ApplicableHeaderTradeDelivery is mandatory and must be written even without delivery data (issue 16).
        /// </summary>
        [TestMethod]
        [DataRow(ZUGFeRDVersion.Version23, Profile.Minimum, @"zugferd23de\Schema\0. Factur-X_1.07.2_MINIMUM\Factur-X_1.07.2_MINIMUM.xsd")]
        [DataRow(ZUGFeRDVersion.Version23, Profile.BasicWL, @"zugferd23de\Schema\1. Factur-X_1.07.2_BASICWL\Factur-X_1.07.2_BASICWL.xsd")]
        [DataRow(ZUGFeRDVersion.Version23, Profile.Basic, @"zugferd23de\Schema\2. Factur-X_1.07.2_BASIC\Factur-X_1.07.2_BASIC.xsd")]
        [DataRow(ZUGFeRDVersion.Version23, Profile.Comfort, @"zugferd23de\Schema\3. Factur-X_1.07.2_EN16931\Factur-X_1.07.2_EN16931.xsd")]
        [DataRow(ZUGFeRDVersion.Version23, Profile.XRechnung, @"zugferd23de\Schema\3. Factur-X_1.07.2_EN16931\Factur-X_1.07.2_EN16931.xsd")]
        [DataRow(ZUGFeRDVersion.Version23, Profile.Extended, @"zugferd23de\Schema\4. Factur-X_1.07.2_EXTENDED\Factur-X_1.07.2_EXTENDED.xsd")]
        [DataRow(ZUGFeRDVersion.Version20, Profile.Comfort, @"zugferd20\Schema\EN16931\zugferd2p0_en16931.xsd")]
        public void TestEmptyHeaderTradeDeliveryIsWritten(ZUGFeRDVersion version, Profile profile, string schema)
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            desc.ActualDeliveryDate = null;

            using MemoryStream stream = new MemoryStream();
            desc.Save(stream, version, profile);
            stream.Position = 0;
            XmlDocument document = new XmlDocument();
            document.Load(stream);

            List<string> validationErrors = _ValidateAgainstSchema(document, _makeSurePathIsCrossPlatformCompatible(@"..\..\..\..\documentation\" + schema));
            Assert.IsEmpty(validationErrors, String.Join(Environment.NewLine, validationErrors));
            XmlNodeList delivery = document.GetElementsByTagName("ApplicableHeaderTradeDelivery", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            Assert.HasCount(1, delivery);
            Assert.IsFalse(delivery[0]!.HasChildNodes);
        } // !TestEmptyHeaderTradeDeliveryIsWritten()


        [TestMethod]
        public void TestInvoiceWithAttachmentXRechnung()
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

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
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
        } // !TestInvoiceWithAttachmentXRechnung()


        /// <summary>
        /// Supporting documents (BG-24) keep URIID and Name in XRechnung1 and with a ReferenceTypeCode; type 130 with a scheme stays BT-18 (issue 21).
        /// </summary>
        [TestMethod]
        [DataRow(Profile.XRechnung, AdditionalReferencedDocumentTypeCode.ReferenceDocument, true, true)]
        [DataRow(Profile.XRechnung1, AdditionalReferencedDocumentTypeCode.ReferenceDocument, false, true)]
        [DataRow(Profile.Comfort, AdditionalReferencedDocumentTypeCode.ReferenceDocument, true, true)]
        [DataRow(Profile.XRechnung, AdditionalReferencedDocumentTypeCode.InvoiceDataSheet, true, false)]
        public void TestSupportingDocumentKeepsUriAndName(Profile profile, AdditionalReferencedDocumentTypeCode typeCode, bool withReferenceTypeCode, bool expectUriAndName)
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            desc.AddAdditionalReferencedDocument("DOC1", typeCode, name: "Timesheet", uriID: "https://example.org/ts.pdf",
                referenceTypeCode: withReferenceTypeCode ? ReferenceTypeCodes.AAB : null);

            using MemoryStream stream = new MemoryStream();
            desc.Save(stream, ZUGFeRDVersion.Version23, profile);
            stream.Position = 0;

            AdditionalReferencedDocument document = InvoiceDescriptor.Load(stream).AdditionalReferencedDocuments.Single();
            Assert.AreEqual(expectUriAndName ? "https://example.org/ts.pdf" : null, document.URIID);
            Assert.AreEqual(expectUriAndName ? "Timesheet" : String.Empty, document.Name ?? String.Empty);
            Assert.AreEqual(typeCode == AdditionalReferencedDocumentTypeCode.InvoiceDataSheet ? ReferenceTypeCodes.AAB : null, document.ReferenceTypeCode);
        } // !TestSupportingDocumentKeepsUriAndName()


        [TestMethod]
        public void TestInvoiceWithAttachmentExtended()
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

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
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
        } // !TestInvoiceWithAttachmentExtended()


        [TestMethod]
        public void TestInvoiceWithAttachmentComfort()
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

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Comfort);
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
        } // !TestInvoiceWithAttachmentComfort()


        [TestMethod]
        public void TestInvoiceWithAttachmentBasic()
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

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Basic);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(loadedInvoice.AdditionalReferencedDocuments.Count, 0);
        } // !TestInvoiceWithAttachmentBasic()


        [TestMethod]
        public void TestXRechnung1()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung1);
            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(Profile.Basic, desc.Profile); // Save does not change Profile

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.Profile, Profile.XRechnung1);
        } // !TestXRechnung1()


        [TestMethod]
        public void TestSaveKeepsProfileAndValidatesStreamAndFileAlike()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            using MemoryStream extended = new MemoryStream();
            desc.Save(extended, ZUGFeRDVersion.Version23, Profile.Extended);
            Assert.AreEqual(Profile.Basic, desc.Profile);

            // without a profile argument the descriptor's own profile is written, so a round trip keeps Extended
            extended.Position = 0;
            InvoiceDescriptor loaded = InvoiceDescriptor.Load(extended);
            using MemoryStream roundTrip = new MemoryStream();
            loaded.Save(roundTrip, ZUGFeRDVersion.Version23);
            Assert.AreEqual(Profile.Extended, loaded.Profile);
            roundTrip.Position = 0;
            Assert.AreEqual(Profile.Extended, InvoiceDescriptor.Load(roundTrip).Profile);

            // BasicWL is a valid 2.x profile for both overloads
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml");
            try
            {
                desc.Save(path, ZUGFeRDVersion.Version23, Profile.BasicWL);
                Assert.AreEqual(Profile.BasicWL, InvoiceDescriptor.Load(path).Profile);
                using MemoryStream basicWL = new MemoryStream();
                desc.Save(basicWL, ZUGFeRDVersion.Version20, Profile.BasicWL);

                // both overloads reject the same invalid input, and Profile is restored after the failure
                desc.TradeLineItems.ForEach(i => i.TaxType = TaxTypes.AAA);
                Assert.ThrowsExactly<UnsupportedException>(() => desc.Save(new MemoryStream(), ZUGFeRDVersion.Version23, Profile.Comfort));
                Assert.ThrowsExactly<UnsupportedException>(() => desc.Save(path, ZUGFeRDVersion.Version23, Profile.Comfort));
                Assert.AreEqual(Profile.Basic, desc.Profile);
            }
            finally
            {
                File.Delete(path);
            }
        } // !TestSaveKeepsProfileAndValidatesStreamAndFileAlike()


        [TestMethod]
        public void TestXRechnung2()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
            Assert.AreEqual(Profile.Basic, desc.Profile); // Save does not change Profile

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.Profile, Profile.XRechnung);
        } // !TestXRechnung2()


        [TestMethod]
        public void TestCreateInvoice_WithProfileEReporting()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            // the writer produced a document without seller and lines; it now refuses the profile
            using MemoryStream ms = new MemoryStream();
            Assert.ThrowsExactly<UnsupportedException>(() => desc.Save(ms, ZUGFeRDVersion.Version23, Profile.EReporting));
            Assert.AreEqual(0, ms.Length);
            Assert.AreEqual(Profile.Basic, desc.Profile); // Save does not change Profile, also when it fails

            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml");
            Assert.ThrowsExactly<UnsupportedException>(() => desc.Save(path, ZUGFeRDVersion.Version23, Profile.EReporting));
            Assert.IsFalse(File.Exists(path));
        } // !TestCreateInvoice_WithProfileEReporting()


        [TestMethod]
        public void TestBuyerOrderReferencedDocumentWithExtended()
        {
            string uuid = System.Guid.NewGuid().ToString();
            DateTime orderDate = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.SetBuyerOrderReferenceDocument(uuid, orderDate);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(Profile.Basic, desc.Profile); // Save does not change Profile

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.OrderNo, uuid);
            Assert.AreEqual(loadedInvoice.OrderDate, orderDate); // explicitly not to be set in XRechnung, see separate test case
        } // !TestBuyerOrderReferencedDocumentWithExtended()


        [TestMethod]
        public void TestBuyerOrderReferencedDocumentWithXRechnung()
        {
            string uuid = System.Guid.NewGuid().ToString();
            DateTime orderDate = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.SetBuyerOrderReferenceDocument(uuid, orderDate);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(Profile.Basic, desc.Profile); // Save does not change Profile

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.OrderNo, uuid);
            Assert.AreEqual(loadedInvoice.OrderDate, null); // explicitly not to be set in XRechnung, see separate test case
        } // !TestBuyerOrderReferencedDocumentWithXRechnung()


        [TestMethod]
        public void TestContractReferencedDocumentWithXRechnung()
        {
            string uuid = System.Guid.NewGuid().ToString();
            DateTime issueDateTime = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.ContractReferencedDocument = new ContractReferencedDocument()
            {
                ID = uuid,
                IssueDateTime = issueDateTime
            };


            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(Profile.Basic, desc.Profile); // Save does not change Profile

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.ContractReferencedDocument.ID, uuid);
            Assert.AreEqual(loadedInvoice.ContractReferencedDocument.IssueDateTime, null); // explicitly not to be set in XRechnung
        } // !TestContractReferencedDocumentWithXRechnung()


        [TestMethod]
        public void TestContractReferencedDocumentWithExtended()
        {
            string uuid = System.Guid.NewGuid().ToString();
            DateTime issueDateTime = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.ContractReferencedDocument = new ContractReferencedDocument()
            {
                ID = uuid,
                IssueDateTime = issueDateTime
            };


            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(Profile.Basic, desc.Profile); // Save does not change Profile

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.ContractReferencedDocument.ID, uuid);
            Assert.AreEqual(loadedInvoice.ContractReferencedDocument.IssueDateTime, issueDateTime); // explicitly not to be set in XRechnung, see separate test case
        } // !TestContractReferencedDocumentWithExtended()


        [TestMethod]
        public void TestTotalRoundingExtended()
        {
            var uuid = Guid.NewGuid().ToString();
            var issueDateTime = DateTime.Today;

            var desc = _InvoiceProvider.CreateInvoice();
            desc.ContractReferencedDocument = new ContractReferencedDocument
            {
                ID = uuid,
                IssueDateTime = issueDateTime
            };
            desc.SetTotals(1.99m, 0m, 0m, 0m, 0m, 2m, 0m, 2m, 0.01m);

            var msExtended = new MemoryStream();
            desc.Save(msExtended, ZUGFeRDVersion.Version23, Profile.Extended);
            msExtended.Seek(0, SeekOrigin.Begin);

            var loadedInvoice = InvoiceDescriptor.Load(msExtended);
            Assert.AreEqual(loadedInvoice.RoundingAmount, 0.01m);

            var msBasic = new MemoryStream();
            desc.Save(msBasic, ZUGFeRDVersion.Version23);
            msBasic.Seek(0, SeekOrigin.Begin);

            loadedInvoice = InvoiceDescriptor.Load(msBasic);
            Assert.IsNull(loadedInvoice.RoundingAmount);
        } // !TestTotalRoundingExtended()


        [TestMethod]
        public void TestTotalRoundingXRechnung()
        {
            var uuid = Guid.NewGuid().ToString();
            var issueDateTime = DateTime.Today;

            var desc = _InvoiceProvider.CreateInvoice();
            desc.ContractReferencedDocument = new ContractReferencedDocument
            {
                ID = uuid,
                IssueDateTime = issueDateTime
            };
            desc.SetTotals(1.99m, 0m, 0m, 0m, 0m, 2m, 0m, 2m, 0.01m);

            var msExtended = new MemoryStream();
            desc.Save(msExtended, ZUGFeRDVersion.Version23, Profile.XRechnung);
            msExtended.Seek(0, SeekOrigin.Begin);

            var loadedInvoice = InvoiceDescriptor.Load(msExtended);
            Assert.AreEqual(loadedInvoice.RoundingAmount, 0.01m);

            var msBasic = new MemoryStream();
            desc.Save(msBasic, ZUGFeRDVersion.Version23);
            msBasic.Seek(0, SeekOrigin.Begin);

            loadedInvoice = InvoiceDescriptor.Load(msBasic);
            Assert.IsNull(loadedInvoice.RoundingAmount);
        } // !TestTotalRoundingExtended()



        [TestMethod]
        public void TestMissingPropertiesAreNull()
        {
            var path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_BASIC_Einfach-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var invoiceDescriptor = InvoiceDescriptor.Load(path);

            Assert.IsTrue(invoiceDescriptor.TradeLineItems.TrueForAll(x => x.BillingPeriodStart == null));
            Assert.IsTrue(invoiceDescriptor.TradeLineItems.TrueForAll(x => x.BillingPeriodEnd == null));
        }

        [TestMethod]
        public void TestMissingPropertiesAreEmpty()
        {
            var path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_BASIC_Einfach-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var invoiceDescriptor = InvoiceDescriptor.Load(path);

            Assert.IsTrue(invoiceDescriptor.TradeLineItems.TrueForAll(x => x.ApplicableProductCharacteristics.Count == 0));
        }

        [TestMethod]
        public void TestReadTradeLineBillingPeriod()
        {
            var path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement data.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var invoiceDescriptor = InvoiceDescriptor.Load(path);

            var tradeLineItem = invoiceDescriptor.TradeLineItems.Single();
            Assert.AreEqual(new DateTime(2021, 01, 01), tradeLineItem.BillingPeriodStart);
            Assert.AreEqual(new DateTime(2021, 01, 31), tradeLineItem.BillingPeriodEnd);
        }

        [TestMethod]
        public void TestReadTradeLineLineID()
        {
            var path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement data.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var invoiceDescriptor = InvoiceDescriptor.Load(path);
            var tradeLineItem = invoiceDescriptor.TradeLineItems.Single();
            Assert.AreEqual("2", tradeLineItem.AssociatedDocument.LineID);
        }

        [TestMethod]
        public void TestReadTradeLineProductCharacteristics()
        {
            var path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement data.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var invoiceDescriptor = InvoiceDescriptor.Load(path);
            var tradeLineItem = invoiceDescriptor.TradeLineItems.Single();

            var firstProductCharacteristic = tradeLineItem.ApplicableProductCharacteristics[0];
            Assert.AreEqual("METER_LOCATION", firstProductCharacteristic.Description);
            Assert.AreEqual("DE213410213", firstProductCharacteristic.Value);

            var secondProductCharacteristic = tradeLineItem.ApplicableProductCharacteristics[1];
            Assert.AreEqual("METER_NUMBER", secondProductCharacteristic.Description);
            Assert.AreEqual("123", secondProductCharacteristic.Value);
        }


        [TestMethod]
        public void TestWriteTradeLineProductCharacteristics()
        {
            var path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement empty.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var fileStream = File.Open(path, FileMode.Open);
            var originalInvoiceDescriptor = InvoiceDescriptor.Load(fileStream);
            fileStream.Close();

            // Modifiy trade line settlement data
            TradeLineItem item0 = originalInvoiceDescriptor.AddTradeLineItem(name: String.Empty, 20.0m, QuantityCodes.C62, taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m);

            item0.AddApplicableProductCharacteristic("Description_1_1", "Value_1_1");
            item0.AddApplicableProductCharacteristic("Description_1_2", "Value_1_2");

            TradeLineItem item1 = originalInvoiceDescriptor.AddTradeLineItem(name: String.Empty, 30.0m, QuantityCodes.C62, taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m);
            item1.AddApplicableProductCharacteristic("Description_2_1", "Value_2_1");
            item1.AddApplicableProductCharacteristic("Description_2_2", "Value_2_2");

            originalInvoiceDescriptor.IsTest = false;

            using (var memoryStream = new MemoryStream())
            {
                originalInvoiceDescriptor.Save(memoryStream, ZUGFeRDVersion.Version23, Profile.Comfort); // BG-32 is not part of Basic
                originalInvoiceDescriptor.Save(@"xrechnung with trade line settlement filled.xml", ZUGFeRDVersion.Version23);

                // Load Invoice and compare to expected
                var invoiceDescriptor = InvoiceDescriptor.Load(memoryStream);

                var firstTradeLineItem = invoiceDescriptor.TradeLineItems[0];
                Assert.AreEqual("Description_1_1", firstTradeLineItem.ApplicableProductCharacteristics[0].Description);
                Assert.AreEqual("Value_1_1", firstTradeLineItem.ApplicableProductCharacteristics[0].Value);
                Assert.AreEqual("Description_1_2", firstTradeLineItem.ApplicableProductCharacteristics[1].Description);
                Assert.AreEqual("Value_1_2", firstTradeLineItem.ApplicableProductCharacteristics[1].Value);

                var secondTradeLineItem = invoiceDescriptor.TradeLineItems[1];
                Assert.AreEqual("Description_2_1", secondTradeLineItem.ApplicableProductCharacteristics[0].Description);
                Assert.AreEqual("Value_2_1", secondTradeLineItem.ApplicableProductCharacteristics[0].Value);
                Assert.AreEqual("Description_2_2", secondTradeLineItem.ApplicableProductCharacteristics[1].Description);
                Assert.AreEqual("Value_2_2", secondTradeLineItem.ApplicableProductCharacteristics[1].Value);
            }
        }

        [TestMethod]
        public void TestWriteTradeLineBillingPeriod()
        {
            // Read XRechnung
            string path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement empty.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor originalInvoiceDescriptor = InvoiceDescriptor.Load(s);
            s.Close();

            // Modifiy trade line settlement data
            originalInvoiceDescriptor.AddTradeLineItem(
                name: String.Empty,
                netUnitPrice: 0m,
                QuantityCodes.C62, taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m,
                billingPeriodStart: new DateTime(2020, 1, 1),
                billingPeriodEnd: new DateTime(2021, 1, 1));

            originalInvoiceDescriptor.AddTradeLineItem(
                name: String.Empty,
                netUnitPrice: 0m,
                QuantityCodes.C62, taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m,
                billingPeriodStart: new DateTime(2021, 1, 1),
                billingPeriodEnd: new DateTime(2022, 1, 1));

            originalInvoiceDescriptor.IsTest = false;

            using (var memoryStream = new MemoryStream())
            {
                originalInvoiceDescriptor.Save(memoryStream, ZUGFeRDVersion.Version23, Profile.Basic);
                originalInvoiceDescriptor.Save(@"xrechnung with trade line settlement filled.xml", ZUGFeRDVersion.Version23);

                // Load Invoice and compare to expected
                var invoiceDescriptor = InvoiceDescriptor.Load(memoryStream);

                var firstTradeLineItem = invoiceDescriptor.TradeLineItems[0];
                Assert.AreEqual(new DateTime(2020, 1, 1), firstTradeLineItem.BillingPeriodStart);
                Assert.AreEqual(new DateTime(2021, 1, 1), firstTradeLineItem.BillingPeriodEnd);

                var secondTradeLineItem = invoiceDescriptor.TradeLineItems[1];
                Assert.AreEqual(new DateTime(2021, 1, 1), secondTradeLineItem.BillingPeriodStart);
                Assert.AreEqual(new DateTime(2022, 1, 1), secondTradeLineItem.BillingPeriodEnd);
            }
        } // !TestWriteTradeLineBillingPeriod()


        [TestMethod]
        public void TestWriteTradeLineBilledQuantity()
        {
            // Read XRechnung
            var path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement empty.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var fileStream = File.Open(path, FileMode.Open);
            var originalInvoiceDescriptor = InvoiceDescriptor.Load(fileStream);
            fileStream.Close();

            // Modifiy trade line settlement data
            originalInvoiceDescriptor.AddTradeLineItem(
                name: String.Empty,
                netUnitPrice: 0m,
                QuantityCodes.C62, taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m,
                billedQuantity: 10);

            originalInvoiceDescriptor.IsTest = false;

            using (var memoryStream = new MemoryStream())
            {
                originalInvoiceDescriptor.Save(memoryStream, ZUGFeRDVersion.Version23, Profile.Basic);
                originalInvoiceDescriptor.Save(@"xrechnung with trade line settlement filled.xml", ZUGFeRDVersion.Version23);

                // Load Invoice and compare to expected
                var invoiceDescriptor = InvoiceDescriptor.Load(memoryStream);
                Assert.AreEqual(10, invoiceDescriptor.TradeLineItems[0].BilledQuantity);
            }
        } // !TestWriteTradeLineBilledQuantity()


        [TestMethod]
        public void TestWriteTradeLineChargeFreePackage()
        {
            // Read XRechnung
            var path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement empty.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var fileStream = File.Open(path, FileMode.Open);
            var originalInvoiceDescriptor = InvoiceDescriptor.Load(fileStream);
            fileStream.Close();

            // Modifiy trade line settlement data
            originalInvoiceDescriptor.AddTradeLineItem(name: String.Empty, netUnitPrice: 0m, QuantityCodes.C62, taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m)
                .SetChargeFreeQuantity(10, QuantityCodes.C62)
                .SetPackageQuantity(20, QuantityCodes.C62);

            originalInvoiceDescriptor.IsTest = false;

            using (var memoryStream = new MemoryStream())
            {
                originalInvoiceDescriptor.Save(memoryStream, ZUGFeRDVersion.Version23, Profile.Extended);
                originalInvoiceDescriptor.Save(@"xrechnung with trade line settlement filled.xml", ZUGFeRDVersion.Version23, Profile.Extended);

                // Load Invoice and compare to expected
                var invoiceDescriptor = InvoiceDescriptor.Load(memoryStream);
                Assert.AreEqual(10, invoiceDescriptor.TradeLineItems[0].ChargeFreeQuantity);
                Assert.AreEqual(QuantityCodes.C62, invoiceDescriptor.TradeLineItems[0].ChargeFreeUnitCode);
                Assert.AreEqual(20, invoiceDescriptor.TradeLineItems[0].PackageQuantity);
                Assert.AreEqual(QuantityCodes.C62, invoiceDescriptor.TradeLineItems[0].PackageUnitCode);
            }
        } // !TestWriteTradeLineChargeFreePackage()


        [TestMethod]
        public void TestWriteTradeLineNetUnitPrice()
        {
            // Read XRechnung
            var path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement empty.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var fileStream = File.Open(path, FileMode.Open);
            var originalInvoiceDescriptor = InvoiceDescriptor.Load(fileStream);
            fileStream.Close();

            // Modifiy trade line settlement data
            originalInvoiceDescriptor.AddTradeLineItem(name: String.Empty, netUnitPrice: 25, QuantityCodes.C62, taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m);

            originalInvoiceDescriptor.IsTest = false;

            using (var memoryStream = new MemoryStream())
            {
                originalInvoiceDescriptor.Save(memoryStream, ZUGFeRDVersion.Version23, Profile.Basic);
                originalInvoiceDescriptor.Save(@"xrechnung with trade line settlement filled.xml", ZUGFeRDVersion.Version23);

                // Load Invoice and compare to expected
                var invoiceDescriptor = InvoiceDescriptor.Load(memoryStream);
                Assert.AreEqual(25, invoiceDescriptor.TradeLineItems[0].NetUnitPrice);
            }
        } // !TestWriteTradeLineNetUnitPrice()


        /// <summary>
        /// Extended-only elements stay out of the lower profiles, and 0..1 elements are written once (issue 14).
        /// </summary>
        [TestMethod]
        [DataRow(Profile.BasicWL, @"1. Factur-X_1.07.2_BASICWL\Factur-X_1.07.2_BASICWL.xsd")]
        [DataRow(Profile.Basic, @"2. Factur-X_1.07.2_BASIC\Factur-X_1.07.2_BASIC.xsd")]
        [DataRow(Profile.Comfort, @"3. Factur-X_1.07.2_EN16931\Factur-X_1.07.2_EN16931.xsd")]
        [DataRow(Profile.XRechnung, @"3. Factur-X_1.07.2_EN16931\Factur-X_1.07.2_EN16931.xsd")]
        [DataRow(Profile.Extended, @"4. Factur-X_1.07.2_EXTENDED\Factur-X_1.07.2_EXTENDED.xsd")]
        public void TestProfileFiltersAndCardinalitiesValidateAgainstSchema(Profile profile, string schema)
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            TradeLineItem line = desc.TradeLineItems[0];
            line.AddApplicableProductCharacteristic("Farbe", "rot");
            line.AssociatedDocument.Notes.Add(new Note("Note 1"));
            line.AssociatedDocument.Notes.Add(new Note("Note 2"));
            line.AddTradeAllowance(CurrencyCodes.EUR, 9.9m, 0.1m, "a1", AllowanceReasonCodes.Discount);
            line.AddTradeAllowance(CurrencyCodes.EUR, 9.9m, 0.2m, "a2", AllowanceReasonCodes.Discount);
            desc.Payer = new Party { Name = "Payer", Country = CountryCodes.DE };
            desc.AddLogisticsServiceCharge(10m, "Fracht", TaxTypes.VAT, TaxCategoryCodes.S, 19m);
            desc.AddDebitorFinancialAccount("DE02120300000000202051", "BYLADEM1001", id: "PROP1");
            desc.AddTradePaymentTerms("Second term", new DateTime(2018, 4, 4));
            desc.AddReceivableSpecifiedTradeAccountingAccount("A1");
            desc.AddReceivableSpecifiedTradeAccountingAccount("A2");

            using MemoryStream stream = new MemoryStream();
            desc.Save(stream, ZUGFeRDVersion.Version23, profile);
            stream.Position = 0;
            XmlDocument document = new XmlDocument();
            document.Load(stream);

            List<string> validationErrors = _ValidateAgainstSchema(document, _makeSurePathIsCrossPlatformCompatible(@"..\..\..\..\documentation\zugferd23de\Schema\" + schema));
            Assert.IsEmpty(validationErrors, String.Join(Environment.NewLine, validationErrors));

            XmlNamespaceManager ns = new XmlNamespaceManager(document.NameTable);
            ns.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            int expectedPaymentTerms = profile == Profile.Extended ? 2 : 1;
            Assert.AreEqual(expectedPaymentTerms, document.SelectNodes("//ram:ApplicableHeaderTradeSettlement/ram:SpecifiedTradePaymentTerms", ns)!.Count);
            if (profile != Profile.BasicWL)
            {
                XmlNodeList lineNotes = document.SelectNodes("//ram:IncludedSupplyChainTradeLineItem[1]/ram:AssociatedDocumentLineDocument/ram:IncludedNote/ram:Content", ns)!;
                Assert.AreEqual(profile == Profile.Extended ? "Note 1" : "Note 1\nNote 2", lineNotes[0]!.InnerText);
            }
        } // !TestProfileFiltersAndCardinalitiesValidateAgainstSchema()


        [TestMethod]
        public void TestWriteTradeLineLineID()
        {
            // Read XRechnung
            var path = @"..\..\..\..\demodata\xRechnung\xrechnung with trade line settlement empty.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var fileStream = File.Open(path, FileMode.Open);
            var originalInvoiceDescriptor = InvoiceDescriptor.Load(fileStream);
            fileStream.Close();

            // Modifiy trade line settlement data
            originalInvoiceDescriptor.TradeLineItems.RemoveAll(_ => true);

            originalInvoiceDescriptor.AddTradeLineCommentItem(lineID: "2", comment: "Comment_2");
            originalInvoiceDescriptor.AddTradeLineCommentItem(lineID: "3", comment: "Comment_3");
            originalInvoiceDescriptor.IsTest = false;

            using (var memoryStream = new MemoryStream())
            {
                originalInvoiceDescriptor.Save(memoryStream, ZUGFeRDVersion.Version23, Profile.Basic);
                originalInvoiceDescriptor.Save(@"xrechnung with trade line settlement filled.xml", ZUGFeRDVersion.Version23);

                // Load Invoice and compare to expected
                var invoiceDescriptor = InvoiceDescriptor.Load(@"xrechnung with trade line settlement filled.xml");

                var firstTradeLineItem = invoiceDescriptor.TradeLineItems[0];
                Assert.AreEqual("2", firstTradeLineItem.AssociatedDocument.LineID);

                var secondTradeLineItem = invoiceDescriptor.TradeLineItems[1];
                Assert.AreEqual("3", secondTradeLineItem.AssociatedDocument.LineID);
            }
        }

        // BR-DE-13
        [TestMethod]
        public void TestLoadingSepaPreNotification()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EN16931_SEPA_Prenotification.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var invoiceDescriptor = InvoiceDescriptor.Load(path);
            Assert.AreEqual(Profile.Comfort, invoiceDescriptor.Profile);
            Assert.AreEqual(InvoiceType.Invoice, invoiceDescriptor.Type);

            Assert.AreEqual("DE98ZZZ09999999999", invoiceDescriptor.PaymentMeans.SEPACreditorIdentifier);
            Assert.AreEqual("REF A-123", invoiceDescriptor.PaymentMeans.SEPAMandateReference);
            Assert.AreEqual(PaymentMeansTypeCodes.SEPADirectDebit, invoiceDescriptor.PaymentMeans.TypeCode);
            Assert.HasCount(1, invoiceDescriptor.DebitorBankAccounts);
            Assert.AreEqual("DE21860000000086001055", invoiceDescriptor.DebitorBankAccounts[0].IBAN);

            Assert.AreEqual("Der Betrag in Höhe von EUR 529,87 wird am 20.03.2018 von Ihrem Konto per SEPA-Lastschrift eingezogen.",
                invoiceDescriptor.GetTradePaymentTerms().FirstOrDefault().Description.Trim());
        } // !TestLoadingSepaPreNotification()


        [TestMethod]
        public void TestStoringSepaPreNotification()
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
                grossUnitPrice: 9.9m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 19.0m,
                taxType: TaxTypes.VAT);
            d.AddTradeLineItem(
                lineID: "2",
                id: new GlobalID(GlobalIDSchemeIdentifiers.EAN, "4000050986428"),
                sellerAssignedID: "ARNR2",
                name: "Joghurt Banane",
                billedQuantity: 50m,
                unitCode: QuantityCodes.H87,
                netUnitPrice: 5.5m,
                grossUnitPrice: 5.5m,
                categoryCode: TaxCategoryCodes.S,
                taxPercent: 7.0m,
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
                "Der Betrag in Höhe von EUR 529,87 wird am 20.03.2018 von Ihrem Konto per SEPA-Lastschrift eingezogen.");
            d.SetTotals(
                473.00m,
                0.00m,
                0.00m,
                473.00m,
                56.87m,
                529.87m,
                0.00m,
                529.87m);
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
                275.00m,
                7.00m,
                275.00m / 100m * 7.00m,
                TaxTypes.VAT,
                TaxCategoryCodes.S);
            d.AddApplicableTradeTax(
                198.00m,
                19.00m,
                198.00m / 100m * 19.00m,
                TaxTypes.VAT,
                TaxCategoryCodes.S);

            using (var stream = new MemoryStream())
            {
                d.Save(stream, ZUGFeRDVersion.Version23, Profile.Comfort);

                stream.Seek(0, SeekOrigin.Begin);

                var d2 = InvoiceDescriptor.Load(stream);
                Assert.AreEqual(d2.Currency, CurrencyCodes.EUR);
                Assert.AreEqual("DE98ZZZ09999999999", d2.PaymentMeans.SEPACreditorIdentifier);
                Assert.AreEqual("REF A-123", d2.PaymentMeans.SEPAMandateReference);
                Assert.HasCount(1, d2.DebitorBankAccounts);
                Assert.AreEqual("DE21860000000086001055", d2.DebitorBankAccounts[0].IBAN);
                Assert.IsTrue(d.Seller.SpecifiedLegalOrganization.ID.SchemeID.HasValue);
                Assert.AreEqual(GlobalIDSchemeIdentifiers.GLN, d.Seller.SpecifiedLegalOrganization.ID.SchemeID.Value);
                Assert.AreEqual("4000001123452", d.Seller.SpecifiedLegalOrganization.ID.ID);
                Assert.AreEqual("Lieferant GmbH", d.Seller.SpecifiedLegalOrganization.TradingBusinessName);
            }
        } // !TestStoringSepaPreNotification()


        [TestMethod]
        public void TestValidTaxTypes()
        {
            InvoiceDescriptor invoice = _InvoiceProvider.CreateInvoice();
            invoice.TradeLineItems.ForEach(i => i.TaxType = TaxTypes.VAT);

            MemoryStream ms = new MemoryStream();
            try
            {
                invoice.Save(ms, version: ZUGFeRDVersion.Version23, profile: Profile.Basic);
            }
            catch (UnsupportedException)
            {
                Assert.Fail();
            }

            try
            {
                invoice.Save(ms, version: ZUGFeRDVersion.Version23, profile: Profile.BasicWL);
            }
            catch (UnsupportedException)
            {
                Assert.Fail();
            }

            try
            {
                invoice.Save(ms, version: ZUGFeRDVersion.Version23, profile: Profile.Comfort);
            }
            catch (UnsupportedException)
            {
                Assert.Fail();
            }

            try
            {
                invoice.Save(ms, version: ZUGFeRDVersion.Version23, profile: Profile.Extended);
            }
            catch (UnsupportedException)
            {
                Assert.Fail();
            }

            try
            {
                invoice.Save(ms, version: ZUGFeRDVersion.Version23, profile: Profile.XRechnung1);
            }
            catch (UnsupportedException)
            {
                Assert.Fail();
            }

            // extended profile supports other tax types as well:
            invoice.TradeLineItems.ForEach(i => i.TaxType = TaxTypes.AAA);
            try
            {
                invoice.Save(ms, version: ZUGFeRDVersion.Version23, profile: Profile.Extended);
            }
            catch (UnsupportedException)
            {
                Assert.Fail();
            }
        } // !TestValidTaxTypes()


        [TestMethod]
        public void TestInvalidTaxTypes()
        {
            InvoiceDescriptor invoice = _InvoiceProvider.CreateInvoice();
            invoice.TradeLineItems.ForEach(i => i.TaxType = TaxTypes.AAA);

            // only the extended profile allows tax types other than VAT; the stream overload validates like the file overload
            foreach (Profile profile in new[] { Profile.Basic, Profile.BasicWL, Profile.Comfort, Profile.XRechnung1, Profile.XRechnung })
            {
                using MemoryStream ms = new MemoryStream();
                Assert.ThrowsExactly<UnsupportedException>(() => invoice.Save(ms, version: ZUGFeRDVersion.Version23, profile: profile), profile.ToString());
            }
        } // !TestInvalidTaxTypes()


        [TestMethod]
        public void TestAdditionalReferencedDocument()
        {
            string id = Guid.NewGuid().ToString();
            string uriID = Guid.NewGuid().ToString();
            DateTime issueDateTime = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            // BG-24
            desc.AddAdditionalReferencedDocument(
                id: id,
                typeCode: AdditionalReferencedDocumentTypeCode.InvoiceDataSheet,
                issueDateTime: issueDateTime,
                name: "Invoice Data Sheet",
                uriID: uriID);
            desc.AddAdditionalReferencedDocument(
                id: id + "2",
                typeCode: AdditionalReferencedDocumentTypeCode.ReferenceDocument,
                referenceTypeCode: ReferenceTypeCodes.PP,
                issueDateTime: issueDateTime);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.HasCount(2, loadedInvoice.AdditionalReferencedDocuments);
            // checks for 1st document
            Assert.AreEqual("Invoice Data Sheet", loadedInvoice.AdditionalReferencedDocuments[0].Name);
            Assert.AreEqual(issueDateTime, loadedInvoice.AdditionalReferencedDocuments[0].IssueDateTime);
            Assert.AreEqual(id, loadedInvoice.AdditionalReferencedDocuments[0].ID);
            Assert.AreEqual(uriID, loadedInvoice.AdditionalReferencedDocuments[0].URIID);
            Assert.IsNull(loadedInvoice.AdditionalReferencedDocuments[0].LineID);
            Assert.IsNull(loadedInvoice.AdditionalReferencedDocuments[0].ReferenceTypeCode);
            Assert.AreEqual(AdditionalReferencedDocumentTypeCode.InvoiceDataSheet, loadedInvoice.AdditionalReferencedDocuments[0].TypeCode);
            // checks for 2nd document
            Assert.AreEqual("", loadedInvoice.AdditionalReferencedDocuments[1].Name);
            Assert.AreEqual(issueDateTime, loadedInvoice.AdditionalReferencedDocuments[1].IssueDateTime);
            Assert.AreEqual(id + "2", loadedInvoice.AdditionalReferencedDocuments[1].ID);
            Assert.IsNull(loadedInvoice.AdditionalReferencedDocuments[1].URIID);
            Assert.IsNull(loadedInvoice.AdditionalReferencedDocuments[1].LineID);
            Assert.IsNull(loadedInvoice.AdditionalReferencedDocuments[1].ReferenceTypeCode);
        } // !TestAdditionalReferencedDocument()


        /// <summary>
        /// Tax representative before delivery terms, and Name/AttachmentBinaryObject before ReferenceTypeCode, as the XSD requires (issue 13).
        /// </summary>
        [TestMethod]
        [DataRow(Profile.Comfort, @"3. Factur-X_1.07.2_EN16931\Factur-X_1.07.2_EN16931.xsd")]
        [DataRow(Profile.Extended, @"4. Factur-X_1.07.2_EXTENDED\Factur-X_1.07.2_EXTENDED.xsd")]
        public void TestHeaderElementOrderValidatesAgainstSchema(Profile profile, string schema)
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            desc.SellerTaxRepresentative = new Party { Name = "Rep", Country = CountryCodes.DE };
            desc.AddSellerTaxRepresentativeTaxRegistration("DE123456789", TaxRegistrationSchemeID.VA);
            desc.ApplicableTradeDeliveryTermsCode = TradeDeliveryTermCodes.EXW;
            desc.AddAdditionalReferencedDocument("ID1", AdditionalReferencedDocumentTypeCode.InvoiceDataSheet, name: "Sheet",
                referenceTypeCode: ReferenceTypeCodes.AAB, attachmentBinaryObject: new byte[] { 1 }, filename: "a.pdf");
            desc.AddAdditionalReferencedDocument("ID2", AdditionalReferencedDocumentTypeCode.ReferenceDocument, name: "Sheet",
                attachmentBinaryObject: new byte[] { 1 }, filename: "a.pdf");

            using MemoryStream stream = new MemoryStream();
            desc.Save(stream, ZUGFeRDVersion.Version23, profile);
            stream.Position = 0;
            XmlDocument document = new XmlDocument();
            document.Load(stream);

            List<string> validationErrors = _ValidateAgainstSchema(document, _makeSurePathIsCrossPlatformCompatible(@"..\..\..\..\documentation\zugferd23de\Schema\" + schema));
            Assert.IsEmpty(validationErrors, String.Join(Environment.NewLine, validationErrors));
            Assert.AreEqual(profile == Profile.Extended, document.OuterXml.Contains("ApplicableTradeDeliveryTerms"));
            StringAssert.Contains(document.OuterXml, "<ram:ReferenceTypeCode>AAB</ram:ReferenceTypeCode>");
        } // !TestHeaderElementOrderValidatesAgainstSchema()


        [TestMethod]
        public void TestPartyExtensions()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.Invoicee = new Party() // most of this information will NOT be stored in the output file
            {
                Name = "Invoicee",
                ContactName = "Max Mustermann",
                Postcode = "83022",
                City = "Rosenheim",
                Street = "Münchnerstraße 123",
                AddressLine3 = "EG links",
                CountrySubdivisionName = "Bayern",
                Country = CountryCodes.DE
            };

            desc.Payee = new Party() // most of this information will NOT be stored in the output file
            {
                Name = "Payee",
                ContactName = "Max Mustermann",
                Postcode = "83022",
                City = "Rosenheim",
                Street = "Münchnerstraße 123",
                AddressLine3 = "EG links",
                CountrySubdivisionName = "Bayern",
                Country = CountryCodes.DE
            };

            desc.Payer = new Party() // most of this information will NOT be stored in the output file
            {
                Name = "Payer",
                ContactName = "Max Mustermann",
                Postcode = "83022",
                City = "Rosenheim",
                Street = "Münchnerstraße 123",
                AddressLine3 = "EG links",
                CountrySubdivisionName = "Bayern",
                Country = CountryCodes.DE
            };

            MemoryStream ms = new MemoryStream();

            // test with Comfort
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Comfort);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.IsNull(loadedInvoice.Invoicee);
            Assert.IsNotNull(loadedInvoice.Seller);
            Assert.IsNotNull(loadedInvoice.Payee);

            Assert.AreEqual(loadedInvoice.Seller.Name, "Lieferant GmbH");
            Assert.AreEqual(loadedInvoice.Seller.Street, "Lieferantenstraße 20");
            Assert.AreEqual(loadedInvoice.Seller.City, "München");
            Assert.AreEqual(loadedInvoice.Seller.Postcode, "80333");

            Assert.AreEqual(loadedInvoice.Payee.Name, "Payee");
            Assert.IsNull(loadedInvoice.Payee.ContactName);
            Assert.AreEqual(loadedInvoice.Payee.Postcode, String.Empty);
            Assert.AreEqual(loadedInvoice.Payee.City, String.Empty);
            Assert.AreEqual(loadedInvoice.Payee.Street, String.Empty);
            Assert.AreEqual(loadedInvoice.Payee.AddressLine3, String.Empty);
            Assert.AreEqual(loadedInvoice.Payee.CountrySubdivisionName, String.Empty);
            Assert.IsNull(loadedInvoice.Payee.Country);

            Assert.IsNull(loadedInvoice.Payer); // PayerTradeParty is Extended only

            // test with Extended
            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.Invoicee.Name, "Invoicee");
            Assert.IsNull(loadedInvoice.Invoicee.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual(loadedInvoice.Invoicee.Postcode, "83022");
            Assert.AreEqual(loadedInvoice.Invoicee.City, "Rosenheim");
            Assert.AreEqual(loadedInvoice.Invoicee.Street, "Münchnerstraße 123");
            Assert.AreEqual(loadedInvoice.Invoicee.AddressLine3, "EG links");
            Assert.AreEqual(loadedInvoice.Invoicee.CountrySubdivisionName, "Bayern");
            Assert.AreEqual(loadedInvoice.Invoicee.Country, CountryCodes.DE);

            Assert.AreEqual(loadedInvoice.Seller.Name, "Lieferant GmbH");
            Assert.AreEqual(loadedInvoice.Seller.Street, "Lieferantenstraße 20");
            Assert.AreEqual(loadedInvoice.Seller.City, "München");
            Assert.AreEqual(loadedInvoice.Seller.Postcode, "80333");

            Assert.AreEqual(loadedInvoice.Payee.Name, "Payee");
            Assert.IsNull(loadedInvoice.Payee.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual(loadedInvoice.Payee.Postcode, "83022");
            Assert.AreEqual(loadedInvoice.Payee.City, "Rosenheim");
            Assert.AreEqual(loadedInvoice.Payee.Street, "Münchnerstraße 123");
            Assert.AreEqual(loadedInvoice.Payee.AddressLine3, "EG links");
            Assert.AreEqual(loadedInvoice.Payee.CountrySubdivisionName, "Bayern");
            Assert.AreEqual(loadedInvoice.Payee.Country, CountryCodes.DE);

            Assert.AreEqual("Payer", loadedInvoice.Payer.Name);
            Assert.IsNull(loadedInvoice.Payer.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual("83022", loadedInvoice.Payer.Postcode);
            Assert.AreEqual("Rosenheim", loadedInvoice.Payer.City);
            Assert.AreEqual("Münchnerstraße 123", loadedInvoice.Payer.Street);
            Assert.AreEqual("EG links", loadedInvoice.Payer.AddressLine3);
            Assert.AreEqual("Bayern", loadedInvoice.Payer.CountrySubdivisionName);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.Payer.Country);

            //
            // Check the output in the XML for Comfort.
            // REM: In Comfort only ID, GlobalID, Name, and SpecifiedLegalOrganization are allowed.

            desc.Payee = new Party()
            {
                ID = new GlobalID(null, "SL1001"),
                Name = "Max Mustermann"
                // Country is not set and should not be written into the XML
            };

            desc.Payer = new Party()
            {
                ID = new GlobalID(null, "SL1002"),
                Name = "Max Mustermann"
                // Country is not set and should not be written into the XML
            };

            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Comfort);
            ms.Seek(0, SeekOrigin.Begin);

            XDocument doc = XDocument.Load(ms);
            XNamespace rsm = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";
            XNamespace ram = "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100";

            Assert.AreEqual(doc.Root
                ?.Element(rsm + "SupplyChainTradeTransaction")
                ?.Element(ram + "ApplicableHeaderTradeSettlement")
                ?.Element(ram + "PayeeTradeParty")
                ?.Element(ram + "ID")?.Value, "SL1001");
            Assert.AreEqual(doc.Root
                ?.Element(rsm + "SupplyChainTradeTransaction")
                ?.Element(ram + "ApplicableHeaderTradeSettlement")
                ?.Element(ram + "PayeeTradeParty")
                ?.Element(ram + "Name")?.Value, "Max Mustermann");
            Assert.IsNull(doc.Root
                ?.Element(rsm + "SupplyChainTradeTransaction")
                ?.Element(ram + "ApplicableHeaderTradeSettlement")
                ?.Element(ram + "PayeeTradeParty")
                ?.Element(ram + "PostalTradeAddress")); // !!!

            // PayerTradeParty is Extended only
            Assert.IsNull(doc.Root
                ?.Element(rsm + "SupplyChainTradeTransaction")
                ?.Element(ram + "ApplicableHeaderTradeSettlement")
                ?.Element(ram + "PayerTradeParty"));

        } // !TestMinimumInvoice()


        [TestMethod]
        public void TestShipTo()
        {

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            desc.ShipTo = new Party()
            {
                ID = new GlobalID(null, "SL1001"),
                GlobalID = new GlobalID(GlobalIDSchemeIdentifiers.GLN, "MusterGLN"),
                Name = "AbKunden AG Mitte",
                Postcode = "12345",
                ContactName = "Einheit: 5.OG rechts",
                Street = "Verwaltung Straße 40",
                City = "Musterstadt",
                Country = CountryCodes.DE,
                CountrySubdivisionName = "Hessen"
            };

            // test minimum
            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Minimum);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNull(loadedInvoice.ShipTo);

            // test basic
            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Basic);
            ms.Seek(0, SeekOrigin.Begin);
            loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.ShipTo);
            Assert.AreEqual(loadedInvoice.ShipTo.ID.ID, "SL1001");
            Assert.AreEqual(loadedInvoice.ShipTo.GlobalID.ID, "MusterGLN");
            Assert.AreEqual(loadedInvoice.ShipTo.GlobalID.SchemeID, GlobalIDSchemeIdentifiers.GLN);
            Assert.AreEqual(loadedInvoice.ShipTo.Name, "AbKunden AG Mitte");
            Assert.AreEqual(loadedInvoice.ShipTo.Postcode, "12345");
            Assert.IsNull(loadedInvoice.ShipTo.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual(loadedInvoice.ShipTo.Street, "Verwaltung Straße 40");
            Assert.AreEqual(loadedInvoice.ShipTo.City, "Musterstadt");
            Assert.AreEqual(loadedInvoice.ShipTo.Country, CountryCodes.DE);
            Assert.AreEqual(loadedInvoice.ShipTo.CountrySubdivisionName, "Hessen");

            // test basic wl
            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.BasicWL);
            ms.Seek(0, SeekOrigin.Begin);
            loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.ShipTo);
            Assert.AreEqual(loadedInvoice.ShipTo.ID.ID, "SL1001");
            Assert.AreEqual(loadedInvoice.ShipTo.GlobalID.ID, "MusterGLN");
            Assert.AreEqual(loadedInvoice.ShipTo.GlobalID.SchemeID, GlobalIDSchemeIdentifiers.GLN);
            Assert.AreEqual(loadedInvoice.ShipTo.Name, "AbKunden AG Mitte");
            Assert.AreEqual(loadedInvoice.ShipTo.Postcode, "12345");
            Assert.IsNull(loadedInvoice.ShipTo.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual(loadedInvoice.ShipTo.Street, "Verwaltung Straße 40");
            Assert.AreEqual(loadedInvoice.ShipTo.City, "Musterstadt");
            Assert.AreEqual(loadedInvoice.ShipTo.Country, CountryCodes.DE);
            Assert.AreEqual(loadedInvoice.ShipTo.CountrySubdivisionName, "Hessen");

            // test comfort
            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Comfort);
            ms.Seek(0, SeekOrigin.Begin);
            loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.ShipTo);
            Assert.AreEqual(loadedInvoice.ShipTo.ID.ID, "SL1001");
            Assert.AreEqual(loadedInvoice.ShipTo.GlobalID.ID, "MusterGLN");
            Assert.AreEqual(loadedInvoice.ShipTo.GlobalID.SchemeID, GlobalIDSchemeIdentifiers.GLN);
            Assert.AreEqual(loadedInvoice.ShipTo.Name, "AbKunden AG Mitte");
            Assert.AreEqual(loadedInvoice.ShipTo.Postcode, "12345");
            Assert.IsNull(loadedInvoice.ShipTo.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual(loadedInvoice.ShipTo.Street, "Verwaltung Straße 40");
            Assert.AreEqual(loadedInvoice.ShipTo.City, "Musterstadt");
            Assert.AreEqual(loadedInvoice.ShipTo.Country, CountryCodes.DE);
            Assert.AreEqual(loadedInvoice.ShipTo.CountrySubdivisionName, "Hessen");

            // test extended
            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);
            loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.ShipTo);
            Assert.AreEqual(loadedInvoice.ShipTo.ID.ID, "SL1001");
            Assert.AreEqual(loadedInvoice.ShipTo.GlobalID.ID, "MusterGLN");
            Assert.AreEqual(loadedInvoice.ShipTo.GlobalID.SchemeID, GlobalIDSchemeIdentifiers.GLN);
            Assert.AreEqual(loadedInvoice.ShipTo.Name, "AbKunden AG Mitte");
            Assert.AreEqual(loadedInvoice.ShipTo.Postcode, "12345");
            Assert.IsNull(loadedInvoice.ShipTo.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual(loadedInvoice.ShipTo.Street, "Verwaltung Straße 40");
            Assert.AreEqual(loadedInvoice.ShipTo.City, "Musterstadt");
            Assert.AreEqual(loadedInvoice.ShipTo.Country, CountryCodes.DE);
            Assert.AreEqual(loadedInvoice.ShipTo.CountrySubdivisionName, "Hessen");
        }


        [TestMethod]
        public void TestParty_WithTaxRegistration()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            desc.ShipTo = new Party()
            {
                ID = new GlobalID(null, "SL1001"),
                GlobalID = new GlobalID(GlobalIDSchemeIdentifiers.GLN, "MusterGLN"),
                Name = "AbKunden AG Mitte",
                Postcode = "12345",
                ContactName = "Einheit: 5.OG rechts",
                Street = "Verwaltung Straße 40",
                City = "Musterstadt",
                Country = CountryCodes.DE,
                CountrySubdivisionName = "Hessen"
            };

            desc.AddShipToTaxRegistration("DE123456789", TaxRegistrationSchemeID.VA);

            desc.Invoicee = new Party()
            {
                Name = "Invoicee",
                ContactName = "Max Mustermann",
                Postcode = "83022",
                City = "Rosenheim",
                Street = "Münchnerstraße 123",
                AddressLine3 = "EG links",
                CountrySubdivisionName = "Bayern",
                Country = CountryCodes.DE
            };

            desc.AddInvoiceeTaxRegistration("DE987654321", TaxRegistrationSchemeID.VA);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.ShipTo);
            Assert.HasCount(1, loadedInvoice.GetShipToTaxRegistration());
            Assert.AreEqual("DE123456789", loadedInvoice.GetShipToTaxRegistration().First().No);

            Assert.IsNotNull(loadedInvoice.Invoicee);
            Assert.HasCount(1, loadedInvoice.GetInvoiceeTaxRegistration());
            Assert.AreEqual("DE987654321", loadedInvoice.GetInvoiceeTaxRegistration().First().No);
        }


        [TestMethod]
        public void TestBuyerFCTaxRegistrationFiltered()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            // CreateInvoice already adds Seller with FC + VA
            // Add both FC + VA for Buyer as well
            desc.AddBuyerTaxRegistration("99/999/99999", TaxRegistrationSchemeID.FC);
            desc.AddBuyerTaxRegistration("DE987654321", TaxRegistrationSchemeID.VA);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Seller: both FC + VA written (Extended allows FC for Seller)
            Assert.AreEqual(2, loadedInvoice.SellerTaxRegistration.Count,
                "Seller should have 2 TaxRegistrations (FC + VA)");

            // Buyer: only VA, FC was filtered out
            Assert.AreEqual(1, loadedInvoice.BuyerTaxRegistration.Count,
                "Buyer should have only 1 TaxRegistration (VA), FC is filtered");
            Assert.AreEqual(TaxRegistrationSchemeID.VA, loadedInvoice.BuyerTaxRegistration.First().SchemeID);
        }


        [TestMethod]
        public void TestUltimateShipToTradePartyOnItemLevel()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.First().UltimateShipTo = new Party()
            {
                Name = "ShipTo",
                City = "ShipToCity"
            };

            // test minimum
            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Minimum);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.TradeLineItems);
            Assert.IsEmpty(loadedInvoice.TradeLineItems);

            // test basic
            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Basic);
            ms.Seek(0, SeekOrigin.Begin);
            loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.TradeLineItems);
            Assert.IsNull(loadedInvoice.TradeLineItems.First().ShipTo);
            Assert.IsNull(loadedInvoice.TradeLineItems.First().UltimateShipTo);

            // test comfort
            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Comfort);
            ms.Seek(0, SeekOrigin.Begin);
            loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.TradeLineItems);
            Assert.IsNull(loadedInvoice.TradeLineItems.First().ShipTo);
            Assert.IsNull(loadedInvoice.TradeLineItems.First().UltimateShipTo);

            // test extended
            ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);
            loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.TradeLineItems);
            Assert.IsNull(loadedInvoice.TradeLineItems.First().ShipTo);
            Assert.IsNotNull(loadedInvoice.TradeLineItems.First().UltimateShipTo);

            Assert.AreEqual(loadedInvoice.TradeLineItems.First().UltimateShipTo.Name, "ShipTo");
            Assert.AreEqual(loadedInvoice.TradeLineItems.First().UltimateShipTo.City, "ShipToCity");
        } // !TestUltimateShipToTradePartyOnItemLevel()


        [TestMethod]
        public void TestMimetypeOfEmbeddedAttachment()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            string filename1 = "myrandomdata.pdf";
            string filename2 = "myrandomdata.bin";
            DateTime timestamp = DateTime.Now.Date;
            byte[] data = new byte[32768];
            new Random().NextBytes(data);

            desc.AddAdditionalReferencedDocument(
                id: "My-File-PDF",
                typeCode: AdditionalReferencedDocumentTypeCode.ReferenceDocument,
                issueDateTime: timestamp,
                name: "EmbeddedPdf",
                attachmentBinaryObject: data,
                filename: filename1);

            desc.AddAdditionalReferencedDocument(
                id: "My-File-BIN",
                typeCode: AdditionalReferencedDocumentTypeCode.ReferenceDocument,
                issueDateTime: timestamp.AddDays(-2),
                name: "EmbeddedPdf",
                attachmentBinaryObject: data,
                filename: filename2);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(loadedInvoice.AdditionalReferencedDocuments.Count, 2);

            foreach (AdditionalReferencedDocument document in loadedInvoice.AdditionalReferencedDocuments)
            {
                if (document.ID == "My-File-PDF")
                {
                    Assert.AreEqual(document.Filename, filename1);
                    Assert.AreEqual("application/pdf", document.MimeType);
                    Assert.AreEqual(timestamp, document.IssueDateTime);
                }

                if (document.ID == "My-File-BIN")
                {
                    Assert.AreEqual(document.Filename, filename2);
                    Assert.AreEqual("application/octet-stream", document.MimeType);
                    Assert.AreEqual(timestamp.AddDays(-2), document.IssueDateTime);
                }
            }
        } // !TestMimetypeOfEmbeddedAttachment()

        [TestMethod]
        public void TestOrderInformation()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            DateTime timestamp = DateTime.Now.Date;

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            desc.OrderDate = timestamp;
            desc.OrderNo = "12345";
            s.Close();

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(timestamp, loadedInvoice.OrderDate);
            Assert.AreEqual("12345", loadedInvoice.OrderNo);

        } // !TestOrderInformation()

        [TestMethod]
        public void TestSellerOrderReferencedDocument()
        {
            string uuid = System.Guid.NewGuid().ToString();
            DateTime issueDateTime = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.SellerOrderReferencedDocument = new SellerOrderReferencedDocument()
            {
                ID = uuid,
                IssueDateTime = issueDateTime
            };

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(Profile.Extended, loadedInvoice.Profile);
            Assert.AreEqual(uuid, loadedInvoice.SellerOrderReferencedDocument.ID);
            Assert.AreEqual(issueDateTime, loadedInvoice.SellerOrderReferencedDocument.IssueDateTime);
        } // !TestSellerOrderReferencedDocument()

        [TestMethod]
        public void TestWriteAndReadBusinessProcess()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.BusinessProcess = "A1";

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual("A1", loadedInvoice.BusinessProcess);
        } // !TestWriteAndReadBusinessProcess

        /// <summary>
        /// This test ensure that Writer and Reader uses the same path and namespace for elements
        /// </summary>
        [TestMethod]
        public void TestWriteAndReadExtended()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            string filename2 = "myrandomdata.bin";
            DateTime timestamp = DateTime.Now.Date;
            byte[] data = new byte[32768];
            new Random().NextBytes(data);

            desc.AddAdditionalReferencedDocument(
                id: "My-File-BIN",
                typeCode: AdditionalReferencedDocumentTypeCode.ReferenceDocument,
                issueDateTime: timestamp.AddDays(-2),
                name: "EmbeddedPdf",
                attachmentBinaryObject: data,
                filename: filename2);

            desc.OrderNo = "12345";
            desc.OrderDate = timestamp;

            desc.SetContractReferencedDocument("12345", timestamp);

            desc.SpecifiedProcuringProject = new SpecifiedProcuringProject { ID = "123", Name = "Project 123" };

            desc.ShipTo = new Party
            {
                ID = new GlobalID(null, "123"),
                GlobalID = new GlobalID(GlobalIDSchemeIdentifiers.DUNS, "789"),
                Name = "Ship To",
                ContactName = "Max Mustermann",
                Street = "Münchnerstr. 55",
                Postcode = "83022",
                City = "Rosenheim",
                Country = CountryCodes.DE
            };

            desc.UltimateShipTo = new Party
            {
                ID = new GlobalID(null, "123"),
                GlobalID = new GlobalID(GlobalIDSchemeIdentifiers.DUNS, "789"),
                Name = "Ultimate Ship To",
                ContactName = "Max Mustermann",
                Street = "Münchnerstr. 55",
                Postcode = "83022",
                City = "Rosenheim",
                Country = CountryCodes.DE
            };

            desc.ShipFrom = new Party
            {
                ID = new GlobalID(null, "123"),
                GlobalID = new GlobalID(GlobalIDSchemeIdentifiers.DUNS, "789"),
                Name = "Ship From",
                ContactName = "Eva Musterfrau",
                Street = "Alpenweg 5",
                Postcode = "83022",
                City = "Rosenheim",
                Country = CountryCodes.DE
            };

            desc.PaymentMeans.SEPACreditorIdentifier = "SepaID";
            desc.PaymentMeans.SEPAMandateReference = "SepaMandat";
            desc.PaymentMeans.FinancialCard = new FinancialCard { Id = "123", CardholderName = "Mustermann" };

            desc.PaymentReference = "PaymentReference";

            desc.Invoicee = new Party()
            {
                Name = "Test",
                ContactName = "Max Mustermann",
                Postcode = "83022",
                City = "Rosenheim",
                Street = "Münchnerstraße 123",
                AddressLine3 = "EG links",
                CountrySubdivisionName = "Bayern",
                Country = CountryCodes.DE
            };

            desc.Payee = new Party() // this information will not be stored in the output file since it is available in Extended profile only
            {
                Name = "Test",
                ContactName = "Max Mustermann",
                Postcode = "83022",
                City = "Rosenheim",
                Street = "Münchnerstraße 123",
                AddressLine3 = "EG links",
                CountrySubdivisionName = "Bayern",
                Country = CountryCodes.DE
            };

            desc.Payer = new Party()
            {
                Name = "Test",
                ContactName = "Max Mustermann",
                Postcode = "83022",
                City = "Rosenheim",
                Street = "Münchnerstraße 123",
                AddressLine3 = "EG links",
                CountrySubdivisionName = "Bayern",
                Country = CountryCodes.DE
            };

            desc.AddDebitorFinancialAccount(iban: "DE02120300000000202052", bic: "BYLADEM1001", bankName: "Musterbank");
            desc.BillingPeriodStart = timestamp;
            desc.BillingPeriodEnd = timestamp.AddDays(14);

            desc.AddTradeCharge(5m, CurrencyCodes.EUR, 15m, "Reason for charge", TaxTypes.AAB, TaxCategoryCodes.AB, 19m, ChargeReasonCodes.HeatTreatment);
            desc.AddLogisticsServiceCharge(10m, "Logistics service charge", TaxTypes.AAC, TaxCategoryCodes.AC, 7m);

            desc.GetTradePaymentTerms().FirstOrDefault().DueDate = timestamp.AddDays(14);
            desc.AddInvoiceReferencedDocument("RE-12344", timestamp, InvoiceType.PartialInvoice);


            //set additional LineItem data
            var lineItem = desc.TradeLineItems.FirstOrDefault(i => i.SellerAssignedID == "TB100A4");
            Assert.IsNotNull(lineItem);
            lineItem.Description = "This is line item TB100A4";
            lineItem.BuyerAssignedID = "0815";
            lineItem.SetOrderReferencedDocument("12345", timestamp, "1");
            lineItem.SetDeliveryNoteReferencedDocument("12345", timestamp, "1");
            lineItem.SetContractReferencedDocument("12345", timestamp, "1");

            lineItem.AddAdditionalReferencedDocument("xyz", AdditionalReferencedDocumentTypeCode.ReferenceDocument, ReferenceTypeCodes.AAB, timestamp); // PEPPOL-EN16931-R101: not in the line settlement; Extended writes it to the line agreement (BG-X-3)
            lineItem.AddAdditionalReferencedDocument("abc", AdditionalReferencedDocumentTypeCode.InvoiceDataSheet, ReferenceTypeCodes.PP, timestamp);

            lineItem.NetQuantity = 3m;
            lineItem.ActualDeliveryDate = timestamp;

            lineItem.ApplicableProductCharacteristics.Add(new ApplicableProductCharacteristic
            {
                Description = "Product characteristics",
                Value = "Product value"
            });

            lineItem.BillingPeriodStart = timestamp;
            lineItem.BillingPeriodEnd = timestamp.AddDays(10);

            lineItem.AddReceivableSpecifiedTradeAccountingAccount("987654");
            lineItem.AddTradeAllowance(CurrencyCodes.EUR, 10m, 50m, "Reason: UnitTest", AllowanceReasonCodes.SpecialRebate);


            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual("471102", loadedInvoice.InvoiceNo);
            Assert.AreEqual(new DateTime(2018, 03, 05), loadedInvoice.InvoiceDate);
            Assert.AreEqual(CurrencyCodes.EUR, loadedInvoice.Currency);
            Assert.IsTrue(loadedInvoice.Notes.Any(n => n.Content == "Rechnung gemäß Bestellung vom 01.03.2018."));
            Assert.AreEqual("04011000-12345-34", loadedInvoice.ReferenceOrderNo);
            Assert.AreEqual("Lieferant GmbH", loadedInvoice.Seller.Name);
            Assert.AreEqual("80333", loadedInvoice.Seller.Postcode);
            Assert.AreEqual("München", loadedInvoice.Seller.City);

            Assert.AreEqual("Lieferantenstraße 20", loadedInvoice.Seller.Street);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.Seller.Country);
            Assert.AreEqual(GlobalIDSchemeIdentifiers.GLN, loadedInvoice.Seller.GlobalID.SchemeID);
            Assert.AreEqual("4000001123452", loadedInvoice.Seller.GlobalID.ID);
            Assert.AreEqual("Max Mustermann", loadedInvoice.SellerContact.Name);
            Assert.AreEqual("Muster-Einkauf", loadedInvoice.SellerContact.OrgUnit);
            Assert.AreEqual("Max@Mustermann.de", loadedInvoice.SellerContact.EmailAddress);
            Assert.AreEqual("+49891234567", loadedInvoice.SellerContact.PhoneNo);

            Assert.AreEqual("Kunden AG Mitte", loadedInvoice.Buyer.Name);
            Assert.AreEqual("69876", loadedInvoice.Buyer.Postcode);
            Assert.AreEqual("Frankfurt", loadedInvoice.Buyer.City);
            Assert.AreEqual("Kundenstraße 15", loadedInvoice.Buyer.Street);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.Buyer.Country);
            Assert.AreEqual<string>("GE2020211", loadedInvoice.Buyer.ID.ID);

            Assert.AreEqual("12345", loadedInvoice.OrderNo);
            Assert.AreEqual(timestamp, loadedInvoice.OrderDate);

            Assert.AreEqual("12345", loadedInvoice.ContractReferencedDocument.ID);
            Assert.AreEqual(timestamp, loadedInvoice.ContractReferencedDocument.IssueDateTime);

            Assert.AreEqual("123", loadedInvoice.SpecifiedProcuringProject.ID);
            Assert.AreEqual("Project 123", loadedInvoice.SpecifiedProcuringProject.Name);

            Assert.AreEqual("Ultimate Ship To", loadedInvoice.UltimateShipTo.Name);
            /**
             * @todo we can add further asserts for the remainder of properties
             */

            Assert.AreEqual<string>("123", loadedInvoice.ShipTo.ID.ID);
            Assert.AreEqual(GlobalIDSchemeIdentifiers.DUNS, loadedInvoice.ShipTo.GlobalID.SchemeID);
            Assert.AreEqual("789", loadedInvoice.ShipTo.GlobalID.ID);
            Assert.AreEqual("Ship To", loadedInvoice.ShipTo.Name);
            Assert.IsNull(loadedInvoice.ShipTo.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual("Münchnerstr. 55", loadedInvoice.ShipTo.Street);
            Assert.AreEqual("83022", loadedInvoice.ShipTo.Postcode);
            Assert.AreEqual("Rosenheim", loadedInvoice.ShipTo.City);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.ShipTo.Country);

            Assert.AreEqual<string>("123", loadedInvoice.ShipFrom.ID.ID);
            Assert.AreEqual(GlobalIDSchemeIdentifiers.DUNS, loadedInvoice.ShipFrom.GlobalID.SchemeID);
            Assert.AreEqual("789", loadedInvoice.ShipFrom.GlobalID.ID);
            Assert.AreEqual("Ship From", loadedInvoice.ShipFrom.Name);
            Assert.IsNull(loadedInvoice.ShipFrom.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual("Alpenweg 5", loadedInvoice.ShipFrom.Street);
            Assert.AreEqual("83022", loadedInvoice.ShipFrom.Postcode);
            Assert.AreEqual("Rosenheim", loadedInvoice.ShipFrom.City);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.ShipFrom.Country);


            Assert.AreEqual(new DateTime(2018, 03, 05), loadedInvoice.ActualDeliveryDate);
            Assert.AreEqual(PaymentMeansTypeCodes.SEPACreditTransfer, loadedInvoice.PaymentMeans.TypeCode);
            Assert.AreEqual("Zahlung per SEPA Überweisung.", loadedInvoice.PaymentMeans.Information);

            Assert.AreEqual("PaymentReference", loadedInvoice.PaymentReference);

            Assert.AreEqual("", loadedInvoice.PaymentMeans.SEPACreditorIdentifier);
            Assert.AreEqual("SepaMandat", loadedInvoice.PaymentMeans.SEPAMandateReference);
            Assert.AreEqual("123", loadedInvoice.PaymentMeans.FinancialCard.Id);
            Assert.AreEqual("Mustermann", loadedInvoice.PaymentMeans.FinancialCard.CardholderName);

            var bankAccount = loadedInvoice.CreditorBankAccounts.FirstOrDefault(a => a.IBAN == "DE02120300000000202051");
            Assert.IsNotNull(bankAccount);
            Assert.AreEqual("Kunden AG", bankAccount.Name);
            Assert.AreEqual("DE02120300000000202051", bankAccount.IBAN);
            Assert.AreEqual("BYLADEM1001", bankAccount.BIC);

            var debitorBankAccount = loadedInvoice.DebitorBankAccounts.FirstOrDefault(a => a.IBAN == "DE02120300000000202052");
            Assert.IsNotNull(debitorBankAccount);
            Assert.AreEqual("DE02120300000000202052", debitorBankAccount.IBAN);


            Assert.AreEqual("Test", loadedInvoice.Invoicee.Name);
            Assert.IsNull(loadedInvoice.Invoicee.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual("83022", loadedInvoice.Invoicee.Postcode);
            Assert.AreEqual("Rosenheim", loadedInvoice.Invoicee.City);
            Assert.AreEqual("Münchnerstraße 123", loadedInvoice.Invoicee.Street);
            Assert.AreEqual("EG links", loadedInvoice.Invoicee.AddressLine3);
            Assert.AreEqual("Bayern", loadedInvoice.Invoicee.CountrySubdivisionName);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.Invoicee.Country);

            Assert.AreEqual("Test", loadedInvoice.Payee.Name);
            Assert.IsNull(loadedInvoice.Payee.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual("83022", loadedInvoice.Payee.Postcode);
            Assert.AreEqual("Rosenheim", loadedInvoice.Payee.City);
            Assert.AreEqual("Münchnerstraße 123", loadedInvoice.Payee.Street);
            Assert.AreEqual("EG links", loadedInvoice.Payee.AddressLine3);
            Assert.AreEqual("Bayern", loadedInvoice.Payee.CountrySubdivisionName);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.Payee.Country);

            Assert.AreEqual("Test", loadedInvoice.Payer.Name);
            Assert.IsNull(loadedInvoice.Payer.ContactName); // ContactName is not written into the postal address
            Assert.AreEqual("83022", loadedInvoice.Payer.Postcode);
            Assert.AreEqual("Rosenheim", loadedInvoice.Payer.City);
            Assert.AreEqual("Münchnerstraße 123", loadedInvoice.Payer.Street);
            Assert.AreEqual("EG links", loadedInvoice.Payer.AddressLine3);
            Assert.AreEqual("Bayern", loadedInvoice.Payer.CountrySubdivisionName);
            Assert.AreEqual(CountryCodes.DE, loadedInvoice.Payer.Country);

            var tax = loadedInvoice.Taxes.FirstOrDefault(t => t.BasisAmount == 275m);
            Assert.IsNotNull(tax);
            Assert.AreEqual(275m, tax.BasisAmount);
            Assert.AreEqual(7m, tax.Percent);
            Assert.AreEqual(TaxTypes.VAT, tax.TypeCode);
            Assert.AreEqual(TaxCategoryCodes.S, tax.CategoryCode);

            Assert.AreEqual(timestamp, loadedInvoice.BillingPeriodStart);
            Assert.AreEqual(timestamp.AddDays(14), loadedInvoice.BillingPeriodEnd);

            //TradeAllowanceCharges
            Assert.AreEqual(loadedInvoice.GetTradeAllowances().Count, 0);
            var tradeAllowanceCharge = loadedInvoice.GetTradeCharges().FirstOrDefault(i => i.Reason == "Reason for charge");
            Assert.IsNotNull(tradeAllowanceCharge);
            Assert.IsTrue(tradeAllowanceCharge.ChargeIndicator);
            Assert.AreEqual("Reason for charge", tradeAllowanceCharge.Reason);
            Assert.AreEqual(5m, tradeAllowanceCharge.BasisAmount);
            Assert.AreEqual(15m, tradeAllowanceCharge.ActualAmount);
            Assert.AreEqual(CurrencyCodes.EUR, tradeAllowanceCharge.Currency);
            Assert.AreEqual(19m, tradeAllowanceCharge.Tax.Percent);
            Assert.AreEqual(TaxTypes.AAB, tradeAllowanceCharge.Tax.TypeCode);
            Assert.AreEqual(TaxCategoryCodes.AB, tradeAllowanceCharge.Tax.CategoryCode);

            //ServiceCharges
            var serviceCharge = desc.ServiceCharges.FirstOrDefault(i => i.Description == "Logistics service charge");
            Assert.IsNotNull(serviceCharge);
            Assert.AreEqual("Logistics service charge", serviceCharge.Description);
            Assert.AreEqual(10m, serviceCharge.Amount);
            Assert.AreEqual(7m, serviceCharge.Tax.Percent);
            Assert.AreEqual(TaxTypes.AAC, serviceCharge.Tax.TypeCode);
            Assert.AreEqual(TaxCategoryCodes.AC, serviceCharge.Tax.CategoryCode);

            //PaymentTerms
            var paymentTerms = loadedInvoice.GetTradePaymentTerms().FirstOrDefault();
            Assert.IsNotNull(paymentTerms);
            Assert.AreEqual("Zahlbar innerhalb 30 Tagen netto bis 04.04.2018, 3% Skonto innerhalb 10 Tagen bis 15.03.2018", paymentTerms.Description);
            Assert.AreEqual(timestamp.AddDays(14), paymentTerms.DueDate);

            Assert.AreEqual(473.0m, loadedInvoice.LineTotalAmount);  // mandatory, even if 0!
            Assert.IsNull(loadedInvoice.ChargeTotalAmount);   // optional
            Assert.IsNull(loadedInvoice.AllowanceTotalAmount); // optional
            Assert.AreEqual(473.0m, loadedInvoice.TaxBasisAmount);
            Assert.AreEqual(56.87m, loadedInvoice.TaxTotalAmount);
            Assert.AreEqual(529.87m, loadedInvoice.GrandTotalAmount);
            Assert.IsNull(loadedInvoice.TotalPrepaidAmount); // optional
            Assert.AreEqual(529.87m, loadedInvoice.DuePayableAmount);

            //InvoiceReferencedDocument
            Assert.AreEqual("RE-12344", loadedInvoice.GetInvoiceReferencedDocuments().First().ID);
            Assert.AreEqual(timestamp, loadedInvoice.GetInvoiceReferencedDocuments().First().IssueDateTime);
            Assert.AreEqual(InvoiceType.PartialInvoice, loadedInvoice.GetInvoiceReferencedDocuments().First().TypeCode);


            //Line items
            var loadedLineItem = loadedInvoice.TradeLineItems.FirstOrDefault(i => i.SellerAssignedID == "TB100A4");
            Assert.IsNotNull(loadedLineItem);
            Assert.IsFalse(string.IsNullOrEmpty(loadedLineItem.AssociatedDocument.LineID));
            Assert.AreEqual("This is line item TB100A4", loadedLineItem.Description);

            Assert.AreEqual("Trennblätter A4", loadedLineItem.Name);

            Assert.AreEqual("TB100A4", loadedLineItem.SellerAssignedID);
            Assert.AreEqual("0815", loadedLineItem.BuyerAssignedID);
            Assert.AreEqual(GlobalIDSchemeIdentifiers.EAN, loadedLineItem.GlobalID.SchemeID);
            Assert.AreEqual("4012345001235", loadedLineItem.GlobalID.ID);

            //GrossPriceProductTradePrice
            Assert.AreEqual(9.9m, loadedLineItem.GrossUnitPrice);
            Assert.AreEqual(QuantityCodes.H87, loadedLineItem.UnitCode);
            Assert.AreEqual(3m, loadedLineItem.NetQuantity);

            //NetPriceProductTradePrice
            Assert.AreEqual(9.9m, loadedLineItem.NetUnitPrice);
            Assert.AreEqual(20m, loadedLineItem.BilledQuantity);

            Assert.AreEqual(TaxTypes.VAT, loadedLineItem.TaxType);
            Assert.AreEqual(TaxCategoryCodes.S, loadedLineItem.TaxCategoryCode);
            Assert.AreEqual(19m, loadedLineItem.TaxPercent);

            Assert.AreEqual("1", loadedLineItem.BuyerOrderReferencedDocument.LineID);
            Assert.AreEqual("12345", loadedLineItem.BuyerOrderReferencedDocument.ID);
            Assert.AreEqual(timestamp, loadedLineItem.BuyerOrderReferencedDocument.IssueDateTime);
            Assert.AreEqual("1", loadedLineItem.DeliveryNoteReferencedDocument.LineID);
            Assert.AreEqual("12345", loadedLineItem.DeliveryNoteReferencedDocument.ID);
            Assert.AreEqual(timestamp, loadedLineItem.DeliveryNoteReferencedDocument.IssueDateTime);
            Assert.AreEqual("1", loadedLineItem.ContractReferencedDocument.LineID);
            Assert.AreEqual("12345", loadedLineItem.ContractReferencedDocument.ID);
            Assert.AreEqual(timestamp, loadedLineItem.ContractReferencedDocument.IssueDateTime);

            Assert.HasCount(2, loadedLineItem.GetAdditionalReferencedDocuments());
            Assert.AreEqual("xyz", loadedLineItem.GetAdditionalReferencedDocuments()[0].ID);
            var lineItemReferencedDoc = loadedLineItem.GetAdditionalReferencedDocuments().FirstOrDefault(d => d.TypeCode == AdditionalReferencedDocumentTypeCode.InvoiceDataSheet);
            Assert.IsNotNull(lineItemReferencedDoc);
            Assert.AreEqual("abc", lineItemReferencedDoc.ID);
            Assert.AreEqual(AdditionalReferencedDocumentTypeCode.InvoiceDataSheet, lineItemReferencedDoc.TypeCode);
            Assert.AreEqual(timestamp, lineItemReferencedDoc.IssueDateTime);
            Assert.AreEqual(ReferenceTypeCodes.PP, lineItemReferencedDoc.ReferenceTypeCode);


            var productCharacteristics = loadedLineItem.ApplicableProductCharacteristics.FirstOrDefault();
            Assert.IsNotNull(productCharacteristics);
            Assert.AreEqual("Product characteristics", productCharacteristics.Description);
            Assert.AreEqual("Product value", productCharacteristics.Value);

            Assert.AreEqual(timestamp, loadedLineItem.ActualDeliveryDate);
            Assert.AreEqual(timestamp, loadedLineItem.BillingPeriodStart);
            Assert.AreEqual(timestamp.AddDays(10), loadedLineItem.BillingPeriodEnd);

            var accountingAccount = loadedLineItem.ReceivableSpecifiedTradeAccountingAccounts.FirstOrDefault();
            Assert.IsNotNull(accountingAccount);
            Assert.AreEqual("987654", accountingAccount.TradeAccountID);
            Assert.IsNull(accountingAccount.TradeAccountTypeCode);


            var lineItemTradeAllowanceCharge = loadedLineItem.GetTradeAllowanceCharges().FirstOrDefault(i => i.Reason == "Reason: UnitTest");
            Assert.IsNotNull(lineItemTradeAllowanceCharge);
            Assert.IsInstanceOfType<TradeAllowance>(lineItemTradeAllowanceCharge);
            Assert.IsFalse(lineItemTradeAllowanceCharge.ChargeIndicator);
            Assert.AreEqual(10m, lineItemTradeAllowanceCharge.BasisAmount);
            Assert.AreEqual(50m, lineItemTradeAllowanceCharge.ActualAmount);
            Assert.AreEqual("Reason: UnitTest", lineItemTradeAllowanceCharge.Reason);
        }

        /// <summary>
        /// This test ensure that BIC won't be written if empty
        /// </summary>
        [TestMethod]
        public void TestFinancialInstitutionBICEmpty()
        {
            DateTime issueDateTime = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            //PayeeSpecifiedCreditorFinancialInstitution
            desc.CreditorBankAccounts[0].BIC = String.Empty;
            //PayerSpecifiedDebtorFinancialInstitution
            desc.AddDebitorFinancialAccount("DE02120300000000202051", String.Empty);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Comfort);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            XmlDocument doc = new XmlDocument();
            doc.Load(ms);
            XmlNamespaceManager nsmgr = new XmlNamespaceManager(doc.DocumentElement.OwnerDocument.NameTable);
            nsmgr.AddNamespace("qdt", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");
            nsmgr.AddNamespace("a", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");
            nsmgr.AddNamespace("rsm", "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100");
            nsmgr.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            nsmgr.AddNamespace("udt", "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100");

            // no financial instituation shall be present if we didn't specify any BIC
            XmlNodeList creditorFinancialInstitutions = doc.SelectNodes("//ram:ApplicableHeaderTradeSettlement/ram:SpecifiedTradeSettlementPaymentMeans/ram:PayeeSpecifiedCreditorFinancialInstitution", nsmgr);
            XmlNodeList debitorFinancialInstitutions = doc.SelectNodes("//ram:ApplicableHeaderTradeSettlement/ram:SpecifiedTradeSettlementPaymentMeans/ram:PayerSpecifiedDebtorFinancialInstitution", nsmgr);

            Assert.AreEqual(creditorFinancialInstitutions.Count, 0);
            Assert.AreEqual(debitorFinancialInstitutions.Count, 0);
        } // !TestFinancialInstitutionBICEmpty()


        /// <summary>
        /// This test ensure that no BIC is created for the debitor account even if it specified
        /// </summary>
        [TestMethod]
        public void TestNoBICIDForDebitorFinancialInstitution()
        {
            DateTime issueDateTime = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            //PayerSpecifiedDebtorFinancialInstitution
            desc.AddDebitorFinancialAccount("DE02120300000000202051", "MYBIC");

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Comfort);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            XmlDocument doc = new XmlDocument();
            doc.Load(ms);
            XmlNamespaceManager nsmgr = new XmlNamespaceManager(doc.DocumentElement.OwnerDocument.NameTable);
            nsmgr.AddNamespace("qdt", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");
            nsmgr.AddNamespace("a", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");
            nsmgr.AddNamespace("rsm", "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100");
            nsmgr.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            nsmgr.AddNamespace("udt", "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100");

            // no financial instituation shall be present for the debitor
            XmlNodeList debitorFinancialInstitutions = doc.SelectNodes("//ram:ApplicableHeaderTradeSettlement/ram:SpecifiedTradeSettlementPaymentMeans/ram:PayeeSpecifiedDebtorFinancialInstitution", nsmgr);
            Assert.AreEqual(debitorFinancialInstitutions.Count, 0);
        } // !TestNoBICIDForDebitorFinancialInstitution()


        /// <summary>
        /// This test ensure that BIC won't be written if empty
        /// </summary>
        [TestMethod]
        public void TestAltteilSteuer()
        {
            InvoiceDescriptor desc = InvoiceDescriptor.CreateInvoice("112233", new DateTime(2021, 04, 23), CurrencyCodes.EUR);
            desc.Notes.Clear();
            desc.Notes.Add(new Note("Rechnung enthält 100 EUR (Umsatz)Steuer auf Altteile gem. Abschn. 10.5 Abs. 3 UStAE", SubjectCodes.ADU));

            desc.TradeLineItems.Clear();
            desc.AddTradeLineItem(name: "Neumotor",
                                  unitCode: QuantityCodes.H87,
                                  unitQuantity: 1,
                                  billedQuantity: 1,
                                  netUnitPrice: 1000,
                                  taxType: TaxTypes.VAT,
                                  categoryCode: TaxCategoryCodes.S,
                                  taxPercent: 19);

            desc.AddTradeLineItem(name: "Bemessungsgrundlage und Umsatzsteuer auf Altteil",
                                  unitCode: QuantityCodes.C62,
                                  unitQuantity: 1,
                                  billedQuantity: 1,
                                  netUnitPrice: 100,
                                  taxType: TaxTypes.VAT,
                                  categoryCode: TaxCategoryCodes.S,
                                  taxPercent: 19);

            desc.AddTradeLineItem(name: "Korrektur/Stornierung Bemessungsgrundlage der Umsatzsteuer auf Altteil",
                                  unitCode: QuantityCodes.C62,
                                  unitQuantity: 1,
                                  billedQuantity: -1,
                                  netUnitPrice: 100,
                                  taxType: TaxTypes.VAT,
                                  categoryCode: TaxCategoryCodes.Z,
                                  taxPercent: 0);

            desc.AddApplicableTradeTax(basisAmount: 1000m,
                                       percent: 19m,
                                       1000m / 100m * 19m,
                                       TaxTypes.VAT,
                                       TaxCategoryCodes.S);

            desc.SetTotals(lineTotalAmount: 1500m,
                     taxBasisAmount: 1500m,
                     taxTotalAmount: 304m,
                     grandTotalAmount: 1804m,
                     duePayableAmount: 1804m
                    );

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.AreEqual(loadedInvoice.Invoicee, null);
            Assert.AreEqual(loadedInvoice.GetNotes().First().SubjectCode, SubjectCodes.ADU);
            Assert.IsNull(loadedInvoice.GetNotes().First().ContentCode);
        } // !TestAltteilSteuer()

        [TestMethod]
        public void TestBasisQuantityStandard()
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();

            desc.TradeLineItems.Clear();
            desc.AddTradeLineItem(name: "Joghurt Banane",
                                  unitCode: QuantityCodes.H87,
                                  sellerAssignedID: "ARNR2",
                                  id: new GlobalID(GlobalIDSchemeIdentifiers.EAN, "4000050986428"),
                                  grossUnitPrice: 5.5m,
                                  netUnitPrice: 5.5m,
                                  billedQuantity: 50,
                                  taxType: TaxTypes.VAT,
                                  categoryCode: TaxCategoryCodes.S,
                                  taxPercent: 7
                                  );
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
            ms.Seek(0, SeekOrigin.Begin);

            XmlDocument doc = new XmlDocument();
            doc.Load(ms);
            XmlNamespaceManager nsmgr = new XmlNamespaceManager(doc.DocumentElement.OwnerDocument.NameTable);
            nsmgr.AddNamespace("qdt", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");
            nsmgr.AddNamespace("a", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");
            nsmgr.AddNamespace("rsm", "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100");
            nsmgr.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            nsmgr.AddNamespace("udt", "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100");

            XmlNode node = doc.SelectSingleNode("//ram:SpecifiedTradeSettlementLineMonetarySummation//ram:LineTotalAmount", nsmgr);
            Assert.AreEqual("275.00", node.InnerText);
        } // !TestBasisQuantityStandard()


        [TestMethod]
        public void TestBasisQuantityMultiple()
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();

            desc.TradeLineItems.Clear();
            TradeLineItem tli = desc.AddTradeLineItem(name: "Joghurt Banane",
                                                      unitCode: QuantityCodes.H87,
                                                      sellerAssignedID: "ARNR2",
                                                      id: new GlobalID(GlobalIDSchemeIdentifiers.EAN, "4000050986428"),
                                                      grossUnitPrice: 5.5m,
                                                      netUnitPrice: 5.5m,
                                                      billedQuantity: 50,
                                                      taxType: TaxTypes.VAT,
                                                      categoryCode: TaxCategoryCodes.S,
                                                      taxPercent: 7,
                                                      unitQuantity: 10
                                                      );
            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
            ms.Seek(0, SeekOrigin.Begin);

            XmlDocument doc = new XmlDocument();
            doc.Load(ms);
            XmlNamespaceManager nsmgr = new XmlNamespaceManager(doc.DocumentElement.OwnerDocument.NameTable);
            nsmgr.AddNamespace("qdt", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");
            nsmgr.AddNamespace("a", "urn:un:unece:uncefact:data:standard:QualifiedDataType:100");
            nsmgr.AddNamespace("rsm", "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100");
            nsmgr.AddNamespace("ram", "urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100");
            nsmgr.AddNamespace("udt", "urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100");

            XmlNode node = doc.SelectSingleNode("//ram:SpecifiedTradeSettlementLineMonetarySummation//ram:LineTotalAmount", nsmgr);
            Assert.AreEqual("27.50", node.InnerText);
        } // !TestBasisQuantityMultiple()


        [TestMethod]
        public void TestTradeAllowanceChargeWithoutExplicitPercentage()
        {
            InvoiceDescriptor invoice = _InvoiceProvider.CreateInvoice();

            // fake values, does not matter for our test case
            invoice.AddTradeCharge(100, CurrencyCodes.EUR, 10, String.Empty, TaxTypes.VAT, TaxCategoryCodes.S, 19, ChargeReasonCodes.Packing);

            MemoryStream ms = new MemoryStream();
            invoice.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            IList<TradeAllowance> allowances = loadedInvoice.GetTradeAllowances();
            IList<TradeCharge> charges = loadedInvoice.GetTradeCharges();

            Assert.AreEqual(allowances.Count, 0);
            Assert.AreEqual(charges.Count, 1);
            Assert.AreEqual(charges[0].BasisAmount, 100m);
            Assert.AreEqual(charges[0].Amount, 10m);
            Assert.AreEqual(charges[0].ChargePercentage, null);
        } // !TestTradeAllowanceChargeWithoutExplicitPercentage()


        [TestMethod]
        public void TestTradeAllowanceChargeWithExplicitPercentage()
        {
            InvoiceDescriptor invoice = _InvoiceProvider.CreateInvoice();

            // fake values, does not matter for our test case
            invoice.AddTradeCharge(100, CurrencyCodes.EUR, 10, 12, String.Empty, TaxTypes.VAT, TaxCategoryCodes.S, 19, ChargeReasonCodes.Packing);

            MemoryStream ms = new MemoryStream();
            invoice.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Position = 0;
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            IList<TradeAllowance> allowances = loadedInvoice.GetTradeAllowances();
            IList<TradeCharge> charges = loadedInvoice.GetTradeCharges();

            Assert.AreEqual(allowances.Count, 0);
            Assert.AreEqual(charges.Count, 1);
            Assert.AreEqual(charges[0].BasisAmount, 100m);
            Assert.AreEqual(charges[0].Amount, 10m);
            Assert.AreEqual(charges[0].ChargePercentage, 12);
        } // !TestTradeAllowanceChargeWithExplicitPercentage()


        [TestMethod]
        [DataRow(Profile.Basic)]
        [DataRow(Profile.BasicWL)]
        [DataRow(Profile.Comfort)]
        [DataRow(Profile.Extended)]
        [DataRow(Profile.XRechnung)]
        public void TestWriteAndReadDespatchAdviceDocumentReferenceAllProfilesButMinimum(Profile profile)
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            string despatchAdviceNo = "421567982";
            DateTime despatchAdviceDate = new DateTime(2024, 5, 14);
            desc.SetDespatchAdviceReferencedDocument(despatchAdviceNo, despatchAdviceDate);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, profile);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNotNull(loadedInvoice.DespatchAdviceReferencedDocument);

            if (profile == Profile.Extended)
            {
                Assert.IsNotNull(loadedInvoice.DespatchAdviceReferencedDocument.IssueDateTime);
            }
            else
            {
                Assert.IsNull(loadedInvoice.DespatchAdviceReferencedDocument.IssueDateTime);
            }
        } //!TestWriteAndReadDespatchAdviceDocumentReferenceAllProfilesButMinimum()


        [TestMethod]
        public void TestWriteAndReadDespatchAdviceDocumentReferenceMinimum()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            string despatchAdviceNo = "421567982";
            DateTime despatchAdviceDate = new DateTime(2024, 5, 14);
            desc.SetDespatchAdviceReferencedDocument(despatchAdviceNo, despatchAdviceDate);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Minimum);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.IsNull(loadedInvoice.DespatchAdviceReferencedDocument);
        } //!TestWriteAndReadDespatchAdviceDocumentReferenceAllProfilesButMinimum()


        [TestMethod]
        public void TestWriteAndReadDespatchAdviceDocumentReferenceExtended()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            string despatchAdviceNo = "421567982";
            DateTime despatchAdviceDate = new DateTime(2024, 5, 14);
            desc.SetDespatchAdviceReferencedDocument(despatchAdviceNo, despatchAdviceDate);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(despatchAdviceNo, loadedInvoice.DespatchAdviceReferencedDocument.ID);
            Assert.AreEqual(despatchAdviceDate, loadedInvoice.DespatchAdviceReferencedDocument.IssueDateTime);
        } //!TestWriteAndReadDespatchAdviceDocumentReferenceExtended()


        [TestMethod]
        [DataRow(Profile.Basic)]
        [DataRow(Profile.Comfort)]
        [DataRow(Profile.Extended)]
        [DataRow(Profile.XRechnung)]
        public void TestSpecifiedTradeAllowanceCharge(Profile profile)
        {
            InvoiceDescriptor invoice = _InvoiceProvider.CreateInvoice();

            invoice.TradeLineItems[0].AddSpecifiedTradeAllowance(CurrencyCodes.EUR, 198m, 19.8m, 10m, "Discount 10%");

            MemoryStream ms = new MemoryStream();
            invoice.Save(ms, ZUGFeRDVersion.Version23, profile);
            ms.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            TradeAllowance allowance = loadedInvoice.TradeLineItems[0].GetSpecifiedTradeAllowances().First();

            Assert.AreEqual(allowance.ChargeIndicator, false);//false = discount
            //CurrencyCodes are not written bei InvoiceDescriptor22Writer
            //Assert.AreEqual(allowanceCharge.Currency, CurrencyCodes.EUR);
            if (profile != Profile.Basic)
            {
                Assert.AreEqual(allowance.BasisAmount, 198m);
                Assert.AreEqual(allowance.ChargePercentage, 10m);
            }
            Assert.AreEqual(allowance.ActualAmount, 19.8m);
            Assert.AreEqual(allowance.Reason, "Discount 10%");
        } // !SpecifiedTradeAllowanceCharge()


        [TestMethod]
        public void TestTradeLineItemsNotWrittenInMinimum()
        {
            InvoiceDescriptor invoice = _InvoiceProvider.CreateInvoice();

            invoice.TradeLineItems[0].AddSpecifiedTradeAllowance(CurrencyCodes.EUR, 198m, 19.8m, 10m, "Discount 10%");

            MemoryStream ms = new MemoryStream();
            invoice.Save(ms, ZUGFeRDVersion.Version23, Profile.Minimum);
            ms.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            Assert.IsNotNull(loadedInvoice.TradeLineItems);
            Assert.IsEmpty(loadedInvoice.TradeLineItems);
        } // !TestSpecifiedTradeAllowanceChargeNotWrittenInMinimum()


        [TestMethod]
        public void TestSellerDescription()
        {
            InvoiceDescriptor invoice = _InvoiceProvider.CreateInvoice();

            string description = "Test description";

            invoice.SetSeller(name: "Lieferant GmbH",
                              postcode: "80333",
                              city: "München",
                              street: "Lieferantenstraße 20",
                              country: CountryCodes.DE,
                              id: String.Empty,
                              globalID: new GlobalID(GlobalIDSchemeIdentifiers.GLN, "4000001123452"),
                              legalOrganization: new LegalOrganization(GlobalIDSchemeIdentifiers.GLN, "4000001123452", "Lieferant GmbH"),
                              description: description
                              );

            MemoryStream ms = new MemoryStream();
            invoice.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(loadedInvoice.Seller.Description, description);
        } // !TestSellerDescription()


        [TestMethod]
        public void TestSellerContact()
        {
            InvoiceDescriptor invoice = _InvoiceProvider.CreateInvoice();

            string description = "Test description";

            invoice.SetSeller(name: "Lieferant GmbH",
                              postcode: "80333",
                              city: "München",
                              street: "Lieferantenstraße 20",
                              country: CountryCodes.DE,
                              id: String.Empty,
                              globalID: new GlobalID(GlobalIDSchemeIdentifiers.GLN, "4000001123452"),
                              legalOrganization: new LegalOrganization(GlobalIDSchemeIdentifiers.GLN, "4000001123452", "Lieferant GmbH"),
                              description: description
                              );

            string sellerContact = "1-123";
            string orgUnit = "2-123";
            string emailAddress = "3-123";
            string phoneNo = "4-123";
            string faxNo = "5-123";
            invoice.SetSellerContact(sellerContact, orgUnit, emailAddress, phoneNo, faxNo);

            MemoryStream ms = new MemoryStream();
            invoice.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Position = 0;

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(sellerContact, loadedInvoice.SellerContact.Name);
            Assert.AreEqual(orgUnit, loadedInvoice.SellerContact.OrgUnit);
            Assert.AreEqual(emailAddress, loadedInvoice.SellerContact.EmailAddress);
            Assert.AreEqual(phoneNo, loadedInvoice.SellerContact.PhoneNo);
            Assert.AreEqual(faxNo, loadedInvoice.SellerContact.FaxNo);

            Assert.AreEqual(loadedInvoice.Seller.Description, description);
        } // !TestSellerContact()

        [TestMethod]
        public void ShouldLoadCiiWithoutQdtNamespace()
        {
            string path = @"..\..\..\..\demodata\xRechnung\xRechnung CII - without qdt.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(desc.Profile, Profile.XRechnung);
            Assert.AreEqual(desc.Type, InvoiceType.Invoice);
            Assert.AreEqual(desc.InvoiceNo, "123456XX");
            Assert.AreEqual(desc.TradeLineItems.Count, 2);
            Assert.AreEqual(desc.LineTotalAmount, 314.86m);
        } // !ShouldLoadCIIWithoutQdtNamespace()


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

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);

            // string comparison
            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string content = reader.ReadToEnd();
            Assert.Contains("<ram:DesignatedProductClassification>", content);
            Assert.Contains("<ram:ClassCode listID=\"HS\" listVersionID=\"List Version ID Value\">Class Code</ram:ClassCode>", content);
            Assert.Contains("<ram:ClassName>Class Name</ram:ClassName>", content);

            // structure comparison
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(DesignatedProductClassificationClassCodes.HS, loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ListID);
            Assert.AreEqual("List Version ID Value", loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ListVersionID);
            Assert.AreEqual("Class Code", loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassCode);
            Assert.AreEqual("Class Name", loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassName);
        } // !TestDesignatedProductClassificationWithFullClassification()


        [TestMethod]
        [DataRow(DesignatedProductClassificationClassCodes.AS)]
        [DataRow(DesignatedProductClassificationClassCodes.IN)]
        [DataRow(DesignatedProductClassificationClassCodes.IS)]
        [DataRow(DesignatedProductClassificationClassCodes.TST)]
        [DataRow(DesignatedProductClassificationClassCodes.VX)]
        public void TestExpandedDesignatedProductClassificationCodes(DesignatedProductClassificationClassCodes classificationCode)
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.First().AddDesignatedProductClassification(classificationCode);

            using MemoryStream ms = new();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(classificationCode, loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ListID);
        } // !TestExpandedDesignatedProductClassificationCodes()


        [TestMethod]
        public void TestDesignatedProductClassificationWithEmptyVersionId()
        {
            // test with empty _Version id value
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.First().AddDesignatedProductClassification(
                DesignatedProductClassificationClassCodes.HS,
                null,
                "Class Code",
                "Class Name"
                );

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(DesignatedProductClassificationClassCodes.HS, desc.TradeLineItems.First().GetDesignatedProductClassifications().First().ListID);
            Assert.IsNull(desc.TradeLineItems.First().GetDesignatedProductClassifications().First().ListVersionID);
            Assert.AreEqual("Class Code", desc.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassCode);
            Assert.AreEqual("Class Name", desc.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassName);
        } // !TestDesignatedProductClassificationWithEmptyVersionId()



        [TestMethod]
        public void TestDesignatedProductClassificationWithEmptyListIdAndVersionId()
        {
            // test with empty _Version id value
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.First().AddDesignatedProductClassification(
                DesignatedProductClassificationClassCodes.HS,
                null,
                "Class Code"
                );

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            var x = loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First();


            Assert.AreEqual(DesignatedProductClassificationClassCodes.HS, loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ListID);
            Assert.AreEqual(String.Empty, loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ListVersionID);
            Assert.AreEqual("Class Code", loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassCode);
            Assert.AreEqual(String.Empty, loadedInvoice.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassName);
        } // !TestDesignatedProductClassificationWithEmptyListIdAndVersionId()


        [TestMethod]
        public void TestDesignatedProductClassificationWithoutAnyOptionalInformation()
        {
            // test with empty _Version id value
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.First().AddDesignatedProductClassification(DesignatedProductClassificationClassCodes.HS);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(DesignatedProductClassificationClassCodes.HS, desc.TradeLineItems.First().GetDesignatedProductClassifications().First().ListID);
            Assert.IsNull(desc.TradeLineItems.First().GetDesignatedProductClassifications().First().ListVersionID);
            Assert.IsNull(desc.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassCode);
            Assert.IsNull(desc.TradeLineItems.First().GetDesignatedProductClassifications().First().ClassName);
        } // !TestDesignatedProductClassificationWithoutAnyOptionalInformation()


        [TestMethod]
        public void TestPaymentTermsMultiCardinalityWithExtended()
        {
            // Arrange
            DateTime timestamp = DateTime.Now.Date;
            decimal baseAmount = 123m;
            decimal percentage = 3m;
            decimal actualAmount = 123m * 3m / 100m;
            var desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms("Zahlbar innerhalb 30 Tagen netto bis 04.04.2018", timestamp.AddDays(14));
            desc.AddTradePaymentTerms("3% Skonto innerhalb 10 Tagen bis 15.03.2018", new DateTime(2018, 3, 15), PaymentTermsType.Skonto, 10, percentage: percentage, baseAmount: baseAmount, actualAmount: actualAmount);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);

            // Act
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Assert
            // PaymentTerms
            var paymentTerms = loadedInvoice.GetTradePaymentTerms();
            Assert.IsNotNull(paymentTerms);
            Assert.HasCount(2, paymentTerms);
            var paymentTerm = loadedInvoice.GetTradePaymentTerms().FirstOrDefault(i => i.Description.StartsWith("Zahlbar"));
            Assert.IsNotNull(paymentTerm);
            Assert.AreEqual("Zahlbar innerhalb 30 Tagen netto bis 04.04.2018", paymentTerm.Description);
            Assert.AreEqual(timestamp.AddDays(14), paymentTerm.DueDate);

            paymentTerm = loadedInvoice.GetTradePaymentTerms().FirstOrDefault(i => i.PaymentTermsType == PaymentTermsType.Skonto);
            Assert.IsNotNull(paymentTerm);
            Assert.AreEqual("3% Skonto innerhalb 10 Tagen bis 15.03.2018", paymentTerm.Description);
            // Assert.AreEqual(10, firstPaymentTerm.DueDays);
            Assert.AreEqual(percentage, paymentTerm.Percentage);
            Assert.AreEqual(baseAmount, paymentTerm.BaseAmount);
            Assert.AreEqual(actualAmount, paymentTerm.ActualAmount);
        } // !TestPaymentTermsMultiCardinalityWithExtended()


        [TestMethod]
        public void TestPaymentTermsMultiCardinalityWithBasic()
        {
            // Arrange
            DateTime timestamp = DateTime.Now.Date;
            var desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms("Zahlbar innerhalb 30 Tagen netto bis 04.04.2018", new DateTime(2018, 4, 4));
            desc.AddTradePaymentTerms("3% Skonto innerhalb 10 Tagen bis 15.03.2018", new DateTime(2018, 3, 15), PaymentTermsType.Skonto, 10, 3m);
            desc.GetTradePaymentTerms().FirstOrDefault().DueDate = timestamp.AddDays(14);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Basic);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);

            // Act
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Assert
            // PaymentTerms
            var paymentTerms = loadedInvoice.GetTradePaymentTerms();
            Assert.IsNotNull(paymentTerms);
            // BT-20 is 0..1 in Basic: both terms are joined into one element, the first due date wins
            Assert.HasCount(1, paymentTerms);
            var paymentTerm = paymentTerms[0];
            Assert.IsNull(paymentTerm.PaymentTermsType);
            Assert.AreEqual("Zahlbar innerhalb 30 Tagen netto bis 04.04.2018\n3% Skonto innerhalb 10 Tagen bis 15.03.2018", paymentTerm.Description);
            Assert.AreEqual(timestamp.AddDays(14), paymentTerm.DueDate);
            Assert.IsNull(paymentTerm.Percentage);
        } // !TestPaymentTermsMultiCardinalityWithBasic()


        [TestMethod]
        public void TestPaymentTermsMultiCardinalityWithMinimum()
        {
            // Arrange
            DateTime timestamp = DateTime.Now.Date;
            var desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms("Zahlbar innerhalb 30 Tagen netto bis 04.04.2018", new DateTime(2018, 4, 4));
            desc.AddTradePaymentTerms("3% Skonto innerhalb 10 Tagen bis 15.03.2018", new DateTime(2018, 3, 15), PaymentTermsType.Skonto, 10, 3m);
            desc.GetTradePaymentTerms().FirstOrDefault().DueDate = timestamp.AddDays(14);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Minimum);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);

            // Act
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Assert
            // PaymentTerms
            var paymentTerms = loadedInvoice.GetTradePaymentTerms();
            Assert.IsNotNull(paymentTerms);
            Assert.IsEmpty(paymentTerms);
        } // !TestPaymentTermsMultiCardinalityWithMinimum()


        [TestMethod]
        public void TestPaymentTermsSingleCardinality()
        {
            // Arrange
            DateTime timestamp = DateTime.Now.Date;
            var desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms("Zahlbar innerhalb 30 Tagen netto bis 04.04.2018", new DateTime(2018, 4, 4));
            desc.GetTradePaymentTerms().First().DueDate = timestamp.AddDays(14);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Comfort);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);

            // Act
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Assert
            // PaymentTerms
            var paymentTerms = loadedInvoice.GetTradePaymentTerms();
            Assert.IsNotNull(paymentTerms);
            Assert.HasCount(1, paymentTerms);
            var paymentTerm = loadedInvoice.GetTradePaymentTerms().FirstOrDefault();
            Assert.IsNotNull(paymentTerm);
            Assert.AreEqual($"Zahlbar innerhalb 30 Tagen netto bis 04.04.2018", paymentTerm.Description);
            Assert.AreEqual(timestamp.AddDays(14), paymentTerm.DueDate);
        } // !TestPaymentTermsSingleCardinality()


        /*
         * This test ensures that a structured payment term following the XRechnung format 
         * ends with a line break character as required by the specification.
         */
        [TestMethod]
        public void TestPaymentTermsXRechnungStructuredEndsWithLineBreak()
        {
            DateTime timestamp = DateTime.Now.Date;
            var desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms(String.Empty, null, PaymentTermsType.Skonto, 14, 2.25m);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);


            // Act
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Assert
            // PaymentTerms
            var paymentTerms = loadedInvoice.GetTradePaymentTerms();
            Assert.IsNotNull(paymentTerms);
            Assert.HasCount(1, paymentTerms);
            var firstPaymentTerm = loadedInvoice.GetTradePaymentTerms().FirstOrDefault();
            Assert.IsNotNull(firstPaymentTerm);

            // #SKONTO# lines are now parsed structurally
            Assert.AreEqual(PaymentTermsType.Skonto, firstPaymentTerm.PaymentTermsType);
            Assert.AreEqual(14, firstPaymentTerm.DueDays);
            Assert.AreEqual(2.25m, firstPaymentTerm.Percentage);
        }


        [TestMethod]
        public void TestPaymentTermsSingleCardinalityXRechnungStructured()
        {
            var description = "14 Tage 2,25%";
            DateTime timestamp = DateTime.Now.Date;
            var desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms(description, null, PaymentTermsType.Skonto, 14, 2.25m);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);

            // Act
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Assert
            // PaymentTerms
            var paymentTerms = loadedInvoice.GetTradePaymentTerms();
            Assert.IsNotNull(paymentTerms);
            Assert.HasCount(1, paymentTerms);

            // #SKONTO# lines are now parsed structurally
            var firstPaymentTerm = loadedInvoice.GetTradePaymentTerms().FirstOrDefault();
            Assert.IsNotNull(firstPaymentTerm);

            Assert.AreEqual(description, firstPaymentTerm.Description);
            Assert.AreEqual(PaymentTermsType.Skonto, firstPaymentTerm.PaymentTermsType);
            Assert.AreEqual(14, firstPaymentTerm.DueDays);
            Assert.AreEqual(2.25m, firstPaymentTerm.Percentage);
        }


        /**
        According to the XRechnung specification, only a single instance of 
        SpecifiedTradePaymentTerms is allowed per invoice, even if multiple 
        payment conditions (e.g., multiple discount options) are provided.
        All payment terms, including discount conditions, must be encoded 
        as structured unstructured text within the Description element.
        **/
        [TestMethod]
        public void TestPaymentTermsMultiCardinalityXRechnungStructuredOnlyOneSpecifiedTradePaymentTermsPresent()
        {
            DateTime timestamp = DateTime.Now.Date;
            var desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms(String.Empty, null, PaymentTermsType.Skonto, 14, 2.25m);
            desc.GetTradePaymentTerms().First().DueDate = timestamp.AddDays(14);
            desc.AddTradePaymentTerms("Description2", null, PaymentTermsType.Skonto, 28, 1m);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);

            // Act
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Assert
            // PaymentTerms
            // #SKONTO# lines are now parsed structurally into separate PaymentTerms
            var paymentTerms = loadedInvoice.GetTradePaymentTerms();
            Assert.IsNotNull(paymentTerms);
            Assert.HasCount(2, paymentTerms);

            Assert.AreEqual(PaymentTermsType.Skonto, paymentTerms[0].PaymentTermsType);
            Assert.AreEqual(14, paymentTerms[0].DueDays);
            Assert.AreEqual(2.25m, paymentTerms[0].Percentage);

            Assert.AreEqual(PaymentTermsType.Skonto, paymentTerms[1].PaymentTermsType);
            Assert.AreEqual(28, paymentTerms[1].DueDays);
            Assert.AreEqual(1m, paymentTerms[1].Percentage);
        }

        /**
        This test checks that multiple payment terms are correctly represented in the XRechnung format.
        XRechnung only allows one SpecifiedTradePaymentTerms element per invoice.
        If there are multiple payment conditions (e.g. different discount options),
        they must be included as separate lines in the Description field using the defined structure.
        This test ensures that the payment terms are properly combined into a single element
        and follow the required line-based syntax.
        **/
        [TestMethod]
        public void TestPaymentTermsMultiCardinalityXRechnungStructured()
        {
            DateTime timestamp = DateTime.Now.Date;

            var desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms(String.Empty, null, PaymentTermsType.Skonto, 14, 2.25m);
            desc.GetTradePaymentTerms().First().DueDate = timestamp.AddDays(14);
            desc.AddTradePaymentTerms("Description2", null, PaymentTermsType.Skonto, 28, 1m);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            Assert.AreEqual(InvoiceDescriptor.GetVersion(ms), ZUGFeRDVersion.Version23);

            // Act
            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            // Assert
            // #SKONTO# lines are now parsed structurally into separate PaymentTerms
            // Writer produces: "#SKONTO#TAGE=14#PROZENT=2.25#\nDescription2\n#SKONTO#TAGE=28#PROZENT=1.00#\n"
            // All freetext lines are assigned to the first term's description
            var paymentTerms = loadedInvoice.GetTradePaymentTerms();
            Assert.IsNotNull(paymentTerms);
            Assert.HasCount(2, paymentTerms);

            Assert.AreEqual(PaymentTermsType.Skonto, paymentTerms[0].PaymentTermsType);
            Assert.AreEqual(14, paymentTerms[0].DueDays);
            Assert.AreEqual(2.25m, paymentTerms[0].Percentage);
            Assert.AreEqual(timestamp.AddDays(14), paymentTerms[0].DueDate);
            Assert.AreEqual("Description2", paymentTerms[0].Description); // freetext goes to first term

            Assert.AreEqual(PaymentTermsType.Skonto, paymentTerms[1].PaymentTermsType);
            Assert.AreEqual(28, paymentTerms[1].DueDays);
            Assert.AreEqual(1m, paymentTerms[1].Percentage);

        } // !TestPaymentTermsMultiCardinalityXRechnungStructured()


        /**
        Tests that the XML serialization of an invoice correctly handles indentation around the <ram:Description> element.
        Specifically verifies that <ram:Description> appears correctly indented, is followed by a newline,
        and that the content inside is properly indented relative to its opening tag.
        **/
        [TestMethod]
        public void TestSingleXRechnungStructuredManually()
        {
            var desc = _InvoiceProvider.CreateInvoice();

            desc.ClearTradePaymentTerms();
            desc.AddTradePaymentTerms(String.Empty, null, PaymentTermsType.Skonto, 14, 2.25m);

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.CII);
            // desc.Save("e:\\output.xml", ZUGFeRDVersion.Version23, Profile.XRechnung);

            var lines = new StreamReader(ms).ReadToEnd().Split(new[] { "\n" }, StringSplitOptions.None).ToList();

            bool insidePaymentTerms = false;
            bool insideDescription = false;
            int noteIndentation = -1;

            foreach (var line in lines)
            {
                // Trim the line to remove leading/trailing whitespace
                var trimmedLine = line.Trim();

                if (trimmedLine.StartsWith("<ram:SpecifiedTradePaymentTerms>", StringComparison.OrdinalIgnoreCase))
                {
                    insidePaymentTerms = true;
                    continue;
                }
                else if (!insidePaymentTerms)
                {
                    continue;
                }

                // Check if we found the opening <ram:Description>
                if (!insideDescription && trimmedLine.StartsWith("<ram:Description>", StringComparison.OrdinalIgnoreCase))
                {
                    insideDescription = true;
                    noteIndentation = line.TakeWhile(char.IsWhiteSpace).Count();
                    Assert.IsGreaterThanOrEqualTo(0, noteIndentation, "Indentation for <ram:Description> should be non-negative.");
                    Assert.AreEqual("<ram:Description>#SKONTO#TAGE=14#PROZENT=2.25#", trimmedLine);

                    continue;
                }

                if (insideDescription && trimmedLine.Contains("</ram:Description"))
                {
                    insideDescription = false;
                }
            }

            // Assert that we entered and exited the <ram:Description> block
            Assert.IsFalse(insideDescription, "We should have exited the <ram:Description> block.");
        } // !TestSingleXRechnungStructuredManually()



        [TestMethod]
        public void TestOfficialXRechnungFileForPaymentTerms()
        {
            string path = @"..\..\..\..\documentation\xRechnung\XRechnung 3.0.1\xrechnung-3.0.1-schematron-2.0.1\generated\cii-br-de-18-freespace-test-869-identity.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            // #SKONTO# lines are now parsed structurally: 3 PaymentTerms, description contains only freetext lines
            Assert.HasCount(3, desc.PaymentTerms);

            // first term gets the freetext description and DueDate
            Assert.AreEqual("testentry\r\ntestentry\r\ntestentry", desc.PaymentTerms[0].Description);
            Assert.AreEqual(PaymentTermsType.Skonto, desc.PaymentTerms[0].PaymentTermsType);
            Assert.AreEqual(7, desc.PaymentTerms[0].DueDays);
            Assert.AreEqual(2.00m, desc.PaymentTerms[0].Percentage);
            Assert.IsNull(desc.PaymentTerms[0].BaseAmount);

            Assert.AreEqual(PaymentTermsType.Skonto, desc.PaymentTerms[1].PaymentTermsType);
            Assert.AreEqual(14, desc.PaymentTerms[1].DueDays);
            Assert.AreEqual(1.00m, desc.PaymentTerms[1].Percentage);
            Assert.IsNull(desc.PaymentTerms[1].BaseAmount);

            Assert.AreEqual(PaymentTermsType.Skonto, desc.PaymentTerms[2].PaymentTermsType);
            Assert.AreEqual(30, desc.PaymentTerms[2].DueDays);
            Assert.AreEqual(0.00m, desc.PaymentTerms[2].Percentage);
            Assert.IsNull(desc.PaymentTerms[2].BaseAmount);
        } // !TestOfficialXRechnungFileForPaymentTerms()


        [TestMethod]
        public void TestBuyerOrderReferenceLineId()
        {
            string path = @"..\..\..\..\demodata\zugferd22\zugferd_2p2_EXTENDED_Fremdwaehrung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.GetTradeLineItems().First().BuyerOrderReferencedDocument.LineID, "1");
            Assert.AreEqual(desc.GetTradeLineItems().First().BuyerOrderReferencedDocument.ID, "ORDER84359");
        }

        [TestMethod]
        public void TestSellerOrderReferenceLineId()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            desc.TradeLineItems[0].SellerOrderReferencedDocument = new SellerOrderReferencedDocument { ID = "ORDER84359", IssueDateTime = new DateTime(2024, 6, 1) };

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            List<TradeLineItem> items = loadedInvoice.GetTradeLineItems();

            Assert.AreEqual(items[0].SellerOrderReferencedDocument.IssueDateTime, new DateTime(2024, 6, 1));
            Assert.AreEqual(items[0].SellerOrderReferencedDocument.ID, "ORDER84359");
        }

        [TestMethod]
        public void TestRequiredDirectDebitFieldsShouldExist()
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
                198.00m / 100m * 19m,
                TaxTypes.VAT,
                TaxCategoryCodes.S);

            using (var stream = new MemoryStream())
            {
                d.Save(stream, ZUGFeRDVersion.Version23, Profile.XRechnung);
                stream.Seek(0, SeekOrigin.Begin);

                // test the raw xml file
                string content = Encoding.UTF8.GetString(stream.ToArray());

                Assert.Contains($"<ram:CreditorReferenceID>DE98ZZZ09999999999</ram:CreditorReferenceID>", content);
                Assert.Contains($"<ram:DirectDebitMandateID>REF A-123</ram:DirectDebitMandateID>", content);
            }
        } // !TestRequiredDirectDebitFieldsShouldExist()

        [TestMethod]
        public void TestInNonDebitInvoiceTheDirectDebitFieldsShouldNotExist()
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
            d.SetPaymentMeans(PaymentMeansTypeCodes.SEPACreditTransfer,
                "Information of Payment Means",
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
                d.Save(stream, ZUGFeRDVersion.Version23, Profile.XRechnung);
                stream.Seek(0, SeekOrigin.Begin);

                // test the raw xml file
                string content = Encoding.UTF8.GetString(stream.ToArray());

                Assert.DoesNotContain($"<ram:CreditorReferenceID>DE98ZZZ09999999999</ram:CreditorReferenceID>", content);
                Assert.DoesNotContain($"<ram:DirectDebitMandateID>REF A-123</ram:DirectDebitMandateID>", content);
            }
        } // !TestInNonDebitInvoiceTheDirectDebitFieldsShouldNotExist()


        [TestMethod]
        public void TestSpecifiedTradePaymentTermsDueDate()
        {
            string path = @"..\..\..\..\documentation\zugferd23en\Examples\2. BASIC\BASIC_Einfach\factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);
            Assert.IsTrue(desc.GetTradePaymentTerms().First().DueDate.HasValue);
            Assert.AreEqual(new DateTime(2024, 12, 15), desc.GetTradePaymentTerms().First().DueDate.Value);
        } // !TestSpecifiedTradePaymentTermsDueDate()


        [TestMethod]
        public void TestSpecifiedTradePaymentTermsDescription()
        {
            string path = @"..\..\..\..\documentation\zugferd23en\Examples\4. EXTENDED\EXTENDED_Warenrechnung\factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);
            Assert.IsNotNull(desc.GetTradePaymentTerms().First().Description);
            Assert.AreEqual("Bei Zahlung innerhalb 14 Tagen gewähren wir 2,0% Skonto.", desc.GetTradePaymentTerms().First().Description);
        } // !TestSpecifiedTradePaymentTermsDescription()


        [TestMethod]
        public void TestSpecifiedTradePaymentTermsCalculationPercent()
        {
            string path = @"..\..\..\..\documentation\zugferd23en\Examples\4. EXTENDED\EXTENDED_Warenrechnung\factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);
            Assert.IsNotNull(desc.GetTradePaymentTerms().First().Percentage);
            Assert.AreEqual(2m, desc.GetTradePaymentTerms().First().Percentage);
        } // !TestSpecifiedTradePaymentTermsCalculationPercent()


        /// <summary>
        /// Extended discount and penalty terms start with BasisDateTime and BasisPeriodMeasure
        /// (https://github.com/zeug-it/zugferd-dotnet/issues/135).
        /// </summary>
        [TestMethod]
        public void TestExtendedPaymentTermsBasisDateAndPeriod()
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            desc.GetTradePaymentTerms().Clear();
            desc.AddTradePaymentTerms("Skonto", paymentTermsType: PaymentTermsType.Skonto, dueDays: 10, percentage: 2m, maturityDate: new DateTime(2018, 3, 20));
            desc.AddTradePaymentTerms("Verzug", paymentTermsType: PaymentTermsType.Verzug, dueDays: 30, percentage: 5m, maturityDate: new DateTime(2018, 4, 5));

            using MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            XmlDocument doc = new XmlDocument();
            doc.LoadXml(Encoding.UTF8.GetString(ms.ToArray()));

            foreach ((string terms, string date, string days) in new[] { ("ApplicableTradePaymentDiscountTerms", "20180320", "10"), ("ApplicableTradePaymentPenaltyTerms", "20180405", "30") })
            {
                XmlNode node = doc.SelectSingleNode($"//*[local-name()='{terms}']")!;
                XmlElement basisDate = (XmlElement)node.ChildNodes[0]!;
                XmlElement period = (XmlElement)node.ChildNodes[1]!;
                Assert.AreEqual("BasisDateTime", basisDate.LocalName, terms);
                Assert.AreEqual(date, basisDate.InnerText, terms);
                Assert.AreEqual("102", ((XmlElement)basisDate.FirstChild!).GetAttribute("format"), terms);
                Assert.AreEqual("BasisPeriodMeasure", period.LocalName, terms);
                Assert.AreEqual(days, period.InnerText, terms);
                Assert.AreEqual("DAY", period.GetAttribute("unitCode"), terms);
            }
        } // !TestExtendedPaymentTermsBasisDateAndPeriod()

        [TestMethod]
        public void TestTradeLineItemUnitChargeFreePackageQuantity()
        {
            string path = @"..\..\..\..\documentation\zugferd23en\Examples\4. EXTENDED\EXTENDED_Warenrechnung\factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);
            Assert.IsNull(desc.GetTradeLineItems().First().NetQuantity);
            Assert.IsNull(desc.GetTradeLineItems().First().ChargeFreeQuantity);
            Assert.IsNotNull(desc.GetTradeLineItems().First().PackageQuantity);
        } // !TestTradeLineItemUnitChargeFreePackageQuantity()

        [TestMethod]
        public void TestApplicableTradeDeliveryTermsExists()
        {
            string uuid = System.Guid.NewGuid().ToString();
            DateTime issueDateTime = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();
            desc.ApplicableTradeDeliveryTermsCode = TradeDeliveryTermCodes.CFR;

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(Profile.Extended, loadedInvoice.Profile);
            Assert.AreEqual(loadedInvoice.ApplicableTradeDeliveryTermsCode, TradeDeliveryTermCodes.CFR);
        } // !TestSellerOrderReferencedDocument()

        [TestMethod]
        public void TestApplicableTradeDeliveryTermsIsNull()
        {
            string uuid = System.Guid.NewGuid().ToString();
            DateTime issueDateTime = DateTime.Today;

            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            MemoryStream ms = new MemoryStream();
            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);

            ms.Seek(0, SeekOrigin.Begin);
            StreamReader reader = new StreamReader(ms);
            string text = reader.ReadToEnd();

            ms.Seek(0, SeekOrigin.Begin);
            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            Assert.AreEqual(Profile.Extended, loadedInvoice.Profile);
            Assert.IsNull(loadedInvoice.ApplicableTradeDeliveryTermsCode);
        } // !TestSellerOrderReferencedDocument()


        [TestMethod]
        public void TestInvoiceExemptions()
        {
            string path = @"..\..\..\..\documentation\zugferd23de\Beispiele\4. EXTENDED\EXTENDED_InnergemeinschLieferungMehrereBestellungen\factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            var tax = desc.GetApplicableTradeTaxes().First();

            Assert.AreEqual("Kein Ausweis der Umsatzsteuer bei innergemeinschaftlichen Lieferungen", tax.ExemptionReason);
            Assert.AreEqual(TaxCategoryCodes.K, tax.CategoryCode);
            Assert.AreEqual(TaxTypes.VAT, tax.TypeCode);
            Assert.AreEqual(0m, tax.Percent);
            Assert.IsNull(tax.ExemptionReasonCode);

            var tradeLineItems = desc.GetTradeLineItems();

            foreach (var tradeLineItem in tradeLineItems)
            {
                Assert.AreEqual("Kein Ausweis der Umsatzsteuer bei innergemeinschaftlichen Lieferungen", tradeLineItem.TaxExemptionReason);
                Assert.AreEqual(TaxCategoryCodes.K, tradeLineItem.TaxCategoryCode);
                Assert.AreEqual(TaxTypes.VAT, tradeLineItem.TaxType);
                Assert.AreEqual(0m, tradeLineItem.TaxPercent);
                Assert.IsNull(tradeLineItem.TaxExemptionReasonCode);
            }

            tax.ExemptionReason = "Steuerfreie innergemeinschaftlichen Lieferung";
            tax.ExemptionReasonCode = TaxExemptionReasonCodes.VATEX_EU_IC;

            desc.GetTradeLineItems().ForEach(x => x.TaxExemptionReason = "Steuerfreie innergemeinschaftlichen Lieferung");
            desc.GetTradeLineItems().ForEach(x => x.TaxExemptionReasonCode = TaxExemptionReasonCodes.VATEX_EU_IC);

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);

            var taxLoaded = loadedInvoice.GetApplicableTradeTaxes().First();

            Assert.AreEqual("Steuerfreie innergemeinschaftlichen Lieferung", taxLoaded.ExemptionReason);
            Assert.AreEqual(TaxCategoryCodes.K, taxLoaded.CategoryCode);
            Assert.AreEqual(TaxTypes.VAT, taxLoaded.TypeCode);
            Assert.AreEqual(0m, taxLoaded.Percent);
            Assert.AreEqual(TaxExemptionReasonCodes.VATEX_EU_IC, taxLoaded.ExemptionReasonCode);

            var tradeLineItemsLoaded = loadedInvoice.GetTradeLineItems();

            foreach (var tradeLineItem in tradeLineItems)
            {
                Assert.AreEqual("Steuerfreie innergemeinschaftlichen Lieferung", tradeLineItem.TaxExemptionReason);
                Assert.AreEqual(TaxCategoryCodes.K, tradeLineItem.TaxCategoryCode);
                Assert.AreEqual(TaxTypes.VAT, tradeLineItem.TaxType);
                Assert.AreEqual(0m, tradeLineItem.TaxPercent);
                Assert.AreEqual(TaxExemptionReasonCodes.VATEX_EU_IC, tradeLineItem.TaxExemptionReasonCode);
            }

        } // !TestInvoiceExemptions()


        [TestMethod]
        public void TestOriginTradeCountry()
        {
            InvoiceDescriptor desc = this._InvoiceProvider.CreateInvoice();

            desc.TradeLineItems[0].OriginTradeCountry = CountryCodes.DE;

            MemoryStream ms = new MemoryStream();

            desc.Save(ms, ZUGFeRDVersion.Version23, Profile.Extended);
            ms.Seek(0, SeekOrigin.Begin);

            InvoiceDescriptor loadedInvoice = InvoiceDescriptor.Load(ms);
            List<TradeLineItem> items = loadedInvoice.GetTradeLineItems();

            Assert.IsNotNull(items[0].OriginTradeCountry);
            Assert.AreEqual(items[0].OriginTradeCountry, CountryCodes.DE);
        } // !TestOriginTradeCountry()


        [TestMethod]
        public void TestLoadingCurrency()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Currency, CurrencyCodes.EUR);
            Assert.AreEqual(desc.TaxCurrency, null);
        } // !TestLoadingCurrency()


        [TestMethod]
        public void TestLoadingSellerCountry()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(desc.Seller.Country, CountryCodes.DE);
        } // !TestLoadingSellerCountry()


        [TestMethod]
        public void TestLoadingBuyerCountry()
        {
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            Stream s = File.Open(path, FileMode.Open);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(s);
            s.Close();

            Assert.AreEqual(CountryCodes.DE, desc.Buyer.Country);
        } // !TestLoadingSellerCountry()


        [TestMethod]
        public void TestLoadingInvoiceType()
        {
            // load standrd invoice
            string path = @"..\..\..\..\demodata\zugferd21\zugferd_2p1_EXTENDED_Warenrechnung-factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);
            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(desc.Type, InvoiceType.Invoice);

            // load correction
            path = @"..\..\..\..\documentation\zugferd23en\Examples\4. EXTENDED\EXTENDED_Rechnungskorrektur\factur-x.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);
            desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(desc.Type, InvoiceType.Correction);
        } // !TestLoadingInvoiceType()


        [TestMethod]
        public void TestNonRSMInvoice()
        {
            string path = @"..\..\..\..\demodata\xRechnung\non_rsm_zugferd-invoice.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(Profile.Extended, desc.Profile);
            Assert.AreEqual("47110818", desc.InvoiceNo);
            Assert.AreEqual(desc.InvoiceDate, new DateTime(2018, 10, 31));
        } // !TestNonRSMInvoice()


        [TestMethod]
        public void TestRSMInvoice()
        {
            string path = @"..\..\..\..\demodata\xRechnung\xRechnung CII.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor desc = InvoiceDescriptor.Load(path);

            Assert.AreEqual(Profile.XRechnung1, desc.Profile);
            Assert.AreEqual("0815-99-1-a", desc.InvoiceNo);
            Assert.AreEqual(desc.InvoiceDate, new DateTime(2020, 06, 21));
        } // !TestRSMInvoice()        

        [TestMethod]
        public void TestAccountingCost()
        {
            var d = new InvoiceDescriptor();
            d.Type = InvoiceType.Invoice;
            d.InvoiceNo = "471103";
            d.Currency = CurrencyCodes.EUR;
            d.InvoiceDate = new DateTime(2025, 11, 11);
            d.AddReceivableSpecifiedTradeAccountingAccount("BRE");

            using (var stream = new MemoryStream())
            {
                d.Save(stream, ZUGFeRDVersion.Version23, Profile.XRechnung, ZUGFeRDFormats.UBL);

                stream.Seek(0, SeekOrigin.Begin);

                var d2 = InvoiceDescriptor.Load(stream);
                Assert.IsTrue(d2.GetReceivableSpecifiedTradeAccountingAccounts().Any(account => account.TradeAccountID == "BRE"));
            }
        } // !TestAccountingCost()


        [TestMethod]
        public void TestAlternateNamespace()
        {
            string path = @"..\..\..\..\demodata\zugferd22\zugferd_23_namespace.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor invoice = InvoiceDescriptor.Load(path);

            // test random fields
            Assert.AreEqual(invoice.InvoiceDate, new DateTime(2025, 10, 24));
            Assert.AreEqual("0000000016", invoice.InvoiceNo);
        } // !TestAlternateNamespace()


        [TestMethod]
        public void TestLocalNamespace()
        {
            string path = @"..\..\..\..\demodata\zugferd22\zugferd_23_local_namespaces.xml";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor invoice = InvoiceDescriptor.Load(path);
            Assert.AreEqual(Profile.Extended, invoice.Profile);
        } // !TestLocalNamespace()


        [TestMethod]
        public void TestExtendedLineAccountsAndReferencesRoundTrip()
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            TradeLineItem line = desc.TradeLineItems[0];
            line.AddReceivableSpecifiedTradeAccountingAccount("A1");
            line.AddReceivableSpecifiedTradeAccountingAccount("A2");
            line.AddAdditionalReferencedDocument("REF-1", AdditionalReferencedDocumentTypeCode.ReferenceDocument, lineID: "7");

            using MemoryStream stream = new();
            desc.Save(stream, ZUGFeRDVersion.Version23, Profile.Extended);
            stream.Position = 0;
            TradeLineItem loaded = InvoiceDescriptor.Load(stream).TradeLineItems[0];

            CollectionAssert.AreEqual(new[] { "A1", "A2" }, loaded.ReceivableSpecifiedTradeAccountingAccounts.Select(a => a.TradeAccountID).ToArray());
            Assert.HasCount(1, loaded.AdditionalReferencedDocuments);
            Assert.AreEqual("REF-1", loaded.AdditionalReferencedDocuments[0].ID);
            Assert.AreEqual("7", loaded.AdditionalReferencedDocuments[0].LineID);
        } // !TestExtendedLineAccountsAndReferencesRoundTrip()


        [TestMethod]
        [DataRow(ZUGFeRDVersion.Version1)]
        [DataRow(ZUGFeRDVersion.Version20)]
        [DataRow(ZUGFeRDVersion.Version23)]
        public void TestGrossPriceAllowanceReasonCodeIsRead(ZUGFeRDVersion version)
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            TradeLineItem line = desc.TradeLineItems[0];
            line.GetTradeAllowanceCharges().Clear();
            line.AddTradeAllowance(CurrencyCodes.EUR, line.GrossUnitPrice, 1m, "Rabatt", AllowanceReasonCodes.Discount);

            using MemoryStream output = new();
            desc.Save(output, version, Profile.Extended);
            XmlDocument xml = new();
            xml.LoadXml(Encoding.UTF8.GetString(output.ToArray()));
            // the v1 and 2.0 writers omit the (schema-valid) ReasonCode, so add it for those versions
            XmlNode actualAmount = xml.SelectSingleNode("//*[local-name()='AppliedTradeAllowanceCharge']/*[local-name()='ActualAmount']")!;
            if (actualAmount.ParentNode!.SelectSingleNode("*[local-name()='ReasonCode']") == null)
            {
                XmlElement reasonCode = xml.CreateElement(actualAmount.Prefix, "ReasonCode", actualAmount.NamespaceURI);
                reasonCode.InnerText = "95";
                actualAmount.ParentNode.InsertAfter(reasonCode, actualAmount);
            }

            using MemoryStream input = new(Encoding.UTF8.GetBytes(xml.OuterXml));
            TradeAllowance allowance = InvoiceDescriptor.Load(input).TradeLineItems[0].GetTradeAllowances().Single();

            Assert.AreEqual(AllowanceReasonCodes.Discount, allowance.ReasonCode);
        } // !TestGrossPriceAllowanceReasonCodeIsRead()


        /// <summary>
        /// A plain gross price (BT-148) is kept in Basic and Comfort; a price allowance without gross price
        /// gets a derived ChargeAmount, so Extended stays schema-valid (issue 17).
        /// </summary>
        [TestMethod]
        [DataRow(Profile.Basic, "2. Factur-X_1.07.3_BASIC", "Factur-X_1.07.3_BASIC.xsd")]
        [DataRow(Profile.Comfort, "3. Factur-X_1.07.3_EN16931", "Factur-X_1.07.3_EN16931.xsd")]
        [DataRow(Profile.Extended, "4. Factur-X_1.07.3_EXTENDED", "Factur-X_1.07.3_EXTENDED.xsd")]
        public void TestGrossPriceIsWrittenAndSchemaValid(Profile profile, string schemaFolder, string schemaFile)
        {
            InvoiceDescriptor desc = _InvoiceProvider.CreateInvoice();
            desc.TradeLineItems.Clear();
            desc.AddTradeLineItem(name: "A", netUnitPrice: 9m, unitCode: QuantityCodes.H87, grossUnitPrice: 10m, billedQuantity: 1,
                                  taxType: TaxTypes.VAT, categoryCode: TaxCategoryCodes.S, taxPercent: 19m);
            if (profile == Profile.Extended)
            {
                desc.TradeLineItems[0].GrossUnitPrice = null;
                desc.TradeLineItems[0].AddTradeAllowance(CurrencyCodes.EUR, null, 1m, "Rabatt");
            }

            using MemoryStream output = new();
            desc.Save(output, ZUGFeRDVersion.Version23, profile);
            XmlDocument xml = new();
            xml.LoadXml(Encoding.UTF8.GetString(output.ToArray()));

            Assert.AreEqual("10.00", xml.SelectSingleNode("//*[local-name()='GrossPriceProductTradePrice']/*[local-name()='ChargeAmount']")?.InnerText);
            List<string> errors = _ValidateAgainstSchema(xml, Path.Combine("..", "..", "..", "..", "documentation", "zugferd233de", "Schema", schemaFolder, schemaFile));
            Assert.IsEmpty(errors, String.Join(Environment.NewLine, errors));
        } // !TestGrossPriceIsWrittenAndSchemaValid()
    }
}
