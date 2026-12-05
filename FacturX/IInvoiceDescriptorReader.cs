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
using System.Xml;
using System.Xml.XPath;

namespace FacturX
{
    internal abstract class IInvoiceDescriptorReader
    {
        protected Dictionary<string, string> _Namespaces = new Dictionary<string, string>();
        public abstract InvoiceDescriptor Load(Stream stream);
        public abstract bool IsReadableByThisReaderVersion(Stream stream);


        public InvoiceDescriptor Load(string filename)
        {
            if (!System.IO.File.Exists(filename))
            {
                throw new FileNotFoundException();
            }

            Stream fs = new FileStream(filename, FileMode.Open, FileAccess.Read);
            InvoiceDescriptor retval = Load(fs);
            fs.Close();
            return retval;
        } // !Load()


        public bool IsReadableByThisReaderVersion(string filename)
        {
            if (!System.IO.File.Exists(filename))
            {
                throw new FileNotFoundException();
            }

            Stream fs = new FileStream(filename, FileMode.Open, FileAccess.Read);
            bool retval = IsReadableByThisReaderVersion(fs);
            fs.Close();
            return retval;
        } // !IsReadableByThisReaderVersion()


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



        private void _AddNamespaceIfExists(XmlNamespaceManager mgr, Dictionary<string, string> declared, string prefix, string expectedUri)
        {
            // Prüfen, ob dieser Namespace im Dokument vorkommt
            bool exists = declared.Values.Contains(expectedUri);

            if (exists)
            {
                mgr.AddNamespace(prefix, expectedUri);
            }
        } //!_AddNamespaceIfExists()


        /// <summary>
        /// Parses untrusted invoice XML: rejects any DTD (internal or external entities), never resolves external
        /// resources and enforces <see cref="InvoiceDescriptor.MaxXmlSizeInBytes"/>.
        /// The stream is not closed.
        /// </summary>
        /// <exception cref="IllegalStreamException">The stream is larger than <see cref="InvoiceDescriptor.MaxXmlSizeInBytes"/>.</exception>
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
        /// Rejects streams larger than <see cref="InvoiceDescriptor.MaxXmlSizeInBytes"/> before any full read.
        /// </summary>
        protected static void _EnsureWithinSizeLimit(Stream stream)
        {
            // Only seekable streams can be checked up front; the public entry points buffer any input with _BufferInput.
            if (stream.CanSeek && stream.Length > InvoiceDescriptor.MaxXmlSizeInBytes)
            {
                throw _TooLarge();
            }
        } // !_EnsureWithinSizeLimit()


        /// <summary>
        /// Reads the whole input once into memory, from position 0 if the stream is seekable (as format detection always did),
        /// so that detection and parsing do not read the caller's stream again. Works for non-seekable streams.
        /// The caller's stream is not closed.
        /// </summary>
        /// <exception cref="IllegalStreamException">The stream is not readable (e.g. disposed) or larger than <see cref="InvoiceDescriptor.MaxXmlSizeInBytes"/>.</exception>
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

            MemoryStream buffer = new MemoryStream();
            byte[] chunk = new byte[81920];
            int read;
            while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > InvoiceDescriptor.MaxXmlSizeInBytes)
                {
                    throw _TooLarge();
                }
            }

            buffer.Position = 0;
            return buffer;
        } // !_BufferInput()


        private static IllegalStreamException _TooLarge()
        {
            return new IllegalStreamException(String.Format("Invoice XML is larger than the maximum of {0} bytes", InvoiceDescriptor.MaxXmlSizeInBytes));
        } // !_TooLarge()


        protected bool _IsReadableByThisReaderVersion(Stream stream, IList<string> validURIs)
        {
            _EnsureWithinSizeLimit(stream);
            long oldStreamPosition = stream.Position;
            stream.Position = 0;
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true, 1024, true))
            {
                // Pretty-printed guideline IDs may contain newlines or tabs; URNs never contain whitespace.
                string data = new string(reader.ReadToEnd().Where(c => !char.IsWhiteSpace(c)).ToArray());
                foreach (string validURI in validURIs)
                {
                    if (data.IndexOf(String.Format(">{0}<", validURI), StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        stream.Position = oldStreamPosition;
                        return true;
                    }
                }
            }

            stream.Position = oldStreamPosition;
            return false;
        } // !_IsReadableByThisReaderVersion()
    }
}
