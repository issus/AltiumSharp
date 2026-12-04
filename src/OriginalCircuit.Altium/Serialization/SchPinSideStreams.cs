using System.Globalization;
using System.Text;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Serialization;

/// <summary>
/// The pin data a schematic library keeps beside a component's Data stream, in one side stream per kind of data.
/// Each stream holds an entry for each pin that needs one, named by the pin's index among the component's pins.
/// The rules here are Altium Designer's own (its library exporter and importer): which pins get an entry, what the
/// entry holds, and in which order the streams are written and read.
/// </summary>
internal static class SchPinSideStreams
{
    /// <summary>The most characters a binary pin record holds of a pin's description, name or designator.</summary>
    internal const int BinaryTextLimit = 254;

    /// <summary>A pin text position or font mode that is custom (Altium's <c>ePinItemMode_Custom</c>).</summary>
    internal const int Custom = 1;

    /// <summary>The pin side streams, in the order Altium writes them and applies them when reading.</summary>
    internal static readonly string[] Names =
    [
        "PinFrac", "PinDesc", "PinMiscData", "PinTextData", "PinWideText", "PinSymbolLineWidth",
        "PinPackageLength", "PinPropagationDelay", "PinFunctionData", "PinVerticalMarginData",
    ];

    /// <summary>What a component's side streams depend on beyond its pins.</summary>
    /// <param name="FontCount">How many fonts the library's font table holds: a custom font id past it is saved as 1.</param>
    /// <param name="VerticalMargins">Whether pins with a custom text position get a PinVerticalMarginData entry.</param>
    internal readonly record struct Settings(int FontCount, bool VerticalMargins);

    /// <summary>
    /// A pin's entry in a side stream, as it is before compression, or <c>null</c> when the pin has none.
    /// </summary>
    internal static byte[]? Encode(string stream, SchPin pin, Settings settings) => stream switch
    {
        "PinFrac" => EncodeFractions(pin),
        "PinDesc" => (pin.Description ?? string.Empty) is { Length: > BinaryTextLimit } description
            ? LengthPrefixed(Encoding.ASCII.GetBytes(description[BinaryTextLimit..]))
            : null,
        "PinMiscData" => string.IsNullOrEmpty(pin.SwapIdPair) ? null : Parameters(("PairSwapID", pin.SwapIdPair)),
        "PinTextData" => EncodeTextSettings(pin, settings.FontCount),
        "PinWideText" => EncodeWideText(pin),
        "PinSymbolLineWidth" => pin.SymbolLineWidth == 0
            ? null
            : Parameters(("SymBol_LineWidth", pin.SymbolLineWidth.ToString(CultureInfo.InvariantCulture))),
        "PinPackageLength" => pin.PinPackageLength.ToRaw() == 0
            ? null
            : Parameters(("PinPackageLength", pin.PinPackageLength.ToRaw().ToString(CultureInfo.InvariantCulture))),
        "PinPropagationDelay" => pin.PinPropagationDelay == 0
            ? null
            : Parameters(("PinPropagationDelay", pin.PinPropagationDelay.ToString("E", CultureInfo.InvariantCulture))),
        "PinFunctionData" => EncodeFunctions(pin),
        "PinVerticalMarginData" => settings.VerticalMargins ? EncodeVerticalMargins(pin) : null,
        _ => throw new ArgumentOutOfRangeException(nameof(stream), stream, "Not a pin side stream."),
    };

