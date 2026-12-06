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
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace ZUGFeRD.Render.Test
{
    [TestClass]
    public class InvoiceDescriptorHtmlRendererTests
    {
        [TestMethod]
        public async Task RenderAsyncEscapesInvoiceTextWhereverItAppears()
        {
            const string text = """</title><script></script><img title="'"><iframe></iframe>&lt;""";
            const string escaped = "&lt;/title&gt;&lt;script&gt;&lt;/script&gt;&lt;img title=&quot;&#39;&quot;&gt;&lt;iframe&gt;&lt;/iframe&gt;&amp;lt;";
            var date = new DateTime(2026, 1, 15);
            var invoice = InvoiceDescriptor.CreateInvoice(text, date, CurrencyCodes.EUR);
            var party = new Party { Name = text, Street = text, Postcode = text, City = text };
            invoice.Buyer = invoice.Seller = invoice.ShipTo = invoice.ShipFrom = party;
            invoice.SetDeliveryNoteReferenceDocument(text, date);
            var item = invoice.AddTradeLineItem(text, 10m, QuantityCodes.H87, description: text,
                id: new GlobalID(GlobalIDSchemeIdentifiers.Sirene, text), sellerAssignedID: text, buyerAssignedID: text);
            item.AddDesignatedProductClassification(DesignatedProductClassificationClassCodes.AA, listVersionID: text);
            invoice.AddNote(text);

            var html = await InvoiceDescriptorHtmlRenderer.RenderAsync(invoice);

            Assert.DoesNotContain("<script>", html);
            Assert.DoesNotContain("<img", html);
            Assert.DoesNotContain("<iframe", html);
            Assert.Contains($"<title>Invoice {escaped}</title>", html);
            Assert.Contains($"<p>{escaped}</p>", html);
        }

        [TestMethod]
        public async Task RenderAsyncPreservesInvoiceTextAndFormatting()
        {
            var invoice = InvoiceDescriptor.CreateInvoice("INV-42", new DateTime(2026, 1, 15), CurrencyCodes.EUR);
            invoice.AddTradeLineItem("Service", 12.50m, QuantityCodes.H87, description: "Monthly service");
            invoice.AddNote("Parts & labor");

            var html = await InvoiceDescriptorHtmlRenderer.RenderAsync(invoice);

            Assert.Contains("<h1>Invoice INV-42, 2026-01-15</h1>", html);
            Assert.Contains("<small>Monthly service</small>", html);
            Assert.Contains("12.50", html);
            Assert.Contains("<p>Parts &amp; labor</p>", html);
        }

        [TestMethod]
        public async Task RenderAsyncRendersMoreLinesThanScribansDefaultLoopLimit()
        {
            var invoice = InvoiceDescriptor.CreateInvoice("INV-BIG", new DateTime(2026, 1, 15), CurrencyCodes.EUR);
            for (int i = 1; i <= 1001; i++) // Scriban's default LoopLimit is 1000
            {
                invoice.AddTradeLineItem($"Item {i}", 1m, QuantityCodes.H87);
            }

            var html = await InvoiceDescriptorHtmlRenderer.RenderAsync(invoice);

            Assert.Contains("Item 1001", html);
        }

        [TestMethod]
        public async Task RenderAsyncLoadsNoExternalResources()
        {
            var invoice = InvoiceDescriptor.CreateInvoice("INV-1", new DateTime(2026, 1, 15), CurrencyCodes.EUR);

            var html = await InvoiceDescriptorHtmlRenderer.RenderAsync(invoice);

            Assert.DoesNotContain("http://", html);
            Assert.DoesNotContain("https://", html);
            Assert.DoesNotContain("<script", html);
            Assert.Contains("<style>", html);
        }
    }
}
