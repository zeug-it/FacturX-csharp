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
using System.Xml;
using System.Xml.XPath;

namespace ZUGFeRD
{
    internal abstract class IInvoiceDescriptorReader
    {
        protected Dictionary<string, string> _Namespaces = new Dictionary<string, string>();
        public abstract InvoiceDescriptor Load(Stream stream);
        public abstract bool IsReadableByThisReaderVersion(RootInfo root);


        /// <summary>
        /// Reads URIUniversalCommunication/URIID of a CII party (BT-34, BT-49); null if absent or without scheme.
        /// </summary>
        protected static ElectronicAddress _ReadElectronicAddress(XmlNode baseNode, string partyXPath, XmlNamespaceManager nsmgr)
        {
            XmlNode uriNode = baseNode.SelectSingleNode(partyXPath + "/ram:URIUniversalCommunication/ram:URIID", nsmgr);
            if (uriNode == null)
            {
                return null;
            }

            return _CreateElectronicAddress(uriNode.InnerText, XmlUtils.NodeAsString(uriNode, "@schemeID", nsmgr));
        } // !_ReadElectronicAddress()


        /// <summary>
        /// Creates an electronic address (BT-34, BT-49); a scheme unknown to the enum is kept in SchemeIDRaw.
        /// Returns null if the scheme is missing, since BT-34-1/BT-49-1 is mandatory and no scheme may be invented.
        /// </summary>
        protected static ElectronicAddress _CreateElectronicAddress(string address, string scheme)
        {
            if (String.IsNullOrWhiteSpace(scheme))
            {
                return null;
            }

            ElectronicAddressSchemeIdentifiers? knownScheme = _ParseKnownCode<ElectronicAddressSchemeIdentifiers>(scheme);
            return new ElectronicAddress()
            {
                Address = address,
                ElectronicAddressSchemeID = knownScheme.GetValueOrDefault(),
                SchemeIDRaw = knownScheme.HasValue ? null : scheme
            };
        } // !_CreateElectronicAddress()


        /// <summary>
        /// Reads an identifier with optional @schemeID; a scheme unknown to the enum is kept in SchemeIDRaw.
        /// </summary>
        protected static GlobalID _ReadGlobalID(XmlNode node, string xpath, XmlNamespaceManager nsmgr)
        {
            string scheme = XmlUtils.NodeAsString(node, xpath + "/@schemeID", nsmgr);
            GlobalIDSchemeIdentifiers? knownScheme = _ParseKnownCode<GlobalIDSchemeIdentifiers>(scheme);
            return new GlobalID(knownScheme, XmlUtils.NodeAsString(node, xpath, nsmgr))
            {
                SchemeIDRaw = knownScheme.HasValue || String.IsNullOrWhiteSpace(scheme) ? null : scheme
            };
        } // !_ReadGlobalID()


        /// <summary>
        /// Maps a code to a defined enum member; unknown codes (also numeric ones) yield null.
        /// </summary>
        private static T? _ParseKnownCode<T>(string code) where T : struct, Enum
        {
            T? value = EnumExtensions.StringToNullableEnum<T>(code);
            return value.HasValue && Enum.IsDefined(typeof(T), value.Value) ? value : null;
        } // !_ParseKnownCode()


