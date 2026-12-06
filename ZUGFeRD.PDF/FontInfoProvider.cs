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
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ZUGFeRD.PDF
{
    internal static class FontInfoProvider
    {
        private const ushort UnicodePlatformId = 0;
        private const ushort MacOsPlatformId = 1;
        private const ushort WindowsPlatformId = 3;
        private const ushort FullFontNameId = 4;
        private const ushort WindowsUsEnglish = 0x0409;
        private const uint CollectionTag = 0x74746366; // ttcf
        private const uint NameTag = 0x6E616D65; // name
        private const uint Os2Tag = 0x4F532F32; // OS/2
        private const int Os2FsTypeOffset = 8;
        private const ushort RestrictedLicenseEmbedding = 0x0002;
        private const ushort PreviewPrintOrEditableEmbedding = 0x000C;
        private const ushort BitmapEmbeddingOnly = 0x0200;
        private const uint TrueTypeVersion = 0x00010000;
        private const uint CffVersion = 0x4F54544F; // OTTO
        private const uint AppleTrueTypeVersion = 0x74727565; // true
        private const int TableDirectoryHeaderSize = 12;
        private const int TableRecordSize = 16;
        private const int NameTableHeaderSize = 6;
        private const int NameRecordSize = 12;

        private static readonly Encoding _iso88591 = Encoding.GetEncoding(28591);
        private static readonly Encoding _macRoman = CodePagesEncodingProvider.Instance.GetEncoding(10000);
        private static readonly Lazy<IReadOnlyList<InstalledFont>> _fonts =
            new Lazy<IReadOnlyList<InstalledFont>>(() => Scan(GetDefaultFontDirectories()), LazyThreadSafetyMode.ExecutionAndPublication);

        internal static IReadOnlyList<InstalledFont> GetInstalledFonts()
        {
            return _fonts.Value;
        }

        internal static IReadOnlyList<InstalledFont> Scan(IEnumerable<string> directories)
        {
            var paths = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string directory in directories)
            {
                try
                {
                    foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                    {
                        switch (Path.GetExtension(path).ToLowerInvariant())
                        {
                            case ".ttf":
                            case ".otf":
                            case ".ttc":
                            case ".otc":
                                paths.Add(path);
                                break;
                        }
                    }
                }
                catch (DirectoryNotFoundException)
                {
                    // Optional system and user font directories may not exist.
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Trace.TraceWarning($"Could not enumerate fonts in '{directory}': {ex.Message}");
                }
            }

            var fonts = new List<InstalledFont>();
            foreach (string path in paths)
            {
                try
                {
                    using (var reader = new BinaryReader(File.OpenRead(path)))
                    {
                        ReadFonts(reader, path, fonts);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    Trace.TraceWarning($"Could not read font file '{path}': {ex.Message}");
                }
            }

            return fonts.AsReadOnly();
        }

        private static IEnumerable<string> GetDefaultFontDirectories()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                string fontDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

                if (!string.IsNullOrEmpty(fontDirectory))
                {
                    yield return fontDirectory;
                }

                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(localAppData))
                {
                    yield return Path.Combine(localAppData, "Microsoft", "Windows", "Fonts");
                }
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                yield return "/System/Library/Fonts";
                yield return "/Library/Fonts";

                string fontDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Library", "Fonts");

                yield return fontDirectory;
            }
            else
            {
                yield return "/usr/share/fonts";
                yield return "/usr/local/share/fonts";

                string fontDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Personal),
                    ".fonts");

                yield return fontDirectory;
            }
        }

        private static void ReadFonts(BinaryReader reader, string path, List<InstalledFont> fonts)
        {
            Stream stream = reader.BaseStream;
            if (ReadUInt32BigEndian(reader) != CollectionTag)
            {
                fonts.Add(ReadFace(reader, 0, path, isCollection: false));
                return;
            }

            uint version = ReadUInt32BigEndian(reader);
            uint faceCount = ReadUInt32BigEndian(reader);
            long offsetsStart = stream.Position;
            if ((version != 0x00010000 && version != 0x00020000) ||
                faceCount == 0 || faceCount > (stream.Length - offsetsStart) / sizeof(uint))
            {
                throw new InvalidDataException("Invalid font collection header.");
            }

            for (uint face = 0; face < faceCount; face++)
            {
                stream.Position = offsetsStart + (long)face * sizeof(uint);
                uint faceOffset = ReadUInt32BigEndian(reader);
                try
                {
                    fonts.Add(ReadFace(reader, faceOffset, path, isCollection: true));
                }
                catch (InvalidDataException ex)
                {
                    Trace.TraceWarning($"Could not read face {face} of font collection '{path}': {ex.Message}");
                }
            }
        }

        private static InstalledFont ReadFace(BinaryReader reader, long faceOffset, string path, bool isCollection)
        {
            Stream stream = reader.BaseStream;
            if (faceOffset > stream.Length - TableDirectoryHeaderSize)
            {
                throw new InvalidDataException("The font table directory is outside the file.");
            }

            stream.Position = faceOffset;
            uint version = ReadUInt32BigEndian(reader);
            if (version != TrueTypeVersion && version != CffVersion && version != AppleTrueTypeVersion)
            {
                throw new InvalidDataException("Invalid font table directory signature.");
            }

            ushort tableCount = ReadUInt16BigEndian(reader);
            stream.Position = faceOffset + TableDirectoryHeaderSize;
            if (tableCount > (stream.Length - stream.Position) / TableRecordSize)
            {
                throw new InvalidDataException("The font table directory is truncated.");
            }

            long nameOffset = -1, nameLength = 0, os2Offset = -1, os2Length = 0;
            for (int i = 0; i < tableCount; i++)
            {
                uint tag = ReadUInt32BigEndian(reader);
                reader.ReadUInt32(); // checksum
                long offset = ReadUInt32BigEndian(reader);
                long length = ReadUInt32BigEndian(reader);
                if (tag == NameTag)
                {
                    nameOffset = offset;
                    nameLength = length;
                }
                else if (tag == Os2Tag)
                {
                    os2Offset = offset;
                    os2Length = length;
                }
            }

            if (nameOffset < 0)
            {
                throw new InvalidDataException("The font has no naming table.");
            }

            return new InstalledFont(ReadNameTable(reader, nameOffset, nameLength), path, isCollection, IsEmbeddable(reader, os2Offset, os2Length));
        }

        /// <summary>
        /// Evaluates the OS/2 fsType embedding permissions: restricted-license fonts (unless a less restrictive
        /// bit is set as well, which legacy fonts do and which then takes precedence) and bitmap-only fonts must not
        /// be embedded as outlines. Fonts without an OS/2 table declare no restriction.
        /// </summary>
        private static bool IsEmbeddable(BinaryReader reader, long os2Offset, long os2Length)
        {
            if (os2Offset < 0)
            {
                return true;
            }
            if (os2Length < Os2FsTypeOffset + sizeof(ushort) || os2Offset + os2Length > reader.BaseStream.Length)
            {
                throw new InvalidDataException("Invalid OS/2 table bounds.");
            }

            reader.BaseStream.Position = os2Offset + Os2FsTypeOffset;
            ushort fsType = ReadUInt16BigEndian(reader);
            bool restricted = (fsType & RestrictedLicenseEmbedding) != 0 && (fsType & PreviewPrintOrEditableEmbedding) == 0;
            return !restricted && (fsType & BitmapEmbeddingOnly) == 0;
        }

        private static string ReadNameTable(BinaryReader reader, long offset, long length)
        {
            Stream stream = reader.BaseStream;
            if (length < NameTableHeaderSize || offset + length > stream.Length)
            {
                throw new InvalidDataException("Invalid naming table bounds.");
            }

            stream.Position = offset + sizeof(ushort); // Skip the naming table version.
            ushort count = ReadUInt16BigEndian(reader);
            ushort storageOffset = ReadUInt16BigEndian(reader);
            if (storageOffset < NameTableHeaderSize + count * NameRecordSize || storageOffset > length)
            {
                throw new InvalidDataException("Invalid naming table string storage offset.");
            }

            string bestName = null;
            int bestRank = int.MaxValue;
            for (int i = 0; i < count; i++)
            {
                stream.Position = offset + NameTableHeaderSize + i * NameRecordSize;
                ushort platform = ReadUInt16BigEndian(reader);
                ushort encoding = ReadUInt16BigEndian(reader);
                ushort language = ReadUInt16BigEndian(reader);
                ushort nameId = ReadUInt16BigEndian(reader);
                ushort byteCount = ReadUInt16BigEndian(reader);
                ushort stringOffset = ReadUInt16BigEndian(reader);

                if (nameId != FullFontNameId || storageOffset + stringOffset + byteCount > length)
                {
                    continue;
                }

                int rank = GetNameRank(platform, language);
                if (rank >= bestRank)
                {
                    continue;
                }

                stream.Position = offset + storageOffset + stringOffset;
                string name = GetEncoding(platform, encoding).GetString(reader.ReadBytes(byteCount));
                if (!string.IsNullOrWhiteSpace(name))
                {
                    bestName = name;
                    bestRank = rank;
                }
            }

            return bestName ?? throw new InvalidDataException("The font has no readable full name.");
        }

        private static int GetNameRank(ushort platform, ushort language)
        {
            if (platform == WindowsPlatformId)
            {
                return language == WindowsUsEnglish ? 0 : 1;
            }

            return platform == UnicodePlatformId ? 2 : 3;
        }

        private static Encoding GetEncoding(ushort platform, ushort encoding)
        {
            switch (platform)
            {
                case UnicodePlatformId:
                case WindowsPlatformId:
                    return Encoding.BigEndianUnicode;

                case MacOsPlatformId when encoding == 0:
                    return _macRoman;

                default:
                    return _iso88591;
            }
        }

        private static ushort ReadUInt16BigEndian(BinaryReader reader)
        {
            return (ushort)((reader.ReadByte() << 8) | reader.ReadByte());
        }

        private static uint ReadUInt32BigEndian(BinaryReader reader)
        {
            return ((uint)ReadUInt16BigEndian(reader) << 16) | ReadUInt16BigEndian(reader);
        }
    }
}
