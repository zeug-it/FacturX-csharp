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
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;
using static PdfSharp.Pdf.PdfDictionary;

namespace FacturX.PDF
{
    internal class InvoiceDescriptorPdfLoader
    {
        internal static Task<InvoiceDescriptor> LoadAsync(Stream pdfStream)
        {
            InvoiceDescriptor result = _Load(pdfStream);
            return Task.FromResult(result);
        } // !LoadAsync()


        internal static Task<InvoiceDescriptor> LoadAsync(string pdfPath)
        {
            if (!File.Exists(pdfPath))
            {
                throw new FileNotFoundException("File not found", pdfPath);
            }

            using (var pdfStream = File.OpenRead(pdfPath))
            {                
                InvoiceDescriptor result = _Load(pdfStream);
                return Task.FromResult(result);
            }
        } // !LoadAsync()


        private static InvoiceDescriptor _Load(Stream pdfStream)
        {
            using (var pdfDocument = PdfReader.Open(pdfStream, PdfDocumentOpenMode.Import))
            {                
                return _LoadXml(pdfDocument);
            }
        } // !_Load()


        private static InvoiceDescriptor _LoadXml(PdfDocument document)
        {
            PdfDictionary file = _GetEmbeddedXmlFile(document);
            if (file?.Stream == null)
            {
                return null;
            }

            byte[] bytes = _DecodeBounded(file, InvoicePdfProcessor.MaxEmbeddedXmlSize);

            // UTF-8 BOM sauber entfernen
            if (bytes.Length >= 3 &&
                bytes[0] == 0xEF &&
                bytes[1] == 0xBB &&
                bytes[2] == 0xBF)
            {
                byte[] trimmed = new byte[bytes.Length - 3];
                Buffer.BlockCopy(bytes, 3, trimmed, 0, trimmed.Length);
                bytes = trimmed;
            }

            MemoryStream ms = new MemoryStream(bytes, writable: false);
            return InvoiceDescriptor.Load(ms);
        } // !_LoadXml()


        /// <summary>
        /// Returns the decoded content of the embedded file stream, but never more than maxSize bytes.
        /// Only unfiltered and plain /FlateDecode streams are accepted, because only these can be decoded
        /// incrementally here; PDFsharp's own filters always decode the whole stream into memory first.
        /// </summary>
        private static byte[] _DecodeBounded(PdfDictionary file, int maxSize)
        {
            byte[] raw = file.Stream.Value;
            PdfItem filter = file.Elements["/Filter"];
            if (filter is PdfArray filters && filters.Elements.Count == 1)
            {
                filter = filters.Elements[0];
            }

            if (filter == null)
            {
                if (raw.Length > maxSize)
                {
                    throw new EmbeddedXmlTooLargeException(maxSize);
                }
                return raw;
            }

            if (!(filter is PdfName name) || name.Value != "/FlateDecode" || file.Elements.ContainsKey("/DecodeParms"))
            {
                throw new NotSupportedException($"Unsupported filter for the embedded invoice XML: {filter}");
            }

            // DeflateStream reads raw deflate data only, so skip a zlib header (RFC 1950) if present
            int offset = raw.Length >= 2 && (raw[0] & 0x0F) == 8 && ((raw[0] << 8) | raw[1]) % 31 == 0 ? 2 : 0;
            using (var deflate = new DeflateStream(new MemoryStream(raw, offset, raw.Length - offset), CompressionMode.Decompress))
            using (var result = new MemoryStream())
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (result.Length + read > maxSize)
                    {
                        throw new EmbeddedXmlTooLargeException(maxSize);
                    }
                    result.Write(buffer, 0, read);
                }
                return result.ToArray();
            }
        } // !_DecodeBounded()


        private static PdfDictionary _GetEmbeddedXmlFile(PdfDocument document, string xmlFileName = null)
        {
            List<string> potentialFilenames = new List<string>() { "FacturX.xml", "zugferd-invoice.xml", "factur-x.xml", "xrechnung.xml" };
            if (!String.IsNullOrWhiteSpace(xmlFileName))
            {
                potentialFilenames.Add(xmlFileName);
                potentialFilenames = potentialFilenames.Distinct().ToList();
            }

            if (!document.Internals.Catalog.Elements.ContainsKey("/AF"))
            {
                throw new Exception($"Could not find PDF Element AF containing {xmlFileName}");
            }

            var element = document.Internals.Catalog.Elements["/AF"];

            if (element is PdfReference)
            {
                PdfReference objectReferece = element as PdfReference;
                element = objectReferece.Value;
            }


            PdfArray xObject = element as PdfArray;
            if (xObject != null)
            {
                foreach (var pdfElement in xObject.Elements)
                {
                    if (!(pdfElement is PdfReference))
                    {
                        continue;
                    }

                    PdfReference reference = (PdfReference)pdfElement;
                    if (!(reference.Value is PdfDictionary))
                    {
                        continue;
                    }

                    var dict = (PdfDictionary)reference.Value;
                    if (dict.Elements.ContainsKey("/EF") && dict.Elements.ContainsKey("/F"))
                    {
                        var filename = dict.Elements["/F"] as PdfString;

                        if (string.IsNullOrWhiteSpace(filename?.Value) || !potentialFilenames.Any(pfn => pfn.Equals(filename.Value, StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }


                        PdfItem efElement = dict.Elements["/EF"];

                        // the element might not be present directly, but be a reference only.
                        // Thus we have to iterate the references
                        while (efElement is PdfReference)
                        {                                                        
                            var efReference = efElement as PdfReference;
                            efElement = document.Internals.GetObject(efReference.ObjectID);
                        }

                        var efDict = efElement as PdfDictionary;
                        var fDict = efDict.Elements["/F"] as PdfReference;

                        if (fDict != null)
                        {
                            return fDict.Value as PdfDictionary;
                        }
                    }
                } // !foreach(pdfElement)
            }
            return null;
        } // !_GetEmbeddedXmlFile()
    }
}