        /// <summary>
        /// Reads the line-level allowances and charges of a CII D16B line (BG-27, BG-28).
        /// ZUGFeRD 1.0 passes its settlement element (SpecifiedSupplyChainTradeSettlement).
        /// Entries without a valid ChargeIndicator are skipped (neither allowance nor charge); a missing BasisAmount
        /// currency falls back to the invoice currency.
        /// </summary>
        protected static void _ReadSpecifiedLineAllowanceCharges(TradeLineItem item, XmlNode tradeLineItem, XmlNamespaceManager nsmgr, CurrencyCodes invoiceCurrency, string settlementElement = "ram:SpecifiedLineTradeSettlement")
        {
            foreach (XmlNode node in tradeLineItem.SelectNodes(".//" + settlementElement + "/ram:SpecifiedTradeAllowanceCharge", nsmgr))
            {
                bool? chargeIndicator = XmlUtils.NodeAsBool(node, "./ram:ChargeIndicator/udt:Indicator", nsmgr);
                if (!chargeIndicator.HasValue)
                {
                    continue;
                }

                decimal? basisAmount = XmlUtils.NodeAsDecimal(node, "./ram:BasisAmount", nsmgr, null);
                CurrencyCodes currency = EnumExtensions.StringToNullableEnum<CurrencyCodes>(XmlUtils.NodeAsString(node, "./ram:BasisAmount/@currencyID", nsmgr)) ?? invoiceCurrency;
                decimal actualAmount = XmlUtils.NodeAsDecimal(node, "./ram:ActualAmount", nsmgr, 0).Value;
                string reason = XmlUtils.NodeAsString(node, "./ram:Reason", nsmgr);
                decimal? chargePercentage = XmlUtils.NodeAsDecimal(node, "./ram:CalculationPercent", nsmgr, null);
                string reasonCode = XmlUtils.NodeAsString(node, "./ram:ReasonCode", nsmgr);

                if (chargeIndicator.Value) // charge
                {
                    item.AddSpecifiedTradeCharge(currency, basisAmount, actualAmount, chargePercentage, reason, EnumExtensions.StringToNullableEnum<ChargeReasonCodes>(reasonCode));
                }
                else // allowance
                {
                    item.AddSpecifiedTradeAllowance(currency, basisAmount, actualAmount, chargePercentage, reason, EnumExtensions.StringToNullableEnum<AllowanceReasonCodes>(reasonCode));
                }
            }
        } // !_ReadSpecifiedLineAllowanceCharges()


        /// <summary>
        /// Reads a CII D16B referenced document (ZUGFeRD 2.x AdditionalReferencedDocument, BG-24 and line level),
        /// including the external location (BT-124).
        /// </summary>
        protected static AdditionalReferencedDocument _ReadCiiAdditionalReferencedDocument(XmlNode node, XmlNamespaceManager nsmgr)
        {
            string strBase64BinaryData = XmlUtils.NodeAsString(node, "ram:AttachmentBinaryObject", nsmgr);
            return new AdditionalReferencedDocument
            {
                ID = XmlUtils.NodeAsString(node, "ram:IssuerAssignedID", nsmgr),
                TypeCode = EnumExtensions.StringToNullableEnum<AdditionalReferencedDocumentTypeCode>(XmlUtils.NodeAsString(node, "ram:TypeCode", nsmgr)),
                Name = XmlUtils.NodeAsString(node, "ram:Name", nsmgr),
                IssueDateTime = DataTypeReader.ReadFormattedIssueDateTime(node, "ram:FormattedIssueDateTime", nsmgr),
                AttachmentBinaryObject = DataTypeReader.ReadBinaryObject(strBase64BinaryData),
                Filename = XmlUtils.NodeAsString(node, "ram:AttachmentBinaryObject/@filename", nsmgr),
                ReferenceTypeCode = EnumExtensions.StringToNullableEnum<ReferenceTypeCodes>(XmlUtils.NodeAsString(node, "ram:ReferenceTypeCode", nsmgr)),
                URIID = XmlUtils.NodeAsString(node, "ram:URIID", nsmgr, null),
                LineID = XmlUtils.NodeAsString(node, "ram:LineID", nsmgr, null)
            };
        } // !_ReadCiiAdditionalReferencedDocument()


        /*
        protected XmlNamespaceManager _GenerateNamespaceManagerFromNode(XmlNode node)
        {
            XmlNamespaceManager nsmgr = new XmlNamespaceManager(node.OwnerDocument.NameTable);
            foreach (XmlAttribute attr in node.Attributes)
            {
                if (attr.Prefix == "xmlns")
                {
                    nsmgr.AddNamespace(attr.LocalName, attr.Value);
                }
                else if (attr.Name == "xmlns")
                {
                    nsmgr.AddNamespace(string.Empty, attr.Value);
                }
            }

            return nsmgr;
        } // !_GenerateNamespaceManagerFromNode()
        */

        //protected XmlNamespaceManager _CreateFixedNamespaceManager(XmlDocument doc)
        //{
        //    var nsmgr = new XmlNamespaceManager(doc.NameTable);

        //    var declared = new Dictionary<string, string>();

