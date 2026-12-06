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
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Schema;

namespace FacturX.Test
{
    public class TestBase
    {
        protected string _makeSurePathIsCrossPlatformCompatible(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return path;
            }

            return path.Replace('\\', System.IO.Path.DirectorySeparatorChar);
        } // !_makeSurePathIsCrossPlatformCompatible()


        protected static InvoiceDescriptor _LoadFromString(string xml)
        {
            using MemoryStream ms = new MemoryStream(Encoding.UTF8.GetBytes(xml));
            return InvoiceDescriptor.Load(ms);
        } // !_LoadFromString()


        /// <summary>
        /// Minimal CII D16B (Factur-X EN 16931) document with the given ExchangedDocument and SupplyChainTradeTransaction content.
        /// </summary>
        protected static string _MinimalCii(string exchangedDocument, string transaction)
        {
            return "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\" " +
                "xmlns:ram=\"urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100\" " +
                "xmlns:qdt=\"urn:un:unece:uncefact:data:standard:QualifiedDataType:100\" " +
                "xmlns:udt=\"urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100\">" +
                "<rsm:ExchangedDocumentContext><ram:GuidelineSpecifiedDocumentContextParameter><ram:ID>urn:cen.eu:en16931:2017</ram:ID>" +
                "</ram:GuidelineSpecifiedDocumentContextParameter></rsm:ExchangedDocumentContext>" +
                "<rsm:ExchangedDocument>" + exchangedDocument + "</rsm:ExchangedDocument>" +
                "<rsm:SupplyChainTradeTransaction>" + transaction + "</rsm:SupplyChainTradeTransaction>" +
                "</rsm:CrossIndustryInvoice>";
        } // !_MinimalCii()


        /// <summary>
        /// Validates the document against the given XSD and returns all validation messages.
        /// </summary>
        protected static List<string> _ValidateAgainstSchema(XmlDocument document, string schemaPath)
        {
            XmlSchemaSet schemas = new XmlSchemaSet
            {
                XmlResolver = new XmlUrlResolver()
            };
            schemas.Add(null, schemaPath);
            document.Schemas.Add(schemas);
            List<string> validationErrors = new List<string>();
            document.Validate((sender, args) => validationErrors.Add(args.Message));
            return validationErrors;
        } // !_ValidateAgainstSchema()
    }
}
