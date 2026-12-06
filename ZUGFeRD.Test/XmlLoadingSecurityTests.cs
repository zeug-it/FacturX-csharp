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
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ZUGFeRD.Test
{
    /// <summary>
    /// Untrusted invoice XML must not be able to use DTDs (entity expansion, external entities) or exhaust memory.
    /// </summary>
    [TestClass]
    public class XmlLoadingSecurityTests : TestBase
    {
        private const string CiiInvoicePath = @"..\..\..\..\demodata\FacturX22\zugferd_2p2_EXTENDED_Fremdwaehrung-factur-x.xml";
        private const string CiiInvoiceIdElement = "<ram:ID>47110815</ram:ID>";


        [TestMethod]
        [DataRow(@"..\..\..\..\demodata\FacturX10\ZUGFeRD_1p0_COMFORT_Einfach.xml", DisplayName = "Version 1")]
        [DataRow(@"..\..\..\..\demodata\FacturX20\zugferd_2p0_BASIC_Einfach.xml", DisplayName = "Version 2.0")]
        [DataRow(CiiInvoicePath, DisplayName = "Version 2.3 CII")]
        [DataRow(@"..\..\..\..\demodata\xRechnung\xRechnung UBL.xml", DisplayName = "UBL")]
        public void Load_DocumentWithInternalEntity_IsRejected(string path)
        {
            string xml = _InsertDoctype(_ReadSample(path), "<!DOCTYPE root [<!ENTITY e \"EXPANDED\">]>");

            Assert.ThrowsExactly<XmlException>(() => _Load(xml));
        } // !Load_DocumentWithInternalEntity_IsRejected()


        [TestMethod]
        public void Load_EntityExpansionDocument_IsRejected()
        {
            // Six levels expand to about 3 million characters: below the runtime's default entity limit, so only
            // prohibiting DTDs stops it; real billion-laughs payloads use more levels.
            StringBuilder doctype = new StringBuilder("<!DOCTYPE root [<!ENTITY lol0 \"lol\">");
            for (int i = 1; i <= 6; i++)
            {
                doctype.AppendFormat("<!ENTITY lol{0} \"{1}\">", i, string.Concat(Enumerable.Repeat("&lol" + (i - 1) + ";", 10)));
            }
            doctype.Append("]>");

            string xml = _InsertDoctype(_ReadSample(CiiInvoicePath), doctype.ToString())
                .Replace(CiiInvoiceIdElement, "<ram:ID>&lol6;</ram:ID>");

            Assert.ThrowsExactly<XmlException>(() => _Load(xml));
        } // !Load_EntityExpansionDocument_IsRejected()


        [TestMethod]
        public void Load_ExternalEntity_IsRejectedAndNotResolved()
        {
            string secretFile = Path.GetTempFileName();
            try
            {
                File.WriteAllText(secretFile, "SECRET-CONTENT");
                string xml = _InsertDoctype(_ReadSample(CiiInvoicePath), $"<!DOCTYPE root [<!ENTITY xxe SYSTEM \"{new Uri(secretFile).AbsoluteUri}\">]>")
                    .Replace(CiiInvoiceIdElement, "<ram:ID>&xxe;</ram:ID>");

                InvoiceDescriptor? desc = null;
                Assert.ThrowsExactly<XmlException>(() => desc = _Load(xml));
                Assert.IsNull(desc);
            }
            finally
            {
                File.Delete(secretFile);
            }
        } // !Load_ExternalEntity_IsRejectedAndNotResolved()


        [TestMethod]
        public void Load_ExternalDtd_IsRejected()
        {
            string xml = _InsertDoctype(_ReadSample(CiiInvoicePath), "<!DOCTYPE root SYSTEM \"http://127.0.0.1:1/external.dtd\">");

            Assert.ThrowsExactly<XmlException>(() => _Load(xml));
        } // !Load_ExternalDtd_IsRejected()


        [TestMethod]
        public void Load_DocumentLargerThanLimit_IsRejected()
        {
            // Well-formed invoice padded with trailing whitespace just beyond the limit.
            byte[] invoice = Encoding.UTF8.GetBytes(_ReadSample(CiiInvoicePath));
            byte[] data = new byte[InvoiceDescriptor.MaxXmlSizeInBytes + 1];
            Array.Fill(data, (byte)' ');
            Buffer.BlockCopy(invoice, 0, data, 0, invoice.Length);

            using (MemoryStream ms = new MemoryStream(data, writable: false))
            {
                Assert.ThrowsExactly<IllegalStreamException>(() => InvoiceDescriptor.Load(ms));
                Assert.ThrowsExactly<IllegalStreamException>(() => InvoiceDescriptor.GetVersion(ms));
            }
        } // !Load_DocumentLargerThanLimit_IsRejected()


        [TestMethod]
        public void Load_UnmodifiedSample_StillLoads()
        {
            InvoiceDescriptor desc = _Load(_ReadSample(CiiInvoicePath));

            Assert.AreEqual("47110815", desc.InvoiceNo);
        } // !Load_UnmodifiedSample_StillLoads()


        private string _ReadSample(string path)
        {
            return File.ReadAllText(_makeSurePathIsCrossPlatformCompatible(path));
        } // !_ReadSample()


        private static string _InsertDoctype(string xml, string doctype)
        {
            int declarationEnd = xml.StartsWith("<?xml", StringComparison.Ordinal) ? xml.IndexOf("?>", StringComparison.Ordinal) + 2 : 0;
            return xml.Insert(declarationEnd, doctype);
        } // !_InsertDoctype()


        private static InvoiceDescriptor _Load(string xml)
        {
            using (MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(xml)))
            {
                return InvoiceDescriptor.Load(ms);
            }
        } // !_Load()
    }
}
