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
using System.Globalization;
using System.Xml;
using System.Xml.XPath;

namespace ZUGFeRD
{
    internal class XmlUtils
    {
        internal static bool NodeExists(XmlNode node, string xpath, XmlNamespaceManager nsmgr = null)
        {
            if (node == null)
            {
                return false;
            }
            try
            {
                return node.SelectSingleNode(xpath, nsmgr) != null;
            }
            catch (XPathException)
            {
                return false;
            }
            catch
            {
                throw;
            };
        } // !NodeExists()


        /// <summary>
        /// Reads an xs:boolean (true/false/1/0, case-insensitive); null if the node is absent or the value is not a boolean.
        /// </summary>
        internal static bool? NodeAsBool(XmlNode node, string xpath, XmlNamespaceManager nsmgr = null)
        {
            switch (NodeAsString(node, xpath, nsmgr).Trim().ToLowerInvariant())
            {
                case "true":
                case "1":
                    return true;
                case "false":
                case "0":
                    return false;
                default:
                    return null;
            }
        } // !NodeAsBool()


        internal static string NodeAsString(XmlNode node, string xpath, XmlNamespaceManager nsmgr = null, string defaultValue = "")
        {
            if (node == null)
            {
                return defaultValue;
            }

            try
            {
                XmlNode selectedNode = node.SelectSingleNode(xpath, nsmgr);
                if (selectedNode == null)
                {
                    return defaultValue;
                }
                else if (selectedNode is XmlAttribute || selectedNode.LocalName.EndsWith("ID", StringComparison.Ordinal))
                {
                    // attributes and identifier elements (udt:IDType, cbc:ID, ...) are tokens; free text stays as written
                    return selectedNode.InnerText.Trim();
                }
                else
                {
                    return selectedNode.InnerText;
                }
            }
            catch (XPathException)
            {
                return defaultValue;
            }
            catch
            {
                throw;
            };
        } // NodeAsString()


        internal static int NodeAsInt(XmlNode node, string xpath, XmlNamespaceManager nsmgr = null, int defaultValue = 0)
        {
            if (node == null)
            {
                return defaultValue;
            }

            string temp = NodeAsString(node, xpath, nsmgr, "");
            if (Int32.TryParse(temp, NumberStyles.Integer, CultureInfo.InvariantCulture, out int retval))
            {
                return retval;
            }
            else
            {
                return defaultValue;
            }
        } // !NodeAsInt()


        /// <summary>
        ///  reads the value from given xpath and interprets the value as decimal
        /// </summary>
        internal static decimal? NodeAsDecimal(XmlNode node, string xpath, XmlNamespaceManager nsmgr = null, decimal? defaultValue = default(decimal?))
        {
            if (node == null)
            {
                return defaultValue;
            }

            return ParseDecimal(NodeAsString(node, xpath, nsmgr, "")) ?? defaultValue;
        } // !NodeAsDecimal()


        /// <summary>
        /// Parses an xs:decimal (optional sign, digits, decimal point, surrounding whitespace); null for anything else,
        /// e.g. thousands separators, exponents, parentheses or currency symbols.
        /// </summary>
        internal static decimal? ParseDecimal(string value)
        {
            const NumberStyles xsdDecimal = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
            if (decimal.TryParse(value, xsdDecimal, CultureInfo.InvariantCulture, out decimal retval))
            {
                return retval;
            }

            return null;
        } // !ParseDecimal()