        //    // Alle deklarierten Namespaces aus dem Dokument einlesen
        //    if (doc.DocumentElement != null)
        //    {
        //        foreach (XmlAttribute attr in doc.DocumentElement.Attributes)
        //        {
        //            if (attr.Prefix == "xmlns")
        //            {
        //                declared[attr.LocalName] = attr.Value;
        //            }
        //            else if (attr.Name == "xmlns")
        //            {
        //                declared[string.Empty] = attr.Value;
        //            }
        //        }
        //    }

        //    // Factur-X / ZUGFeRD relevante Namespaces
        //    foreach(KeyValuePair<string,string> ns in _Namespaces)
        //    {
        //        _AddNamespaceIfExists(nsmgr, declared, ns.Key, ns.Value);
        //    }

        //    return nsmgr;
        //} // !_CreateFixedNamespaceManager()
        protected XmlNamespaceManager _CreateFixedNamespaceManager(XmlDocument doc)
        {
            var nsmgr = new XmlNamespaceManager(doc.NameTable);

            foreach (var ns in _Namespaces)
            {
                nsmgr.AddNamespace(ns.Key, ns.Value);
            }

            return nsmgr;
        }


        /// <summary>
        /// Reads one CII SpecifiedTradePaymentTerms node. Discount and penalty terms become separate entries, so neither
        /// overwrites the other; description and due date go to the first entry.
        /// </summary>
        protected static void _ReadPaymentTerms(InvoiceDescriptor descriptor, XmlNode paymentTermsNode, XmlNamespaceManager nsmgr)
        {
            string description = XmlUtils.NodeAsString(paymentTermsNode, "ram:Description", nsmgr).TrimEnd(' '); // remove trailing spaces before </ram:Description>
            DateTime? dueDate = XmlUtils.NodeAsDateTime(paymentTermsNode, "ram:DueDateDateTime/udt:DateTimeString", nsmgr);
            XmlNode discountNode = paymentTermsNode.SelectSingleNode("ram:ApplicableTradePaymentDiscountTerms", nsmgr);
            XmlNode penaltyNode = paymentTermsNode.SelectSingleNode("ram:ApplicableTradePaymentPenaltyTerms", nsmgr);

            if (discountNode == null && penaltyNode == null)
            {
                descriptor.AddTradePaymentTerms(description, dueDate);
                return;
            }

            if (discountNode != null)
            {
                _AddPaymentTerms(descriptor, discountNode, PaymentTermsType.Skonto, "ram:ActualDiscountAmount", description, dueDate, nsmgr);
                description = null;
                dueDate = null;
            }

            if (penaltyNode != null)
            {
                _AddPaymentTerms(descriptor, penaltyNode, PaymentTermsType.Verzug, "ram:ActualPenaltyAmount", description, dueDate, nsmgr);
            }
        } // !_ReadPaymentTerms()


        private static void _AddPaymentTerms(InvoiceDescriptor descriptor, XmlNode termsNode, PaymentTermsType type, string actualAmountElement, string description, DateTime? dueDate, XmlNamespaceManager nsmgr)
        {
            int? dueDays = null;
            if (EnumExtensions.StringToNullableEnum<QuantityCodes>(XmlUtils.NodeAsString(termsNode, "ram:BasisPeriodMeasure/@unitCode", nsmgr)) == QuantityCodes.DAY)
            {
                dueDays = XmlUtils.NodeAsInt(termsNode, "ram:BasisPeriodMeasure", nsmgr);
            }

            descriptor.AddTradePaymentTerms(description, dueDate, type, dueDays,
                                            XmlUtils.NodeAsDecimal(termsNode, "ram:CalculationPercent", nsmgr),
                                            XmlUtils.NodeAsDecimal(termsNode, "ram:BasisAmount", nsmgr),
                                            XmlUtils.NodeAsDecimal(termsNode, actualAmountElement, nsmgr),
                                            XmlUtils.NodeAsDateTime(termsNode, "ram:BasisDateTime/udt:DateTimeString", nsmgr));
        } // !_AddPaymentTerms()



        private void _AddNamespaceIfExists(XmlNamespaceManager mgr, Dictionary<string, string> declared, string prefix, string expectedUri)
        {
            // Prüfen, ob dieser Namespace im Dokument vorkommt
            bool exists = declared.Values.Contains(expectedUri);

            if (exists)
            {
                mgr.AddNamespace(prefix, expectedUri);
            }
        } //!_AddNamespaceIfExists()


