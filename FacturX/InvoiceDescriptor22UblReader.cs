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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;


namespace FacturX
{
    internal class InvoiceDescriptor22UBLReader : IInvoiceDescriptorReader
    {
        private const string InvoiceNamespace = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
        private const string CreditNoteNamespace = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";

        /// <summary>
        /// Parses the ZUGFeRD invoice from the given stream.
        ///
        /// Make sure that the stream is open, otherwise an IllegalStreamException exception is thrown.
        /// Important: the stream will not be closed by this function.
        /// </summary>
        /// <param name="stream"></param>
        /// <returns>The parsed ZUGFeRD invoice</returns>
        /// <remarks>BT-110 wird bei fehlender Währungszuordnung nur aus einer strukturell eindeutigen Kopfgruppe gelesen (R053).</remarks>
        public override InvoiceDescriptor Load(Stream stream)
        {
            if (!stream.CanRead)
            {
                throw new IllegalStreamException("Cannot read from stream");
            }

            // UBL was always read from the start of the stream; keep that for callers that pass a stream not positioned at 0.
            if (stream.CanSeek)
            {
                stream.Position = 0;
            }

            XmlDocument doc = _LoadXmlDocument(stream);
            XmlNode baseNode = doc.DocumentElement;

            // Decide by the parsed root element, never by text: any namespace prefix is legal XML.
            // A root without namespace is tolerated as before.
            bool isInvoice;
            if (_IsUblRoot(baseNode, "Invoice", InvoiceNamespace))
            {
                isInvoice = true;
            }
            else if (_IsUblRoot(baseNode, "CreditNote", CreditNoteNamespace))
            {
                isInvoice = false;
            }
            else
            {
                throw new UnsupportedException($"Unsupported UBL root element '{baseNode?.Name}', expected Invoice or CreditNote");
            }

            XmlNamespaceManager nsmgr = new XmlNamespaceManager(doc.NameTable);
            nsmgr.AddNamespace("ubl", isInvoice ? InvoiceNamespace : CreditNoteNamespace);
            nsmgr.AddNamespace("cac", "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2");
            nsmgr.AddNamespace("cbc", "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2");

            string typeSelector = isInvoice ? "//cbc:InvoiceTypeCode" : "//cbc:CreditNoteTypeCode";
            string tradeLineItemSelector = isInvoice ? "//cac:InvoiceLine" : "//cac:CreditNoteLine";

            InvoiceDescriptor retval = new InvoiceDescriptor
            {
                IsTest = XmlUtils.NodeAsBool(doc.DocumentElement, "//cbc:TestIndicator", nsmgr) ?? false,
                BusinessProcess = XmlUtils.NodeAsString(doc.DocumentElement, "//cbc:ProfileID", nsmgr),
                Profile = default(Profile).FromString(XmlUtils.NodeAsString(doc.DocumentElement, "/*/cbc:CustomizationID", nsmgr)),
                InvoiceNo = XmlUtils.NodeAsString(doc.DocumentElement, "/*/cbc:ID", nsmgr),
                InvoiceDate = XmlUtils.NodeAsDateTime(doc.DocumentElement, "/*/cbc:IssueDate", nsmgr),
                Type = EnumExtensions.StringToEnum<InvoiceType>(XmlUtils.NodeAsString(doc.DocumentElement, typeSelector, nsmgr))
            };

            foreach (XmlNode node in baseNode.SelectNodes("./cbc:Note", nsmgr))
            {
                string content = XmlUtils.NodeAsString(node, ".", nsmgr);
                if (string.IsNullOrWhiteSpace(content)) continue;
                // XRechnung convention "#ADU#text"; any other '#' is part of the note text.
                SubjectCodes? subjectCode = null;
                Match subjectMatch = SubjectNotePattern.Match(content);
                if (subjectMatch.Success)
                {
                    subjectCode = EnumExtensions.StringToNullableEnum<SubjectCodes>(subjectMatch.Groups[1].Value);
                    if (subjectCode.HasValue)
                    {
                        content = subjectMatch.Groups[2].Value;
                    }
                }
                retval.AddNote(content, subjectCode);
            }

            retval.ReferenceOrderNo = XmlUtils.NodeAsString(doc, "//cbc:BuyerReference", nsmgr);

            retval.Seller = _nodeAsParty(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party", nsmgr);

            if (doc.SelectSingleNode("//cac:AccountingSupplierParty/cac:Party/cbc:EndpointID", nsmgr) != null)
            {
                string id = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party/cbc:EndpointID", nsmgr);
                string schemeID = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party/cbc:EndpointID/@schemeID", nsmgr);

                var eas = EnumExtensions.StringToNullableEnum<ElectronicAddressSchemeIdentifiers>(schemeID);

                if (eas.HasValue)
                {
                    retval.SetSellerElectronicAddress(id, eas.Value);
                }
            }

            _readTaxRegistrations(doc, "//cac:AccountingSupplierParty/cac:Party/cac:PartyTaxScheme", nsmgr, retval.AddSellerTaxRegistration);

            if (doc.SelectSingleNode("//cac:AccountingSupplierParty/cac:Party/cac:Contact", nsmgr) != null)
            {
                retval.SellerContact = new Contact()
                {
                    Name = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party/cac:Contact/cbc:Name", nsmgr),
                    OrgUnit = String.Empty, // TODO: Find value //OrgUnit = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party/ram:DefinedTradeContact/ram:DepartmentName", nsmgr),
                    PhoneNo = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party/cac:Contact/cbc:Telephone", nsmgr),
                    FaxNo = String.Empty, // TODO: Find value //FaxNo = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party/cac:Contact/", nsmgr),
                    EmailAddress = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party/cac:Contact/cbc:ElectronicMail", nsmgr)
                };
            }

            retval.Buyer = _nodeAsParty(doc.DocumentElement, "//cac:AccountingCustomerParty/cac:Party", nsmgr);

            if (doc.SelectSingleNode("//cac:AccountingCustomerParty/cac:Party/cbc:EndpointID", nsmgr) != null)
            {
                string id = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingCustomerParty/cac:Party/cbc:EndpointID", nsmgr);
                string schemeID = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingCustomerParty/cac:Party/cbc:EndpointID/@schemeID", nsmgr);

                var eas = EnumExtensions.StringToNullableEnum<ElectronicAddressSchemeIdentifiers>(schemeID);

                if (eas.HasValue)
                {
                    retval.SetBuyerElectronicAddress(id, eas.Value);
                }
            }

            _readTaxRegistrations(doc, "//cac:AccountingCustomerParty/cac:Party/cac:PartyTaxScheme", nsmgr, retval.AddBuyerTaxRegistration);

            if (doc.SelectSingleNode("//cac:AccountingCustomerParty/cac:Party/cac:Contact", nsmgr) != null)
            {
                retval.BuyerContact = new Contact()
                {
                    Name = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingCustomerParty/cac:Party/cac:Contact/cbc:Name", nsmgr),
                    OrgUnit = String.Empty, // TODO: Find value //OrgUnit = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingCustomerParty/cac:Party/ram:DefinedTradeContact/ram:DepartmentName", nsmgr),
                    PhoneNo = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingCustomerParty/cac:Party/cac:Contact/cbc:Telephone", nsmgr),
                    FaxNo = String.Empty, // TODO: Find value //FaxNo = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingCustomerParty/cac:Party/cac:Contact/", nsmgr),
                    EmailAddress = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingCustomerParty/cac:Party/cac:Contact/cbc:ElectronicMail", nsmgr)
                };
            }
            
            // BT-62 and BT-59 are cac:PartyName/cbc:Name, not the legal registration name of seller and buyer.
            retval.SellerTaxRepresentative = _nodeAsParty(doc.DocumentElement, "/*/cac:TaxRepresentativeParty", nsmgr, "cac:PartyName/cbc:Name");
            _readTaxRegistrations(doc, "/*/cac:TaxRepresentativeParty/cac:PartyTaxScheme", nsmgr, retval.AddSellerTaxRepresentativeTaxRegistration); // BT-63

            //Get all referenced and embedded documents (BG-24)
            // TODO //XmlNodeList referencedDocNodes = doc.SelectNodes(".//ram:ApplicableHeaderTradeAgreement/ram:AdditionalReferencedDocument", nsmgr);
            //foreach (XmlNode referenceNode in referencedDocNodes)
            //{
            //  retval._AdditionalReferencedDocuments.Add(_readAdditionalReferencedDocument(referenceNode, nsmgr));
            //}

            //-------------------------------------------------
            // hzi: With old implementation only the first document has been read instead of all documents
            //-------------------------------------------------
            //if (doc.SelectSingleNode("//ram:AdditionalReferencedDocument", nsmgr) != null)
            //{
            //    string _issuerAssignedID = XmlUtils.NodeAsString(doc, "//ram:AdditionalReferencedDocument/ram:IssuerAssignedID", nsmgr);
            //    string _typeCode = XmlUtils.NodeAsString(doc, "//ram:AdditionalReferencedDocument/ram:TypeCode", nsmgr);
            //    string _referenceTypeCode = XmlUtils.NodeAsString(doc, "//ram:AdditionalReferencedDocument/ram:ReferenceTypeCode", nsmgr);
            //    string _name = XmlUtils.NodeAsString(doc, "//ram:AdditionalReferencedDocument/ram:Name", nsmgr);
            //    DateTime? _date = XmlUtils.NodeAsDateTime(doc.DocumentElement, "//ram:AdditionalReferencedDocument/ram:FormattedIssueDateTime/qdt:DateTimeString", nsmgr);

            //    if (doc.SelectSingleNode("//ram:AdditionalReferencedDocument/ram:AttachmentBinaryObject", nsmgr) != null)
            //    {
            //        string _filename = XmlUtils.NodeAsString(doc, "//ram:AdditionalReferencedDocument/ram:AttachmentBinaryObject/@filename", nsmgr);
            //        byte[] data = Convert.FromBase64String(XmlUtils.NodeAsString(doc, "//ram:AdditionalReferencedDocument/ram:AttachmentBinaryObject", nsmgr));

            //        retval.AddAdditionalReferencedDocument(id: _issuerAssignedID,
            //                                               typeCode: default(AdditionalReferencedDocumentTypeCode).FromString(_typeCode),
            //                                               issueDateTime: _date,
            //                                               referenceTypeCode: default(ReferenceTypeCodes).FromString(_referenceTypeCode),
            //                                               name: _name,
            //                                               attachmentBinaryObject: data,
            //                                               filename: _filename);
            //    }
            //    else
            //    {
            //        retval.AddAdditionalReferencedDocument(id: _issuerAssignedID,
            //                                               typeCode: default(AdditionalReferencedDocumentTypeCode).FromString(_typeCode),
            //                                               issueDateTime: _date,
            //                                               referenceTypeCode: default(ReferenceTypeCodes).FromString(_referenceTypeCode),
            //                                               name: _name);
            //    }
            //}
            //-------------------------------------------------

            // Header delivery only; cac:Delivery of a line belongs to that line.
            XmlNode deliveryNode = baseNode.SelectSingleNode("./cac:Delivery", nsmgr);
            if (deliveryNode != null)
            {
                XmlNode deliveryLocationNode = deliveryNode.SelectSingleNode("./cac:DeliveryLocation", nsmgr);
                if (deliveryLocationNode != null)
                {
                    retval.ShipTo = _nodeAsAddressParty(deliveryLocationNode, "./cac:Address", nsmgr) ?? new Party();
                    retval.ShipTo.GlobalID = new GlobalID();
                    retval.ShipTo.ID = new GlobalID(EnumExtensions.StringToNullableEnum<GlobalIDSchemeIdentifiers>(XmlUtils.NodeAsString(deliveryLocationNode, "./cbc:ID/@schemeID", nsmgr)), XmlUtils.NodeAsString(deliveryLocationNode, "./cbc:ID", nsmgr));
                    retval.ShipTo.Name = XmlUtils.NodeAsString(deliveryNode, "./cac:DeliveryParty/cac:PartyName/cbc:Name", nsmgr);
                }
                retval.ActualDeliveryDate = XmlUtils.NodeAsDateTime(deliveryNode, "./cbc:ActualDeliveryDate", nsmgr);
            }
            // TODO: Find value //retval.ShipFrom = _nodeAsParty(doc.DocumentElement, "//ram:ApplicableHeaderTradeDelivery/ram:ShipFromTradeParty", nsmgr);

            // TODO: Find value //string _deliveryNoteNo = XmlUtils.NodeAsString(doc.DocumentElement, "//ram:ApplicableHeaderTradeDelivery/ram:DeliveryNoteReferencedDocument/ram:IssuerAssignedID", nsmgr);
            // TODO: Find value //DateTime? _deliveryNoteDate = XmlUtils.NodeAsDateTime(doc.DocumentElement, "//ram:ApplicableHeaderTradeDelivery/ram:DeliveryNoteReferencedDocument/ram:IssueDateTime/udt:DateTimeString", nsmgr);

            //if (!_deliveryNoteDate.HasValue)
            //{
            //  _deliveryNoteDate = XmlUtils.NodeAsDateTime(doc.DocumentElement, "//ram:ApplicableHeaderTradeDelivery/ram:DeliveryNoteReferencedDocument/ram:IssueDateTime", nsmgr);
            //}

            //if (_deliveryNoteDate.HasValue || !String.IsNullOrWhiteSpace(_deliveryNoteNo))
            //{
            //  retval.DeliveryNoteReferencedDocument = new DeliveryNoteReferencedDocument()
            //  {
            //    ID = _deliveryNoteNo,
            //    IssueDateTime = _deliveryNoteDate
            //  };
            //}

            // TODO: Find value //retval.Invoicee = _nodeAsParty(doc.DocumentElement, "//ram:ApplicableHeaderTradeSettlement/ram:InvoiceeTradeParty", nsmgr);
            retval.Payee = _nodeAsParty(doc.DocumentElement, "/*/cac:PayeeParty", nsmgr, "cac:PartyName/cbc:Name");

            retval.PaymentReference = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:PaymentMeans/cbc:PaymentID", nsmgr);
            // Der öffentliche Enum-Standard AED ist kein Präsenznachweis für BT-5.
            // Für die Summenzuordnung zählt nur eine tatsächlich gelesene Dokumentwährung.
            CurrencyCodes? documentCurrency = EnumExtensions.StringToNullableEnum<CurrencyCodes>(
                XmlUtils.NodeAsString(doc.DocumentElement, "/*/cbc:DocumentCurrencyCode", nsmgr));
            retval.Currency = documentCurrency.GetValueOrDefault();

            // BT-6: AED ist ein gültiger Code, kein Ersatz für eine fehlende Angabe.
            retval.TaxCurrency = EnumExtensions.StringToNullableEnum<CurrencyCodes>(
                XmlUtils.NodeAsString(doc.DocumentElement, "/*/cbc:TaxCurrencyCode", nsmgr));

            // TODO: Multiple SpecifiedTradeSettlementPaymentMeans can exist for each account/institution (with different SEPA?)
            PaymentMeans tempPaymentMeans = new PaymentMeans()
            {
                TypeCode = EnumExtensions.StringToNullableEnum<PaymentMeansTypeCodes>(XmlUtils.NodeAsString(doc.DocumentElement, "//cac:PaymentMeans/cbc:PaymentMeansCode", nsmgr)),
                Information = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:PaymentMeans/cbc:PaymentMeansCode/@name", nsmgr),
                SEPACreditorIdentifier = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:AccountingSupplierParty/cac:Party/cac:PartyIdentification/cbc:ID[@schemeID='SEPA']", nsmgr),
                SEPAMandateReference = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:PaymentMeans/cac:PaymentMandate/cbc:ID", nsmgr)
            };

            var financialCardId = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:PaymentMeans/cac:CardAccount/cbc:PrimaryAccountNumberID", nsmgr);
            var financialCardCardholderName = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:PaymentMeans/cac:CardAccount/cbc:HolderName", nsmgr);

            if (!string.IsNullOrWhiteSpace(financialCardId) || !string.IsNullOrWhiteSpace(financialCardCardholderName))
            {
                tempPaymentMeans.FinancialCard = new FinancialCard()
                {
                    Id = financialCardId,
                    CardholderName = financialCardCardholderName
                };
            }

            retval.PaymentMeans = tempPaymentMeans;

            retval.BillingPeriodStart = XmlUtils.NodeAsDateTime(doc.DocumentElement, "/*[1]/cac:InvoicePeriod/cbc:StartDate", nsmgr); // do not find InvoicePeriod in <cac:InvoiceLine>
            retval.BillingPeriodEnd = XmlUtils.NodeAsDateTime(doc.DocumentElement, "/*[1]/cac:InvoicePeriod/cbc:EndDate", nsmgr);

            XmlNodeList creditorFinancialAccountNodes = doc.SelectNodes("//cac:PaymentMeans/cac:PayeeFinancialAccount", nsmgr);
            foreach (XmlNode node in creditorFinancialAccountNodes)
            {
                retval._AddCreditorFinancialAccount(_nodeAsBankAccount(node, ".", nsmgr));
            }

            XmlNodeList debitorFinancialAccountNodes = doc.SelectNodes("//cac:PaymentMeans/cac:PaymentMandate/cac:PayerFinancialAccount", nsmgr);
            foreach (XmlNode node in debitorFinancialAccountNodes)
            {
                retval._AddDebitorFinancialAccount(_nodeAsBankAccount(node, ".", nsmgr));
            }

            DateTime? taxPointDate = XmlUtils.NodeAsDateTime(baseNode, "./cbc:TaxPointDate", nsmgr); // BT-7, same target as CII
            foreach (XmlNode node in doc.SelectNodes("/*/cac:TaxTotal/cac:TaxSubtotal", nsmgr))
            {
                retval._AddApplicableTradeTax(XmlUtils.NodeAsDecimal(node, "cbc:TaxableAmount", nsmgr, 0).Value,
                                             XmlUtils.NodeAsDecimal(node, "cac:TaxCategory/cbc:Percent", nsmgr, 0).Value,
                                             XmlUtils.NodeAsDecimal(node, "cbc:TaxAmount", nsmgr, 0).Value,
                                             EnumExtensions.StringToNullableEnum<TaxTypes>(XmlUtils.NodeAsString(node, "cac:TaxCategory/cac:TaxScheme/cbc:ID", nsmgr)),
                                             EnumExtensions.StringToNullableEnum<TaxCategoryCodes>(XmlUtils.NodeAsString(node, "cac:TaxCategory/cbc:ID", nsmgr)),
                                             null,
                                             EnumExtensions.StringToNullableEnum<TaxExemptionReasonCodes>(XmlUtils.NodeAsString(node, "cac:TaxCategory/cbc:TaxExemptionReasonCode", nsmgr)),
                                             XmlUtils.NodeAsString(node, "cac:TaxCategory/cbc:TaxExemptionReason", nsmgr)
                                             ).TaxPointDate = taxPointDate;
            }

            // As both document level and document item level element have same name
            // only using the //cac:AllowanceCharge gives all the allowances from the file
            // so we specify the node with the parent node
            foreach (XmlNode node in baseNode.SelectNodes("./cac:AllowanceCharge", nsmgr))
            {
                bool? chargeIndicator = XmlUtils.NodeAsBool(node, ".//cbc:ChargeIndicator", nsmgr);
                if (!chargeIndicator.HasValue)
                {
                    continue; // neither allowance nor charge
                }

                if (chargeIndicator.Value) // charge
                {
                    retval._AddTradeCharge(XmlUtils.NodeAsDecimal(node, ".//cbc:BaseAmount", nsmgr),
                                           retval.Currency,
                                           XmlUtils.NodeAsDecimal(node, ".//cbc:Amount", nsmgr, 0).Value,
                                           XmlUtils.NodeAsDecimal(node, ".//cbc:MultiplierFactorNumeric", nsmgr), // BT-101
                                           XmlUtils.NodeAsString(node, ".//cbc:AllowanceChargeReason", nsmgr),
                                           EnumExtensions.StringToNullableEnum<TaxTypes>(XmlUtils.NodeAsString(node, ".//cac:TaxCategory/cac:TaxScheme/cbc:ID", nsmgr)),
                                           EnumExtensions.StringToNullableEnum<TaxCategoryCodes>(XmlUtils.NodeAsString(node, ".//cac:TaxCategory/cbc:ID", nsmgr)),
                                           XmlUtils.NodeAsDecimal(node, ".//cac:TaxCategory/cbc:Percent", nsmgr, 0).Value,
                                           EnumExtensions.StringToNullableEnum<ChargeReasonCodes>(XmlUtils.NodeAsString(node, "./cbc:AllowanceChargeReasonCode", nsmgr)));
                }
                else // allowance
                {
                    retval._AddTradeAllowance(XmlUtils.NodeAsDecimal(node, ".//cbc:BaseAmount", nsmgr),
                                              retval.Currency,
                                              XmlUtils.NodeAsDecimal(node, ".//cbc:Amount", nsmgr, 0).Value,
                                              XmlUtils.NodeAsDecimal(node, ".//cbc:MultiplierFactorNumeric", nsmgr), // BT-94
                                              XmlUtils.NodeAsString(node, ".//cbc:AllowanceChargeReason", nsmgr),
                                              EnumExtensions.StringToNullableEnum<TaxTypes>(XmlUtils.NodeAsString(node, ".//cac:TaxCategory/cac:TaxScheme/cbc:ID", nsmgr)),
                                              EnumExtensions.StringToNullableEnum<TaxCategoryCodes>(XmlUtils.NodeAsString(node, ".//cac:TaxCategory/cbc:ID", nsmgr)),
                                              XmlUtils.NodeAsDecimal(node, ".//cac:TaxCategory/cbc:Percent", nsmgr, 0).Value,
                                              EnumExtensions.StringToNullableEnum<AllowanceReasonCodes>(XmlUtils.NodeAsString(node, "./cbc:AllowanceChargeReasonCode", nsmgr)));
                }
            }

            // TODO: Find value //foreach (XmlNode node in doc.SelectNodes("//ram:SpecifiedLogisticsServiceCharge", nsmgr))
            //{
            //  retval.AddLogisticsServiceCharge(XmlUtils.NodeAsDecimal(node, ".//ram:AppliedAmount", nsmgr, 0).Value,
            //                                   XmlUtils.NodeAsString(node, ".//ram:Description", nsmgr),
            //                                   default(TaxTypes).FromString(XmlUtils.NodeAsString(node, ".//ram:AppliedTradeTax/ram:TypeCode", nsmgr)),
            //                                   default(TaxCategoryCodes).FromString(XmlUtils.NodeAsString(node, ".//ram:AppliedTradeTax/ram:CategoryCode", nsmgr)),
            //                                   XmlUtils.NodeAsDecimal(node, ".//ram:AppliedTradeTax/ram:RateApplicablePercent", nsmgr, 0).Value);
            //

            // BG-3 is 0..n
            foreach (XmlNode invoiceReferencedDocumentNodes in baseNode.SelectNodes("./cac:BillingReference/cac:InvoiceDocumentReference", nsmgr))
            {
                retval.AddInvoiceReferencedDocument(
                    XmlUtils.NodeAsString(invoiceReferencedDocumentNodes, "./cbc:ID", nsmgr),
                    XmlUtils.NodeAsDateTime(invoiceReferencedDocumentNodes, "./cbc:IssueDate", nsmgr)
                );
            }

            XmlNode despatchDocumentReferenceIdNode = baseNode.SelectSingleNode("./cac:DespatchDocumentReference/cbc:ID", nsmgr);
            if (despatchDocumentReferenceIdNode != null)
            {
                retval.SetDespatchAdviceReferencedDocument(despatchDocumentReferenceIdNode.InnerText);
            }

            XmlNode receiptDocumentReferenceIdNode = baseNode.SelectSingleNode("./cac:ReceiptDocumentReference/cbc:ID", nsmgr);
            if (receiptDocumentReferenceIdNode != null)
            {
                retval.SetReceivingAdviceReferencedDocument(receiptDocumentReferenceIdNode.InnerText);
            }

            // BT-9 is cbc:DueDate in invoices and cac:PaymentMeans/cbc:PaymentDueDate in credit notes.
            DateTime? dueDate = XmlUtils.NodeAsDateTime(baseNode, "./cbc:DueDate", nsmgr)
                ?? XmlUtils.NodeAsDateTime(baseNode, "./cac:PaymentMeans/cbc:PaymentDueDate", nsmgr);
            // Only terms that are in the document; the due date goes to the first one (or a term of its own).
            foreach (XmlNode paymentTermsNode in baseNode.SelectNodes("./cac:PaymentTerms", nsmgr))
            {
                retval.AddTradePaymentTerms(XmlUtils.NodeAsString(paymentTermsNode, "./cbc:Note", nsmgr), dueDate);
                dueDate = null;
            }
            if (dueDate.HasValue)
            {
                retval.AddTradePaymentTerms(String.Empty, dueDate);
            }

            retval.LineTotalAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement, "//cac:LegalMonetaryTotal/cbc:LineExtensionAmount", nsmgr);
            retval.ChargeTotalAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement, "//cac:LegalMonetaryTotal/cbc:ChargeTotalAmount", nsmgr);
            retval.AllowanceTotalAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement, "//cac:LegalMonetaryTotal/cbc:AllowanceTotalAmount", nsmgr);
            retval.TaxBasisAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement, "//cac:LegalMonetaryTotal/cbc:TaxExclusiveAmount", nsmgr);
            if (documentCurrency.HasValue)
            {
                retval.TaxTotalAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement,
                    $"/*/cac:TaxTotal/cbc:TaxAmount[@currencyID='{documentCurrency.Value.EnumToString()}']", nsmgr);
            }
            if (!retval.TaxTotalAmount.HasValue)
            {
                // R053 kennzeichnet BT-110 durch die eine Kopfgruppe mit Steueraufschlüsselung.
                // Nur eindeutig zuordenbare Beträge tolerieren; nie das erste BT-111 oder Positionssteuern übernehmen.
                XmlNodeList taxTotalAmounts = doc.DocumentElement.SelectNodes("/*/cac:TaxTotal[cac:TaxSubtotal]/cbc:TaxAmount", nsmgr);
                if (taxTotalAmounts?.Count == 1)
                {
                    retval.TaxTotalAmount = XmlUtils.NodeAsDecimal(taxTotalAmounts[0], ".", nsmgr);
                }
            }
            if (retval.TaxCurrency.HasValue && (!documentCurrency.HasValue || retval.TaxCurrency.Value != documentCurrency.Value))
            {
                retval.TaxTotalAmountInAccountingCurrency = XmlUtils.NodeAsDecimal(doc.DocumentElement,
                    $"/*/cac:TaxTotal/cbc:TaxAmount[@currencyID='{retval.TaxCurrency.Value.EnumToString()}']", nsmgr);
            }
            retval.GrandTotalAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement, "//cac:LegalMonetaryTotal/cbc:TaxInclusiveAmount", nsmgr);
            retval.RoundingAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement, "//cac:LegalMonetaryTotal/cbc:PayableRoundingAmount", nsmgr);
            retval.TotalPrepaidAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement, "//cac:LegalMonetaryTotal/cbc:PrepaidAmount", nsmgr);
            retval.DuePayableAmount = XmlUtils.NodeAsDecimal(doc.DocumentElement, "//cac:LegalMonetaryTotal/cbc:PayableAmount", nsmgr);

            foreach (XmlNode node in baseNode.SelectNodes("./cbc:AccountingCost", nsmgr)) // BT-19; BT-133 is read per line
            {
                string content = XmlUtils.NodeAsString(node, ".", nsmgr);
                if (string.IsNullOrWhiteSpace(content)) continue;
                retval.AddReceivableSpecifiedTradeAccountingAccount(content);
            }

            // TODO: Find value //retval.OrderDate = XmlUtils.NodeAsDateTime(doc.DocumentElement, "//cac:OrderReference/ram:BuyerOrderReferencedDocument/ram:FormattedIssueDateTime/qdt:DateTimeString", nsmgr);
            retval.OrderNo = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:OrderReference/cbc:ID", nsmgr);

            // Read SellerOrderReferencedDocument
            if (doc.SelectSingleNode("//cac:OrderReference/cbc:SalesOrderID", nsmgr) != null)
            {
                retval.SellerOrderReferencedDocument = new SellerOrderReferencedDocument()
                {
                    ID = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:OrderReference/cbc:SalesOrderID", nsmgr),
                    // unclear how to map
                    //    IssueDateTime = XmlUtils.NodeAsDateTime(tradeLineItem, ".//ram:SpecifiedLineTradeAgreement/ram:BuyerOrderReferencedDocument/ram:FormattedIssueDateTime/qdt:DateTimeString", nsmgr),
                    //    LineID = XmlUtils.NodeAsString(tradeLineItem, ".//ram:SpecifiedSupplyChainTradeAgreement/ram:BuyerOrderReferencedDocument/ram:LineID", nsmgr),
                };
            }

            // Read ContractReferencedDocument
            if (doc.SelectSingleNode("//cac:ContractDocumentReference/cbc:ID", nsmgr) != null)
            {
                retval.ContractReferencedDocument = new ContractReferencedDocument
                {
                    ID = XmlUtils.NodeAsString(doc.DocumentElement, "//cac:ContractDocumentReference/cbc:ID", nsmgr),
                    // TODO: Find value //IssueDateTime = XmlUtils.NodeAsDateTime(doc.DocumentElement, "//ram:ApplicableHeaderTradeAgreement/ram:ContractReferencedDocument/ram:FormattedIssueDateTime", nsmgr)
                };
            }

            // Read AdditionalReferencedDocument
            foreach (XmlNode node in doc.SelectNodes("//cac:AdditionalDocumentReference", nsmgr))
            {
                retval.AdditionalReferencedDocuments.Add(_readDocumentReference(node, nsmgr));
            }

            // BT-17 tender or lot reference, mapped like the CII binding (type code 50)
            XmlNode originatorDocumentIdNode = baseNode.SelectSingleNode("./cac:OriginatorDocumentReference/cbc:ID", nsmgr);
            if (originatorDocumentIdNode != null)
            {
                retval.AdditionalReferencedDocuments.Add(new AdditionalReferencedDocument()
                {
                    ID = originatorDocumentIdNode.InnerText,
                    TypeCode = AdditionalReferencedDocumentTypeCode.PriceSalesCatalogueResponse
                });
            }

            XmlNode projectIdNode = baseNode.SelectSingleNode("./cac:ProjectReference/cbc:ID", nsmgr);
            if (projectIdNode != null)
            {
                retval.SpecifiedProcuringProject = new SpecifiedProcuringProject
                {
                    ID = projectIdNode.InnerText,
                    Name = String.Empty // TODO: Find value //Name = XmlUtils.NodeAsString(doc.DocumentElement, "//ram:ApplicableHeaderTradeAgreement/ram:SpecifiedProcuringProject/ram:Name", nsmgr)
                };
            }

            foreach (XmlNode node in doc.SelectNodes(tradeLineItemSelector, nsmgr))
            {
                retval._AddTradeLineItems(_parseTradeLineItem(node, retval.Currency, nsmgr));
            }

            return retval;
        } // !Load()


        public override bool IsReadableByThisReaderVersion(Stream stream)
        {
            List<string> validURIs = new List<string>()
                {
                  "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2",
                  "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2",
                  "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2",
                };

            return _IsReadableByThisReaderVersion(stream, validURIs);
        } // !IsReadableByThisReaderVersion()

        private new bool _IsReadableByThisReaderVersion(Stream stream, IList<string> validURIs)
        {
            _EnsureWithinSizeLimit(stream);
            long oldStreamPosition = stream.Position;
            stream.Position = 0;
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true, 1024, true))
            {
                string data = reader.ReadToEnd().Replace(" ", String.Empty).ToLower();
                foreach (string validURI in validURIs)
                {
                    if (data.Contains(string.Format("=\"{0}\"", validURI.ToLower())))
                    {
                        stream.Position = oldStreamPosition;
                        return true;
                    }
                }
            }

            stream.Position = oldStreamPosition;
            return false;
        }

        private static bool _IsUblRoot(XmlNode root, string localName, string namespaceUri)
        {
            return root != null
                && root.LocalName == localName
                && (root.NamespaceURI == namespaceUri || root.NamespaceURI.Length == 0);
        } // !_IsUblRoot()


        private static List<TradeLineItem> _parseTradeLineItem(XmlNode tradeLineItem, CurrencyCodes invoiceCurrency, XmlNamespaceManager nsmgr = null, string parentLineId = null)
        {
            if (tradeLineItem == null)
            {
                return null;
            }

            List<TradeLineItem> resultList = new List<TradeLineItem>();

            string lineId = XmlUtils.NodeAsString(tradeLineItem, "./cbc:ID", nsmgr);
            bool isInvoice = XmlUtils.NodeExists(tradeLineItem, "./cbc:InvoicedQuantity", nsmgr);
            decimal? billedQuantity = isInvoice
                ? XmlUtils.NodeAsDecimal(tradeLineItem, "./cbc:InvoicedQuantity", nsmgr)
                : XmlUtils.NodeAsDecimal(tradeLineItem, "./cbc:CreditedQuantity", nsmgr);
            QuantityCodes? unitCode = isInvoice
                ? EnumExtensions.StringToNullableEnum<QuantityCodes>(XmlUtils.NodeAsString(tradeLineItem, "./cbc:InvoicedQuantity/@unitCode", nsmgr))
                : EnumExtensions.StringToNullableEnum<QuantityCodes>(XmlUtils.NodeAsString(tradeLineItem, "./cbc:CreditedQuantity/@unitCode", nsmgr));

            decimal netUnitPrice = XmlUtils.NodeAsDecimal(tradeLineItem, "./cac:Price/cbc:PriceAmount", nsmgr, 0).Value; // BT-146
            XmlNode priceAllowanceChargeNode = tradeLineItem.SelectSingleNode("./cac:Price/cac:AllowanceCharge", nsmgr);
            decimal? priceBasisAmount = XmlUtils.NodeAsDecimal(priceAllowanceChargeNode, "./cbc:BaseAmount", nsmgr); // BT-148
            decimal? grossUnitPrice = priceBasisAmount;
            if ((grossUnitPrice == null) && (priceAllowanceChargeNode != null))
            {
                // BT-148 is optional, but the gross price is the net price plus the price discount (BT-147)
                grossUnitPrice = netUnitPrice + XmlUtils.NodeAsDecimal(priceAllowanceChargeNode, "./cbc:Amount", nsmgr, 0).Value;
            }

            TradeLineItem item = new TradeLineItem(lineId)
            {
                GlobalID = new GlobalID(EnumExtensions.StringToNullableEnum<GlobalIDSchemeIdentifiers>(XmlUtils.NodeAsString(tradeLineItem, "./cac:Item/cac:StandardItemIdentification/cbc:ID/@schemeID", nsmgr)),
                                        XmlUtils.NodeAsString(tradeLineItem, "./cac:Item/cac:StandardItemIdentification/cbc:ID", nsmgr)),
                SellerAssignedID = XmlUtils.NodeAsString(tradeLineItem, "./cac:Item/cac:SellersItemIdentification/cbc:ID", nsmgr),
                BuyerAssignedID = XmlUtils.NodeAsString(tradeLineItem, "./cac:Item/cac:BuyersItemIdentification/cbc:ID", nsmgr),
                Name = XmlUtils.NodeAsString(tradeLineItem, "./cac:Item/cbc:Name", nsmgr),
                Description = XmlUtils.NodeAsString(tradeLineItem, "./cac:Item/cbc:Description", nsmgr),
                NetQuantity = XmlUtils.NodeAsDecimal(tradeLineItem, "./cac:Price/cbc:BaseQuantity", nsmgr),
                BilledQuantity = billedQuantity ?? 0,
                LineTotalAmount = XmlUtils.NodeAsDecimal(tradeLineItem, "./cbc:LineExtensionAmount", nsmgr, 0),
                TaxCategoryCode = EnumExtensions.StringToNullableEnum<TaxCategoryCodes>(XmlUtils.NodeAsString(tradeLineItem, "./cac:Item/cac:ClassifiedTaxCategory/cbc:ID", nsmgr)),
                TaxType = EnumExtensions.StringToNullableEnum<TaxTypes>(XmlUtils.NodeAsString(tradeLineItem, "./cac:Item/cac:ClassifiedTaxCategory/cac:TaxScheme/cbc:ID", nsmgr)),
                TaxPercent = XmlUtils.NodeAsDecimal(tradeLineItem, "./cac:Item/cac:ClassifiedTaxCategory/cbc:Percent", nsmgr, 0).Value,
                NetUnitPrice = netUnitPrice,
                GrossUnitPrice = grossUnitPrice,
                UnitCode = unitCode,
                BillingPeriodStart = XmlUtils.NodeAsDateTime(tradeLineItem, "./cac:InvoicePeriod/cbc:StartDate", nsmgr),
                BillingPeriodEnd = XmlUtils.NodeAsDateTime(tradeLineItem, "./cac:InvoicePeriod/cbc:EndDate", nsmgr),
            };

            if (!String.IsNullOrWhiteSpace(parentLineId))
            {
                item.SetParentLineId(parentLineId);
            }

            // Read ApplicableProductCharacteristic
            if (tradeLineItem.SelectNodes("./cac:Item/cac:CommodityClassification", nsmgr) != null)
            {
                foreach (XmlNode commodityClassification in tradeLineItem.SelectNodes("./cac:Item/cac:CommodityClassification/cbc:ItemClassificationCode", nsmgr))
                {
                    DesignatedProductClassificationClassCodes? listID = EnumExtensions.StringToNullableEnum<DesignatedProductClassificationClassCodes>(XmlUtils.NodeAsString(commodityClassification, "./@listID", nsmgr));
                    item._AddDesignatedProductClassification(
                        listID,
                        XmlUtils.NodeAsString(commodityClassification, "./@listVersionID", nsmgr),
                        commodityClassification.InnerText,
                        String.Empty // no name in Peppol Billing!
                        );
                }
            }

            // Read ApplicableProductCharacteristic
            if (tradeLineItem.SelectNodes("./cac:Item/cac:AdditionalItemProperty", nsmgr) != null)
            {
                foreach (XmlNode applicableProductCharacteristic in tradeLineItem.SelectNodes("./cac:Item/cac:AdditionalItemProperty", nsmgr))
                {
                    item.ApplicableProductCharacteristics.Add(new ApplicableProductCharacteristic()
                    {
                        Description = XmlUtils.NodeAsString(applicableProductCharacteristic, "./cbc:Name", nsmgr),
                        Value = XmlUtils.NodeAsString(applicableProductCharacteristic, "./cbc:Value", nsmgr),
                    });
                }
            }

            // Read BuyerOrderReferencedDocument
            XmlNode orderLineReferenceNode = tradeLineItem.SelectSingleNode("./cac:OrderLineReference", nsmgr);
            if (orderLineReferenceNode != null)
            {
                item.BuyerOrderReferencedDocument = new BuyerOrderReferencedDocument()
                {
                    ID = XmlUtils.NodeAsString(orderLineReferenceNode, "./cac:OrderReference/cbc:ID", nsmgr),
                    LineID = XmlUtils.NodeAsString(orderLineReferenceNode, "./cbc:LineID", nsmgr), // BT-132
                };
            }

            // BT-133 and the line delivery date belong to this line, not to the header
            foreach (XmlNode accountingCostNode in tradeLineItem.SelectNodes("./cbc:AccountingCost", nsmgr))
            {
                if (!string.IsNullOrWhiteSpace(accountingCostNode.InnerText))
                {
                    item.AddReceivableSpecifiedTradeAccountingAccount(accountingCostNode.InnerText);
                }
            }
            item.ActualDeliveryDate = XmlUtils.NodeAsDateTime(tradeLineItem, "./cac:Delivery/cbc:ActualDeliveryDate", nsmgr);

            // Read AdditionalReferencedDocument
            foreach (XmlNode node in tradeLineItem.SelectNodes("./cac:DocumentReference", nsmgr))
            {
                item.AdditionalReferencedDocuments.Add(_readDocumentReference(node, nsmgr));
            }

            //Read IncludedReferencedProducts
            //TODO:

            // TODO: Find value //if (tradeLineItem.SelectSingleNode(".//ram:SpecifiedLineTradeAgreement/ram:ContractReferencedDocument", nsmgr) != null)
            //{
            //  item.ContractReferencedDocument = new ContractReferencedDocument()
            //  {
            //    ID = XmlUtils.NodeAsString(tradeLineItem, ".//ram:SpecifiedLineTradeAgreement/ram:ContractReferencedDocument/ram:IssuerAssignedID", nsmgr),
            //    IssueDateTime = XmlUtils.NodeAsDateTime(tradeLineItem, ".//ram:SpecifiedLineTradeAgreement/ram:ContractReferencedDocument/ram:FormattedIssueDateTime/qdt:DateTimeString", nsmgr)
            //  };
            //}

            // TODO: Find value //if (tradeLineItem.SelectSingleNode(".//ram:SpecifiedLineTradeSettlement", nsmgr) != null)
            //{
            //  XmlNodeList LineTradeSettlementNodes = tradeLineItem.SelectSingleNode(".//ram:SpecifiedLineTradeSettlement", nsmgr).ChildNodes;
            //  foreach (XmlNode LineTradeSettlementNode in LineTradeSettlementNodes)
            //  {
            //    switch (LineTradeSettlementNode.Name)
            //    {
            //      case "ram:ApplicableTradeTax":
            //        //TODO
            //        break;
            //      case "ram:BillingSpecifiedPeriod":
            //        //TODO
            //        break;
            //      case "ram:SpecifiedTradeAllowanceCharge":
            //        //TODO
            //        break;
            //      case "ram:SpecifiedTradeSettlementLineMonetarySummation":
            //        //TODO
            //        break;
            //      case "ram:AdditionalReferencedDocument":
            //        //TODO
            //        break;
            //      case "ram:ReceivableSpecifiedTradeAccountingAccount":
            //        // TODO: Find value //item._ReceivableSpecifiedTradeAccountingAccounts.Add(new ReceivableSpecifiedTradeAccountingAccount()
            //        //{
            //        //  TradeAccountID = XmlUtils.NodeAsString(LineTradeSettlementNode, "./ram:ID", nsmgr),
            //        //  TradeAccountTypeCode = (AccountingAccountTypeCodes)_nodeAsInt(LineTradeSettlementNode, ".//ram:TypeCode", nsmgr)
            //        //});
            //        break;
            //    }
            //  }
            //}

            XmlNodeList noteNodes = tradeLineItem.SelectNodes("./cbc:Note", nsmgr);
            foreach (XmlNode noteNode in noteNodes)
            {
                item.AssociatedDocument.Notes.Add(new Note(
                            content: noteNode.InnerText
                ));
            }

            // BG-27 / BG-28, allowances and charges of the invoice line itself.
            // Only direct children, the allowance of the price (BT-147) is a different concept.
            XmlNodeList specifiedTradeAllowanceChargeNodes = tradeLineItem.SelectNodes("./cac:AllowanceCharge", nsmgr);
            foreach (XmlNode specifiedTradeAllowanceChargeNode in specifiedTradeAllowanceChargeNodes)
            {
                bool? chargeIndicator = XmlUtils.NodeAsBool(specifiedTradeAllowanceChargeNode, "./cbc:ChargeIndicator", nsmgr);
                if (!chargeIndicator.HasValue)
                {
                    continue; // neither allowance nor charge
                }
                decimal? basisAmount = XmlUtils.NodeAsDecimal(specifiedTradeAllowanceChargeNode, "./cbc:BaseAmount", nsmgr, null); // BT-137 / BT-142
                string basisAmountCurrency = XmlUtils.NodeAsString(specifiedTradeAllowanceChargeNode, "./cbc:BaseAmount/@currencyID", nsmgr);
                decimal actualAmount = XmlUtils.NodeAsDecimal(specifiedTradeAllowanceChargeNode, "./cbc:Amount", nsmgr, 0).Value; // BT-136 / BT-141
                decimal? chargePercentage = XmlUtils.NodeAsDecimal(specifiedTradeAllowanceChargeNode, "./cbc:MultiplierFactorNumeric", nsmgr); // BT-138 / BT-143
                string reason = XmlUtils.NodeAsString(specifiedTradeAllowanceChargeNode, "./cbc:AllowanceChargeReason", nsmgr);
                string reasonCode = XmlUtils.NodeAsString(specifiedTradeAllowanceChargeNode, "./cbc:AllowanceChargeReasonCode", nsmgr);

                if (chargeIndicator.Value) // charge
                {
                    item.AddSpecifiedTradeCharge((EnumExtensions.StringToNullableEnum<CurrencyCodes>(basisAmountCurrency) ?? invoiceCurrency),
                                                 basisAmount,
                                                 actualAmount,
                                                 chargePercentage,
                                                 reason,
                                                 EnumExtensions.StringToNullableEnum<ChargeReasonCodes>(reasonCode));
                }
                else // allowance
                {
                    item.AddSpecifiedTradeAllowance((EnumExtensions.StringToNullableEnum<CurrencyCodes>(basisAmountCurrency) ?? invoiceCurrency),
                                                    basisAmount,
                                                    actualAmount,
                                                    chargePercentage,
                                                    reason,
                                                    EnumExtensions.StringToNullableEnum<AllowanceReasonCodes>(reasonCode));
                }
            }

            // BT-147 / BT-148, the discount of the item price. UBL allows one of them per line.
            if (priceAllowanceChargeNode != null)
            {
                bool? chargeIndicator = XmlUtils.NodeAsBool(priceAllowanceChargeNode, "./cbc:ChargeIndicator", nsmgr);
                decimal actualAmount = XmlUtils.NodeAsDecimal(priceAllowanceChargeNode, "./cbc:Amount", nsmgr, 0).Value; // BT-147
                string actualAmountCurrency = XmlUtils.NodeAsString(priceAllowanceChargeNode, "./cbc:Amount/@currencyID", nsmgr);
                string reason = XmlUtils.NodeAsString(priceAllowanceChargeNode, "./cbc:AllowanceChargeReason", nsmgr);
                string reasonCode = XmlUtils.NodeAsString(priceAllowanceChargeNode, "./cbc:AllowanceChargeReasonCode", nsmgr);

                if (chargeIndicator == true) // charge
                {
                    item.AddTradeCharge((EnumExtensions.StringToNullableEnum<CurrencyCodes>(actualAmountCurrency) ?? invoiceCurrency),
                                        priceBasisAmount,
                                        actualAmount,
                                        reason,
                                        EnumExtensions.StringToNullableEnum<ChargeReasonCodes>(reasonCode));
                }
                else if (chargeIndicator == false) // allowance; without a valid indicator it is neither
                {
                    item.AddTradeAllowance((EnumExtensions.StringToNullableEnum<CurrencyCodes>(actualAmountCurrency) ?? invoiceCurrency),
                                           priceBasisAmount,
                                           actualAmount,
                                           reason,
                                           EnumExtensions.StringToNullableEnum<AllowanceReasonCodes>(reasonCode));
                }
            }

            if (!item.UnitCode.HasValue)
            {
                // UnitCode alternativ aus InvoicedQuantity oder CreditedQuantity extrahieren
                item.UnitCode = EnumExtensions.StringToNullableEnum<QuantityCodes>(XmlUtils.NodeAsString(tradeLineItem, "./cbc:InvoicedQuantity/@unitCode", nsmgr))
                    ?? EnumExtensions.StringToNullableEnum<QuantityCodes>(XmlUtils.NodeAsString(tradeLineItem, "./cbc:CreditedQuantity/@unitCode", nsmgr));
            }

            // TODO: Find value //if (tradeLineItem.SelectSingleNode(".//ram:SpecifiedLineTradeDelivery/ram:DeliveryNoteReferencedDocument/ram:IssuerAssignedID", nsmgr) != null)
            //{
            //  item.DeliveryNoteReferencedDocument = new DeliveryNoteReferencedDocument()
            //  {
            //    ID = XmlUtils.NodeAsString(tradeLineItem, ".//ram:SpecifiedLineTradeDelivery/ram:DeliveryNoteReferencedDocument/ram:IssuerAssignedID", nsmgr),
            //    IssueDateTime = XmlUtils.NodeAsDateTime(tradeLineItem, ".//ram:SpecifiedLineTradeDelivery/ram:DeliveryNoteReferencedDocument/ram:FormattedIssueDateTime/qdt:DateTimeString", nsmgr),
            //  };
            //}

            // TODO: Find value //if (tradeLineItem.SelectSingleNode(".//ram:SpecifiedLineTradeDelivery/ram:ActualDeliverySupplyChainEvent/ram:OccurrenceDateTime", nsmgr) != null)
            //{
            //  item.ActualDeliveryDate = XmlUtils.NodeAsDateTime(tradeLineItem, ".//ram:SpecifiedLineTradeDelivery/ram:ActualDeliverySupplyChainEvent/ram:OccurrenceDateTime/udt:DateTimeString", nsmgr);
            //}

            //if (tradeLineItem.SelectSingleNode(".//ram:SpecifiedLineTradeAgreement/ram:ContractReferencedDocument/ram:IssuerAssignedID", nsmgr) != null)
            //{
            //    item.ContractReferencedDocument = new ContractReferencedDocument()
            //    {
            //        ID = XmlUtils.NodeAsString(tradeLineItem, ".//ram:SpecifiedLineTradeAgreement/ram:ContractReferencedDocument/ram:IssuerAssignedID", nsmgr),
            //        IssueDateTime = XmlUtils.NodeAsDateTime(tradeLineItem, ".//ram:SpecifiedLineTradeAgreement/ram:ContractReferencedDocument/ram:FormattedIssueDateTime/qdt:DateTimeString", nsmgr),
            //    };
            //}

            //Get all referenced AND embedded documents
            // TODO: Find value //XmlNodeList referenceNodes = tradeLineItem.SelectNodes(".//ram:SpecifiedLineTradeAgreement/ram:AdditionalReferencedDocument", nsmgr);
            //foreach (XmlNode referenceNode in referenceNodes)
            //{
            //  item._AdditionalReferencedDocuments.Add(_readAdditionalReferencedDocument(referenceNode, nsmgr));
            //}

            //Add main item to result list
            resultList.Add(item);

            //Find sub invoice lines recursively - use direct children only (not .//)
            //to avoid capturing grandchildren which would cause duplicate entries with wrong ParentLineIDs
            string subSelector = isInvoice ? "cac:SubInvoiceLine" : "cac:SubCreditNoteLine";
            XmlNodeList subInvoiceLineNodes = tradeLineItem.SelectNodes(subSelector, nsmgr);
            foreach (XmlNode subInvoiceLineNode in subInvoiceLineNodes)
            {
                List<TradeLineItem> parseResultList = _parseTradeLineItem(subInvoiceLineNode, invoiceCurrency, nsmgr, item.AssociatedDocument.LineID);
                foreach (TradeLineItem resultItem in parseResultList)
                {
                    //Don't add nodes that are already in the resultList
                    if (!resultList.Any(t => t.AssociatedDocument.LineID == resultItem.AssociatedDocument.LineID))
                    {
                        resultList.Add(resultItem);
                    }
                }
            }

            return resultList;
        } // !_parseTradeLineItem()


        private static LegalOrganization _nodeAsLegalOrganization(XmlNode partyNode, string xpath, XmlNamespaceManager nsmgr = null)
        {
            if (partyNode == null)
            {
                return null;
            }

            XmlNode node = partyNode.SelectSingleNode(xpath, nsmgr);
            if (node == null)
            {
                return null;
            }

            var retval = new LegalOrganization()
            {
                ID = new GlobalID(EnumExtensions.StringToNullableEnum<GlobalIDSchemeIdentifiers>(XmlUtils.NodeAsString(node, "cbc:CompanyID/@schemeID", nsmgr)),
                                        XmlUtils.NodeAsString(node, "cbc:CompanyID", nsmgr)),
                TradingBusinessName = XmlUtils.NodeAsString(partyNode, "cac:PartyName/cbc:Name", nsmgr),
            };
            return retval;
        } // !_nodeAsLegalOrganization()


        /// <param name="nameXPath">Element holding the party name; falls back to the legal registration name when absent.</param>
        private static Party _nodeAsParty(XmlNode baseNode, string xpath, XmlNamespaceManager nsmgr = null, string nameXPath = null)
        {
            if (baseNode == null)
            {
                return null;
            }

            XmlNode node = baseNode.SelectSingleNode(xpath, nsmgr);
            if (node == null)
            {
                return null;
            }

            Party retval = _nodeAsAddressParty(node, $"{xpath}/cac:PostalAddress", nsmgr) ?? new Party();
            var id = new GlobalID(EnumExtensions.StringToNullableEnum<GlobalIDSchemeIdentifiers>(XmlUtils.NodeAsString(node, "cac:PartyIdentification/cbc:ID/@schemeID", nsmgr)), XmlUtils.NodeAsString(node, "cac:PartyIdentification/cbc:ID", nsmgr));
            if (id.SchemeID == GlobalIDSchemeIdentifiers.GLN)
            {
                retval.ID = new GlobalID();
                retval.GlobalID = id;
            }
            else
            {
                retval.ID = id;
                retval.GlobalID = new GlobalID();
            }
            retval.Name = XmlUtils.NodeAsString(node, "cac:PartyLegalEntity/cbc:RegistrationName", nsmgr);
            if (nameXPath != null)
            {
                retval.Name = XmlUtils.NodeAsString(node, nameXPath, nsmgr, retval.Name);
            }
            retval.SpecifiedLegalOrganization = _nodeAsLegalOrganization(node, "cac:PartyLegalEntity", nsmgr);

            if (string.IsNullOrWhiteSpace(retval.Description))
            {
                retval.Description = XmlUtils.NodeAsString(node, "cac:PartyLegalEntity/cbc:CompanyLegalForm", nsmgr);
            }

            if (string.IsNullOrWhiteSpace(retval.ContactName))
            {
                retval.ContactName = null;
            }

            if (string.IsNullOrWhiteSpace(retval.AddressLine3))
            {
                retval.AddressLine3 = String.Empty;
            }

            if (string.IsNullOrWhiteSpace(retval.CountrySubdivisionName))
            {
                retval.CountrySubdivisionName = String.Empty;
            }

            if (string.IsNullOrWhiteSpace(retval.City))
            {
                retval.City = String.Empty;
            }

            if (string.IsNullOrWhiteSpace(retval.Postcode))
            {
                retval.Postcode = String.Empty;
            }

            if (string.IsNullOrWhiteSpace(retval.Street))
            {
                retval.Street = String.Empty;
            }

            return retval;
        } // !_nodeAsParty()


        private static readonly Regex SubjectNotePattern = new Regex("^#([A-Z]{3})#(.*)$", RegexOptions.Singleline, TimeSpan.FromSeconds(1));

        private static void _readTaxRegistrations(XmlNode baseNode, string xpath, XmlNamespaceManager nsmgr, Action<string, TaxRegistrationSchemeID> add)
        {
            foreach (XmlNode node in baseNode.SelectNodes(xpath, nsmgr))
            {
                string id = XmlUtils.NodeAsString(node, ".//cbc:CompanyID", nsmgr);
                TaxRegistrationSchemeID schemeID = UBLTaxRegistrationSchemeIDMapper.Map(XmlUtils.NodeAsString(node, ".//cac:TaxScheme/cbc:ID", nsmgr));
                add(id, schemeID);
            }
        } // !_readTaxRegistrations()


        private static Party _nodeAsAddressParty(XmlNode baseNode, string xpath, XmlNamespaceManager nsmgr = null)
        {
            if (baseNode == null)
            {
                return null;
            }

            XmlNode node = baseNode.SelectSingleNode(xpath, nsmgr);
            if (node == null)
            {
                return null;
            }

            Party retval = new Party()
            {
                Street = XmlUtils.NodeAsString(node, "cbc:StreetName", nsmgr),
                Street2 = XmlUtils.NodeAsString(node, "cbc:AdditionalStreetName", nsmgr),
                AddressLine3 = XmlUtils.NodeAsString(node, "cac:AddressLine/cbc:Line", nsmgr),
                City = XmlUtils.NodeAsString(node, "cbc:CityName", nsmgr),
                Postcode = XmlUtils.NodeAsString(node, "cbc:PostalZone", nsmgr),
                CountrySubdivisionName = XmlUtils.NodeAsString(node, "cbc:CountrySubentity", nsmgr),
                Country = EnumExtensions.StringToNullableEnum<CountryCodes>(XmlUtils.NodeAsString(node, "cac:Country/cbc:IdentificationCode", nsmgr)),
            };

            return retval;
        } // !_nodeAsAddressParty()


        private static BankAccount _nodeAsBankAccount(XmlNode baseNode, string xpath, XmlNamespaceManager nsmgr = null)
        {
            if (baseNode == null)
            {
                return null;
            }

            XmlNode node = baseNode.SelectSingleNode(xpath, nsmgr);
            if (node == null)
            {
                return null;
            }

            BankAccount retval = new BankAccount()
            {
                Name = XmlUtils.NodeAsString(node, "cbc:Name", nsmgr),
                IBAN = XmlUtils.NodeAsString(node, "cbc:ID", nsmgr),
                BIC = XmlUtils.NodeAsString(node, "cac:FinancialInstitutionBranch/cbc:ID", nsmgr, null),
                BankName = XmlUtils.NodeAsString(node, "cac:FinancialInstitutionBranch/cbc:Name", nsmgr, null),
                ID = String.Empty
            };

            return retval;
        } // !_nodeAsAddressParty()

        /// <summary>
        /// Reads a cac:AdditionalDocumentReference (header) or cac:DocumentReference (line).
        /// </summary>
        private static AdditionalReferencedDocument _readDocumentReference(XmlNode node, XmlNamespaceManager nsmgr)
        {
            AdditionalReferencedDocument document = new AdditionalReferencedDocument()
            {
                ID = XmlUtils.NodeAsString(node, ".//cbc:ID", nsmgr),
                ReferenceTypeCode = EnumExtensions.StringToNullableEnum<ReferenceTypeCodes>(XmlUtils.NodeAsString(node, ".//cbc:ID/@schemeID", nsmgr)),
                TypeCode = EnumExtensions.StringToNullableEnum<AdditionalReferencedDocumentTypeCode>(XmlUtils.NodeAsString(node, ".//cbc:DocumentTypeCode", nsmgr)),
                Name = XmlUtils.NodeAsString(node, ".//cbc:DocumentDescription", nsmgr),
                URIID = XmlUtils.NodeAsString(node, "./cac:Attachment/cac:ExternalReference/cbc:URI", nsmgr, null) // BT-124
            };

            XmlNode binaryObjectNode = node.SelectSingleNode(".//cac:Attachment/cbc:EmbeddedDocumentBinaryObject", nsmgr);
            if (binaryObjectNode != null)
            {
                document.Filename = binaryObjectNode.Attributes["filename"]?.InnerText;
                document.AttachmentBinaryObject = Convert.FromBase64String(binaryObjectNode.InnerText);
            }

            return document;
        } // !_readDocumentReference()
    }
}