        /// <summary>
        ///  reads the value from given xpath and interprets the value as date time.
        ///
        ///  If the selected element carries no format attribute but has a udt/qdt DateTimeString or DateString child
        ///  (e.g. ram:FormattedIssueDateTime), that child is read, so its format attribute is honoured.
        ///  CII formats 102 (yyyyMMdd), 610 (yyyyMM, first day of month) and 616 (yyyyWW, Monday of the ISO week) are
        ///  supported; without a format, yyyyMMdd and xs:date / xs:dateTime (with optional fraction and time zone, which
        ///  is kept as written, not converted) are accepted.
        ///  An unparseable or impossible value returns null; this method does not throw for invalid content.
        /// </summary>
        internal static DateTime? NodeAsDateTime(XmlNode node, string xpath, XmlNamespaceManager nsmgr = null, DateTime? defaultValue = null)
        {
            if (node == null)
            {
                return defaultValue;
            }

            XmlNode dateNode = node.SelectSingleNode(xpath, nsmgr);
            if (dateNode == null)
            {
                return defaultValue;
            }

            XmlElement dateElement = dateNode as XmlElement;
            if (dateElement != null && !dateElement.HasAttribute("format"))
            {
                XmlElement child = dateElement.SelectSingleNode("*[local-name()='DateTimeString' or local-name()='DateString']") as XmlElement;
                if (child != null)
                {
                    dateElement = child;
                    dateNode = child;
                }
            }

            string format = dateElement?.GetAttribute("format") ?? String.Empty;
            string rawValue = dateNode.InnerText;

            if (String.IsNullOrWhiteSpace(rawValue)) // we have to deal with real-life ZUGFeRD files :(
            {
                return defaultValue;
            }

            // to protect from space and /r /n characters
            rawValue = rawValue.Trim();

            switch (format)
            {
                case "102":
                    return _ParseExact(rawValue, "yyyyMMdd");
                case "610":
                    return _ParseExact(rawValue, "yyyyMM");
                case "616":
                    return _ParseIsoWeek(rawValue);
            }

            // if none of the codes above is present, use fallback approach
            DateTime? compact = rawValue.Length == 8 ? _ParseExact(rawValue, "yyyyMMdd") : null;
            if (compact.HasValue)
            {
                return compact;
            }

            // xs:date / xs:dateTime; DateTimeOffset keeps the clock time as written (DateTime would convert offsets to local time)
            if (DateTimeOffset.TryParseExact(rawValue, _XsdDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset parsed))
            {
                return DateTime.SpecifyKind(parsed.DateTime, DateTimeKind.Unspecified);
            }

            return null;
        } // !NodeAsDateTime()


        private static readonly string[] _XsdDateFormats =
        {
            "yyyy-MM-ddK",
            "yyyy-MM-ddTHH:mm:ssK",
            "yyyy-MM-ddTHH:mm:ss.FFFFFFFK"
        };


        private static DateTime? _ParseExact(string value, string format)
        {
            if (DateTime.TryParseExact(value, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime result))
            {
                return result;
            }

            return null;
        } // !_ParseExact()


        private static DateTime? _ParseIsoWeek(string value)
        {
            if (value.Length != 6 ||
                !Int32.TryParse(value.Substring(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out int yearNumber) ||
                !Int32.TryParse(value.Substring(4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int weekNumber))
            {
                return null;
            }

            if (yearNumber < 1 || yearNumber > 9998 || weekNumber < 1 || weekNumber > 53)
            {
                return null;
            }

            // code from https://capens.net/content/get-first-day-given-week-iso-8601
            DateTime jan4 = new DateTime(yearNumber, 1, 4, 0, 0, 0, DateTimeKind.Unspecified);
            DateTime day = jan4.AddDays((weekNumber - 1) * 7); // get a day in the requested week
            int dayOfWeek = ((int)day.DayOfWeek + 6) % 7; // get day of week, with [mon = 0 ... sun = 6] instead of [sun = 0 ... sat = 6]
            DateTime monday = day.AddDays(-dayOfWeek);
            // An ISO week belongs to the year of its Thursday. Week 53 of 2024 is not a week of 2024.
            if (monday.AddDays(3).Year != yearNumber)
            {
                return null;
            }

            return monday;
        } // !_ParseIsoWeek()


        internal static T NodeAsEnum<T>(XmlNode node, string xpath, XmlNamespaceManager nsmgr = null, T defaultValue = default(T)) where T : Enum
        {
            int value = NodeAsInt(node, xpath, nsmgr);
            if (Enum.IsDefined(typeof(T), value))
            {
                return (T)(object)value;
            }
            else
            {
                return defaultValue;
            }
        } // !NodeAsEnum<T>()
    }
}