        protected static Contact _nodeAsContact(XmlNode baseNode, string xpath, XmlNamespaceManager nsmgr = null)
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

            Contact retval = new Contact()
            {
                Name = XmlUtils.NodeAsString(node, "./ram:PersonName", nsmgr),
                OrgUnit = XmlUtils.NodeAsString(node, "./ram:DepartmentName", nsmgr),
                PhoneNo = XmlUtils.NodeAsString(node, "./ram:TelephoneUniversalCommunication/ram:CompleteNumber", nsmgr),
                FaxNo = XmlUtils.NodeAsString(node, "./ram:FaxUniversalCommunication/ram:CompleteNumber", nsmgr),
                EmailAddress = XmlUtils.NodeAsString(node, "./ram:EmailURIUniversalCommunication/ram:URIID", nsmgr)
            };
            return retval;
        } // !_nodeAsContact()


        /// <summary>
        /// Reads a CII D16B trade party (ZUGFeRD 2.x), including its legal organization (BT-30, BT-47, BT-61).
        /// </summary>
        protected static Party _ReadCiiParty(XmlNode baseNode, string xpath, XmlNamespaceManager nsmgr = null)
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
                ID = _ReadGlobalID(node, "./ram:ID", nsmgr),
                GlobalID = _ReadGlobalID(node, "./ram:GlobalID", nsmgr),
                Name = XmlUtils.NodeAsString(node, "./ram:Name", nsmgr),
                Description = XmlUtils.NodeAsString(node, "./ram:Description", nsmgr), // BT-33 Seller only
                Postcode = XmlUtils.NodeAsString(node, "./ram:PostalTradeAddress/ram:PostcodeCode", nsmgr),
                City = XmlUtils.NodeAsString(node, "./ram:PostalTradeAddress/ram:CityName", nsmgr),
                Country = EnumExtensions.StringToNullableEnum<CountryCodes>(XmlUtils.NodeAsString(node, "./ram:PostalTradeAddress/ram:CountryID", nsmgr)),
                SpecifiedLegalOrganization = _ReadCiiLegalOrganization(node, "./ram:SpecifiedLegalOrganization", nsmgr),
            };

            retval.Street = XmlUtils.NodeAsString(node, "./ram:PostalTradeAddress/ram:LineOne", nsmgr); // BT-35
            retval.Street2 = XmlUtils.NodeAsString(node, "./ram:PostalTradeAddress/ram:LineTwo", nsmgr); // BT-36

            retval.AddressLine3 = XmlUtils.NodeAsString(node, "./ram:PostalTradeAddress/ram:LineThree", nsmgr);
            retval.CountrySubdivisionName = XmlUtils.NodeAsString(node, "./ram:PostalTradeAddress/ram:CountrySubDivisionName", nsmgr);

            return retval;
        } // !_ReadCiiParty()


        private static LegalOrganization _ReadCiiLegalOrganization(XmlNode baseNode, string xpath, XmlNamespaceManager nsmgr)
        {
            XmlNode node = baseNode.SelectSingleNode(xpath, nsmgr);
            if (node == null)
            {
                return null;
            }

            return new LegalOrganization()
            {
                ID = _ReadGlobalID(node, "ram:ID", nsmgr),
                TradingBusinessName = XmlUtils.NodeAsString(node, "ram:TradingBusinessName", nsmgr),
            };
        } // !_ReadCiiLegalOrganization()


        /// <summary>
        /// Parses untrusted invoice XML: rejects any DTD (internal or external entities), never resolves external
        /// resources and enforces <see cref="InvoiceDescriptor.XmlSizeLimitInBytes"/>.
        /// The stream is not closed.
        /// </summary>
        /// <exception cref="IllegalStreamException">The stream is larger than <see cref="InvoiceDescriptor.XmlSizeLimitInBytes"/>.</exception>
        /// <exception cref="XmlException">The document is malformed or contains a DTD.</exception>
        protected static XmlDocument _LoadXmlDocument(Stream stream)
        {
            _EnsureWithinSizeLimit(stream);

            XmlDocument doc = new XmlDocument { XmlResolver = null };
            // XmlTextReader with default settings reproduces XmlDocument.Load(Stream) exactly (no newline or attribute
            // normalization, lenient character references); it is not disposed because that would close the caller's stream.
            XmlTextReader reader = new XmlTextReader(stream, doc.NameTable)
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };
            doc.Load(reader);
            return doc;
        } // !_LoadXmlDocument()


        /// <summary>
        /// Rejects streams larger than <see cref="InvoiceDescriptor.XmlSizeLimitInBytes"/> before any full read.
        /// </summary>
        protected static void _EnsureWithinSizeLimit(Stream stream)
        {
            // Only seekable streams can be checked up front; the public entry points buffer any input with _BufferInput.
            if (stream.CanSeek && stream.Length > InvoiceDescriptor.XmlSizeLimitInBytes)
            {
                throw _TooLarge();
            }
        } // !_EnsureWithinSizeLimit()


        /// <summary>
        /// Reads the whole input once into memory, from position 0 if the stream is seekable (as format detection always did),
        /// so that detection and parsing do not read the caller's stream again. Works for non-seekable streams.
        /// The caller's stream is not closed.
        /// </summary>
        /// <exception cref="IllegalStreamException">The stream is not readable (e.g. disposed) or larger than <see cref="InvoiceDescriptor.XmlSizeLimitInBytes"/>.</exception>
        internal static MemoryStream _BufferInput(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }
            if (!stream.CanRead)
            {
                throw new IllegalStreamException("Cannot read from stream");
            }

            _EnsureWithinSizeLimit(stream);
            if (stream.CanSeek)
            {
                stream.Position = 0;
            }

            long limit = InvoiceDescriptor.XmlSizeLimitInBytes;
            MemoryStream buffer = new MemoryStream();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > limit)
                {
                    throw _TooLarge();
                }
            }

            buffer.Position = 0;
            return buffer;
        } // !_BufferInput()


        private static IllegalStreamException _TooLarge()
        {
            return new IllegalStreamException(String.Format("Invoice XML is larger than the maximum of {0} bytes", InvoiceDescriptor.XmlSizeLimitInBytes));
        } // !_TooLarge()


        /// <summary>
        /// Reads SpecifiedTradeProduct/ApplicableProductCharacteristic and IncludedReferencedProduct of a CII line
        /// (same element names in ZUGFeRD 1.0 and CII D16B).
        /// </summary>
        protected static void _ReadProductCharacteristicsAndIncludedProducts(TradeLineItem item, XmlNode tradeLineItem, XmlNamespaceManager nsmgr)
        {
            foreach (XmlNode characteristicNode in tradeLineItem.SelectNodes(".//ram:SpecifiedTradeProduct/ram:ApplicableProductCharacteristic", nsmgr))
            {
                item.ApplicableProductCharacteristics.Add(new ApplicableProductCharacteristic()
                {
                    Description = XmlUtils.NodeAsString(characteristicNode, ".//ram:Description", nsmgr),
                    Value = XmlUtils.NodeAsString(characteristicNode, ".//ram:Value", nsmgr),
                });
            }

            foreach (XmlNode includedItem in tradeLineItem.SelectNodes(".//ram:SpecifiedTradeProduct/ram:IncludedReferencedProduct", nsmgr))
            {
                item.IncludedReferencedProducts.Add(new IncludedReferencedProduct()
                {
                    GlobalID = _ReadGlobalID(includedItem, ".//ram:GlobalID", nsmgr),
                    SellerAssignedID = XmlUtils.NodeAsString(includedItem, ".//ram:SellerAssignedID", nsmgr),
                    BuyerAssignedID = XmlUtils.NodeAsString(includedItem, ".//ram:BuyerAssignedID", nsmgr),
                    IndustryAssignedID = XmlUtils.NodeAsString(includedItem, ".//ram:IndustryAssignedID", nsmgr),
                    Name = XmlUtils.NodeAsString(includedItem, ".//ram:Name", nsmgr),
                    Description = XmlUtils.NodeAsString(includedItem, ".//ram:Description", nsmgr),
                    UnitQuantity = XmlUtils.NodeAsDecimal(includedItem, ".//ram:UnitQuantity", nsmgr, null),
                    UnitCode = EnumExtensions.StringToNullableEnum<QuantityCodes>(XmlUtils.NodeAsString(includedItem, ".//ram:UnitQuantity/@unitCode", nsmgr, null))
                });
            }
        } // !_ReadProductCharacteristicsAndIncludedProducts()


        /// <summary>
        /// Root element of an invoice and, for CII, its trimmed guideline ID (BT-24); the input for format detection.
        /// </summary>
        internal sealed class RootInfo
        {
            internal string NamespaceURI;
            internal string LocalName;
            internal string GuidelineID;
        }


        /// <summary>
        /// Reads the root element and the guideline ID of the document context (the root's first child in CII) with a
        /// streaming reader and the same safe settings as <see cref="_LoadXmlDocument"/>; the rest of the document is not read.
        /// The stream position is restored.
        /// </summary>
        /// <exception cref="XmlException">The start of the document is malformed or contains a DTD.</exception>
        internal static RootInfo _ReadRootInfo(Stream stream)
        {
            long position = stream.Position;
            XmlReaderSettings settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                CloseInput = false,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = true
            };

            try
            {
                using (XmlReader reader = XmlReader.Create(stream, settings))
                {
                    reader.MoveToContent();
                    RootInfo root = new RootInfo { NamespaceURI = reader.NamespaceURI, LocalName = reader.LocalName };
                    if (reader.IsEmptyElement || !reader.Read() || reader.MoveToContent() != XmlNodeType.Element)
                    {
                        return root;
                    }

                    // depth 0: document context, 1: its parameters, 2: their ID; BusinessProcess (BT-23) also has an ID
                    using (XmlReader context = reader.ReadSubtree())
                    {
                        bool inGuideline = false;
                        while (context.Read())
                        {
                            if (context.NodeType != XmlNodeType.Element)
                            {
                                continue;
                            }
                            if (context.Depth == 1)
                            {
                                inGuideline = context.LocalName == "GuidelineSpecifiedDocumentContextParameter";
                            }
                            else if (inGuideline && context.Depth == 2 && context.LocalName == "ID")
                            {
                                root.GuidelineID = context.ReadElementContentAsString().Trim();
                                break;
                            }
                        }
                    }

                    return root;
                }
            }
            finally
            {
                stream.Position = position;
            }
        } // !_ReadRootInfo()


        /// <summary>
        /// True if the root element has the given name and namespace and the guideline ID is one of validURIs (case-insensitive).
        /// </summary>
        protected static bool _IsReadableByThisReaderVersion(RootInfo root, string rootLocalName, string rootNamespace, IList<string> validURIs)
        {
            return root.LocalName == rootLocalName
                && root.NamespaceURI == rootNamespace
                && validURIs.Contains(root.GuidelineID, StringComparer.OrdinalIgnoreCase);
        } // !_IsReadableByThisReaderVersion()


        /// <summary>
        /// Reads one bank account per payment means node. Account and institution are taken from the same node, so a
        /// payment means without institution does not shift the BICs of the following means to the wrong IBAN.
        /// </summary>
        protected static List<BankAccount> _ReadBankAccounts(XmlNodeList paymentMeansNodes, string accountElement, string institutionElement, XmlNamespaceManager nsmgr)
        {
            List<BankAccount> accounts = new List<BankAccount>();
            foreach (XmlNode paymentMeansNode in paymentMeansNodes)
            {
                XmlNode account = paymentMeansNode.SelectSingleNode(accountElement, nsmgr);
                XmlNode institution = paymentMeansNode.SelectSingleNode(institutionElement, nsmgr);
                if (account == null && institution == null)
                {
                    continue;
                }

                accounts.Add(new BankAccount()
                {
                    IBAN = XmlUtils.NodeAsString(account, "ram:IBANID", nsmgr),
                    ID = XmlUtils.NodeAsString(account, "ram:ProprietaryID", nsmgr),
                    Name = XmlUtils.NodeAsString(account, "ram:AccountName", nsmgr),
                    BIC = XmlUtils.NodeAsString(institution, "ram:BICID", nsmgr),
                    Bankleitzahl = XmlUtils.NodeAsString(institution, "ram:GermanBankleitzahlID", nsmgr),
                    BankName = XmlUtils.NodeAsString(institution, "ram:Name", nsmgr)
                });
            }

            return accounts;
        } // !_ReadBankAccounts()
    }
}
