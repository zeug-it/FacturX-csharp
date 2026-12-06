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
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ZUGFeRD.PDF
{
    /// <summary>
    /// Checks the raw bytes of an untrusted PDF before PDFsharp opens it. PDFsharp decodes every object stream
    /// and cross-reference stream completely into memory while opening a document and offers no limit for that,
    /// so a tiny PDF could otherwise allocate gigabytes (decompression bomb).
    /// </summary>
    internal static class PdfInputGuard
    {
        // PDFsharp decodes nested FlateDecode filters as well; real PDFs never nest deeper
        private const int MaxFlateLayers = 4;


        /// <summary>
        /// Reads the PDF (at most <see cref="InvoicePdfProcessor.MaxPdfSize"/> bytes) and rejects it when the
        /// zlib streams in it inflate to more than <see cref="InvoicePdfProcessor.MaxDecodedPdfSize"/> bytes in total,
        /// when it is encrypted or when it uses LZWDecode, ASCIIHexDecode or ASCII85Decode.
        /// </summary>
        internal static byte[] ReadChecked(Stream pdfStream)
        {
            long maxPdfSize = InvoicePdfProcessor.MaxPdfSize;
            long remaining = maxPdfSize;
            using (var pdf = new MemoryStream())
            {
                CopyBounded(pdfStream, pdf, ref remaining);
                if (remaining < 0)
                {
                    throw new InvalidDataException($"The PDF exceeds the maximum size of {maxPdfSize} bytes.");
                }

                byte[] bytes = pdf.ToArray();
                Check(bytes, InvoicePdfProcessor.MaxDecodedPdfSize);
                return bytes;
            }
        } // !ReadChecked()


        /// <summary>
        /// Scans every name and every stream in the raw bytes, including bytes inside other streams, because
        /// PDFsharp finds objects by offset and a sequential parser could be led astray.
        /// Stream dictionaries are never compressed (streams cannot live in object streams), and PDFsharp
        /// ignores indirect /Filter values and raw deflate data without zlib header, so every stream PDFsharp
        /// inflates starts with a zlib header after a stream keyword and optional white-space.
        /// The compressed bytes read for all candidates together are limited to twice the PDF size plus 1 MiB,
        /// because candidates may overlap and deflate data can consume input without producing output.
        /// </summary>
        internal static void Check(byte[] pdf, long maxDecodedSize)
        {
            long remaining = maxDecodedSize;
            long maxCompressedRead = 2L * pdf.Length + 1024 * 1024;
            using (var input = new BudgetedInput(pdf, maxCompressedRead))
            {
                for (int i = 0; i < pdf.Length; i++)
                {
                    if (pdf[i] == '/')
                    {
                        _CheckName(_ReadName(pdf, i + 1));
                    }
                    else if (_IsStreamKeyword(pdf, i, out int dataStart) &&
                             pdf.Length - dataStart >= 2 && IsZlibHeader(pdf[dataStart], pdf[dataStart + 1]))
                    {
                        input.Position = dataStart + 2;
                        try
                        {
                            _Inflate(input, 1, ref remaining);
                        }
                        catch (InvalidDataException)
                        {
                            // corrupt or ended data; the bytes inflated so far are already counted
                        }

                        if (input.Remaining < 0)
                        {
                            throw new InvalidDataException($"The compressed streams in the PDF exceed the read limit of {maxCompressedRead} bytes (overlapping streams).");
                        }
                        if (remaining < 0)
                        {
                            throw new InvalidDataException($"The streams in the PDF exceed the maximum decoded size of {maxDecodedSize} bytes.");
                        }
                    }
                }
            }
        } // !Check()


        private static void _CheckName(string name)
        {
            switch (name)
            {
                case "Encrypt":
                    // encrypted streams cannot be checked here, and PDF/A-3 forbids encryption anyway
                    throw new NotSupportedException("Encrypted PDFs are not supported.");
                case "LZWDecode": case "LZW": // no LZW decoder in the framework; PDF/A-2 and PDF/A-3 forbid it
                case "ASCIIHexDecode": case "AHx": // ASCII filters in front of FlateDecode hide the zlib header from this scan
                case "ASCII85Decode": case "A85":
                    // RunLengthDecode is not listed: PDFsharp 1.3.0 does not implement it, and "/RL" occurs by chance in binary data
                    throw new NotSupportedException($"PDFs with {name} filters are not supported.");
            }
        } // !_CheckName()


        /// <summary>
        /// Copies source to destination until the end of source or until more than remaining bytes were read.
        /// Every byte read is subtracted from remaining, also when source throws; remaining is negative when
        /// the limit was exceeded, and then the last chunk is not written.
        /// </summary>
        internal static void CopyBounded(Stream source, Stream destination, ref long remaining)
        {
            byte[] buffer = new byte[81920];
            int read;
            while (remaining >= 0 && (read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                remaining -= read;
                if (remaining >= 0)
                {
                    destination.Write(buffer, 0, read);
                }
            }
        } // !CopyBounded()


        /// <summary>
        /// Two bytes form a zlib header (RFC 1950) with the deflate method.
        /// </summary>
        internal static bool IsZlibHeader(byte cmf, byte flg)
        {
            return (cmf & 0x0F) == 8 && ((cmf << 8) | flg) % 31 == 0;
        } // !IsZlibHeader()


        private static void _Inflate(Stream deflateData, int layer, ref long remaining)
        {
            using (var inflated = new DeflateStream(deflateData, CompressionMode.Decompress, leaveOpen: true))
            {
                byte[] head = new byte[2];
                int read = inflated.Read(head, 0, 2);
                if (read == 1)
                {
                    read += inflated.Read(head, 1, 1);
                }
                remaining -= read;

                if (read == 2 && IsZlibHeader(head[0], head[1]))
                {
                    if (layer >= MaxFlateLayers)
                    {
                        throw new NotSupportedException($"PDFs with more than {MaxFlateLayers} nested FlateDecode filters are not supported.");
                    }
                    _Inflate(inflated, layer + 1, ref remaining);
                }
                else
                {
                    CopyBounded(inflated, Stream.Null, ref remaining);
                }
            }
        } // !_Inflate()


        /// <summary>
        /// Returns the name starting at offset with #xx escapes decoded, at most 16 characters (enough for the names checked here).
        /// </summary>
        private static string _ReadName(byte[] pdf, int offset)
        {
            var name = new StringBuilder();
            int i = offset;
            while (i < pdf.Length && _IsRegular(pdf[i]) && name.Length <= 16)
            {
                if (pdf[i] == '#' && i + 2 < pdf.Length && _HexValue(pdf[i + 1]) >= 0 && _HexValue(pdf[i + 2]) >= 0)
                {
                    name.Append((char)(_HexValue(pdf[i + 1]) * 16 + _HexValue(pdf[i + 2])));
                    i += 3;
                }
                else
                {
                    name.Append((char)pdf[i]);
                    i++;
                }
            }
            return name.ToString();
        } // !_ReadName()


        private static bool _IsStreamKeyword(byte[] pdf, int i, out int dataStart)
        {
            dataStart = 0;
            const string keyword = "stream";
            if (i + keyword.Length > pdf.Length)
            {
                return false;
            }
            for (int k = 0; k < keyword.Length; k++)
            {
                if (pdf[i + k] != keyword[k])
                {
                    return false;
                }
            }

            // PDFsharp also accepts white-space other than an end of line; extra candidates are harmless,
            // because no white-space byte can start a zlib header
            dataStart = i + keyword.Length;
            while (dataStart < pdf.Length && _IsWhiteSpace(pdf[dataStart]))
            {
                dataStart++;
            }
            return true;
        } // !_IsStreamKeyword()


        private static bool _IsWhiteSpace(byte b)
        {
            return b == 0 || b == 9 || b == 10 || b == 12 || b == 13 || b == 32;
        } // !_IsWhiteSpace()


        private static bool _IsRegular(byte b)
        {
            if (_IsWhiteSpace(b))
            {
                return false;
            }
            switch (b)
            {
                case (byte)'(': case (byte)')': case (byte)'<': case (byte)'>': case (byte)'[': case (byte)']':
                case (byte)'{': case (byte)'}': case (byte)'/': case (byte)'%':
                    return false;
                default:
                    return true;
            }
        } // !_IsRegular()


        private static int _HexValue(byte b)
        {
            if (b >= '0' && b <= '9') return b - '0';
            if (b >= 'a' && b <= 'f') return b - 'a' + 10;
            if (b >= 'A' && b <= 'F') return b - 'A' + 10;
            return -1;
        } // !_HexValue()


        /// <summary>
        /// The PDF as one stream for all candidates, counting the bytes read. Each read returns at most 64 bytes,
        /// so DeflateStream reads at most that much beyond the end of a zlib stream. After the limit is exceeded,
        /// reads return 0 (end of stream).
        /// </summary>
        private sealed class BudgetedInput : MemoryStream
        {
            private const int MaxRead = 64;

            internal long Remaining { get; private set; }

            internal BudgetedInput(byte[] pdf, long limit) : base(pdf, writable: false)
            {
                Remaining = limit;
            }

            // MemoryStream routes Read(Span<byte>) of derived types to this overload
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (Remaining < 0)
                {
                    return 0;
                }
                int read = base.Read(buffer, offset, Math.Min(count, MaxRead));
                Remaining -= read;
                return read;
            }
        }
    }
}
