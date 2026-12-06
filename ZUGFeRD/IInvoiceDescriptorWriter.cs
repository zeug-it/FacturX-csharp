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
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace ZUGFeRD
{
    internal abstract class IInvoiceDescriptorWriter
    {
        protected Dictionary<string, string> _Namespaces = new Dictionary<string, string>();
        protected InvoiceDescriptor _Descriptor;
        public abstract void Save(InvoiceDescriptor descriptor, Stream stream, ZUGFeRDFormats format = ZUGFeRDFormats.CII, InvoiceFormatOptions options = null);


        /// <summary>
        /// Renders into memory first and opens the target only after that succeeded, so a failed save leaves an existing
        /// file unchanged and no handle open. The target is written in place, which keeps its permissions, ACLs and symlinks.
        /// </summary>
        public void Save(InvoiceDescriptor descriptor, string filename, ZUGFeRDFormats format = ZUGFeRDFormats.CII, InvoiceFormatOptions options = null)
        {
            if (!Validate(descriptor, true))
            {
                return;
            }

            using (MemoryStream buffer = new MemoryStream())
            {
                Save(descriptor, buffer, format, options);

                using (FileStream fs = new FileStream(filename, FileMode.Create, FileAccess.Write))
                {
                    buffer.WriteTo(fs);
                }
            }
        } // !Save()


        /// <summary>
        /// Checks the descriptor against the rules of the target version and profile. Returns false or, with
        /// <paramref name="throwExceptions"/>, throws on the first violation. The syntax writers that a version writer
        /// delegates to (CII, UBL) are validated by that version writer, so they keep this default.
        /// </summary>
        internal virtual bool Validate(InvoiceDescriptor descriptor, bool throwExceptions = true)
        {
            return true;
        } // !Validate()


        /// <summary>
        /// Rejects a profile that the target version cannot write (no guideline ID), before anything is written.
        /// </summary>
        protected static bool _ValidateProfile(InvoiceDescriptor descriptor, ZUGFeRDVersion version, bool throwExceptions)
        {
            if (throwExceptions)
            {
                _ = descriptor.Profile.EnumToString(version); // throws UnsupportedException when the version has no such profile
                return true;
            }

            return descriptor.Profile.ToGuidelineId(version) != null;
        } // !_ValidateProfile()


        protected void _WriteHeaderComments(ProfileAwareXmlTextWriter writer, InvoiceFormatOptions options)
        {
            if (options == null || writer == null)
            {
                return;
            }

            if (!options.IncludeXmlComments || options.XmlHeaderComments == null)
            {
                return;
            }

            foreach (string comment in options.XmlHeaderComments)
            {
                if (!String.IsNullOrEmpty(comment))
                {
                    writer.WriteComment(comment);
                }
            }
        } // !_WriteHeaderComments()


        protected void _WriteComment(ProfileAwareXmlTextWriter writer, InvoiceFormatOptions options, string comment)
        {
            if ((writer == null) || (options == null) || String.IsNullOrEmpty(comment))
            {
                return;
            }

            if (!options.IncludeXmlComments)
            {
                return;
            }

            writer.WriteComment(comment);
        } // !_WriteComment()


        protected string _formatDecimal(decimal? value, int numDecimals = 2)
        {
            if (value == null)
            {
                return String.Empty;
            }

            return RoundAmount(value.Value, numDecimals).ToString($"F{numDecimals}", CultureInfo.InvariantCulture);
        } // !_formatDecimal()


        /// <summary>
        /// Formats with numDecimals, or with maxNumDecimals when rounding to numDecimals would change the value
        /// (e.g. a rate of 2.125 % is written as 2.1250, 19 % stays 19.00).
        /// </summary>
        protected string _formatAdaptiveDecimal(decimal? value, int numDecimals = 2, int maxNumDecimals = 4)
        {
            if (value == null)
            {
                return String.Empty;
            }

            return _formatDecimal(value, RoundAmount(value.Value, numDecimals) == value.Value ? numDecimals : maxNumDecimals);
        } // !_formatAdaptiveDecimal()


        /// <summary>
        /// Writes an element with the value formatted by <see cref="_formatAdaptiveDecimal"/>, with forceCurrency in the
        /// currency of the invoice. Does nothing when value is null.
        /// </summary>
        protected void _writeOptionalAdaptiveAmount(ProfileAwareXmlTextWriter writer, string prefix, string tagName, decimal? value, int numDecimals = 2, int maxNumDecimals = 4, bool forceCurrency = false, Profile profile = Profile.Unknown)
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

            writer.WriteValue(_formatAdaptiveDecimal(value, numDecimals, maxNumDecimals));
            writer.WriteEndElement(); // !tagName
        } // !_writeOptionalAdaptiveAmount()


        internal static decimal RoundAmount(decimal value, int numDecimals = 2)
        {
            return Math.Round(value, numDecimals, MidpointRounding.AwayFromZero);
        }


        /// <summary>
        /// Determines whether a VAT breakdown (BG-23) may carry a VAT exemption reason text (BT-120) or code (BT-121).
        /// EN 16931 forbids both for the categories listed below.
        /// </summary>
        protected static bool _AllowsTaxExemptionReason(TaxCategoryCodes? categoryCode)
        {
            switch (categoryCode)
            {
                case TaxCategoryCodes.S: // BR-S-10
                case TaxCategoryCodes.Z: // BR-Z-10
                case TaxCategoryCodes.L: // BR-AF-10 (IGIC)
                case TaxCategoryCodes.M: // BR-AG-10 (IPSI)
                    return false;
                default:
                    return true;
            }
        } // !_AllowsTaxExemptionReason()


        protected string _formatDate(DateTime date, bool formatAs102 = true, bool toUBLDate = false)
        {
            if (formatAs102)
            {
                return date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            }
            else
            {
                if (toUBLDate)
                    return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                return date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            }
        } // !_formatDate()


        /// <summary>
        /// Writes BasisDateTime and BasisPeriodMeasure of CII discount or penalty terms (first two elements of the sequence).
        /// </summary>
        protected void _writePaymentTermsBasis(ProfileAwareXmlTextWriter writer, PaymentTerms paymentTerms)
        {
            if (paymentTerms.MaturityDate.HasValue)
            {
                writer.WriteStartElement("ram", "BasisDateTime");
                writer.WriteStartElement("udt", "DateTimeString");
                writer.WriteAttributeString("format", "102");
                writer.WriteValue(_formatDate(paymentTerms.MaturityDate.Value));
                writer.WriteEndElement(); // !udt:DateTimeString
                writer.WriteEndElement(); // !ram:BasisDateTime
            }

            if (paymentTerms.DueDays.HasValue)
            {
                writer.WriteStartElement("ram", "BasisPeriodMeasure");
                writer.WriteAttributeString("unitCode", "DAY");
                writer.WriteValue(paymentTerms.DueDays.Value.ToString(CultureInfo.InvariantCulture));
                writer.WriteEndElement(); // !ram:BasisPeriodMeasure
            }
        } // !_writePaymentTermsBasis()
    }
}
