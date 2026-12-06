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
using System.IO.Compression;
using System.Text;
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

            // encrypted streams cannot be checked for decompression bombs (and PDF/A-3 forbids encryption)
            var ex = await Assert.ThrowsExceptionAsync<NotSupportedException>(async () => await InvoicePdfProcessor.LoadFromPdfAsync(path));

            Assert.AreEqual("Encrypted PDFs are not supported.", ex.Message);
        } // BasicLoadPdfFileWithPassword()


        [TestMethod]
        [DataRow(1)]
        [DataRow(2)] // [/FlateDecode /FlateDecode]: a 1 KB file
        public void LoadPdfWithObjectStreamBombIsRejected(int flateLayers)
        {
            // PDFsharp would inflate the whole object stream while opening the document
            byte[] pdf = _CreatePdfWithObjectStream(InvoicePdfProcessor.MaxDecodedPdfSize + 1, flateLayers);

            Assert.ThrowsException<InvalidDataException>(() => InvoicePdfProcessor.LoadFromPdf(new MemoryStream(pdf)));
        } // !LoadPdfWithObjectStreamBombIsRejected()


        [TestMethod]
        [DataRow("stream   \r\n")]
        [DataRow("stream   ")] // PDFsharp needs no end of line after the keyword
        public void LoadPdfWithObjectStreamBombAfterWhiteSpaceIsRejected(string streamKeyword)
        {
            byte[] pdf = _CreatePdfWithObjectStream(InvoicePdfProcessor.MaxDecodedPdfSize + 1, 1, streamKeyword);

            Assert.ThrowsException<InvalidDataException>(() => InvoicePdfProcessor.LoadFromPdf(new MemoryStream(pdf)));
        } // !LoadPdfWithObjectStreamBombAfterWhiteSpaceIsRejected()


        [TestMethod]
        public void LoadPdfWithAsciiHexEncodedObjectStreamBombIsRejected()
        {
            // [/AHx /FlateDecode]: the raw bytes start with hex digits, not with a zlib header
            byte[] pdf = _CreatePdfWithObjectStream(InvoicePdfProcessor.MaxDecodedPdfSize + 1, 1, asciiHex: true);

            var ex = Assert.ThrowsException<NotSupportedException>(() => InvoicePdfProcessor.LoadFromPdf(new MemoryStream(pdf)));
            Assert.AreEqual("PDFs with AHx filters are not supported.", ex.Message);
        } // !LoadPdfWithAsciiHexEncodedObjectStreamBombIsRejected()


        [TestMethod]
        public void LoadPdfWithOverlappingZlibStreamsIsRejected()
        {
            // one zlib stream of 2000 stored blocks; each block holds a stream keyword and a zlib header, so every
            // candidate inflates all following blocks again: 28 KB of input, 28 MB read, 18 MB decoded
            const int blocks = 2000;
            byte[] payload = Encoding.ASCII.GetBytes("stream\n\u0078\u0001");
            using MemoryStream pdf = new MemoryStream();
            pdf.Write(Encoding.ASCII.GetBytes("%PDF-1.5\nstream\n\u0078\u0001"));
            for (int i = 0; i < blocks; i++)
            {
                pdf.WriteByte(0); // stored block, not final
                pdf.Write(new byte[] { (byte)payload.Length, 0, (byte)~payload.Length, 0xFF });
                pdf.Write(payload);
            }
            pdf.Write(new byte[] { 1, 0, 0, 0xFF, 0xFF }); // empty final block

            var ex = Assert.ThrowsException<InvalidDataException>(() => InvoicePdfProcessor.LoadFromPdf(new MemoryStream(pdf.ToArray())));
            StringAssert.Contains(ex.Message, "read limit");
        } // !LoadPdfWithOverlappingZlibStreamsIsRejected()


        /// <summary>
        /// A minimal PDF 1.5 whose only compressed object (5 0) is padded with spaces to decodedSize bytes
        /// and stored in an object stream that is referenced from a cross-reference stream.
        /// </summary>
        private static byte[] _CreatePdfWithObjectStream(long decodedSize, int flateLayers, string streamKeyword = "stream\n", bool asciiHex = false)
        {
            byte[] header = Encoding.ASCII.GetBytes("5 0 << /Foo 1 >>");
            byte[] spaces = new byte[1024 * 1024];
            Array.Fill(spaces, (byte)' ');
            using MemoryStream compressed = new MemoryStream();
            using (ZLibStream zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                zlib.Write(header);
                for (long left = decodedSize - header.Length; left > 0; left -= spaces.Length)
                {
                    zlib.Write(spaces, 0, (int)Math.Min(left, spaces.Length));
                }
            }
            byte[] data = compressed.ToArray();
            for (int i = 1; i < flateLayers; i++)
            {
                data = Filtering.FlateDecode.Encode(data);
            }
            string filter = flateLayers == 1 ? "/FlateDecode" : "[" + string.Join(" ", Enumerable.Repeat("/FlateDecode", flateLayers)) + "]";
            if (asciiHex)
            {
                data = Encoding.ASCII.GetBytes(Convert.ToHexString(data) + ">");
                filter = "[/AHx " + filter.Trim('[', ']') + "]";
            }

            using MemoryStream pdf = new MemoryStream();
            List<long> offsets = new List<long>();
            void Write(string s) => pdf.Write(Encoding.ASCII.GetBytes(s));
            void Obj(string body) { offsets.Add(pdf.Position); Write($"{offsets.Count} 0 obj\n{body}\nendobj\n"); }
            Write("%PDF-1.5\n");
            Obj("<< /Type /Catalog /Pages 2 0 R /X 5 0 R >>");
            Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
            Obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] >>");
            offsets.Add(pdf.Position);
            Write($"4 0 obj\n<< /Type /ObjStm /N 1 /First 4 /Filter {filter} /Length {data.Length} >>\n{streamKeyword}");
            pdf.Write(data);
            Write("\nendstream\nendobj\n");
            long xref = pdf.Position;

            // cross-reference stream rows (/W [1 4 2]): free 0, objects 1-4 in use, 5 in object stream 4, 6 = this stream
            using MemoryStream rows = new MemoryStream();
            void Row(byte type, long field2, int field3)
            {
                rows.WriteByte(type);
                rows.Write(new[] { (byte)(field2 >> 24), (byte)(field2 >> 16), (byte)(field2 >> 8), (byte)field2, (byte)(field3 >> 8), (byte)field3 });
            }
            Row(0, 0, 0xFFFF);
            offsets.ForEach(offset => Row(1, offset, 0));
            Row(2, 4, 0);
            Row(1, xref, 0);
            Write($"6 0 obj\n<< /Type /XRef /Size 7 /W [1 4 2] /Root 1 0 R /Length {rows.Length} >>\nstream\n");
            pdf.Write(rows.ToArray());
            Write($"\nendstream\nendobj\nstartxref\n{xref}\n%%EOF\n");
            return pdf.ToArray();
        } // !_CreatePdfWithObjectStream()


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
