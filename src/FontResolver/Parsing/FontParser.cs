namespace FontResolution.Parsing;

internal static class FontParser
{
    private const int FontHeaderLength = 12;
    private const int TableRecordLength = 16;

    // The OS/2 table up to and including fsSelection
    private const int Os2DataLength = 64;

    public static FontMetadata? ExtractFontMetadata(string fontFilePath)
    {
        try
        {
            using var fs = new FileStream(fontFilePath, FileMode.Open, FileAccess.Read);
            var metadata = ParseFontMetadata(fs);
            if (metadata is not null)
            {
                metadata.FilePath = fontFilePath;
            }
            return metadata;
        }
        catch
        {
            return null;
        }
    }

    private static FontMetadata? ParseFontMetadata(Stream stream)
    {
        Span<byte> bytes = ReadBytes(stream, 0, FontHeaderLength);

        // Read the font header (big-endian)
        var scalarType = BinaryParser.ReadUint32BigEndian(bytes, 0);

        // Verify it's a valid TTF/OTF file
        if (
            scalarType != 0x00010000
            && // TrueType version 1.0
            scalarType != 0x74727565
            && // "true" - TrueType
            scalarType != 0x4F54544F
        ) // "OTTO" - OpenType with CFF outline
        {
            return null;
        }

        var tableCount = BinaryParser.ReadUint16BigEndian(bytes, 4);

        // Find the "name" and "os/2" tables
        uint? nameTableOffset = null;
        uint nameTableLength = 0;
        uint? os2TableOffset = null;
        var tableRecordOffset = 0;
        Span<byte> tableRecords = ReadBytes(
            stream,
            FontHeaderLength,
            tableCount * TableRecordLength
        );

        for (var i = 0; i < tableCount; i++)
        {
            var tag = BinaryParser.ReadAsciiString(tableRecords, tableRecordOffset, 4);
            var offset = BinaryParser.ReadUint32BigEndian(tableRecords, tableRecordOffset + 8);

            if (tag == "name")
            {
                nameTableOffset = offset;
                nameTableLength = BinaryParser.ReadUint32BigEndian(
                    tableRecords,
                    tableRecordOffset + 12
                );
            }
            else if (tag == "OS/2")
            {
                os2TableOffset = offset;
            }

            tableRecordOffset += TableRecordLength;
        }

        if (nameTableOffset is null)
        {
            return null;
        }

        var metadata = new FontMetadata();

        ParseNameTable(ReadBytes(stream, nameTableOffset.Value, nameTableLength), metadata);

        // Extract OS/2 table data if available for more accurate weight/width/style info
        var hasOs2Data =
            os2TableOffset.HasValue
            && ParseOs2Table(ReadBytes(stream, os2TableOffset.Value, Os2DataLength), metadata);

        // Parse style from subfamily if not already set from OS/2
        if (!hasOs2Data)
        {
            ParseStyleFromSubfamily(metadata, metadata.Subfamily);
        }

        // Return metadata if we at least have a family name
        return !string.IsNullOrEmpty(metadata.Family) ? metadata : null;
    }

    private static byte[] ReadBytes(Stream stream, long offset, long length)
    {
        var bytes = new byte[Math.Max(0, Math.Min(length, stream.Length - offset))];
        stream.Seek(offset, SeekOrigin.Begin);

        // A single read can return less, e.g. on network shares
        var bytesRead = 0;
        int read;
        while (
            bytesRead < bytes.Length
            && (read = stream.Read(bytes, bytesRead, bytes.Length - bytesRead)) > 0
        )
        {
            bytesRead += read;
        }

        return bytes;
    }

