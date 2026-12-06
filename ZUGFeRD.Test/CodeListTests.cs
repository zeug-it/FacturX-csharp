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
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ZUGFeRD.Test
{
    [TestClass]
    public class CodeListTests
    {
        private static readonly Type _EnumExtensions = typeof(InvoiceDescriptor).Assembly.GetType("ZUGFeRD.EnumExtensions")!;

        private static T RoundTrip<T>(T value, string expectedCode) where T : struct, Enum
        {
            string code = typeof(T).GetField(value.ToString())!.GetCustomAttribute<EnumStringValueAttribute>()!.Value;
            Assert.AreEqual(expectedCode, code);
            MethodInfo stringToEnum = _EnumExtensions.GetMethod("StringToEnum", BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(typeof(T));
            return (T)stringToEnum.Invoke(null, [code])!;
        }

        [TestMethod]
        public void CodeListsV17b_NewCodes_RoundTrip()
        {
            Assert.AreEqual(CurrencyCodes.XCG, RoundTrip(CurrencyCodes.XCG, "XCG"));
            Assert.AreEqual(CurrencyCodes.ANG, RoundTrip(CurrencyCodes.ANG, "ANG"));
            Assert.AreEqual(CurrencyCodes.BGN, RoundTrip(CurrencyCodes.BGN, "BGN"));

            (GlobalIDSchemeIdentifiers, string)[] icd =
            [
                (GlobalIDSchemeIdentifiers.HitachiRail, "0241"),
                (GlobalIDSchemeIdentifiers.OpenPeppolServiceProviderIdentificationScheme, "0242"),
                (GlobalIDSchemeIdentifiers.BusinessPartnerNumberCatenaX, "0243"),
                (GlobalIDSchemeIdentifiers.TaxIdentificationNigeria, "0244"),
                (GlobalIDSchemeIdentifiers.TaxIdentificationNumberSlovakia, "0245"),
                (GlobalIDSchemeIdentifiers.GermanElectronicBusinessAddress, "0246"),
                (GlobalIDSchemeIdentifiers.NameUnknown, "0247"),
                (GlobalIDSchemeIdentifiers.OmanVatIdentificationNumber, "0248"),
            ];
            foreach (var (value, code) in icd)
            {
                Assert.AreEqual(value, RoundTrip(value, code));
            }

            (ElectronicAddressSchemeIdentifiers, string)[] eas =
            [
                (ElectronicAddressSchemeIdentifiers.OpenPeppolServiceProviderIdentificationScheme, "0242"),
                (ElectronicAddressSchemeIdentifiers.TaxIdentificationNigeria, "0244"),
                (ElectronicAddressSchemeIdentifiers.TaxIdentificationNumberSlovakia, "0245"),
                (ElectronicAddressSchemeIdentifiers.GermanElectronicBusinessAddress, "0246"),
                (ElectronicAddressSchemeIdentifiers.OmanVatIdentificationNumber, "0248"),
            ];
            foreach (var (value, code) in eas)
            {
                Assert.AreEqual(value, RoundTrip(value, code));
            }
        }
    }
}
