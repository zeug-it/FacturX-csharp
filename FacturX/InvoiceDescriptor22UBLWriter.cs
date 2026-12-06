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

namespace FacturX
{
    internal class InvoiceDescriptor22UBLWriter : IInvoiceDescriptorWriter
    {
        private ProfileAwareXmlTextWriter _Writer;
        private InvoiceDescriptor _Descriptor;

        /// <summary>
        /// cac:OrderReference/cbc:ID when only the sales order reference (BT-14) is known (Peppol BIS Billing 3.0).
        /// </summary>
        internal const string NoOrderReference = "NA";

        private readonly Profile ALL_PROFILES = Profile.Minimum | Profile.BasicWL | Profile.Basic | Profile.Comfort | Profile.Extended | Profile.XRechnung1 | Profile.XRechnung;

        /// <summary>
        /// Schreibt UBL; BR-53 und R054 koppeln BT-6 an die tatsächliche BT-111-Ausgabe.
        /// </summary>
        public override void Save(InvoiceDescriptor descriptor, Stream stream, FacturXFormats format = FacturXFormats.UBL, InvoiceFormatOptions options = null)
        {
            if (!stream.CanWrite)
            {
                throw new IllegalStreamException("Cannot write to stream");
            }


            // Non-seekable targets (HTTP response, pipe) are written without rewinding.
            long streamPosition = stream.CanSeek ? stream.Position : 0;

            this._Descriptor = descriptor;
            this._Writer = new ProfileAwareXmlTextWriter(stream, descriptor.Profile, options?.AutomaticallyCleanInvalidCharacters ?? false);
            bool isInvoice = _IsInvoiceAccordingToUBLSpecification(this._Descriptor.Type);

            Dictionary<string, string> namespaces = new Dictionary<string, string>()
            {
                { "cac", "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" },
                { "cbc", "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" },
                { "ext", "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2" },
                { "xs", "http://www.w3.org/2001/XMLSchema" }
            };

            if (isInvoice)
            {
                namespaces.Add("ubl", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            }
            else
            {
                namespaces.Add("ubl", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            }
            this._Writer.SetNamespaces(namespaces);


            _Writer.WriteStartDocument();
            _WriteHeaderComments(_Writer, options);

            #region Kopfbereich
            // UBL has different namespace for different types
            if (isInvoice)
            {
                _Writer.WriteStartElement("ubl", "Invoice");
                _Writer.WriteAttributeString("xmlns", "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2");
            }
            else
            {
                _Writer.WriteStartElement("ubl", "CreditNote");
                _Writer.WriteAttributeString("xmlns", "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2");
            }
            _Writer.WriteAttributeString("xmlns", "cac", "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2");
            _Writer.WriteAttributeString("xmlns", "cbc", "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2");
            _Writer.WriteAttributeString("xmlns", "ext", "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2");
            _Writer.WriteAttributeString("xmlns", "xs", "http://www.w3.org/2001/XMLSchema");
            #endregion


            _Writer.WriteElementString("cbc", "CustomizationID", Profile.XRechnung.EnumToString(FacturXVersion.Version23));
            _Writer.WriteElementString("cbc", "ProfileID", "urn:fdc:peppol.eu:2017:poacc:billing:01:1.0");

            _Writer.WriteElementString("cbc", "ID", this._Descriptor.InvoiceNo); //Rechnungsnummer

            if (this._Descriptor.InvoiceDate.HasValue)
            {
                _Writer.WriteElementString("cbc", "IssueDate", _formatDate(this._Descriptor.InvoiceDate.Value, false, true));
            }


            DateTime? dueDate = this._Descriptor.GetTradePaymentTerms().FirstOrDefault(x => x.DueDate.HasValue)?.DueDate;
            if (isInvoice && dueDate.HasValue)
            {
                _Writer.WriteElementString("cbc", "DueDate", _formatDate(dueDate.Value, false, true));
            }

            // BT-7 and BT-8 are document level in UBL; the model keeps them per tax (like CII). BR-CO-3: mutually exclusive.
            DateTime? taxPointDate = this._Descriptor.GetApplicableTradeTaxes().FirstOrDefault(t => t.TaxPointDate.HasValue)?.TaxPointDate;
            DateTypeCodes? dueDateTypeCode = taxPointDate.HasValue ? null
                : this._Descriptor.GetApplicableTradeTaxes().FirstOrDefault(t => t.DueDateTypeCode.HasValue)?.DueDateTypeCode;

            if (isInvoice)
            {
                _Writer.WriteElementString("cbc", "InvoiceTypeCode", String.Format("{0}", EnumExtensions.EnumToString<InvoiceType>(this._Descriptor.Type))); //Code für den Rechnungstyp
                _writeNotes(_Writer, this._Descriptor.Notes);
                _writeTaxPointDate(taxPointDate);
            }
            else
            {
                // The credit note schema places TaxPointDate before the type code.
                _writeTaxPointDate(taxPointDate);
                _Writer.WriteElementString("cbc", "CreditNoteTypeCode", String.Format("{0}", EnumExtensions.EnumToString<InvoiceType>(this._Descriptor.Type))); //Code für den Rechnungstyp
                _writeNotes(_Writer, this._Descriptor.Notes);
            }

            _Writer.WriteElementString("cbc", "DocumentCurrencyCode", this._Descriptor.Currency.EnumToString());

            //   BT-6
            // BR-53/R054: BT-6 nur zusammen mit der tatsächlich geschriebenen BT-111-Gruppe.
            // R005 verlangt eine andere Währung; auch die Voraussetzungen für BT-110 gehören zur Bedingung.
            bool writeAccountingCurrency = this._Descriptor.AnyApplicableTradeTaxes() &&
                this._Descriptor.TaxTotalAmount.HasValue &&
                this._Descriptor.TaxCurrency.HasValue &&
                this._Descriptor.TaxCurrency.Value != this._Descriptor.Currency &&
                this._Descriptor.TaxTotalAmountInAccountingCurrency.HasValue;
            if (writeAccountingCurrency)
            {
                _Writer.WriteElementString("cbc", "TaxCurrencyCode", this._Descriptor.TaxCurrency.Value.EnumToString());
            }

            //   BT-19
            if (this._Descriptor.AnyReceivableSpecifiedTradeAccountingAccounts())
            {
                foreach (ReceivableSpecifiedTradeAccountingAccount traceAccountingAccount in this._Descriptor.GetReceivableSpecifiedTradeAccountingAccounts())
                {
                    if (string.IsNullOrWhiteSpace(traceAccountingAccount.TradeAccountID))
                    {
                        continue;
                    }

                    _Writer.WriteOptionalElementString("cbc", "AccountingCost", traceAccountingAccount.TradeAccountID);

                    break; // Cardinality 0..1
                }
            }

            _Writer.WriteOptionalElementString("cbc", "BuyerReference", this._Descriptor.ReferenceOrderNo);

            if (this._Descriptor.BillingPeriodStart.HasValue || this._Descriptor.BillingPeriodEnd.HasValue || dueDateTypeCode.HasValue)
            {
                _Writer.WriteStartElement("cac", "InvoicePeriod");

                if (this._Descriptor.BillingPeriodStart.HasValue)
                {
                    _Writer.WriteElementString("cbc", "StartDate", _formatDate(this._Descriptor.BillingPeriodStart.Value, false, true));
                }
                if (this._Descriptor.BillingPeriodEnd.HasValue)
                {
                    _Writer.WriteElementString("cbc", "EndDate", _formatDate(this._Descriptor.BillingPeriodEnd.Value, false, true));
                }
                if (dueDateTypeCode.HasValue)
                {
                    _Writer.WriteOptionalElementString("cbc", "DescriptionCode", UBLDateTypeCodeMapper.Map(dueDateTypeCode.Value)); // BT-8
                }

                _Writer.WriteEndElement(); // !InvoicePeriod
            }

            // OrderReference is optional
            string salesOrderId = this._Descriptor.SellerOrderReferencedDocument?.ID;
            if (!string.IsNullOrWhiteSpace(this._Descriptor.OrderNo) || !string.IsNullOrWhiteSpace(salesOrderId))
            {
                _WriteComment(_Writer, options, InvoiceCommentConstants.BuyerOrderReferencedDocumentComment);
                _Writer.WriteStartElement("cac", "OrderReference");
                // cbc:ID is mandatory in UBL; Peppol BIS 3.0 prescribes "NA" when only BT-14 is known.
                _Writer.WriteElementString("cbc", "ID", string.IsNullOrWhiteSpace(this._Descriptor.OrderNo) ? NoOrderReference : this._Descriptor.OrderNo);
                _Writer.WriteOptionalElementString("cbc", "SalesOrderID", salesOrderId); // BT-14
                _Writer.WriteEndElement(); // !OrderReference
            }

            // BillingReference
            foreach (InvoiceReferencedDocument invoiceReferencedDocument in this._Descriptor.GetInvoiceReferencedDocuments())
            {
                _Writer.WriteStartElement("cac", "BillingReference");
                _Writer.WriteStartElement("cac", "InvoiceDocumentReference");
                _Writer.WriteOptionalElementString("cbc", "ID", invoiceReferencedDocument.ID);
                if (invoiceReferencedDocument.IssueDateTime.HasValue)
                {
                    _Writer.WriteElementString("cbc", "IssueDate", _formatDate(invoiceReferencedDocument.IssueDateTime.Value, false, true));
                }
                _Writer.WriteEndElement(); // !cac:InvoiceDocumentReference
                _Writer.WriteEndElement(); // !cac:BillingReference
            }

            // DespatchDocumentReference
            if (this._Descriptor.DespatchAdviceReferencedDocument != null)
            {
                _WriteComment(_Writer, options, InvoiceCommentConstants.DespatchAdviceReferencedDocumentComment);
                _Writer.WriteStartElement("cac", "DespatchDocumentReference");
                _Writer.WriteOptionalElementString("cbc", "ID", this._Descriptor.DespatchAdviceReferencedDocument.ID);
                _Writer.WriteEndElement(); // !DespatchDocumentReference
            }

            // ReceiptDocumentReference
            if (this._Descriptor.ReceivingAdviceReferencedDocument != null)
            {
                _Writer.WriteStartElement("cac", "ReceiptDocumentReference", Profile.Comfort | Profile.Extended | Profile.XRechnung1 | Profile.XRechnung);
                _Writer.WriteOptionalElementString("cbc", "ID", this._Descriptor.ReceivingAdviceReferencedDocument.ID);
                _Writer.WriteEndElement(); // !ReceiptDocumentReference
            }

            // ContractDocumentReference
            if (this._Descriptor.ContractReferencedDocument != null)
            {
                _Writer.WriteStartElement("cac", "ContractDocumentReference");
                _Writer.WriteOptionalElementString("cbc", "ID", this._Descriptor.ContractReferencedDocument.ID);
                _Writer.WriteEndElement(); // !ContractDocumentReference
            }

            if (this._Descriptor.AdditionalReferencedDocuments.Count > 0)
            {
                foreach (AdditionalReferencedDocument document in this._Descriptor.AdditionalReferencedDocuments)
                {
                    _Writer.WriteStartElement("cac", "AdditionalDocumentReference");
                    _Writer.WriteStartElement("cbc", "ID"); // BT-18, BT-22

                    if (document.ReferenceTypeCode.HasValue)
                    {
                        _Writer.WriteAttributeString("schemeID", document.ReferenceTypeCode.Value.EnumToString()); // BT-18-1
                    }

                    _Writer.WriteValue(document.ID);
                    _Writer.WriteEndElement(); // !cbc:ID
                    if (document.TypeCode.HasValue)
                    {
                        _Writer.WriteElementString("cbc", "DocumentTypeCode", EnumExtensions.EnumToString<AdditionalReferencedDocumentTypeCode>(document.TypeCode.Value));
                    }
                    _Writer.WriteOptionalElementString("cbc", "DocumentDescription", document.Name); // BT-123

                    if (document.AttachmentBinaryObject != null || !string.IsNullOrWhiteSpace(document.URIID))
                    {
                        _Writer.WriteStartElement("cac", "Attachment");

                        if (document.AttachmentBinaryObject != null)
                        {
                            _Writer.WriteStartElement("cbc", "EmbeddedDocumentBinaryObject"); // BT-125
                            _Writer.WriteAttributeString("filename", document.Filename);
                            _Writer.WriteAttributeString("mimeCode", MimeTypeMapper.GetMimeType(document.Filename));
                            _Writer.WriteValue(Convert.ToBase64String(document.AttachmentBinaryObject));
                            _Writer.WriteEndElement(); // !cbc:EmbeddedDocumentBinaryObject
                        }

                        if (!string.IsNullOrWhiteSpace(document.URIID))
                        {
                            _Writer.WriteStartElement("cac", "ExternalReference");
                            _Writer.WriteElementString("cbc", "URI", document.URIID); // BT-124
                            _Writer.WriteEndElement(); // !cac:ExternalReference
                        }

                        _Writer.WriteEndElement(); // !cac:Attachment
                    }

                    _Writer.WriteEndElement(); // !AdditionalDocumentReference
                }
            }

            string projectId = this._Descriptor.SpecifiedProcuringProject?.ID;
            if (!string.IsNullOrWhiteSpace(projectId))
            {
                if (isInvoice)
                {
                    _Writer.WriteStartElement("cac", "ProjectReference");
                    _Writer.WriteElementString("cbc", "ID", projectId);
                    _Writer.WriteEndElement(); // !ProjectReference
                }
                else
                {
                    _Writer.WriteStartElement("cac", "AdditionalDocumentReference");
                    _Writer.WriteElementString("cbc", "ID", projectId);
                    // BT-11 uses document type code 50 on credit notes.
                    _Writer.WriteElementString("cbc", "DocumentTypeCode", AdditionalReferencedDocumentTypeCode.PriceSalesCatalogueResponse.EnumToString());
                    _Writer.WriteEndElement(); // !AdditionalDocumentReference
                }
            }


            #region SellerTradeParty

            // AccountingSupplierParty = PartyTypes.SellerTradeParty
            _WriteComment(_Writer, options, InvoiceCommentConstants.SellerTradePartyComment);
            _writeOptionalParty(_Writer, PartyTypes.SellerTradeParty, this._Descriptor.Seller, this._Descriptor.SellerContact, this._Descriptor.SellerElectronicAddress, this._Descriptor.SellerTaxRegistration);
            #endregion

            #region BuyerTradeParty
            //AccountingCustomerParty = PartyTypes.BuyerTradeParty
            _WriteComment(_Writer, options, InvoiceCommentConstants.BuyerTradePartyComment);
            _writeOptionalParty(_Writer, PartyTypes.BuyerTradeParty, this._Descriptor.Buyer, this._Descriptor.BuyerContact, this._Descriptor.BuyerElectronicAddress, this._Descriptor.BuyerTaxRegistration);
            #endregion

            _writePayeeParty(_Writer, this._Descriptor.Payee);

            if (this._Descriptor.SellerTaxRepresentative != null)
            {
                _writeOptionalParty(_Writer, PartyTypes.SellerTaxRepresentativeTradeParty, this._Descriptor.SellerTaxRepresentative,
                    taxRegistrations: this._Descriptor.SellerTaxRepresentativeTaxRegistration);
            }

            // Delivery = ShipToTradeParty
            if ((this._Descriptor.ShipTo != null) || (this._Descriptor.ActualDeliveryDate.HasValue))
            {
                _Writer.WriteStartElement("cac", "Delivery");

                if (this._Descriptor.ActualDeliveryDate.HasValue)
                {
                    _Writer.WriteStartElement("cbc", "ActualDeliveryDate");
                    _Writer.WriteValue(_formatDate(this._Descriptor.ActualDeliveryDate.Value, false, true));
                    _Writer.WriteEndElement(); // !ActualDeliveryDate
                }

                if (this._Descriptor.ShipTo != null)
                {
                    _Writer.WriteStartElement("cac", "DeliveryLocation");

                    if (this._Descriptor.ShipTo.ID != null) // despite this is a mandatory field, the component should not throw an exception if this is not the case
                    {
                        _Writer.WriteOptionalElementString("cbc", "ID", this._Descriptor.ShipTo.ID.ID);
                    }
                    _Writer.WriteStartElement("cac", "Address");
                    _Writer.WriteOptionalElementString("cbc", "StreetName", this._Descriptor.ShipTo.Street);
                    _Writer.WriteOptionalElementString("cbc", "AdditionalStreetName", this._Descriptor.ShipTo.AddressLine3);
                    _Writer.WriteOptionalElementString("cbc", "CityName", this._Descriptor.ShipTo.City);
                    _Writer.WriteOptionalElementString("cbc", "PostalZone", this._Descriptor.ShipTo.Postcode);
                    _Writer.WriteOptionalElementString("cbc", "CountrySubentity", this._Descriptor.ShipTo.CountrySubdivisionName);
                    _Writer.WriteStartElement("cac", "Country");
                    if (this._Descriptor.ShipTo.Country.HasValue)
                    {
                        _Writer.WriteElementString("cbc", "IdentificationCode", this._Descriptor.ShipTo.Country.Value.EnumToString());
                    }
                    _Writer.WriteEndElement(); // !Country
                    _Writer.WriteEndElement(); // !Address
                    _Writer.WriteEndElement(); // !DeliveryLocation

                    if (!string.IsNullOrWhiteSpace(this._Descriptor.ShipTo.Name))
                    {
                        _Writer.WriteStartElement("cac", "DeliveryParty");
                        _Writer.WriteStartElement("cac", "PartyName");
                        _Writer.WriteStartElement("cbc", "Name");
                        _Writer.WriteValue(this._Descriptor.ShipTo.Name);
                        _Writer.WriteEndElement(); // !Name
                        _Writer.WriteEndElement(); // !PartyName
                        _Writer.WriteEndElement(); // !DeliveryParty
                    }
                }

                _Writer.WriteEndElement(); // !Delivery
            }

            // PaymentMeans
            _WriteComment(_Writer, options, InvoiceCommentConstants.ApplicableHeaderTradeSettlementComment);
            DateTime? creditNoteDueDate = isInvoice ? null : dueDate;
            PaymentMeansTypeCodes? paymentCode = this._Descriptor.PaymentMeans?.TypeCode;
            if (!paymentCode.HasValue && creditNoteDueDate.HasValue)
            {
                // UBL requires a payment means code even when only the due date is known.
                paymentCode = PaymentMeansTypeCodes.InstrumentNotDefined;
            }

            void WritePaymentMeansStart()
            {
                _Writer.WriteStartElement("cac", "PaymentMeans");
                if (paymentCode.HasValue)
                {
                    _Writer.WriteElementString("cbc", "PaymentMeansCode", paymentCode.Value.EnumToString());
                }

                if (creditNoteDueDate.HasValue)
                {
                    _Writer.WriteElementString("cbc", "PaymentDueDate", _formatDate(creditNoteDueDate.Value, false, true));
                    creditNoteDueDate = null;
                }

                if (paymentCode.HasValue)
                {
                    _Writer.WriteOptionalElementString("cbc", "PaymentID", this._Descriptor.PaymentReference);
                }
            }

            void WriteCardAccount()
            {
                var card = this._Descriptor.PaymentMeans?.FinancialCard;
                if (paymentCode.HasValue && card != null)
                {
                    _Writer.WriteStartElement("cac", "CardAccount");
                    _Writer.WriteElementString("cbc", "PrimaryAccountNumberID", card.Id);
                    _Writer.WriteOptionalElementString("cbc", "HolderName", card.CardholderName);
                    _Writer.WriteEndElement(); // !CardAccount
                }
            }

            if (!this._Descriptor.AnyCreditorFinancialAccount() && !this._Descriptor.AnyDebitorFinancialAccount())
            {
                if (paymentCode.HasValue)
                {
                    _WriteComment(_Writer, options, InvoiceCommentConstants.SpecifiedTradeSettlementPaymentMeansComment);
                    WritePaymentMeansStart();
                    WriteCardAccount();
                    _Writer.WriteEndElement(); // !PaymentMeans
                }
            }
            else
            {
                foreach (BankAccount account in this._Descriptor.GetCreditorFinancialAccounts())
                {
                    _WriteComment(_Writer, options, InvoiceCommentConstants.SpecifiedTradeSettlementPaymentMeansComment);
                    WritePaymentMeansStart();
                    WriteCardAccount();

                    // PayeeFinancialAccount
                    _Writer.WriteStartElement("cac", "PayeeFinancialAccount");
                    _Writer.WriteElementString("cbc", "ID", account.IBAN);
                    _Writer.WriteOptionalElementString("cbc", "Name", account.Name);

                    if (!string.IsNullOrWhiteSpace(account.BIC))
                    {
                        _Writer.WriteStartElement("cac", "FinancialInstitutionBranch");
                        _Writer.WriteElementString("cbc", "ID", account.BIC);

                        //[UBL - CR - 664] - A UBL invoice should not include the FinancialInstitutionBranch FinancialInstitution
                        //_Writer.WriteStartElement("cac", "FinancialInstitution");
                        //_Writer.WriteElementString("cbc", "Name", account.BankName);

                        //_Writer.WriteEndElement(); // !FinancialInstitution
                        _Writer.WriteEndElement(); // !FinancialInstitutionBranch
                    }

                    _Writer.WriteEndElement(); // !PayeeFinancialAccount

                    _Writer.WriteEndElement(); // !PaymentMeans
                }

                // BR-67 allows only one mandate. Use the first debtor account.
                foreach (BankAccount account in this._Descriptor.GetDebitorFinancialAccounts().Take(1))
                {
                    WritePaymentMeansStart();

                    _Writer.WriteStartElement("cac", "PaymentMandate");

                    //PEPPOL-EN16931-R061: Mandate reference MUST be provided for direct debit.
                    _Writer.WriteOptionalElementString("cbc", "ID", this._Descriptor.PaymentMeans?.SEPAMandateReference);

                    _Writer.WriteStartElement("cac", "PayerFinancialAccount");

                    _Writer.WriteElementString("cbc", "ID", account.IBAN);

                    //[UBL-CR-440]-A UBL invoice should not include the PaymentMeans PaymentMandate PayerFinancialAccount Name
                    //_Writer.WriteElementString("cbc", "Name", account.Name);

                    //[UBL-CR-446]-A UBL invoice should not include the PaymentMeans PaymentMandate PayerFinancialAccount FinancialInstitutionBranch
                    //_Writer.WriteStartElement("cac", "FinancialInstitutionBranch");
                    //_Writer.WriteElementString("cbc", "ID", account.BIC);

                    //[UBL - CR - 664] - A UBL invoice should not include the FinancialInstitutionBranch FinancialInstitution
                    //_Writer.WriteStartElement("cac", "FinancialInstitution");
                    //_Writer.WriteElementString("cbc", "Name", account.BankName);

                    //_Writer.WriteEndElement(); // !FinancialInstitution
                    //_Writer.WriteEndElement(); // !FinancialInstitutionBranch

                    _Writer.WriteEndElement(); // !PayerFinancialAccount
                    _Writer.WriteEndElement(); // !PaymentMandate

                    _Writer.WriteEndElement(); // !PaymentMeans
                }
            }

            // PaymentTerms (optional)
            if (this._Descriptor.GetTradePaymentTerms().Where(x => !string.IsNullOrEmpty(x.Description)).ToList().Count > 0)
            {
                _Writer.WriteStartElement("cac", "PaymentTerms");

                if (this._Descriptor.GetTradePaymentTerms().Any(x => !string.IsNullOrWhiteSpace(x.Description)))
                {
                    _Writer.WriteStartElement("cbc", "Note");

                    foreach (PaymentTerms paymentTerms in this._Descriptor.GetTradePaymentTerms().Where(x => !string.IsNullOrEmpty(x.Description)))
                    {
                        _Writer.WriteRawString("\n");
                        _Writer.WriteRawIndention();
                        _Writer.WriteValue(paymentTerms.Description);
                    }

                    _Writer.WriteRawString("\n");
                    _Writer.WriteEndElement(); // !Note()
                }

                _Writer.WriteEndElement(); // !PaymentTerms
            }

            #region AllowanceCharge
            foreach (TradeAllowance allowance in descriptor.GetTradeAllowances())
            {
                _WriteDocumentLevelAllowanceCharges(_Writer, allowance);
            } // !foreach(allowance)

            foreach (TradeCharge charge in descriptor.GetTradeCharges())
            {
                _WriteDocumentLevelAllowanceCharges(_Writer, charge);
            } // !foreach(charge)            
            #endregion

            // Tax Total
            if (this._Descriptor.AnyApplicableTradeTaxes() && (this._Descriptor.TaxTotalAmount != null))
            {
                _Writer.WriteStartElement("cac", "TaxTotal");
                _writeOptionalAmount(_Writer, "cbc", "TaxAmount", this._Descriptor.TaxTotalAmount, forceCurrency: true);

                foreach (Tax tax in this._Descriptor.GetApplicableTradeTaxes())
                {
                    _WriteComment(_Writer, options, InvoiceCommentConstants.ApplicableTradeTaxComment);
                    _Writer.WriteStartElement("cac", "TaxSubtotal");
                    _writeOptionalAmount(_Writer, "cbc", "TaxableAmount", tax.BasisAmount, forceCurrency: true);
                    _writeOptionalAmount(_Writer, "cbc", "TaxAmount", tax.TaxAmount, forceCurrency: true);

                    _Writer.WriteStartElement("cac", "TaxCategory");
                    _Writer.WriteElementString("cbc", "ID", tax.CategoryCode.EnumToString());

                    if (tax.CategoryCode != TaxCategoryCodes.O) // BR-O-05
                    {
                        _Writer.WriteElementString("cbc", "Percent", _formatAdaptiveDecimal(tax.Percent));
                    }

                    if (_AllowsTaxExemptionReason(tax.CategoryCode))
                    {
                        if (tax.ExemptionReasonCode.HasValue)
                        {
                            _Writer.WriteElementString("cbc", "TaxExemptionReasonCode", tax.ExemptionReasonCode.Value.EnumToString());
                        }
                        _Writer.WriteOptionalElementString("cbc", "TaxExemptionReason", tax.ExemptionReason);
                    }
                    _Writer.WriteStartElement("cac", "TaxScheme");
                    _Writer.WriteElementString("cbc", "ID", tax.TypeCode.EnumToString());
                    _Writer.WriteEndElement(); // !TaxScheme

                    _Writer.WriteEndElement(); // !TaxCategory
                    _Writer.WriteEndElement(); // !TaxSubtotal
                }

                _Writer.WriteEndElement(); // !TaxTotal
            }

            if (writeAccountingCurrency)
            {
                // BT-111 uses a separate TaxTotal group without TaxSubtotal elements.
                // BR-CO-14: Der Buchungswährungsbetrag darf nicht gegen die BT-110-Aufschlüsselung geprüft werden.
                _Writer.WriteStartElement("cac", "TaxTotal");
                _Writer.WriteStartElement("cbc", "TaxAmount");
                _Writer.WriteAttributeString("currencyID", this._Descriptor.TaxCurrency.Value.EnumToString());
                _Writer.WriteValue(_formatDecimal(this._Descriptor.TaxTotalAmountInAccountingCurrency.Value));
                _Writer.WriteEndElement(); // !TaxAmount
                _Writer.WriteEndElement(); // !TaxTotal
            }

            _WriteComment(_Writer, options, InvoiceCommentConstants.SpecifiedTradeSettlementHeaderMonetarySummationComment);
            _Writer.WriteStartElement("cac", "LegalMonetaryTotal");
            _writeOptionalAmount(_Writer, "cbc", "LineExtensionAmount", this._Descriptor.LineTotalAmount, forceCurrency: true);
            _writeOptionalAmount(_Writer, "cbc", "TaxExclusiveAmount", this._Descriptor.TaxBasisAmount, forceCurrency: true);
            _writeOptionalAmount(_Writer, "cbc", "TaxInclusiveAmount", this._Descriptor.GrandTotalAmount, forceCurrency: true);
            _writeOptionalAmount(_Writer, "cbc", "AllowanceTotalAmount", this._Descriptor.AllowanceTotalAmount, forceCurrency: true);
            _writeOptionalAmount(_Writer, "cbc", "ChargeTotalAmount", this._Descriptor.ChargeTotalAmount, forceCurrency: true);
            //_writeOptionalAmount(_Writer, "cbc", "TaxAmount", this._Descriptor.TaxTotalAmount, forceCurrency: true);
            _writeOptionalAmount(_Writer, "cbc", "PrepaidAmount", this._Descriptor.TotalPrepaidAmount, forceCurrency: true);
            _writeOptionalAmount(_Writer, "cbc", "PayableRoundingAmount", this._Descriptor.RoundingAmount, forceCurrency: true);
            _writeOptionalAmount(_Writer, "cbc", "PayableAmount", this._Descriptor.DuePayableAmount, forceCurrency: true);            
            _Writer.WriteEndElement(); //!LegalMonetaryTotal            

            foreach (TradeLineItem tradeLineItem in this._Descriptor.GetTradeLineItems())
            {
                //Skip items with parent line id because these are written recursively in the _WriteTradeLineItem method
                if (String.IsNullOrEmpty(tradeLineItem.AssociatedDocument.ParentLineID))
                {
                    _WriteComment(_Writer, options, InvoiceCommentConstants.IncludedSupplyChainTradeLineItemComment);
                    _WriteTradeLineItem(tradeLineItem, isInvoice, options);
                }
            }


            _Writer.WriteEndDocument(); //Invoice
            _Writer.Dispose(); // flushes; the target stream stays open

            if (stream.CanSeek)
            {
                stream.Seek(streamPosition, SeekOrigin.Begin);
            }

        }


        private void _WriteDocumentLevelAllowanceCharges(ProfileAwareXmlTextWriter writer, AbstractTradeAllowanceCharge tradeAllowanceCharge)
        {
            if (tradeAllowanceCharge == null)
            {
                return;
            }

            _Writer.WriteStartElement("cac", "AllowanceCharge");

            _Writer.WriteElementString("cbc", "ChargeIndicator", tradeAllowanceCharge.ChargeIndicator ? "true" : "false");

            if ((tradeAllowanceCharge is TradeAllowance allowance) && (allowance.ReasonCode != null))
            {
                _Writer.WriteStartElement("cbc", "AllowanceChargeReasonCode"); // BT-97                
                string s = EnumExtensions.EnumToString<AllowanceReasonCodes>(allowance.ReasonCode);
                _Writer.WriteValue(EnumExtensions.EnumToString<AllowanceReasonCodes>(allowance.ReasonCode));
                _Writer.WriteEndElement();
            }
            else if ((tradeAllowanceCharge is TradeCharge charge) && (charge.ReasonCode != null))
            {
                _Writer.WriteStartElement("cbc", "AllowanceChargeReasonCode"); // BT-104
                _Writer.WriteValue(EnumExtensions.EnumToString<ChargeReasonCodes>(charge.ReasonCode));
                _Writer.WriteEndElement();
            }

            if (!string.IsNullOrWhiteSpace(tradeAllowanceCharge.Reason))
            {
                _Writer.WriteStartElement("cbc", "AllowanceChargeReason"); // BT-97 / BT-104
                _Writer.WriteValue(tradeAllowanceCharge.Reason);
                _Writer.WriteEndElement();
            }

            if (tradeAllowanceCharge.ChargePercentage.HasValue && tradeAllowanceCharge.BasisAmount != null)
            {
                _Writer.WriteStartElement("cbc", "MultiplierFactorNumeric");
                _Writer.WriteValue(_formatAdaptiveDecimal(tradeAllowanceCharge.ChargePercentage.Value));
                _Writer.WriteEndElement();
            }

            _Writer.WriteStartElement("cbc", "Amount"); // BT-92 / BT-99
            _Writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
            _Writer.WriteValue(_formatDecimal(tradeAllowanceCharge.ActualAmount));
            _Writer.WriteEndElement();

            if (tradeAllowanceCharge.BasisAmount != null)
            {
                _Writer.WriteStartElement("cbc", "BaseAmount"); // BT-93 / BT-100
                _Writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
                _Writer.WriteValue(_formatDecimal(tradeAllowanceCharge.BasisAmount));
                _Writer.WriteEndElement();
            }

            // Same as the CII writers: an allowance/charge without tax has no TaxCategory.
            if (tradeAllowanceCharge.Tax != null)
            {
                _Writer.WriteStartElement("cac", "TaxCategory");
                _Writer.WriteElementString("cbc", "ID", tradeAllowanceCharge.Tax.CategoryCode.EnumToString());
                _Writer.WriteElementString("cbc", "Percent", _formatAdaptiveDecimal(tradeAllowanceCharge.Tax.Percent));
                _Writer.WriteStartElement("cac", "TaxScheme");
                _Writer.WriteElementString("cbc", "ID", tradeAllowanceCharge.Tax.TypeCode.EnumToString());
                _Writer.WriteEndElement(); // cac:TaxScheme
                _Writer.WriteEndElement(); // cac:TaxCategory
            }

            _Writer.WriteEndElement(); // !AllowanceCharge()            
        } // !_WriteDocumentLevelAllowanceCharges()


        private void _WriteTradeLineItem(TradeLineItem tradeLineItem, bool isInvoice = true, InvoiceFormatOptions options = null)
        {
            if (String.IsNullOrWhiteSpace(tradeLineItem.AssociatedDocument.ParentLineID))
            {
                if (isInvoice)
                {
                    _Writer.WriteStartElement("cac", "InvoiceLine");
                }
                else
                {
                    _Writer.WriteStartElement("cac", "CreditNoteLine");
                }
            }
            else
            {
                if (isInvoice)
                {
                    _Writer.WriteStartElement("cac", "SubInvoiceLine");
                }
                else
                {
                    _Writer.WriteStartElement("cac", "SubCreditNoteLine");
                }
            }
            _Writer.WriteElementString("cbc", "ID", tradeLineItem.AssociatedDocument.LineID);

            if (tradeLineItem.AssociatedDocument?.Notes?.Count > 0)
            {
                // BT-127
                _Writer.WriteStartElement("cbc", "Note");
                _Writer.WriteValue(String.Join("\n", tradeLineItem.AssociatedDocument.Notes.Select(n => n.Content)));
                _Writer.WriteEndElement(); // cbc:Note
            }

            if (isInvoice)
            {
                _Writer.WriteStartElement("cbc", "InvoicedQuantity");
            }
            else
            {
                _Writer.WriteStartElement("cbc", "CreditedQuantity");
            }
            _Writer.WriteAttributeString("unitCode", tradeLineItem.UnitCode.EnumToString());
            _Writer.WriteValue(_formatDecimal(tradeLineItem.BilledQuantity, 4));
            _Writer.WriteEndElement(); // !InvoicedQuantity || CreditedQuantity

            _WriteComment(_Writer, options, InvoiceCommentConstants.SpecifiedTradeSettlementLineMonetarySummationComment);
            decimal lineTotalAmount = 0m;
            if (tradeLineItem.LineTotalAmount.HasValue)
            {
                lineTotalAmount = tradeLineItem.LineTotalAmount.Value;
            }
            else
            {
                lineTotalAmount = tradeLineItem.NetUnitPrice * tradeLineItem.BilledQuantity;
                if (tradeLineItem.NetQuantity.HasValue && (tradeLineItem.NetQuantity.Value != 0))
                {
                    lineTotalAmount /= tradeLineItem.NetQuantity.Value;
                }
            }
            _Writer.WriteStartElement("cbc", "LineExtensionAmount");
            _Writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
            _Writer.WriteValue(_formatDecimal(lineTotalAmount));
            _Writer.WriteEndElement(); // cbc:LineExtensionAmount

            _Writer.WriteOptionalElementString("cbc", "AccountingCost", // BT-133, 0..1
                tradeLineItem.ReceivableSpecifiedTradeAccountingAccounts?.FirstOrDefault(a => !string.IsNullOrWhiteSpace(a.TradeAccountID))?.TradeAccountID);

            if (tradeLineItem.BillingPeriodStart.HasValue || tradeLineItem.BillingPeriodEnd.HasValue)
            {
                _Writer.WriteStartElement("cac", "InvoicePeriod");

                if (tradeLineItem.BillingPeriodStart.HasValue)
                {
                    _Writer.WriteElementString("cbc", "StartDate", _formatDate(tradeLineItem.BillingPeriodStart.Value, false, true));
                }

                if (tradeLineItem.BillingPeriodEnd.HasValue)
                {
                    _Writer.WriteElementString("cbc", "EndDate", _formatDate(tradeLineItem.BillingPeriodEnd.Value, false, true));
                }

                _Writer.WriteEndElement(); // !InvoicePeriod
            }

            if (!string.IsNullOrWhiteSpace(tradeLineItem.BuyerOrderReferencedDocument?.LineID))
            {
                _Writer.WriteStartElement("cac", "OrderLineReference");
                _Writer.WriteElementString("cbc", "LineID", tradeLineItem.BuyerOrderReferencedDocument.LineID); // BT-132
                _Writer.WriteEndElement(); // !OrderLineReference
            }

            foreach (AdditionalReferencedDocument document in tradeLineItem.AdditionalReferencedDocuments
                .Where(d => d.TypeCode == AdditionalReferencedDocumentTypeCode.InvoiceDataSheet))
            {
                _Writer.WriteStartElement("cac", "DocumentReference");
                _Writer.WriteStartElement("cbc", "ID"); // BT-128

                if (document.ReferenceTypeCode.HasValue)
                {
                    _Writer.WriteAttributeString("schemeID", document.ReferenceTypeCode.Value.EnumToString()); // BT-128-1
                }

                _Writer.WriteValue(document.ID);
                _Writer.WriteEndElement(); // !cbc:ID
                _Writer.WriteElementString("cbc", "DocumentTypeCode", document.TypeCode.Value.EnumToString());
                _Writer.WriteOptionalElementString("cbc", "DocumentDescription", document.Name);

                _Writer.WriteEndElement(); // !DocumentReference
            }

            foreach (var specifiedTradeAllowanceCharge in tradeLineItem.GetSpecifiedTradeAllowances())
            {
                _WriteItemLevelSpecifiedTradeAllowanceCharge(specifiedTradeAllowanceCharge);
            }

            foreach (var specifiedTradeAllowanceCharge in tradeLineItem.GetSpecifiedTradeCharges())
            {
                _WriteItemLevelSpecifiedTradeAllowanceCharge(specifiedTradeAllowanceCharge);
            }

            _Writer.WriteStartElement("cac", "Item");

            _Writer.WriteOptionalElementString("cbc", "Description", tradeLineItem.Description);
            _Writer.WriteElementString("cbc", "Name", tradeLineItem.Name);

            if (!string.IsNullOrWhiteSpace(tradeLineItem.BuyerAssignedID))
            {
                _Writer.WriteStartElement("cac", "BuyersItemIdentification");
                _Writer.WriteElementString("cbc", "ID", tradeLineItem.BuyerAssignedID);
                _Writer.WriteEndElement(); //!BuyersItemIdentification
            }

            if (!string.IsNullOrWhiteSpace(tradeLineItem.SellerAssignedID))
            {
                _Writer.WriteStartElement("cac", "SellersItemIdentification");
                _Writer.WriteElementString("cbc", "ID", tradeLineItem.SellerAssignedID);
                _Writer.WriteEndElement(); //!SellersItemIdentification
            }

            if (!string.IsNullOrWhiteSpace(tradeLineItem.GlobalID?.ID))
            {
                _Writer.WriteStartElement("cac", "StandardItemIdentification");
                _Writer.WriteStartElement("cbc", "ID"); // BT-157
                if (!string.IsNullOrWhiteSpace(tradeLineItem.GlobalID.GetSchemeID()))
                {
                    _Writer.WriteAttributeString("schemeID", tradeLineItem.GlobalID.GetSchemeID()); // BT-157-1
                }
                _Writer.WriteValue(tradeLineItem.GlobalID.ID);
                _Writer.WriteEndElement(); // !ID
                _Writer.WriteEndElement(); //!StandardItemIdentification
            }

            if (tradeLineItem.OriginTradeCountry.HasValue)
            {
                _Writer.WriteStartElement("cac", "OriginCountry");
                _Writer.WriteElementString("cbc", "IdentificationCode", tradeLineItem.OriginTradeCountry.Value.EnumToString()); // BT-159
                _Writer.WriteEndElement(); //!OriginCountry
            }

            _writeIncludedReferencedProducts(_Writer, tradeLineItem.IncludedReferencedProducts);
            _WriteCommodityClassification(_Writer, tradeLineItem.GetDesignatedProductClassifications());

            //[UBL-SR-48] - Invoice lines shall have one and only one classified tax category.
            _Writer.WriteStartElement("cac", "ClassifiedTaxCategory");
            _Writer.WriteElementString("cbc", "ID", tradeLineItem.TaxCategoryCode.EnumToString());
            _Writer.WriteElementString("cbc", "Percent", _formatAdaptiveDecimal(tradeLineItem.TaxPercent));

            _Writer.WriteStartElement("cac", "TaxScheme");
            _Writer.WriteElementString("cbc", "ID", tradeLineItem.TaxType.EnumToString());
            _Writer.WriteEndElement();// !TaxScheme

            _Writer.WriteEndElement();// !ClassifiedTaxCategory

            _writeApplicableProductCharacteristics(_Writer, tradeLineItem.ApplicableProductCharacteristics);

            _Writer.WriteEndElement(); //!Item

            _Writer.WriteStartElement("cac", "Price");  // BG-29

            _WriteComment(_Writer, options, InvoiceCommentConstants.NetPriceProductTradePriceComment);
            _Writer.WriteStartElement("cbc", "PriceAmount");
            _Writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
            // UBL-DT-01 explicitly excempts the price amount from the 2 decimal rule for amount elements,
            // thus allowing for 4 decimal places (needed for e.g. fuel prices)
            _Writer.WriteValue(_formatDecimal(tradeLineItem.NetUnitPrice, 4));
            _Writer.WriteEndElement();

            if (tradeLineItem.NetQuantity.HasValue)
            {
                _Writer.WriteStartElement("cbc", "BaseQuantity"); // BT-149
                _Writer.WriteAttributeString("unitCode", tradeLineItem.UnitCode.EnumToString()); // BT-150
                _Writer.WriteValue(_formatDecimal(tradeLineItem.NetQuantity, 4));
                _Writer.WriteEndElement();
            }

            // Only one price allowance possible in UBL; it carries the gross price (BT-148).
            // Like the CII writer for XRechnung (PEPPOL-EN16931-R046), the gross price is written only together with a price discount.
            AbstractTradeAllowanceCharge priceAllowanceCharge = tradeLineItem.GetTradeAllowanceCharges().FirstOrDefault();
            if (priceAllowanceCharge != null)
            {
                _Writer.WriteStartElement("cac", "AllowanceCharge");
                _Writer.WriteElementString("cbc", "ChargeIndicator", priceAllowanceCharge is TradeCharge ? "true" : "false");

                _Writer.WriteStartElement("cbc", "Amount"); // BT-147
                _Writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
                _Writer.WriteValue(_formatDecimal(priceAllowanceCharge.ActualAmount));
                _Writer.WriteEndElement();

                // BT-148 is the gross price itself; the allowance basis is only the fallback
                decimal? grossUnitPrice = tradeLineItem.GrossUnitPrice ?? priceAllowanceCharge.BasisAmount;
                if (grossUnitPrice.HasValue) // BT-148 is optional
                {
                    _Writer.WriteStartElement("cbc", "BaseAmount"); // BT-148
                    _Writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
                    _Writer.WriteValue(_formatDecimal(grossUnitPrice.Value, 4));
                    _Writer.WriteEndElement();
                }

                _Writer.WriteEndElement(); // !AllowanceCharge()
            }

            _Writer.WriteEndElement(); //!Price

            // TODO Add Tax Information for the tradeline item

            //Write sub invoice lines recursively
            foreach (TradeLineItem subTradeLineItem in this._Descriptor.GetTradeLineItems().Where(t => t.AssociatedDocument.ParentLineID == tradeLineItem.AssociatedDocument.LineID))
            {
                _WriteTradeLineItem(subTradeLineItem, isInvoice, options);
            }

            _Writer.WriteEndElement(); //!InvoiceLine
        }

        private void _WriteItemLevelSpecifiedTradeAllowanceCharge(AbstractTradeAllowanceCharge specifiedTradeAllowanceCharge)
        {
            _Writer.WriteStartElement("cac", "AllowanceCharge");
            _Writer.WriteElementString("cbc", "ChargeIndicator",
                specifiedTradeAllowanceCharge.ChargeIndicator ? "true" : "false"); // BG-28-0
            switch (specifiedTradeAllowanceCharge)
            {
                case TradeAllowance allowance when allowance.ReasonCode != null:
                    _Writer.WriteOptionalElementString("cbc", "AllowanceChargeReasonCode", allowance.ReasonCode.EnumToString()); // BT-140
                    break;
                case TradeCharge charge when charge.ReasonCode != null:
                    _Writer.WriteOptionalElementString("cbc", "AllowanceChargeReasonCode", charge.ReasonCode.EnumToString()); // BT-145
                    break;
            }

            _Writer.WriteOptionalElementString("cbc", "AllowanceChargeReason",
                specifiedTradeAllowanceCharge.Reason); // BT-139, BT-144

            if (specifiedTradeAllowanceCharge.ChargePercentage.HasValue)
            {
                _Writer.WriteOptionalElementString("cbc", "MultiplierFactorNumeric",
                    _formatAdaptiveDecimal(specifiedTradeAllowanceCharge.ChargePercentage));
            }

            _Writer.WriteStartElement("cbc", "Amount");
            _Writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
            _Writer.WriteValue(_formatDecimal(specifiedTradeAllowanceCharge.ActualAmount));
            _Writer.WriteEndElement(); // !Amount
            if (specifiedTradeAllowanceCharge.BasisAmount.HasValue)
            {
                _Writer.WriteStartElement("cbc", "BaseAmount"); // BT-137, BT-142
                _Writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
                _Writer.WriteValue(_formatDecimal(specifiedTradeAllowanceCharge.BasisAmount));
                _Writer.WriteEndElement(); // !BaseAmount
            }

            _Writer.WriteEndElement(); // !AllowanceCharge
        }


        private void _WriteCommodityClassification(ProfileAwareXmlTextWriter writer, List<DesignatedProductClassification> designatedProductClassifications)
        {
            if ((designatedProductClassifications == null) || (designatedProductClassifications.Count == 0))
            {
                return;
            }

            foreach (DesignatedProductClassification classification in designatedProductClassifications)
            {
                if (classification.ListID == null)
                {
                    continue;
                }

                writer.WriteStartElement("cac", "CommodityClassification");
                writer.WriteStartElement("cbc", "ItemClassificationCode"); // BT-158
                _Writer.WriteAttributeString("listID", classification.ListID.EnumToString()); // BT-158-1

                if (!String.IsNullOrWhiteSpace(classification.ListVersionID))
                {
                    _Writer.WriteAttributeString("listVersionID", classification.ListVersionID); // BT-158-2
                }

                // no name attribute in Peppol Billing!
                writer.WriteValue(classification.ClassCode, profile: ALL_PROFILES);

                writer.WriteEndElement(); // !ItemClassificationCode
                writer.WriteEndElement(); // !CommodityClassification
            }
        } // !_WriteCommodityClassification()


        private void _writeOptionalParty(ProfileAwareXmlTextWriter writer, PartyTypes partyType, Party party, Contact contact = null, ElectronicAddress ElectronicAddress = null, List<TaxRegistration> taxRegistrations = null)
        {
            // filter according to https://github.com/stephanstapel/ZUGFeRD-csharp/pull/221
            switch (partyType)
            {
                case PartyTypes.Unknown:
                    return;
                case PartyTypes.SellerTradeParty:
                    break;
                case PartyTypes.BuyerTradeParty:
                    break;
                case PartyTypes.SellerTaxRepresentativeTradeParty:
                    break;
                case PartyTypes.ShipFromTradeParty:
                    return;
                case PartyTypes.ShipToTradeParty: // ship to trade party/ cac:Delivery has very minimized information, thus generic _writeOptionalParty() cannot be used
                    return;
                default:
                    return;
            }

            if (party != null)
            {
                switch (partyType)
                {
                    case PartyTypes.SellerTradeParty:
                        writer.WriteStartElement("cac", "AccountingSupplierParty", this._Descriptor.Profile);
                        break;
                    case PartyTypes.BuyerTradeParty:
                        writer.WriteStartElement("cac", "AccountingCustomerParty", this._Descriptor.Profile);
                        break;
                    case PartyTypes.SellerTaxRepresentativeTradeParty:
                        writer.WriteStartElement("cac", "TaxRepresentativeParty", this._Descriptor.Profile);
                        break;
                        //case PartyTypes.ShipToTradeParty:
                        //    writer.WriteStartElement("ram", "ShipToTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.UltimateShipToTradeParty:
                        //    writer.WriteStartElement("ram", "UltimateShipToTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.ShipFromTradeParty:
                        //    writer.WriteStartElement("ram", "ShipFromTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.InvoiceeTradeParty:
                        //    writer.WriteStartElement("ram", "InvoiceeTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.PayeeTradeParty:
                        //    writer.WriteStartElement("ram", "PayeeTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.PayerTradeParty:
                        //    writer.WriteStartElement("ram", "PayerTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.SalesAgentTradeParty:
                        //    writer.WriteStartElement("ram", "SalesAgentTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.BuyerTaxRepresentativeTradeParty:
                        //    writer.WriteStartElement("ram", "BuyerTaxRepresentativeTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.ProductEndUserTradeParty:
                        //    writer.WriteStartElement("ram", "ProductEndUserTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.BuyerAgentTradeParty:
                        //    writer.WriteStartElement("ram", "BuyerAgentTradeParty", this._Descriptor.Profile);
                        //    break;
                        //case PartyTypes.InvoicerTradeParty:
                        //    writer.WriteStartElement("ram", "InvoicerTradeParty", this._Descriptor.Profile);
                        //    break;
                }

                // TaxRepresentativeParty is already of type PartyType in UBL, no nested cac:Party needed
                if (partyType != PartyTypes.SellerTaxRepresentativeTradeParty)
                    writer.WriteStartElement("cac", "Party", this._Descriptor.Profile);

                if (!String.IsNullOrWhiteSpace(ElectronicAddress?.Address))
                {
                    writer.WriteStartElement("cbc", "EndpointID");
                    writer.WriteAttributeString("schemeID", ElectronicAddress.GetSchemeID());
                    writer.WriteValue(ElectronicAddress.Address);
                    writer.WriteEndElement();
                }

                if (partyType == PartyTypes.SellerTradeParty)
                {
                    // This is the identification of the seller, not the buyer
                    if (!string.IsNullOrWhiteSpace(this._Descriptor.PaymentMeans?.SEPACreditorIdentifier))
                    {
                        writer.WriteStartElement("cac", "PartyIdentification");
                        writer.WriteStartElement("cbc", "ID"); // BT-90
                        writer.WriteAttributeString("schemeID", "SEPA");
                        writer.WriteValue(this._Descriptor.PaymentMeans.SEPACreditorIdentifier);
                        writer.WriteEndElement();//!ID
                        writer.WriteEndElement();//!PartyIdentification
                    }
                    // no 'else' because the cardinality is 0..n
                    if ((party.ID != null) && (!String.IsNullOrWhiteSpace(party.ID.ID)))
                    {
                        writer.WriteStartElement("cac", "PartyIdentification");
                        writer.WriteStartElement("cbc", "ID"); // BT-29
                        // 'SchemeID' is optional
                        if (!String.IsNullOrWhiteSpace(party.ID.GetSchemeID()))
                        {
                            writer.WriteAttributeString("schemeID", party.ID.GetSchemeID());
                        }
                        writer.WriteValue(party.ID.ID);
                        writer.WriteEndElement();//!ID
                        writer.WriteEndElement();//!PartyIdentification
                    }
                }
                else if (partyType == PartyTypes.BuyerTradeParty)
                {
                    if ((party.GlobalID != null) && (!String.IsNullOrWhiteSpace(party.GlobalID.ID)))
                    {
                        writer.WriteStartElement("cac", "PartyIdentification");
                        writer.WriteStartElement("cbc", "ID");

                        if (!String.IsNullOrWhiteSpace(party.GlobalID.GetSchemeID()))
                        {
                            writer.WriteAttributeString("schemeID", party.GlobalID.GetSchemeID());
                        }
                        writer.WriteValue(party.GlobalID.ID);
                        writer.WriteEndElement();//!ID
                        writer.WriteEndElement();//!PartyIdentification
                    }
                    else if ((party.ID != null) && (!String.IsNullOrWhiteSpace(party.ID.ID)))
                    {
                        writer.WriteStartElement("cac", "PartyIdentification");
                        writer.WriteStartElement("cbc", "ID");

                        if (!String.IsNullOrWhiteSpace(party.ID.GetSchemeID()))
                        {
                            writer.WriteAttributeString("schemeID", party.ID.GetSchemeID());
                        }

                        writer.WriteValue(party.ID.ID);
                        writer.WriteEndElement();//!ID
                        writer.WriteEndElement();//!PartyIdentification
                    }
                }

                bool isTaxRepresentative = partyType == PartyTypes.SellerTaxRepresentativeTradeParty;
                string partyName = isTaxRepresentative && !string.IsNullOrWhiteSpace(party.Name)
                    ? party.Name
                    : party.SpecifiedLegalOrganization?.TradingBusinessName;
                if (!string.IsNullOrWhiteSpace(partyName))
                {
                    writer.WriteStartElement("cac", "PartyName");
                    writer.WriteElementString("cbc", "Name", partyName);
                    writer.WriteEndElement(); // !PartyName
                }

                writer.WriteStartElement("cac", "PostalAddress");
                _Writer.WriteOptionalElementString("cbc", "StreetName", party.Street);
                _Writer.WriteOptionalElementString("cbc", "AdditionalStreetName", party.Street2);
                if (!string.IsNullOrWhiteSpace(party.AddressLine3))
                {
                    writer.WriteStartElement("cac", "AddressLine");
                    _Writer.WriteOptionalElementString("cbc", "Line", party.AddressLine3);
                    writer.WriteEndElement(); //!AddressLine
                }
                _Writer.WriteElementString("cbc", "CityName", party.City);
                _Writer.WriteElementString("cbc", "PostalZone", party.Postcode);
                _Writer.WriteOptionalElementString("cbc", "CountrySubentity", party.CountrySubdivisionName);

                writer.WriteStartElement("cac", "Country");
                if (party.Country.HasValue)
                {
                    _Writer.WriteElementString("cbc", "IdentificationCode", party.Country.Value.EnumToString());
                }
                writer.WriteEndElement(); //!Country

                writer.WriteEndElement(); //!PostalTradeAddress


                if (taxRegistrations != null)
                {
                    IEnumerable<TaxRegistration> registrations = taxRegistrations;
                    if (partyType == PartyTypes.BuyerTradeParty || isTaxRepresentative)
                    {
                        registrations = registrations.Where(t => t.SchemeID == TaxRegistrationSchemeID.VA && !string.IsNullOrWhiteSpace(t.No)).Take(1);
                    }

                    foreach (var tax in registrations)
                    {
                        _Writer.WriteStartElement("cac", "PartyTaxScheme");
                        _Writer.WriteElementString("cbc", "CompanyID", tax.No);
                        _Writer.WriteStartElement("cac", "TaxScheme");
                        _Writer.WriteElementString("cbc", "ID", UBLTaxRegistrationSchemeIDMapper.Map(tax.SchemeID));
                        _Writer.WriteEndElement(); //!TaxScheme
                        _Writer.WriteEndElement(); //!PartyTaxScheme
                    }
                }
                
                if (!isTaxRepresentative &&
                    (party.SpecifiedLegalOrganization != null || !string.IsNullOrWhiteSpace(party.Description) || !string.IsNullOrWhiteSpace(party.Name)))
                {
                    writer.WriteStartElement("cac", "PartyLegalEntity");

                    if ((party.SpecifiedLegalOrganization != null) || !String.IsNullOrWhiteSpace(party.Name))
                    {
                        writer.WriteOptionalElementString("cbc", "RegistrationName", party.Name);

                        if (party.SpecifiedLegalOrganization?.ID != null && !String.IsNullOrWhiteSpace(party.SpecifiedLegalOrganization.ID.ID))
                        {
                            //Party legal registration identifier (BT-30)
                            _Writer.WriteStartElement("cbc", "CompanyID");

                            if (!String.IsNullOrWhiteSpace(party.SpecifiedLegalOrganization.ID.GetSchemeID()))
                            {
                                _Writer.WriteAttributeString("schemeID", party.SpecifiedLegalOrganization.ID.GetSchemeID());
                            }
                            _Writer.WriteValue(party.SpecifiedLegalOrganization.ID.ID);
                            _Writer.WriteEndElement(); // !CompanyID
                        }
                    }

                    //Party additional legal information (BT-33)
                    _Writer.WriteOptionalElementString("cbc", "CompanyLegalForm", party.Description);

                    writer.WriteEndElement(); //!PartyLegalEntity
                }

                if (contact != null)
                {
                    writer.WriteStartElement("cac", "Contact");
                    string contactPoint = string.IsNullOrWhiteSpace(contact.Name) ? contact.OrgUnit : contact.Name;
                    writer.WriteOptionalElementString("cbc", "Name", contactPoint);
                    writer.WriteOptionalElementString("cbc", "Telephone", contact.PhoneNo);
                    writer.WriteOptionalElementString("cbc", "ElectronicMail", contact.EmailAddress);
                    writer.WriteEndElement(); // !Contact
                }

                if (partyType != PartyTypes.SellerTaxRepresentativeTradeParty)
                    writer.WriteEndElement(); //!Party
                _Writer.WriteEndElement(); //!*TradeParty
            }
        } // !_writeOptionalParty()

        /// <summary>
        /// BG-10: EN 16931-3-2 maps only BT-59, BT-60 and BT-61; Peppol forbids EndpointID and advises against an address.
        /// </summary>
        private static void _writePayeeParty(ProfileAwareXmlTextWriter writer, Party payee)
        {
            if (payee == null)
            {
                return;
            }

            writer.WriteStartElement("cac", "PayeeParty");

            GlobalID identifier = !String.IsNullOrWhiteSpace(payee.GlobalID?.ID) ? payee.GlobalID : payee.ID;
            if (!String.IsNullOrWhiteSpace(identifier?.ID))
            {
                writer.WriteStartElement("cac", "PartyIdentification");
                writer.WriteStartElement("cbc", "ID"); // BT-60
                if (!String.IsNullOrWhiteSpace(identifier.GetSchemeID()))
                {
                    writer.WriteAttributeString("schemeID", identifier.GetSchemeID()); // BT-60-1
                }
                writer.WriteValue(identifier.ID);
                writer.WriteEndElement(); // !ID
                writer.WriteEndElement(); // !PartyIdentification
            }

            writer.WriteStartElement("cac", "PartyName");
            writer.WriteElementString("cbc", "Name", payee.Name ?? String.Empty); // BT-59, mandatory in BG-10
            writer.WriteEndElement(); // !PartyName

            GlobalID legalId = payee.SpecifiedLegalOrganization?.ID;
            if (!String.IsNullOrWhiteSpace(legalId?.ID))
            {
                writer.WriteStartElement("cac", "PartyLegalEntity");
                writer.WriteStartElement("cbc", "CompanyID"); // BT-61
                if (!String.IsNullOrWhiteSpace(legalId.GetSchemeID()))
                {
                    writer.WriteAttributeString("schemeID", legalId.GetSchemeID()); // BT-61-1
                }
                writer.WriteValue(legalId.ID);
                writer.WriteEndElement(); // !CompanyID
                writer.WriteEndElement(); // !PartyLegalEntity
            }

            writer.WriteEndElement(); // !PayeeParty
        } // !_writePayeeParty()


        private void _writeTaxPointDate(DateTime? taxPointDate)
        {
            if (taxPointDate.HasValue)
            {
                _Writer.WriteElementString("cbc", "TaxPointDate", _formatDate(taxPointDate.Value, false, true)); // BT-7
            }
        } // !_writeTaxPointDate()


        private void _writeIncludedReferencedProducts(ProfileAwareXmlTextWriter writer, List<IncludedReferencedProduct> includedReferencedProducts)
        {
            if (includedReferencedProducts.Count > 0)
            {
                foreach (var item in includedReferencedProducts)
                {
                    //TODO:
                }
            }
        }

        private void _writeApplicableProductCharacteristics(ProfileAwareXmlTextWriter writer, List<ApplicableProductCharacteristic> productCharacteristics)
        {

            if (productCharacteristics.Count > 0)
            {
                foreach (var characteristic in productCharacteristics)
                {
                    writer.WriteStartElement("cac", "AdditionalItemProperty");
                    writer.WriteElementString("cbc", "Name", characteristic.Description);
                    writer.WriteElementString("cbc", "Value", characteristic.Value);
                    writer.WriteEndElement();
                }
            }
        } // !_writeApplicableProductCharacteristics()

        private void _writeNotes(ProfileAwareXmlTextWriter writer, List<Note> notes)
        {
            if (notes.Count > 0)
            {
                foreach (Note note in notes)
                {
                    // BT-21 has no UBL element; XRechnung carries it as "#ADU#text" (read back by the UBL reader).
                    string content = note.SubjectCode.HasValue ? $"#{note.SubjectCode.Value.EnumToString()}#{note.Content}" : note.Content;
                    writer.WriteElementString("cbc", "Note", content);
                }
            }
        } // !_writeNotes()

        private void _writeOptionalAmount(ProfileAwareXmlTextWriter writer, string prefix, string tagName, decimal? value, int numDecimals = 2, bool forceCurrency = false, Profile profile = Profile.Unknown)
        {
            if (!value.HasValue)
            {
                return;
            }

            writer.WriteStartElement(prefix, tagName, profile);
            if (forceCurrency)
            {
                writer.WriteAttributeString("currencyID", this._Descriptor.Currency.EnumToString());
            }
            writer.WriteValue(_formatDecimal(value.Value, numDecimals));
            writer.WriteEndElement(); // !tagName
        } // !_writeOptionalAmount()


        internal override bool Validate(InvoiceDescriptor descriptor, bool throwExceptions = true)
        {
            throw new NotImplementedException();
        }


        private bool _IsInvoiceAccordingToUBLSpecification(InvoiceType type)
        {
            switch (type)
            {
                case InvoiceType.RequestForPayment: // 71
                case InvoiceType.DebitNoteRelatedToGoodsOrServices: // 80
                case InvoiceType.MeteredServicesInvoice: // 82
                case InvoiceType.DebitnoteRelatedToFinancialAdjustments: // 84
                case InvoiceType.TaxNotification: // 102
                case InvoiceType.FinalPaymentRequestBasedOnCompletionOfWork: // 218
                case InvoiceType.PaymentRequestForCompletedUnits: // 219
                case InvoiceType.PartialInvoice: // 326
                case InvoiceType.CommercialInvoiceWithPackingList: // 331
                case InvoiceType.Invoice: // 380
                case InvoiceType.CommissionNote: // 382
                case InvoiceType.DebitNote: // 383
                case InvoiceType.Correction: // 384
                case InvoiceType.PrepaymentInvoice: // 386
                case InvoiceType.TaxInvoice: // 388
                case InvoiceType.SelfBilledInvoice: // 389
                case InvoiceType.FactoredInvoice: // 393
                case InvoiceType.ConsignmentInvoice: // 395
                case InvoiceType.ForwardersInvoiceDiscrepancyReport: // 553
                case InvoiceType.InsurersInvoice: // 575
                case InvoiceType.ForwardersInvoice: // 623
                case InvoiceType.FreightInvoice: // 780
                case InvoiceType.ClaimNotification: // 817
                case InvoiceType.ConsularInvoice: // 870
                case InvoiceType.PartialConstructionInvoice: // 875
                case InvoiceType.PartialFinalConstructionInvoice: // 876
                case InvoiceType.FinalConstructionInvoice: // 877
                    return true;
                case InvoiceType.CreditNoteRelatedToGoodsOrServices: // 81
                case InvoiceType.CreditNoteRelatedToFinancialAdjustments: // 83
                case InvoiceType.CreditNote: // 381
                case InvoiceType.FactoredCreditNote: // 396
                case InvoiceType.ForwardersCreditNote: // 532
                    return false;
                default:
                    throw new NotImplementedException($"Invoice type {type} not implemented in UBL writer.");
            }
        } // !_IsInvoiceAccordingToUBLSpecification()
    }
}
