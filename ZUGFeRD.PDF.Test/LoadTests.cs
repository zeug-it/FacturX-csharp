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
using ZUGFeRD;
using ZUGFeRD.PDF;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Filters;

namespace ZUGFeRD.PDF.Test
{
    [TestClass]
    public sealed class LoadTests : TestBase
    {
        [TestMethod]
        public async Task BasicLoadExampleFile()
        {
            string path = @"..\..\..\..\documentation\zugferd23en\Examples\4. EXTENDED\EXTENDED_Warenrechnung\EXTENDED_Warenrechnung.pdf";
            path = _makeSurePathIsCrossPlatformCompatible(path);
            InvoiceDescriptor desc = await InvoicePdfProcessor.LoadFromPdfAsync(path);

            Assert.IsNotNull(desc);
            Assert.AreEqual("R87654321012345", desc.InvoiceNo);
        } // !BasicLoadExampleFile()


        [TestMethod]
        public async Task BasicLoadNonExistingFile()
        {
            string path = @"doesnotexist.pdf";
            path = _makeSurePathIsCrossPlatformCompatible(path);
            await Assert.ThrowsExceptionAsync<FileNotFoundException>(() => InvoicePdfProcessor.LoadFromPdfAsync(path));
        } // !BasicLoadNonExistingFile()


        [TestMethod]
        public async Task BasicLoadFileWithNonLowerXMLName()
        {
            string path = @"..\..\..\..\documentation\zugferd10\Beispiele\ZUGFeRD_1p0_BASIC_Einfach.pdf";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            InvoiceDescriptor? desc = await InvoicePdfProcessor.LoadFromPdfAsync(path);

            Assert.IsNotNull(desc);
            Assert.AreEqual("471102", desc.InvoiceNo);
        } // !BasicLoadFileWithNonLowerXMLName()


        [TestMethod]
        public async Task BasicLoadPdfFileWithPassword()
        {
            string path = @"..\..\..\..\ZUGFeRD.PDF.Test\PDFWithPassword.pdf";
            path = _makeSurePathIsCrossPlatformCompatible(path);

            var ex = await Assert.ThrowsExceptionAsync<Exception>(async () => await InvoicePdfProcessor.LoadFromPdfAsync(path));

            Assert.IsFalse(string.IsNullOrWhiteSpace(ex.Source));
            Assert.IsTrue(ex.Source.Equals("ZUGFeRD.PDF"));
            Assert.IsTrue(ex.Message.Trim().Equals("Could not find PDF Element AF containing"));
        } // BasicLoadPdfFileWithPassword()


        [TestMethod]
        public void LoadGeneratedPdfWithFlateEncodedXml()
        {
            using MemoryStream pdf = _CreatePdfWithEmbeddedXml(paddedXmlSize: 0);

            InvoiceDescriptor desc = InvoicePdfProcessor.LoadFromPdf(pdf);

            Assert.AreEqual("471102", desc.InvoiceNo);
        } // !LoadGeneratedPdfWithFlateEncodedXml()


        [TestMethod]
        public void LoadPdfWithOversizedEmbeddedXmlIsRejected()
        {
            // well-formed XML padded with whitespace: a few KB compressed, one byte over the limit decoded
            using MemoryStream pdf = _CreatePdfWithEmbeddedXml(paddedXmlSize: InvoicePdfProcessor.MaxEmbeddedXmlSize + 1);

            Assert.ThrowsException<EmbeddedXmlTooLargeException>(() => InvoicePdfProcessor.LoadFromPdf(pdf));
        } // !LoadPdfWithOversizedEmbeddedXmlIsRejected()


        private static MemoryStream _CreatePdfWithEmbeddedXml(int paddedXmlSize)
        {
            using MemoryStream xml = new MemoryStream();
            new InvoiceProvider().CreateInvoice().Save(xml, ZUGFeRDVersion.Version23, Profile.Comfort);
            byte[] xmlBytes = xml.ToArray();
            byte[] content = new byte[Math.Max(paddedXmlSize, xmlBytes.Length)];
            Array.Fill(content, (byte)' ');
            Buffer.BlockCopy(xmlBytes, 0, content, 0, xmlBytes.Length);

            PdfDocument document = new PdfDocument();
            document.AddPage();
            PdfDictionary file = new PdfDictionary();
            file.CreateStream(Filtering.FlateDecode.Encode(content));
            file.Elements.Add("/Filter", new PdfName("/FlateDecode"));
            file.Elements.Add("/Type", new PdfName("/EmbeddedFile"));
            document.Internals.AddObject(file);
            PdfDictionary ef = new PdfDictionary();
            ef.Elements.Add("/F", file.Reference);
            PdfDictionary fileSpec = new PdfDictionary();
            fileSpec.Elements.Add("/Type", new PdfName("/Filespec"));
            fileSpec.Elements.Add("/F", new PdfString("factur-x.xml"));
            fileSpec.Elements.Add("/EF", ef);
            document.Internals.AddObject(fileSpec);
            PdfArray af = new PdfArray(document);
            af.Elements.Add(fileSpec.Reference!); // set by AddObject()
            document.Internals.Catalog.Elements.Add("/AF", af);

            MemoryStream pdf = new MemoryStream();
            document.Save(pdf, closeStream: false);
            pdf.Position = 0;
            return pdf;
        } // !_CreatePdfWithEmbeddedXml()
    }
}
