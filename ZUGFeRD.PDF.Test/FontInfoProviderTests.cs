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
using System.Diagnostics;

namespace ZUGFeRD.PDF.Test;

[TestClass]
public class FontInfoProviderTests
{
    // These synthetic fixtures contain only OpenType headers and naming tables.
    private static readonly string _fixtures = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "FontFixtures"));

    [TestMethod]
    public async Task ConcurrentReadersShareTheCachedSnapshot()
    {
        var snapshots = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => FontInfoProvider.GetInstalledFonts())));

        foreach (var snapshot in snapshots)
        {
            Assert.AreSame(snapshots[0], snapshot);
        }
    }

    [TestMethod]
    public void ScanOrdersFilesByOrdinalPath()
    {
        var fonts = FontInfoProvider.Scan(new[] { _fixtures, _fixtures });
        string[] paths = fonts.Select(font => Path.GetFileName(font.FilePath)).ToArray();
        CollectionAssert.AreEqual(new[]
        {
            "01-preferred.ttf", "02-unicode.otf", "03-symbol.ttf",
            "04-collection.ttc", "04-collection.ttc"
        }, paths);
        Assert.AreEqual("Opentypé", fonts[1].FamilyName);
    }

    [TestMethod]
    [DataRow("01-preferred.ttf", "Preferred")]
    [DataRow("03-symbol.ttf", "Symbøl")]
    public void ScanPrefersEnglishWindowsNamesAndDecodesSymbolNames(string fileName, string fullName)
    {
        var fonts = FontInfoProvider.Scan(new[] { _fixtures });
        Assert.AreEqual(fullName, fonts.Single(font => Path.GetFileName(font.FilePath) == fileName).FamilyName);
    }

    [TestMethod]
    [DataRow(".ttc")]
    [DataRow(".otc")]
    [DataRow(".ttf")]
    public void ScanFindsBothValidFacesAndReportsTheCorruptFace(string extension)
    {
        DirectoryInfo directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
        using StringWriter diagnostics = new StringWriter();
        using TextWriterTraceListener listener = new TextWriterTraceListener(diagnostics);
        Trace.Listeners.Add(listener);
        try
        {
            string path = Path.Combine(directory.FullName, "collection" + extension);
            File.Copy(Path.Combine(_fixtures, "04-collection.ttc"), path);

            var fonts = FontInfoProvider.Scan(new[] { directory.FullName });
            CollectionAssert.AreEqual(new[] { "Collection Regular", "Collection Bold" },
                fonts.Select(font => font.FamilyName).ToArray());
            Assert.IsTrue(fonts.All(font => font.IsCollection));
            StringAssert.Contains(diagnostics.ToString(), $"Could not read face 1 of font collection '{path}'");
        }
        finally
        {
            Trace.Listeners.Remove(listener);
            directory.Delete(recursive: true);
        }
    }
}