    private static void ParseNameTable(Span<byte> bytes, FontMetadata metadata)
    {
        var count = BinaryParser.ReadUint16BigEndian(bytes, 2);
        var stringDataOffset = BinaryParser.ReadUint16BigEndian(bytes, 4);

        // The priority of the record each value was taken from
        var namePriorities = new Dictionary<int, int>();

        var nameRecordOffset = 6;
        for (var i = 0; i < count; i++, nameRecordOffset += 12)
        {
            var platformId = BinaryParser.ReadUint16BigEndian(bytes, nameRecordOffset);
            var encodingId = BinaryParser.ReadUint16BigEndian(bytes, nameRecordOffset + 2);
            var languageId = BinaryParser.ReadUint16BigEndian(bytes, nameRecordOffset + 4);
            var nameId = BinaryParser.ReadUint16BigEndian(bytes, nameRecordOffset + 6);
            var length = BinaryParser.ReadUint16BigEndian(bytes, nameRecordOffset + 8);
            var offset = BinaryParser.ReadUint16BigEndian(bytes, nameRecordOffset + 10);

            // Windows US English first, it's UTF-16 while Mac names are only read as ASCII, then Mac
            // English, then any other language
            var priority =
                platformId == 3 && languageId == 0x0409 ? 3
                : platformId == 1 && languageId == 0 ? 2
                : 1;

            if (platformId > 3 || platformId == 2 || !IsRelevantNameId(nameId))
            {
                continue;
            }

            var stringPos = stringDataOffset + offset;

            if (stringPos + length > bytes.Length)
            {
                continue;
            }

            var nameBytes = bytes.Slice(stringPos, length);

            var decodedString = DecodeNameTableString(nameBytes, platformId, encodingId);

            if (decodedString is null)
            {
                continue;
            }

            // Records are sorted by platform and language, so the preferred one can come last
            if (!namePriorities.TryGetValue(nameId, out var storedPriority) || priority > storedPriority)
            {
                SetMetadataValue(metadata, nameId, decodedString);
                namePriorities[nameId] = priority;
            }
        }
    }

    private static bool IsRelevantNameId(ushort nameId)
    {
        return nameId is 1
            || nameId is 2
            || nameId is 4
            || nameId is 6
            || nameId is 16
            || nameId is 17;
    }

    private static void SetMetadataValue(FontMetadata metadata, ushort nameId, string value)
    {
        switch (nameId)
        {
            case 1: // Legacy Family name
                metadata.Family = value;
                break;
            case 2: // Legacy Subfamily
                metadata.Subfamily = value;
                ParseStyleFromSubfamily(metadata, value);
                break;
            case 4: // Full font name
                metadata.FullName = value;
                break;
            case 6: // PostScript name
                metadata.PostScriptName = value;
                break;
            case 16: // Preferred Family (Typographic Family)
                metadata.PreferredFamily = value;
                break;
            case 17: // Preferred Subfamily (Typographic Subfamily)
                metadata.PreferredSubfamily = value;
                break;
            default:
                break;
        }
    }

    private static void ParseStyleFromSubfamily(FontMetadata metadata, string subfamily)
    {
        if (subfamily is null)
        {
            return;
        }

        // Spelled "Extra Bold", "Extra-Bold" or "ExtraBold" depending on the font
        var lower = subfamily.ToLowerInvariant().Replace(" ", "").Replace("-", "");

        // Parse weight, width, and style
        var weight = ParseWeight(lower);
        var width = ParseWidth(lower);
        var style = ParseStyle(lower);

        // Update metadata with parsed attributes (note: FontAttributes order is Weight, Style, Width)
        metadata.Attributes = new FontAttributes
        {
            Weight = weight,
            Style = style,
            Width = width,
        };
    }

    private static FontStyle ParseStyle(string lowerSubfamily)
    {
        if (lowerSubfamily.Contains("oblique"))
        {
            return FontStyle.Oblique;
        }

        if (lowerSubfamily.Contains("italic"))
        {
            return FontStyle.Italic;
        }

        return FontStyle.Normal;
    }

    private static FontWeight ParseWeight(string lowerSubfamily)
    {
        if (lowerSubfamily.Contains("thin") || lowerSubfamily.Contains("hairline"))
        {
            return FontWeight.Thin;
        }

        if (lowerSubfamily.Contains("extralight") || lowerSubfamily.Contains("ultralight"))
        {
            return FontWeight.ExtraLight;
        }

        if (lowerSubfamily.Contains("light"))
        {
            return FontWeight.Light;
        }

        if (lowerSubfamily.Contains("medium"))
        {
            return FontWeight.Medium;
        }

        if (lowerSubfamily.Contains("semibold") || lowerSubfamily.Contains("demibold"))
        {
            return FontWeight.SemiBold;
        }

        if (lowerSubfamily.Contains("extrabold") || lowerSubfamily.Contains("ultrabold"))
        {
            return FontWeight.ExtraBold;
        }

        if (lowerSubfamily.Contains("bold"))
        {
            return FontWeight.Bold;
        }

        if (lowerSubfamily.Contains("black") || lowerSubfamily.Contains("heavy"))
        {
            return FontWeight.Black;
        }

        return FontWeight.Normal;
    }

