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
    [DataRow(-1, true)] // no OS/2 table: no restriction declared
    [DataRow(0x0000, true)] // installable
    [DataRow(0x0002, false)] // restricted license
    [DataRow(0x0004, true)] // preview & print
    [DataRow(0x0008, true)] // editable
    [DataRow(0x0006, true)] // legacy: the less restrictive bit wins
    [DataRow(0x0200, false)] // bitmap embedding only
    public void ScanReadsTheEmbeddingPermission(int fsType, bool embeddable)
    {
        DirectoryInfo directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N")));
        try
        {
            File.WriteAllBytes(Path.Combine(directory.FullName, "font.ttf"), _CreateFont("Permission", fsType));

            Assert.AreEqual(embeddable, FontInfoProvider.Scan(new[] { directory.FullName }).Single().IsEmbeddable);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>
    /// A TrueType table directory with a naming table (full name) and, unless fsType is negative, an OS/2 table.
    /// </summary>
    private static byte[] _CreateFont(string fullName, int fsType)
    {
        byte[] nameBytes = System.Text.Encoding.BigEndianUnicode.GetBytes(fullName);
        var name = new List<byte>();
        foreach (int value in new[] { 0, 1, 18, 3, 1, 0x0409, 4, nameBytes.Length, 0 }) // header, one Windows full-name record
        {
            name.AddRange(new[] { (byte)(value >> 8), (byte)value });
        }
        name.AddRange(nameBytes);
        var tables = new List<(string Tag, byte[] Data)>();
        if (fsType >= 0)
        {
            tables.Add(("OS/2", new byte[] { 0, 0, 0, 0, 1, 144, 0, 5, (byte)(fsType >> 8), (byte)fsType }));
        }
        tables.Add(("name", name.ToArray()));

        var font = new List<byte> { 0, 1, 0, 0, 0, (byte)tables.Count, 0, 0, 0, 0, 0, 0 };
        int offset = 12 + 16 * tables.Count;
        foreach (var (tag, data) in tables)
        {
            font.AddRange(System.Text.Encoding.ASCII.GetBytes(tag));
            font.AddRange(new byte[4]); // checksum
            font.AddRange(new[] { (byte)(offset >> 24), (byte)(offset >> 16), (byte)(offset >> 8), (byte)offset });
            font.AddRange(new byte[] { 0, 0, (byte)(data.Length >> 8), (byte)data.Length });
            offset += data.Length;
        }
        tables.ForEach(table => font.AddRange(table.Data));
        return font.ToArray();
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
