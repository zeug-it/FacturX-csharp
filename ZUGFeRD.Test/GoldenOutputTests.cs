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
using System.Security.Cryptography;

namespace ZUGFeRD.Test
{
    /// <summary>
    /// Writes every invoice XML of demodata/ and documentation/ in every version, profile and format
    /// into the directory named by the environment variable GOLDEN_OUT, so two builds can be compared
    /// with <c>diff -r</c>. Reported as inconclusive when GOLDEN_OUT is not set.
    /// </summary>
    [TestClass]
    public class GoldenOutputTests
    {
        [TestMethod]
        public void WriteGoldenOutput()
        {
            string? outDir = Environment.GetEnvironmentVariable("GOLDEN_OUT");
            if (string.IsNullOrEmpty(outDir))
            {
                Assert.Inconclusive("GOLDEN_OUT is not set; no golden output written.");
            }

            Directory.CreateDirectory(outDir);
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
            IEnumerable<string> inputs = new[] { "demodata", "documentation" }
                .SelectMany(dir => Directory.EnumerateFiles(Path.Combine(root, dir), "*.xml", SearchOption.AllDirectories));
            Profile[] profiles = Enum.GetValues(typeof(Profile)).Cast<Profile>().Where(p => p != Profile.Unknown).ToArray();
            List<string> failures = new List<string>();
            int written = 0;

            foreach (string input in inputs)
            {
                byte[] source = File.ReadAllBytes(input);
                // named by content hash, so renaming the data folders does not change the output names
                string key = Convert.ToHexString(SHA256.HashData(source))[..16];
                try
                {
                    InvoiceDescriptor.Load(new MemoryStream(source));
                }
                catch (Exception ex)
                {
                    failures.Add($"{key} load {ex.GetType().Name}");
                    continue;
                }

                foreach (ZUGFeRDVersion version in Enum.GetValues(typeof(ZUGFeRDVersion)))
                {
                    foreach (Profile profile in profiles)
                    {
                        foreach (ZUGFeRDFormats format in Enum.GetValues(typeof(ZUGFeRDFormats)))
                        {
                            string name = $"{key}_{(int)version}_{profile}_{format}";
                            try
                            {
                                InvoiceDescriptor desc = InvoiceDescriptor.Load(new MemoryStream(source));
                                using MemoryStream output = new MemoryStream();
                                desc.Save(output, version, profile, format);
                                File.WriteAllBytes(Path.Combine(outDir, name + ".xml"), output.ToArray());
                                written++;
                            }
                            catch (Exception ex)
                            {
                                failures.Add($"{name} {ex.GetType().Name}");
                            }
                        }
                    }
                }
            }

            File.WriteAllLines(Path.Combine(outDir, "_failures.txt"), failures.Distinct().OrderBy(f => f, StringComparer.Ordinal));
            Assert.IsGreaterThan(0, written, "no golden output written");
        }
    }
}