    private static FontWidth ParseWidth(string lowerSubfamily)
    {
        // The prefixed widths contain the plain ones, so they have to be checked first
        if (lowerSubfamily.Contains("ultracondensed"))
        {
            return FontWidth.UltraCondensed;
        }

        if (lowerSubfamily.Contains("extracondensed"))
        {
            return FontWidth.ExtraCondensed;
        }

        if (lowerSubfamily.Contains("semicondensed"))
        {
            return FontWidth.SemiCondensed;
        }

        if (lowerSubfamily.Contains("condensed"))
        {
            return FontWidth.Condensed;
        }

        if (lowerSubfamily.Contains("ultraexpanded"))
        {
            return FontWidth.UltraExpanded;
        }

        if (lowerSubfamily.Contains("extraexpanded"))
        {
            return FontWidth.ExtraExpanded;
        }

        if (lowerSubfamily.Contains("semiexpanded"))
        {
            return FontWidth.SemiExpanded;
        }

        if (lowerSubfamily.Contains("expanded"))
        {
            return FontWidth.Expanded;
        }

        return FontWidth.Medium;
    }

    private static bool ParseOs2Table(Span<byte> bytes, FontMetadata metadata)
    {
        try
        {
            // OS/2 table structure (v0+):
            // Offset 4: usWeightClass (USHORT) - font weight (100-900)
            // Offset 6: usWidthClass (USHORT) - font width (1-9)
            // Offset 8: fsType (USHORT) - embedding permissions
            // Offset 62: fsSelection (USHORT) - contains style bits

            // Check if we have enough bytes for OS/2 table
            if (bytes.Length < Os2DataLength)
            {
                return false;
            }

            // Read usWeightClass (offset 4 in OS/2)
            var usWeightClass = BinaryParser.ReadUint16BigEndian(bytes, 4);
            var weight = FontWeight.Normal;
            if (usWeightClass >= 100 && usWeightClass <= 900)
            {
                weight = (FontWeight)usWeightClass;
            }

            // Read usWidthClass (offset 6 in OS/2)
            var usWidthClass = BinaryParser.ReadUint16BigEndian(bytes, 6);
            var width = FontWidth.Medium;
            if (usWidthClass >= 1 && usWidthClass <= 9)
            {
                width = WidthClassToEnum(usWidthClass);
            }

            // Read fsSelection for style bits (offset 62 in OS/2)
            var fsSelection = BinaryParser.ReadUint16BigEndian(bytes, 62);

            // Bit 9: Oblique, Bit 6: Regular, Bit 0: Italic
            var style =
                ((fsSelection & 0x0200) != 0) ? FontStyle.Oblique
                : ((fsSelection & 0x0001) != 0) ? FontStyle.Italic
                : FontStyle.Normal;

            // Update attributes with extracted OS/2 data (note: FontAttributes order is Weight, Style, Width)
            metadata.Attributes = new FontAttributes
            {
                Weight = weight,
                Style = style,
                Width = width,
            };
            return true;
        }
        catch
        {
            // Silently continue if OS/2 parsing fails
            return false;
        }
    }

    private static FontWidth WidthClassToEnum(int widthClass)
    {
        switch (widthClass)
        {
            case 1:
                return FontWidth.UltraCondensed;
            case 2:
                return FontWidth.ExtraCondensed;
            case 3:
                return FontWidth.Condensed;
            case 4:
                return FontWidth.SemiCondensed;
            case 5:
                return FontWidth.Medium;
            case 6:
                return FontWidth.SemiExpanded;
            case 7:
                return FontWidth.Expanded;
            case 8:
                return FontWidth.ExtraExpanded;
            case 9:
                return FontWidth.UltraExpanded;
            default:
                return FontWidth.Medium;
        }
    }

    private static string? DecodeNameTableString(
        Span<byte> data,
        ushort platformId,
        ushort encodingId
    )
    {
        try
        {
            // Unicode and Windows strings are UTF-16BE whatever the encoding, e.g. symbol fonts use encoding 0
            if (platformId is 0 or 3)
            {
                return BinaryParser.ReadUtf16StringBigEndian(data);
            }

            // Macintosh platform
            if (platformId == 1)
            {
                if (encodingId == 0)
                {
                    return BinaryParser.ReadAsciiString(data).TrimEnd('\0');
                }
            }

            return null;
        }
        catch
        {
            return null;
        }
    }
}