    /// <summary>
    /// Applies a pin's entry in a side stream to the pin, as Altium does when it opens the library. The streams are
    /// applied in <see cref="Names"/> order: a long description is completed by PinDesc and replaced by PinWideText.
    /// PinFrac is not handled here; its fractions are read with the pin's record.
    /// </summary>
    internal static void Apply(string stream, SchPin pin, byte[] entry)
    {
        switch (stream)
        {
            case "PinDesc":
                pin.Description = (pin.Description ?? string.Empty) + Encoding.ASCII.GetString(LengthPrefixedBytes(entry));
                break;
            case "PinMiscData":
                if (GetParameter(UnicodeText(entry), "PairSwapID", mbcs: false, out var pair))
                    pin.SwapIdPair = pair;
                break;
            case "PinTextData":
                ApplyTextSettings(pin, entry);
                break;
            case "PinWideText":
                ApplyWideText(pin, UnicodeText(entry));
                break;
            case "PinSymbolLineWidth":
                if (GetParameter(UnicodeText(entry), "SymBol_LineWidth", mbcs: false, out var width))
                    pin.SymbolLineWidth = ParseInt(width);
                break;
            case "PinPackageLength":
                if (GetParameter(UnicodeText(entry), "PinPackageLength", mbcs: false, out var length))
                    pin.PinPackageLength = Coord.FromRaw(ParseInt(length));
                break;
            case "PinPropagationDelay":
                if (GetParameter(UnicodeText(entry), "PinPropagationDelay", mbcs: false, out var delay))
                    pin.PinPropagationDelay = double.TryParse(delay,
                        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                        CultureInfo.InvariantCulture, out var seconds) ? seconds : 0;
                break;
            case "PinFunctionData":
                var functions = UnicodeText(entry);
                pin.SelectedFunctions = ReadFunctions(functions, "PinSelectedFunctionsCount", "PinSelectedFunction");
                pin.Functions = ReadFunctions(functions, "PinDefinedFunctionsCount", "PinDefinedFunction");
                break;
            case "PinVerticalMarginData":
                var margins = UnicodeText(entry);
                if (GetParameter(margins, "PinDesignatorVerticalMargin", mbcs: false, out var designator) &&
                    int.TryParse(designator, NumberStyles.Integer, CultureInfo.InvariantCulture, out var designatorMargin))
                {
                    pin.DesignatorPositionMode = Custom;
                    pin.DesignatorCustomPositionVerticalMargin = Coord.FromRaw(designatorMargin);
                }
                if (GetParameter(margins, "PinNameVerticalMargin", mbcs: false, out var name) &&
                    int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var nameMargin))
                {
                    pin.NamePositionMode = Custom;
                    pin.NameCustomPositionVerticalMargin = Coord.FromRaw(nameMargin);
                }
                break;
        }
    }

    /// <summary>
    /// The pin's swap part and part-pin as Altium holds them, in one string: <c>part|&amp;|partpin</c>, or, for a pin
    /// read without the delimiter, the part alone (empty when it has none).
    /// </summary>
    internal static string SwapIdPartAndPartPin(SchPin pin) =>
        pin.HasSwapIdSeparator || !string.IsNullOrEmpty(pin.SwapIdSequence)
            ? $"{pin.SwapIdPart}|&|{pin.SwapIdSequence}"
            : pin.SwapIdPart ?? string.Empty;

    /// <summary>Sets the pin's swap part and part-pin from the one string Altium holds them in.</summary>
    internal static void SetSwapIdPartAndPartPin(SchPin pin, string? value)
    {
        value ??= string.Empty;
        var separator = value.IndexOf("|&|", StringComparison.Ordinal);
        pin.HasSwapIdSeparator = separator >= 0;
        pin.SwapIdPart = separator >= 0 ? value[..separator] : value;
        pin.SwapIdSequence = separator >= 0 ? value[(separator + 3)..] : string.Empty;
    }

    /// <summary>
    /// The byte Altium keeps a pin text's custom settings in: bit 0 custom position, bit 1 the orientation turns with
    /// the component, bits 2-3 the orientation in quarter turns (these three only for a custom position), bit 4 custom
    /// font.
    /// </summary>
    internal static byte TextSettings(int positionMode, int rotationAnchor, int rotation, int fontMode)
    {
        byte settings = 0;
        if (positionMode == Custom)
        {
            settings |= 1;
            if (rotationAnchor == 1)
                settings |= 2;
            settings |= (byte)((rotation << 2) & 0xC);
        }
        if (fontMode == Custom)
            settings |= 0x10;
        return settings;
    }

    /// <summary>Whether the pin's name or designator has any custom text setting.</summary>
    internal static bool HasCustomText(SchPin pin) =>
        pin.NamePositionMode == Custom || pin.NameFontMode == Custom ||
        pin.DesignatorPositionMode == Custom || pin.DesignatorFontMode == Custom;

    private static byte[]? EncodeFractions(SchPin pin)
    {
        var x = Fraction(pin.Location.X);
        var y = Fraction(pin.Location.Y);
        var length = Fraction(pin.Length);
        if (x == 0 && y == 0 && length == 0)
            return null;
        var entry = new byte[12];
        BitConverter.TryWriteBytes(entry.AsSpan(0), x);
        BitConverter.TryWriteBytes(entry.AsSpan(4), y);
        BitConverter.TryWriteBytes(entry.AsSpan(8), length);
        return entry;

        // The part of a coordinate below one DXP unit (100000), as Altium splits it: the remainder of a division that
        // truncates toward zero, so a negative coordinate has a negative fraction.
        static int Fraction(Coord value) => value.ToRaw() % 100_000;
    }

    private static byte[]? EncodeTextSettings(SchPin pin, int fontCount)
    {
        if (!HasCustomText(pin))
            return null;
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);
        Write(pin.NamePositionMode, pin.NameCustomPositionMargin, pin.NameCustomPositionRotationRelative,
            pin.NameCustomPositionRotationAnchor, pin.NameFontMode, pin.NameCustomFontId, pin.NameCustomColor);
        Write(pin.DesignatorPositionMode, pin.DesignatorCustomPositionMargin, pin.DesignatorCustomPositionRotationRelative,
            pin.DesignatorCustomPositionRotationAnchor, pin.DesignatorFontMode, pin.DesignatorCustomFontId,
            pin.DesignatorCustomColor);
        writer.Flush();
        return ms.ToArray();

        void Write(int positionMode, Coord margin, int rotation, int anchor, int fontMode, int fontId, int color)
        {
            writer.Write(TextSettings(positionMode, anchor, rotation, fontMode));
            if (positionMode == Custom)
                writer.Write(margin.ToRaw());
            if (fontMode == Custom)
            {
                writer.Write((short)(fontId > fontCount ? 1 : fontId));
                writer.Write(color);
            }
        }
    }

    private static void ApplyTextSettings(SchPin pin, byte[] entry)
    {
        if (entry.Length == 0)
            return;
        var position = 0;

        var name = Read();
        pin.NamePositionMode = name.PositionMode;
        if (name.PositionMode == Custom)
        {
            pin.NameCustomPositionRotationAnchor = name.Anchor;
            pin.NameCustomPositionRotationRelative = name.Rotation;
            pin.NameCustomPositionMargin = Coord.FromRaw(name.Margin);
        }
        pin.NameFontMode = name.FontMode;
        if (name.FontMode == Custom)
        {
            pin.NameCustomFontId = name.FontId;
            pin.NameCustomColor = name.Color;
        }

        var designator = Read();
        pin.DesignatorPositionMode = designator.PositionMode;
        if (designator.PositionMode == Custom)
        {
            pin.DesignatorCustomPositionRotationAnchor = designator.Anchor;
            pin.DesignatorCustomPositionRotationRelative = designator.Rotation;
            pin.DesignatorCustomPositionMargin = Coord.FromRaw(designator.Margin);
        }
        pin.DesignatorFontMode = designator.FontMode;
        if (designator.FontMode == Custom)
        {
            pin.DesignatorCustomFontId = designator.FontId;
            pin.DesignatorCustomColor = designator.Color;
        }

        // One text's settings. Bytes past the end of the entry read as zero, as Altium's stream reads leave them.
        (int PositionMode, int Anchor, int Rotation, int Margin, int FontMode, int FontId, int Color) Read()
        {
            var settings = Byte();
            int positionMode = 0, anchor = 0, rotation = 0, margin = 0, fontMode = 0, fontId = 0, color = 0;
            if ((settings & 1) != 0)
            {
                positionMode = Custom;
                anchor = (settings & 2) != 0 ? 1 : 0;
                rotation = (settings & 0xC) >> 2;
                margin = Int32();
            }
            if ((settings & 0x10) != 0)
            {
                fontMode = Custom;
                fontId = (short)(Byte() | (Byte() << 8));
                color = Int32();
            }
            return (positionMode, anchor, rotation, margin, fontMode, fontId, color);
        }

        int Byte() => position < entry.Length ? entry[position++] : 0;
        int Int32() => Byte() | (Byte() << 8) | (Byte() << 16) | (Byte() << 24);
    }

    private static byte[]? EncodeWideText(SchPin pin)
    {
        var text = new StringBuilder();
        Add("Desc", pin.Description);
        Add("Name", pin.Name);
        Add("Desig", pin.Designator);
        Add("SwapId", pin.SwapIdPin);
        Add("SwapIDPart", SwapIdPartAndPartPin(pin));
        Add("DefValue", pin.DefaultValue);
        return text.Length == 0 ? null : UnicodeEntry(text.ToString());

        // Altium keeps a text here when its binary record cannot hold it: too long, or not plain ASCII (Altium leaves
        // out U+008E, the character it escapes '|' with).
        void Add(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value) &&
                (value.Length >= BinaryTextLimit || value.Any(c => c > '~' && c != '\u008e')))
                AppendParameter(text, key, value);
        }
    }

    private static void ApplyWideText(SchPin pin, string text)
    {
        if (GetParameter(text, "Desc", mbcs: true, out var description))
            pin.Description = description;
        if (GetParameter(text, "Desig", mbcs: true, out var designator))
            pin.Designator = designator;
        if (GetParameter(text, "Name", mbcs: true, out var name))
            pin.Name = name;
        if (GetParameter(text, "SwapId", mbcs: true, out var swapId))
            pin.SwapIdPin = swapId;
        if (GetParameter(text, "SwapIDPart", mbcs: true, out var swapPart))
            SetSwapIdPartAndPartPin(pin, swapPart);
        if (GetParameter(text, "DefValue", mbcs: true, out var defaultValue))
            pin.DefaultValue = defaultValue;
    }

    private static byte[]? EncodeFunctions(SchPin pin)
    {
        var text = new StringBuilder();
        Add(pin.SelectedFunctions, "PinSelectedFunctionsCount", "PinSelectedFunction");
        Add(pin.Functions, "PinDefinedFunctionsCount", "PinDefinedFunction");
        return text.Length == 0 ? null : UnicodeEntry(text.ToString());

        void Add(List<string>? functions, string countKey, string key)
        {
            if (functions is not { Count: > 0 })
                return;
            AppendParameter(text, countKey, functions.Count.ToString(CultureInfo.InvariantCulture));
            for (var i = 0; i < functions.Count; i++)
                AppendParameter(text, key + (i + 1).ToString(CultureInfo.InvariantCulture), functions[i]);
        }
    }

    private static List<string> ReadFunctions(string text, string countKey, string key)
    {
        var functions = new List<string>();
        if (!GetParameter(text, countKey, mbcs: false, out var countText))
            return functions;
        var count = Math.Min(ParseInt(countText), 4096);
        for (var i = 1; i <= count; i++)
        {
            GetParameter(text, key + i.ToString(CultureInfo.InvariantCulture), mbcs: false, out var function);
            functions.Add(function);
        }
        return functions;
    }

    private static byte[]? EncodeVerticalMargins(SchPin pin)
    {
        var text = new StringBuilder();
        if (pin.DesignatorPositionMode == Custom)
            AppendParameter(text, "PinDesignatorVerticalMargin",
                pin.DesignatorCustomPositionVerticalMargin.ToRaw().ToString(CultureInfo.InvariantCulture));
        if (pin.NamePositionMode == Custom)
            AppendParameter(text, "PinNameVerticalMargin",
                pin.NameCustomPositionVerticalMargin.ToRaw().ToString(CultureInfo.InvariantCulture));
        return text.Length == 0 ? null : UnicodeEntry(text.ToString());
    }

    private static byte[] Parameters((string Key, string Value) parameter)
    {
        var text = new StringBuilder();
        AppendParameter(text, parameter.Key, parameter.Value);
        return UnicodeEntry(text.ToString());
    }

    /// <summary>
    /// Appends <c>|KEY=value</c> as Altium does: the key in upper case, and in the value '|' written as '¦' and
    /// U+008E doubled.
    /// </summary>
    private static void AppendParameter(StringBuilder text, string key, string value)
    {
        text.Append('|').Append(key.ToUpperInvariant()).Append('=');
        foreach (var c in value)
        {
            if (c == '|')
                text.Append('¦');
            else if (c == '\u008e')
                text.Append('\u008e').Append('\u008e');
            else
                text.Append(c);
        }
    }

    /// <summary>
    /// The value of the first <c>|KEY=value</c> whose key is <paramref name="key"/> (in any case), as Altium reads it.
    /// With <paramref name="mbcs"/>, a doubled U+008E is one U+008E and a single one or a '¦' is '|'; without it,
    /// U+008E is '|'. Empty, and <c>false</c>, when the key is not there.
    /// </summary>
    internal static bool GetParameter(string text, string key, bool mbcs, out string value)
    {
        value = string.Empty;
        var prefix = key + "=";
        foreach (var item in text.Split('|'))
        {
            if (!item.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;
            value = item[prefix.Length..];
            value = mbcs ? Unescape(value) : value.Replace('\u008e', '|');
            return true;
        }
        return false;

        static string Unescape(string value)
        {
            if (value.IndexOfAny(['\u008e', '¦']) < 0)
                return value;
            var result = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '\u008e' && i + 1 < value.Length && value[i + 1] == '\u008e')
                {
                    result.Append('\u008e');
                    i++;
                }
                else
                {
                    result.Append(c is '\u008e' or '¦' ? '|' : c);
                }
            }
            return result.ToString();
        }
    }

    private static byte[] UnicodeEntry(string text) => LengthPrefixed(Encoding.Unicode.GetBytes(text));

    private static byte[] LengthPrefixed(byte[] bytes)
    {
        var entry = new byte[4 + bytes.Length];
        BitConverter.TryWriteBytes(entry.AsSpan(0), bytes.Length);
        bytes.CopyTo(entry, 4);
        return entry;
    }

    /// <summary>The bytes after an entry's int32 byte count, as many as it claims and the entry holds.</summary>
    private static byte[] LengthPrefixedBytes(byte[] entry)
    {
        if (entry.Length < 4)
            return [];
        var length = Math.Clamp(BitConverter.ToInt32(entry, 0), 0, entry.Length - 4);
        return entry.AsSpan(4, length).ToArray();
    }

    private static string UnicodeText(byte[] entry) => Encoding.Unicode.GetString(LengthPrefixedBytes(entry));

    private static int ParseInt(string text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
