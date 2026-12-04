using System.Globalization;
using System.Text;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Primitives;
using OriginalCircuit.Altium.Serialization.Binary;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Serialization.Writers;

/// <summary>
/// The records of a schematic document (.SchDoc) as ordered key/value lists: each in the key order Altium Designer
/// writes it in and leaving out what it leaves out (<c>FileFormatV5.Export…</c> in Altium.Sch.DataModel.dll), and the
/// merge that writes the edits made to a loaded object over the parameters its record was read with.
/// </summary>
internal static class SchDocRecords
{
    /// <summary>The HEADER value of a schematic document's FileHeader and Additional streams.</summary>
    internal const string FileHeader = "Protel for Windows - Schematic Capture Binary File Version 5.0";

    /// <summary>
    /// The parameters Altium Designer gives every new sheet, in the order it writes them: hidden, with no value (*),
    /// their names read-only.
    /// </summary>
    internal static readonly string[] StandardParameterNames =
    [
        "CurrentTime", "CurrentDate", "Time", "Date", "DocumentFullPathAndName", "DocumentName", "ModifiedDate",
        "ApprovedBy", "CheckedBy", "Author", "CompanyName", "DrawnBy", "Engineer", "Organization", "Address1",
        "Address2", "Address3", "Address4", "Title", "DocumentNumber", "Revision", "SheetNumber", "SheetTotal", "Rule",
        "ImagePath", "ProjectName", "Application_BuildNumber",
    ];

    // The version information Altium Designer writes in a new sheet's settings record (a gzip-compressed blob it reads
    // back to tell which release saved the file), as Altium Designer Develop writes it.
    private const string NewSheetFileVersionInfo =
        "H4sIAAAAAAAACp3PzWrEIBAH8FfxBUzVGFcPe9qFpYdCKW3vEzO2QqJBTduFsM9el7KnwvbjIoPDzPx/h8UPW41gB9Ua2hvoqOzr03fKUKPtpuMopOntuo92mTCUx+OMW7be+RDTM6bsY9i26wOOCBkvH4I3pmHrLk4zFN/70ZfjZRBzhhfc3oaCKcBI7pdxJE/zzT6+B5Iw+1xiIj4QW6djqCczgYQkxELyMs8xFRzO/fLqM3n7uticToczRQ1KKXCcQicHKgW3lVIrUFoxpnohQV2l8H9QdkuNPJEAE2biavhpGYt3S7ClbqjE2Yc/GLTRTLcbRrVuOeUcLQUNLWVCCrBcMMbEVYP8ZhBN+zvD4J0jM/hUYzrnPyro59yfJROw1kUCAAA=";

    /// <summary>
    /// The settings record (RECORD=31) Altium Designer writes for a new sheet: one font (Times New Roman 10, the
    /// system font), snap and visible grids of 10, the border and title block on, and a custom 1500 × 950 sheet with
    /// 6 × 4 zones.
    /// </summary>
    internal static List<KeyValuePair<string, string>> NewSheet()
    {
        var r = new Record("31");
        r.Add("FontIdCount", "1");
        r.Add("Size1", "10");
        r.Add("FontName1", "Times New Roman");
        r.Add("UseMBCS", "T");
        r.Add("IsBOC", "T");
        r.Add("HotSpotGridOn", "T");
        r.Add("HotSpotGridSize", "4");
        r.Add("SystemFont", "1");
        r.Add("BorderOn", "T");
        r.Add("TitleBlockOn", "T");
        r.Add("SheetNumberSpaceSize", "12");
        r.Add("AreaColor", "16317695");
        r.Add("SnapGridOn", "T");
        r.Add("SnapGridSize", "10");
        r.Add("VisibleGridOn", "T");
        r.Add("VisibleGridSize", "10");
        r.Add("CustomX", "1500");
        r.Add("CustomY", "950");
        r.Add("CustomXZones", "6");
        r.Add("CustomYZones", "4");
        r.Add("CustomMarginWidth", "20");
        r.Add("Display_Unit", "0");
        r.Add("FileVersionInfo", NewSheetFileVersionInfo);
        return r.Items;
    }

    /// <summary>
    /// Whether Altium Designer stores a value in UTF-8 as well as ANSI: when it has a character beyond '~' other than
    /// U+008E, the stand-in for '|' (StrUtils.HasNonAnsiSymbols).
    /// </summary>
    private static bool NeedsUtf8(string value)
    {
        foreach (var c in value)
        {
            if (c > '~' && c != '') return true;
        }
        return false;
    }

    // The UTF-8 form of a value, trimmed as Altium writes it, one character per byte for the record's ANSI encoding.
    private static string Utf8(string value) => AltiumEncoding.EncodeUtf8ParameterValue(value.Trim());

    /// <summary>
    /// A record built here other than through <see cref="Record"/> with each value Altium would also store in UTF-8 in
    /// that form, before the value itself (see <see cref="Record.Text"/>).
    /// </summary>
    private static List<KeyValuePair<string, string>> WithUtf8(IEnumerable<KeyValuePair<string, string>> record)
    {
        var result = new List<KeyValuePair<string, string>>();
        foreach (var (key, value) in record)
        {
            if (NeedsUtf8(value))
            {
                result.Add(new("%UTF8%" + key, Utf8(value)));
                result.Add(new("||" + key, value));
            }
            else
            {
                result.Add(new(key, value));
            }
        }
        return result;
    }

    /// <summary>Builds one record's parameters, leaving out the values Altium leaves out.</summary>
    private sealed class Record
    {
        private bool _pipeNext;

        public Record(string recordType) => Add("RECORD", recordType);

        public List<KeyValuePair<string, string>> Items { get; } = new();

        public void Add(string key, string value)
        {
            if (_pipeNext)
            {
                key = "|" + key;
                _pipeNext = false;
            }
            Items.Add(new KeyValuePair<string, string>(key, value));
        }

        public void Int(string key, int value)
        {
            if (value != 0) Add(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public void Bool(string key, bool value)
        {
            if (value) Add(key, "T");
        }

        public void String(string key, string? value) => Text(key, value);

        /// <summary>
        /// A text value as Altium stores one: plain ASCII as it is, anything else as UTF-8 under a <c>%UTF8%</c> key
        /// followed by its ANSI form after an empty field (<c>|%UTF8%Text=…|||Text=…</c>).
        /// </summary>
        public void Text(string key, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            if (!NeedsUtf8(value))
            {
                Add(key, value);
                return;
            }
            Add("%UTF8%" + key, Utf8(value));
            Add("||" + key, value);
        }

        /// <summary>A length in whole DXP units (10 mils) with the rest, in raw units, under <c>_Frac</c>.</summary>
        public void Coord(string key, Coord value)
        {
            var raw = value.ToRaw();
            Int(key, raw / 100_000);
            Int(key + "_Frac", raw % 100_000);
        }

        /// <summary>
        /// Puts an extra '|' before the next key. Altium Designer writes one after a placed pin's swap part, so the key
        /// that follows it reads as <c>||Key</c>.
        /// </summary>
        public void PipeNext() => _pipeNext = true;

        /// <summary>
        /// The bookkeeping every object of a document starts with: its owner, whether it can be selected on its own, its
        /// position in the sheet's object list, and the part and display mode it is drawn in.
        /// </summary>
        public void Placement(int? ownerIndex, bool isNotAccessible, int indexInSheet, int ownerPartId,
            int ownerPartDisplayMode, bool graphicallyLocked)
        {
            if (ownerIndex is { } owner) Int("OwnerIndex", owner);
            Bool("IsNotAccesible", isNotAccessible);
            Int("IndexInSheet", indexInSheet);
            Int("OwnerPartId", ownerPartId);
            Int("OwnerPartDisplayMode", ownerPartDisplayMode);
            Bool("GraphicallyLocked", graphicallyLocked);
        }
    }

    /// <summary>
    /// A placed component's record (RECORD=1). <paramref name="indexInSheet"/> is its position among the sheet's objects.
    /// A component built in code gets the values Altium gives one placed from a library: its design item id and pin
    /// count when it has none of its own.
    /// </summary>
    internal static List<KeyValuePair<string, string>> Component(SchComponent c, int indexInSheet)
    {
        var r = new Record("1");
        r.Text("LibReference", !string.IsNullOrEmpty(c.LibReference) ? c.LibReference : c.Name);
        r.Text("ComponentDescription", c.Description);
        r.Int("PartCount", c.PartCount + 1);
        r.Int("DisplayModeCount", c.DisplayModeCount);
        r.Placement(null, false, indexInSheet, c.OwnerPartId, c.OwnerPartDisplayMode, c.GraphicallyLocked);
        r.Coord("Location.X", c.Location.X);
        r.Coord("Location.Y", c.Location.Y);
        r.Int("DisplayMode", c.DisplayMode);
        r.Bool("IsMirrored", c.IsMirrored);
        r.Int("Orientation", c.Orientation);
        r.Int("CurrentPartId", c.CurrentPartId);
        r.Bool("ShowHiddenFields", c.ShowHiddenFields);
        r.Bool("ShowHiddenPins", c.ShowHiddenPins);
        r.Text("LibraryPath", c.LibraryPath);
        r.Text("SourceLibraryName", c.SourceLibraryName);
        r.Text("DatabaseTableName", c.DatabaseTableName);
        r.Text("SheetPartFileName", c.SheetPartFileName);
        r.Text("TargetFileName", c.TargetFileName);
        r.String("UniqueID", c.UniqueId);
        r.Int("AreaColor", c.AreaColor);
        r.Int("Color", c.Color);
        r.Int("PinColor", c.PinColor);
        r.Bool("OverideColors", c.OverrideColors);
        r.Bool("DisplayFieldNames", c.DisplayFieldNames);
        r.Bool("DesignatorLocked", c.DesignatorLocked);
        r.Add("PartIDLocked", c.PartIdLocked ? "T" : "F");
        r.Bool("PinsMoveable", c.PinsMoveable);
        r.Text("AliasList", c.AliasList);
        r.Text("DesignItemId", !string.IsNullOrEmpty(c.DesignItemId) || c.IsLoaded ? c.DesignItemId : c.Name);
        r.String("VaultGUID", c.VaultGuid);
        r.String("ItemGUID", c.ItemGuid);
        r.String("RevisionGUID", c.RevisionGuid);
        r.String("SymbolVaultGUID", c.SymbolVaultGuid);
        r.String("SymbolItemGUID", c.SymbolItemGuid);
        r.String("SymbolRevisionGUID", c.SymbolRevisionGuid);
        r.String("GenericComponentTemplateGUID", c.GenericComponentTemplateGuid);
        r.Int("AllPinCount", !c.IsLoaded && c.AllPinCount == 0 ? c.Pins.Count : c.AllPinCount);
        r.Int("ComponentKind", c.ComponentKind);
        if (c.ComponentKindVersion2 is { } kindVersion2)
            r.Add("ComponentKindVersion2", kindVersion2.ToString(CultureInfo.InvariantCulture));

        // Not ones Altium Designer writes today: kept for a component read with them.
        r.String("SymbolReference", c.SymbolReference);
        r.String("DatabaseLibraryName", c.DatabaseLibraryName);
        r.String("LibraryIdentifier", c.LibraryIdentifier);
        r.String("NotUsedBTableName", c.NotUsedBTableName);
        r.String("ConfigurationParameters", c.ConfigurationParameters);
        r.String("ConfiguratorName", c.ConfiguratorName);
        r.Bool("Disabled", c.Disabled);
        r.Bool("Dimmed", c.Dimmed);
        r.Bool("IsUnmanaged", c.IsUnmanaged);
        r.Bool("IsUserConfigurable", c.IsUserConfigurable);
        r.Int("LibIdentifierKind", c.LibIdentifierKind);
        r.String("RevisionDetails", c.RevisionDetails);
        r.String("RevisionHRID", c.RevisionHrid);
        r.String("RevisionState", c.RevisionState);
        r.String("RevisionStatus", c.RevisionStatus);
        r.String("SymbolItemsGUID", c.SymbolItemsGuid);
        r.Bool("UseDBTableName", c.UseDbTableName);
        r.Bool("UseLibraryName", c.UseLibraryName);
        r.Int("VariantOption", c.VariantOption);
        r.String("VaultHRID", c.VaultHrid);
        return r.Items;
    }

    /// <summary>A placed pin's record (RECORD=2), owned by its component's record.</summary>
    internal static List<KeyValuePair<string, string>> Pin(SchPin pin, int? ownerIndex)
    {
        var r = new Record("2");
        if (ownerIndex is { } owner) r.Int("OwnerIndex", owner);
        r.Int("IndexInSheet", pin.IndexInSheet); // not one Altium writes for a pin: kept for a pin read with it
        r.Int("OwnerPartId", pin.OwnerPartId);
        r.Int("OwnerPartDisplayMode", pin.OwnerPartDisplayMode);
        r.Int("SymBol_InnerEdge", pin.SymbolInnerEdge);
        r.Int("SymBol_OuterEdge", pin.SymbolOuterEdge);
        r.Int("SymBol_Inner", pin.SymbolInside);
        r.Int("SymBol_Outer", pin.SymbolOutside);
        r.Text("Description", pin.Description);
        r.Int("FormalType", pin.FormalType);
        r.Int("Electrical", (int)pin.ElectricalType);
        r.Int("PinConglomerate", SchLibWriter.GetPinConglomerate(pin));
        r.Coord("PinLength", pin.Length);
        r.Coord("Location.X", pin.Location.X);
        r.Coord("Location.Y", pin.Location.Y);
        r.Int("Color", pin.Color);
        r.Text("Name", pin.Name);
        r.Text("Designator", pin.Designator);
        r.Text("SwapIdPin", pin.SwapIdPin);

        // The swap part field, "part|&|partpin": Altium writes its '|' as '¦' in the UTF-8 form and as the byte 0x8E
        // ('Ž' in Windows-1252) in the ANSI form, and puts an extra '|' before the key that follows.
        var swapPart = SchPinSideStreams.SwapIdPartAndPartPin(pin);
        if (swapPart.Contains('|', StringComparison.Ordinal))
        {
            r.Add("%UTF8%SwapIDPart", AltiumEncoding.EncodeUtf8ParameterValue(swapPart.Replace('|', '¦')));
            r.Add("||SwapIDPart", swapPart.Replace('|', 'Ž'));
            r.PipeNext();
        }
        else
        {
            r.Text("SwapIDPart", swapPart);
        }

        r.Text("DefaultValue", pin.DefaultValue);
        r.String("SwapIdPair", pin.SwapIdPair);
        TextSettings(r, "PinName_PositionConglomerate", "Name", pin.NamePositionMode, pin.NameCustomPositionRotationAnchor,
            pin.NameCustomPositionRotationRelative, pin.NameCustomPositionMargin, pin.NameCustomPositionVerticalMargin,
            pin.NameFontMode, pin.NameCustomFontId, pin.NameCustomColor);
        TextSettings(r, "PinDesignator_PositionConglomerate", "Designator", pin.DesignatorPositionMode,
            pin.DesignatorCustomPositionRotationAnchor, pin.DesignatorCustomPositionRotationRelative,
            pin.DesignatorCustomPositionMargin, pin.DesignatorCustomPositionVerticalMargin, pin.DesignatorFontMode,
            pin.DesignatorCustomFontId, pin.DesignatorCustomColor);
        r.Int("SymBol_LineWidth", pin.SymbolLineWidth);
        r.Coord("PinPackageLength", pin.PinPackageLength);
        // Always written, in seconds, as .NET's "E" format writes it (0.000000E+000).
        r.Add("PinPropagationDelay", pin.PinPropagationDelay.ToString("E", CultureInfo.InvariantCulture));
        r.String("UniqueID", pin.UniqueId);
        Functions(r, "PinSelectedFunctionsCount", "PinSelectedFunction", pin.SelectedFunctions);
        Functions(r, "PinDefinedFunctionsCount", "PinDefinedFunction", pin.Functions);

        // Not ones Altium Designer writes today: kept for a pin read with them.
        r.Int("Width", pin.Width);
        r.Int("AreaColor", pin.AreaColor);
        r.String("HiddenNetName", pin.HiddenNetName);
        r.Bool("Disabled", pin.Disabled);
        r.Bool("Dimmed", pin.Dimmed);
        return r.Items;

        static void Functions(Record r, string countKey, string key, List<string>? functions)
        {
            if (functions is not { Count: > 0 }) return;
            r.Add(countKey, functions.Count.ToString(CultureInfo.InvariantCulture));
            for (var i = 0; i < functions.Count; i++)
                r.Text(key + (i + 1).ToString(CultureInfo.InvariantCulture), functions[i]);
        }
    }

    private static void TextSettings(Record r, string settingsKey, string prefix, int positionMode, int anchor,
        int rotation, Coord margin, Coord verticalMargin, int fontMode, int fontId, int color)
    {
        if (positionMode != SchPinSideStreams.Custom && fontMode != SchPinSideStreams.Custom)
            return;
        r.Int(settingsKey, SchPinSideStreams.TextSettings(positionMode, anchor, rotation, fontMode));
        if (positionMode == SchPinSideStreams.Custom)
        {
            r.Coord(prefix + "_CustomPosition_Margin", margin);
            r.Coord(prefix + "_CustomPosition_VerticalMargin", verticalMargin);
        }
        if (fontMode == SchPinSideStreams.Custom)
        {
            r.Int(prefix + "_CustomFontID", fontId);
            r.Int(prefix + "_CustomColor", color);
        }
    }

    private static List<KeyValuePair<string, string>> Wire(SchWire w, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("27");
        r.Placement(ownerIndex, w.IsNotAccessible, indexInSheet, w.OwnerPartId, w.OwnerPartDisplayMode, w.GraphicallyLocked);
        r.Int("LineWidth", w.LineWidth);
        r.Int("Color", w.Color);
        r.Int("UnderlineColor", w.UnderlineColor);
        r.String("UniqueID", w.UniqueId);
        Vertices(r, w.Vertices);
        r.Int("LineStyle", (int)w.LineStyle);
        r.Int("AreaColor", w.AreaColor);
        r.Bool("IsSolid", w.IsSolid);
        r.Bool("Transparent", w.IsTransparent);
        r.Bool("AutoWire", w.AutoWire);
        r.Bool("Disabled", w.Disabled);
        r.Bool("Dimmed", w.Dimmed);
        return r.Items;
    }

    private static void Vertices(Record r, IReadOnlyList<CoordPoint> vertices)
    {
        r.Int("LocationCount", vertices.Count);
        for (var i = 0; i < vertices.Count; i++)
        {
            var n = (i + 1).ToString(CultureInfo.InvariantCulture);
            r.Coord("X" + n, vertices[i].X);
            r.Coord("Y" + n, vertices[i].Y);
        }
    }

    private static List<KeyValuePair<string, string>> Junction(SchJunction j, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("29");
        r.Placement(ownerIndex, j.IsNotAccessible, indexInSheet, j.OwnerPartId, j.OwnerPartDisplayMode, j.GraphicallyLocked);
        r.Coord("Location.X", j.Location.X);
        r.Coord("Location.Y", j.Location.Y);
        r.Int("Color", j.Color);
        r.Bool("Locked", j.Locked);
        r.String("UniqueID", j.UniqueId);
        r.Bool("Disabled", j.Disabled);
        r.Bool("Dimmed", j.Dimmed);
        return r.Items;
    }

    private static List<KeyValuePair<string, string>> NetLabel(SchNetLabel n, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("25");
        r.Placement(ownerIndex, n.IsNotAccessible, indexInSheet, n.OwnerPartId, n.OwnerPartDisplayMode, n.GraphicallyLocked);
        r.Coord("Location.X", n.Location.X);
        r.Coord("Location.Y", n.Location.Y);
        r.Int("Orientation", n.Orientation);
        r.Int("Justification", (int)n.Justification);
        r.Int("Color", n.Color);
        r.Int("FontID", n.FontId);
        r.String("Text", n.Text);
        r.Bool("IsMirrored", n.IsMirrored);
        r.String("UniqueID", n.UniqueId);
        r.Int("AreaColor", n.AreaColor);
        r.Bool("Disabled", n.Disabled);
        r.Bool("Dimmed", n.Dimmed);
        return r.Items;
    }

    private static List<KeyValuePair<string, string>> Power(SchPowerObject p, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("17");
        r.Placement(ownerIndex, p.IsNotAccessible, indexInSheet, p.OwnerPartId, p.OwnerPartDisplayMode, p.GraphicallyLocked);
        r.Int("Style", (int)p.Style);
        r.Add("ShowNetName", p.ShowNetName ? "T" : "F");
        r.Coord("Location.X", p.Location.X);
        r.Coord("Location.Y", p.Location.Y);
        r.Int("Orientation", (int)(p.Rotation / 90.0) % 4);
        r.Int("Color", p.Color);
        r.Int("FontID", p.FontId);
        r.String("Text", p.Text);
        r.Bool("IsCrossSheetConnector", p.IsCrossSheetConnector);
        r.String("UniqueID", p.UniqueId);
        r.Int("AreaColor", p.AreaColor);
        r.Bool("IsCustomStyle", p.IsCustomStyle);
        r.Bool("IsMirrored", p.IsMirrored);
        r.Int("Justification", p.Justification);
        r.Bool("Disabled", p.Disabled);
        r.Bool("Dimmed", p.Dimmed);
        return r.Items;
    }

    /// <summary>A bus's record (RECORD=26), in the order Altium writes one.</summary>
    private static List<KeyValuePair<string, string>> Bus(SchBus b, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("26");
        r.Placement(ownerIndex, b.IsNotAccessible, indexInSheet, b.OwnerPartId, b.OwnerPartDisplayMode, b.GraphicallyLocked);
        r.Int("LineWidth", b.LineWidth);
        r.Int("Color", b.Color);
        Vertices(r, b.Vertices);
        r.String("UniqueID", b.UniqueId);
        // Kept by the model but not by Altium Designer's own records.
        r.Int("LineStyle", b.LineStyle);
        r.Int("AreaColor", b.AreaColor);
        r.Bool("Disabled", b.Disabled);
        r.Bool("Dimmed", b.Dimmed);
        return r.Items;
    }

    /// <summary>A bus entry's record (RECORD=37), in the order Altium writes one.</summary>
    private static List<KeyValuePair<string, string>> BusEntry(SchBusEntry b, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("37");
        r.Placement(ownerIndex, b.IsNotAccessible, indexInSheet, b.OwnerPartId, b.OwnerPartDisplayMode, b.GraphicallyLocked);
        r.String("UniqueID", b.UniqueId);
        r.Coord("Location.X", b.Location.X);
        r.Coord("Location.Y", b.Location.Y);
        r.Coord("Corner.X", b.Corner.X);
        r.Coord("Corner.Y", b.Corner.Y);
        r.Int("LineWidth", b.LineWidth);
        r.Int("Color", b.Color);
        r.Bool("Disabled", b.Disabled);
        r.Bool("Dimmed", b.Dimmed);
        return r.Items;
    }

    // The text Altium Designer stores for a sheet entry's arrow kind and name style and a sheet symbol's type, indexed
    // by the value the models hold (SchDataUtils.ArrowKindToString, BusTextStyleToString, SheetSymbolTypeToString).
    private static readonly string[] ArrowKinds = ["Block & Triangle", "Triangle", "Arrow", "Arrow Tail"];
    private static readonly string[] TextStyles = ["Full", "Prefix"];
    private static readonly string[] SheetSymbolTypes = ["Normal", "Device Sheet", "Design Item"];

    // The text Altium Designer stores for a No-ERC marker's symbol (SchDataSerializer.NoERCSymbolStrings).
    private static readonly string[] NoErcSymbols = ["Thin Cross", "Thick Cross", "Small Cross", "Checkbox", "Triangle"];

    /// <summary>A sheet entry's arrow kind as read from its record: Altium's name for it, or a number.</summary>
    internal static int ArrowKind(ParameterCollection p) => Named(p["ARROWKIND"].AsStringOrDefault(), ArrowKinds);

    /// <summary>A sheet entry's name style as read from its record: Altium's name for it, or a number.</summary>
    internal static int TextStyle(ParameterCollection p) => Named(p["TEXTSTYLE"].AsStringOrDefault(), TextStyles);

    /// <summary>A sheet symbol's type as read from its record: Altium's name for it, or a number.</summary>
    internal static int SheetSymbolType(ParameterCollection p) => Named(p["SYMBOLTYPE"].AsStringOrDefault(), SheetSymbolTypes);

    /// <summary>A No-ERC marker's symbol as read from its record: Altium's name for it, or a number.</summary>
    internal static int NoErcSymbol(ParameterCollection p) => Named(p["SYMBOL"].AsStringOrDefault(), NoErcSymbols);

    private static int Named(string? value, string[] names)
    {
        if (string.IsNullOrEmpty(value))
            return 0;
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            return number;
        var index = Array.FindIndex(names, n => string.Equals(n, value, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? 0 : index;
    }

    private static string Name(int value, string[] names) =>
        value >= 0 && value < names.Length ? names[value] : value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A sheet symbol's record (RECORD=15), in the order Altium writes one. Its name and file name are not part of it:
    /// they are the labels that follow its entries (see <see cref="SheetSymbolLabel"/>).
    /// </summary>
    private static List<KeyValuePair<string, string>> SheetSymbol(SchSheetSymbol s, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("15");
        r.Placement(ownerIndex, s.IsNotAccessible, indexInSheet, s.OwnerPartId, s.OwnerPartDisplayMode, s.GraphicallyLocked);
        r.Coord("Location.X", s.Location.X);
        r.Coord("Location.Y", s.Location.Y);
        r.Coord("XSize", s.XSize);
        r.Coord("YSize", s.YSize);
        r.Int("LineWidth", s.LineWidth);
        r.Int("Color", s.Color);
        r.Int("AreaColor", s.AreaColor);
        r.Bool("IsSolid", s.IsSolid);
        r.Bool("ShowHiddenFields", s.ShowHiddenFields);
        r.String("UniqueID", s.UniqueId);
        r.Add("SymbolType", Name(s.SymbolType, SheetSymbolTypes));
        r.Text("DesignItemId", s.DesignItemId);
        r.Text("SourceLibraryName", s.SourceLibraryName);
        r.String("VaultGUID", s.VaultGuid);
        r.String("ItemGUID", s.ItemGuid);
        r.String("RevisionGUID", s.RevisionGuid);
        // Kept by the model but not by Altium Designer's own records.
        r.Bool("IsMirrored", s.IsMirrored);
        r.Int("LibIdentifierKind", s.LibIdentifierKind);
        r.Text("LibraryIdentifier", s.LibraryIdentifier);
        r.Bool("Disabled", s.Disabled);
        r.Bool("Dimmed", s.Dimmed);
        return r.Items;
    }

    /// <summary>A sheet entry's record (RECORD=16), in the order Altium writes one.</summary>
    private static List<KeyValuePair<string, string>> SheetEntry(SchSheetEntry e, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("16");
        r.Placement(ownerIndex, e.IsNotAccessible, indexInSheet, e.OwnerPartId, e.OwnerPartDisplayMode, e.GraphicallyLocked);
        r.Int("Side", e.Side);
        // In whole 100-mil steps, the rest in raw units under DistanceFromTop_Frac1.
        var distance = e.DistanceFromTop.ToRaw();
        r.Int("DistanceFromTop", distance / 1_000_000);
        r.Int("DistanceFromTop_Frac1", distance % 1_000_000);
        r.Int("Color", e.Color);
        r.Int("AreaColor", e.AreaColor);
        r.Int("TextColor", e.TextColor);
        r.Int("TextFontID", e.FontId);
        r.Add("TextStyle", Name(e.TextStyle, TextStyles));
        r.Text("Name", e.Name);
        r.Text("HarnessType", e.HarnessType);
        r.String("UniqueID", e.UniqueId);
        r.Int("IOType", e.IoType);
        r.Int("Style", e.Style);
        r.Add("ArrowKind", Name(e.ArrowKind, ArrowKinds));
        // Kept by the model but not by Altium Designer's own records.
        r.Int("HarnessColor", e.HarnessColor);
        r.Bool("Disabled", e.Disabled);
        r.Bool("Dimmed", e.Dimmed);
        return r.Items;
    }

    /// <summary>
    /// A text frame's record (RECORD=28), in the order Altium writes one (ExportTextFrame), with the keys older files
    /// also have (LineStyle, Orientation, Transparent) where those files have them.
    /// </summary>
    private static List<KeyValuePair<string, string>> TextFrame(SchTextFrame t, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("28");
        r.Placement(ownerIndex, t.IsNotAccessible, indexInSheet, t.OwnerPartId, t.OwnerPartDisplayMode, t.GraphicallyLocked);
        r.Coord("Location.X", t.Corner1.X);
        r.Coord("Location.Y", t.Corner1.Y);
        r.Coord("Corner.X", t.Corner2.X);
        r.Coord("Corner.Y", t.Corner2.Y);
        r.Int("LineWidth", t.LineWidth);
        r.Int("Color", t.BorderColor);
        r.Int("LineStyle", t.LineStyle);
        r.Int("AreaColor", t.FillColor);
        r.Int("TextColor", t.TextColor);
        r.Int("FontID", t.FontId);
        r.Bool("IsSolid", t.IsFilled);
        r.Bool("ShowBorder", t.ShowBorder);
        r.Int("Orientation", t.Orientation);
        r.Int("Alignment", (int)t.Alignment);
        r.Bool("WordWrap", t.WordWrap);
        r.Bool("ClipToRect", t.ClipToRect);
        r.Text("Text", t.Text);
        r.Int("TextMargin", t.TextMargin);
        r.Int("TextMargin_Frac", t.TextMarginFrac);
        r.Bool("Transparent", t.IsTransparent);
        r.String("UniqueID", t.UniqueId);
        // Kept by the model but not by Altium Designer's own records.
        r.Bool("Disabled", t.Disabled);
        r.Bool("Dimmed", t.Dimmed);
        return r.Items;
    }

    /// <summary>A port's record (RECORD=18), in the order Altium writes one.</summary>
    private static List<KeyValuePair<string, string>> Port(SchPort p, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("18");
        r.Placement(ownerIndex, p.IsNotAccessible, indexInSheet, p.OwnerPartId, p.OwnerPartDisplayMode, p.GraphicallyLocked);
        r.Int("Style", p.Style);
        r.Int("IOType", p.IoType);
        r.Int("Alignment", p.Alignment);
        r.Coord("Width", p.Width);
        r.Coord("Location.X", p.Location.X);
        r.Coord("Location.Y", p.Location.Y);
        r.Int("Color", p.Color);
        r.Int("FontID", p.FontId);
        r.Int("AreaColor", p.AreaColor);
        r.Int("TextColor", p.TextColor);
        r.Text("Name", p.Name);
        r.Text("HarnessType", p.HarnessType);
        r.String("UniqueID", p.UniqueId);
        r.Coord("Height", p.Height);
        r.Int("BorderWidth", p.BorderWidth);
        r.Bool("AutoSize", p.AutoSize);
        r.Bool("PortNameIsHidden", !p.ShowNetName);
        // Kept by the model but not by Altium Designer's own records.
        r.Int("ConnectedEnd", p.ConnectedEnd);
        r.Text("CrossReference", p.CrossReference);
        r.Int("HarnessColor", p.HarnessColor);
        r.Bool("IsCustomStyle", p.IsCustomStyle);
        r.Bool("Disabled", p.Disabled);
        r.Bool("Dimmed", p.Dimmed);
        return r.Items;
    }

    /// <summary>
    /// A No-ERC marker's record (RECORD=22), in the order Altium writes one: whether it is active and whether it
    /// suppresses everything are always written, and what it suppresses only when it does not suppress everything.
    /// </summary>
    private static List<KeyValuePair<string, string>> NoErc(SchNoErc n, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("22");
        r.Placement(ownerIndex, n.IsNotAccessible, indexInSheet, n.OwnerPartId, n.OwnerPartDisplayMode, n.GraphicallyLocked);
        r.Coord("Location.X", n.Location.X);
        r.Coord("Location.Y", n.Location.Y);
        r.Int("Color", n.Color);
        r.Int("Orientation", n.Orientation);
        r.Add("Symbol", Name(n.Symbol, NoErcSymbols));
        r.Add("IsActive", n.IsActive ? "T" : "F");
        r.Add("SuppressAll", n.SuppressAll ? "T" : "F");
        if (!n.SuppressAll)
        {
            r.String("ErrorKindSetToSuppress", n.ErrorKindSetToSuppress);
            r.String("ConnectionPairsToSuppress", n.ConnectionPairsToSuppress);
        }
        r.String("UniqueID", n.UniqueId);
        // Kept by the model but not by Altium Designer's own records.
        r.Int("AreaColor", n.AreaColor);
        r.Bool("Disabled", n.Disabled);
        r.Bool("Dimmed", n.Dimmed);
        return r.Items;
    }

    /// <summary>
    /// The label that shows a sheet symbol's name (RECORD=32) or the file name of the sheet it stands for (RECORD=33),
    /// owned by the sheet symbol at <paramref name="ownerIndex"/>, in the order Altium writes one.
    /// </summary>
    internal static List<KeyValuePair<string, string>> SheetSymbolLabel(SchLabel label, bool isFileName, int ownerIndex)
    {
        var r = new Record(isFileName ? "33" : "32");
        r.Placement(ownerIndex, label.IsNotAccessible, -1, -1, label.OwnerPartDisplayMode, label.GraphicallyLocked);
        r.Coord("Location.X", label.Location.X);
        r.Coord("Location.Y", label.Location.Y);
        r.Int("Orientation", (int)(label.Rotation / 90.0) % 4);
        r.Int("Justification", (int)label.Justification);
        r.Int("Color", label.Color);
        r.Int("FontID", label.FontId);
        r.Bool("IsHidden", label.IsHidden);
        r.Text("Text", label.Text);
        r.Bool("IsMirrored", label.IsMirrored);
        r.String("UniqueID", label.UniqueId);
        return r.Items;
    }

    /// <summary>A sheet template's record (RECORD=39), which owns the sheet's border and title block.</summary>
    private static List<KeyValuePair<string, string>> Template(SchTemplate t, int? ownerIndex, int indexInSheet)
    {
        var r = new Record("39");
        r.Placement(ownerIndex, t.IsNotAccessible, indexInSheet, t.OwnerPartId, 0, false);
        r.String("FileName", t.FileName);
        return r.Items;
    }

    /// <summary>
    /// The record of any object a document holds, owned by the record at <paramref name="ownerIndex"/> (none when
    /// null) and at <paramref name="indexInSheet"/> in its owner's object list (the object's stored IndexInSheet when
    /// null). Null for an object no record is written for.
    /// </summary>
    internal static List<KeyValuePair<string, string>>? Primitive(object primitive, int? ownerIndex, int? indexInSheet)
    {
        var index = 0;
        switch (primitive)
        {
            case SchPin pin: return Pin(pin, ownerIndex);
            case SchComponent component: return Component(component, indexInSheet ?? component.IndexInSheet);
            case SchWire wire: return Wire(wire, ownerIndex, indexInSheet ?? wire.IndexInSheet);
            case SchJunction junction: return Junction(junction, ownerIndex, indexInSheet ?? junction.IndexInSheet);
            case SchNetLabel netLabel: return NetLabel(netLabel, ownerIndex, indexInSheet ?? netLabel.IndexInSheet);
            case SchPowerObject power: return Power(power, ownerIndex, indexInSheet ?? power.IndexInSheet);
            case SchTemplate template: return Template(template, ownerIndex, indexInSheet ?? template.IndexInSheet);
            case SchParameter p: return Captured(w => SchLibWriter.WriteParameterRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchLine p: return Captured(w => SchLibWriter.WriteLineRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchRectangle p: return Captured(w => SchLibWriter.WriteRectangleRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchLabel p: return Captured(w => SchLibWriter.WriteLabelRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchArc p: return Captured(w => SchLibWriter.WriteArcRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchPolygon p: return Captured(w => SchLibWriter.WritePolygonRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchPolyline p: return Captured(w => SchLibWriter.WritePolylineRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchBezier p: return Captured(w => SchLibWriter.WriteBezierRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchEllipse p: return Captured(w => SchLibWriter.WriteEllipseRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchRoundedRectangle p: return Captured(w => SchLibWriter.WriteRoundedRectangleRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchPie p: return Captured(w => SchLibWriter.WritePieRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchEllipticalArc p: return Captured(w => SchLibWriter.WriteEllipticalArcRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchTextFrame p: return TextFrame(p, ownerIndex, indexInSheet ?? p.IndexInSheet);
            case SchImage p: return Captured(w => SchLibWriter.WriteImageRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchSymbol p: return Captured(w => SchLibWriter.WriteSymbolRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchNoErc p: return NoErc(p, ownerIndex, indexInSheet ?? p.IndexInSheet);
            case SchBus p: return Bus(p, ownerIndex, indexInSheet ?? p.IndexInSheet);
            case SchBusEntry p: return BusEntry(p, ownerIndex, indexInSheet ?? p.IndexInSheet);
            case SchPort p: return Port(p, ownerIndex, indexInSheet ?? p.IndexInSheet);
            case SchSheetSymbol p: return SheetSymbol(p, ownerIndex, indexInSheet ?? p.IndexInSheet);
            case SchSheetEntry p: return SheetEntry(p, ownerIndex, indexInSheet ?? p.IndexInSheet);
            case SchParameterSet p: return Captured(w => SchLibWriter.WriteParameterSetRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchBlanket p: return Captured(w => SchLibWriter.WriteBlanketRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchImplementation p: return Captured(w => SchLibWriter.WriteImplementationRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchMapDefiner p: return Captured(w => SchLibWriter.WriteMapDefinerRecord(w, p, ref index), ownerIndex, indexInSheet);
            case SchNote p: return Placed(Note(p), ownerIndex, indexInSheet);
            case SchHyperlink p: return Placed(Hyperlink(p), ownerIndex, indexInSheet);
            case SchCompileMask p: return Placed(CompileMask(p), ownerIndex, indexInSheet);
            case SchHarnessConnector p: return Placed(HarnessConnector(p), ownerIndex, indexInSheet);
            case SchHarnessEntry p: return Placed(HarnessEntry(p), ownerIndex, indexInSheet);
            case SchHarnessType p: return Placed(HarnessType(p), ownerIndex, indexInSheet);
            case SchSignalHarness p: return Placed(SignalHarness(p), ownerIndex, indexInSheet);
            case SchOpaqueRecord p:
                return Placed(p.OrderedParameters is { } ordered ? new List<KeyValuePair<string, string>>(ordered) : p.Parameters.ToList(),
                    ownerIndex, indexInSheet);
            default: return null;
        }
    }

    /// <summary>
    /// What a record read from a file makes of <paramref name="model"/>, to tell later whether it was edited (see
    /// <see cref="SchOrderedRecord.Snapshot"/>): its record with no owner and its stored position. Null for a record
    /// that is always written as read.
    /// </summary>
    internal static List<KeyValuePair<string, string>>? Snapshot(object model, SchDocument document) => model switch
    {
        SchRawRecord raw => IsSheetRecord(raw) && document.SheetSettings is { } sheet ? sheet.ToList() : null,
        _ => Primitive(model, ownerIndex: null, indexInSheet: null),
    };

    /// <summary>Whether a record kept without a model is the sheet's settings record (RECORD=31).</summary>
    internal static bool IsSheetRecord(SchRawRecord raw) =>
        raw.Parameters.TryGetValue("RECORD", out var type) && type == "31";

    /// <summary>
    /// Writes a record the way a library writer writes it, and reads its parameters back in order.
    /// </summary>
    private static List<KeyValuePair<string, string>> Captured(Action<BinaryFormatWriter> write, int? ownerIndex,
        int? indexInSheet)
    {
        using var ms = new MemoryStream();
        using (var writer = new BinaryFormatWriter(ms, leaveOpen: true))
        {
            write(writer);
            writer.Flush();
        }
        var bytes = ms.GetBuffer();
        var length = BitConverter.ToInt32(bytes, 0) & 0x00FFFFFF;
        var text = AltiumEncoding.Windows1252.GetString(bytes, 4, length).TrimEnd('\0');
        return Placed(SchLibReader.ParseParametersOrdered(text), ownerIndex, indexInSheet);
    }

    /// <summary>
    /// Gives a record the owner and sheet position of an object in a document, in the place Altium writes them: the
    /// owner index, whether it can be selected on its own and the IndexInSheet follow the record type. A null
    /// <paramref name="indexInSheet"/> keeps the stored one.
    /// </summary>
    private static List<KeyValuePair<string, string>> Placed(List<KeyValuePair<string, string>> record, int? ownerIndex,
        int? indexInSheet)
    {
        var notAccessible = Take(record, "IsNotAccesible");
        Take(record, "OwnerIndex");
        var stored = Take(record, "IndexInSheet");

        var at = record.Count > 0 && KeyIs(record[0].Key, "RECORD") ? 1 : 0;
        if (ownerIndex is { } owner && owner != 0)
            record.Insert(at++, new("OwnerIndex", owner.ToString(CultureInfo.InvariantCulture)));
        if (notAccessible != null)
            record.Insert(at++, new("IsNotAccesible", notAccessible));
        var index = indexInSheet is { } i ? i.ToString(CultureInfo.InvariantCulture) : stored;
        if (!string.IsNullOrEmpty(index) && index != "0")
            record.Insert(at, new("IndexInSheet", index));
        return record;
    }

    private static string? Take(List<KeyValuePair<string, string>> record, string key)
    {
        var at = IndexOf(record, key);
        if (at < 0) return null;
        var value = record[at].Value;
        record.RemoveAt(at);
        return value;
    }

    // Keys compare without case and without the empty fields ('|') a key can be preceded by.
    private static string Bare(string key) => key.TrimStart('|');

    private static bool KeyIs(string key, string bare) => string.Equals(Bare(key), bare, StringComparison.OrdinalIgnoreCase);

    private static int IndexOf(List<KeyValuePair<string, string>> record, string bare)
    {
        for (var i = 0; i < record.Count; i++)
        {
            if (KeyIs(record[i].Key, bare)) return i;
        }
        return -1;
    }

    /// <summary>
    /// Writes the edits made to a loaded object over the parameters its record was read with: the keys that changed
    /// from <paramref name="before"/> (what the writer made of the object when it was read) to <paramref name="after"/>
    /// (what it makes of it now) are set, added or taken out in <paramref name="captured"/>; everything else in it is
    /// kept as read, in its order. Returns <paramref name="captured"/> itself when nothing changed.
    /// </summary>
    internal static List<KeyValuePair<string, string>> Merge(List<KeyValuePair<string, string>> captured,
        List<KeyValuePair<string, string>> before, List<KeyValuePair<string, string>> after)
    {
        if (Same(before, after))
            return captured;

        var result = new List<KeyValuePair<string, string>>(captured);
        var old = new Dictionary<string, KeyValuePair<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in before)
            old.TryAdd(Bare(p.Key), p);
        var kept = new HashSet<string>(after.Select(p => Bare(p.Key)), StringComparer.OrdinalIgnoreCase);

        foreach (var key in old.Keys)
        {
            if (!kept.Contains(key))
                Take(result, key);
        }

        for (var i = 0; i < after.Count; i++)
        {
            var (rawKey, value) = after[i];
            var key = Bare(rawKey);
            if (old.TryGetValue(key, out var was) && was.Key == rawKey && was.Value == value)
                continue;

            var at = IndexOf(result, key);
            if (at >= 0)
            {
                // The key as read, unless it changed form (a %UTF8% pair's plain key, or the pipes before it).
                var existing = result[at].Key;
                result[at] = new(string.Equals(existing, rawKey, StringComparison.OrdinalIgnoreCase) ? existing : rawKey, value);
            }
            else
            {
                result.Insert(InsertionPoint(result, after, i), new(rawKey, value));
            }
        }
        return result;
    }

    // A key that is new to the record goes before the next of the writer's keys the record has, else after the one
    // before it, so it lands where Altium would write it.
    private static int InsertionPoint(List<KeyValuePair<string, string>> record, List<KeyValuePair<string, string>> after, int i)
    {
        for (var j = i + 1; j < after.Count; j++)
        {
            var at = IndexOf(record, Bare(after[j].Key));
            if (at >= 0) return at;
        }
        for (var j = i - 1; j >= 0; j--)
        {
            var at = IndexOf(record, Bare(after[j].Key));
            if (at >= 0) return at + 1;
        }
        return record.Count;
    }

    private static bool Same(List<KeyValuePair<string, string>> a, List<KeyValuePair<string, string>> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (a[i].Key != b[i].Key || a[i].Value != b[i].Value) return false;
        }
        return true;
    }

    /// <summary>Joins a record's parameters into the text Altium stores: <c>|KEY=VALUE|KEY=VALUE…</c>.</summary>
    internal static string ToText(List<KeyValuePair<string, string>> record)
    {
        var sb = new StringBuilder();
        foreach (var (key, value) in record)
            sb.Append('|').Append(key).Append('=').Append(value);
        return sb.ToString();
    }

    #region Records of the objects only a document holds

    private static List<KeyValuePair<string, string>> SignalHarness(SchSignalHarness harness)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "218",
            ["LOCATIONCOUNT"] = harness.Vertices.Count.ToString(CultureInfo.InvariantCulture),
        };
        for (var i = 0; i < harness.Vertices.Count; i++)
        {
            SchLibWriter.AddSchVertex(parameters, i + 1, harness.Vertices[i].X, harness.Vertices[i].Y, omitZero: false);
        }
        if (harness.Color != 0) parameters["Color"] = harness.Color.ToString(CultureInfo.InvariantCulture);
        if (harness.LineWidth != 0) parameters["LineWidth"] = harness.LineWidth.ToString(CultureInfo.InvariantCulture);
        if (harness.IsNotAccessible) parameters["IsNotAccesible"] = "T";
        if (harness.IndexInSheet != 0) parameters["IndexInSheet"] = harness.IndexInSheet.ToString(CultureInfo.InvariantCulture);
        if (harness.OwnerPartId != 0) parameters["OwnerPartId"] = harness.OwnerPartId.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(harness.UniqueId)) parameters["UniqueID"] = harness.UniqueId;
        return WithUtf8(parameters);
    }

    private static List<KeyValuePair<string, string>> HarnessConnector(SchHarnessConnector c)
    {
        var parameters = new Dictionary<string, string> { ["RECORD"] = "215" };
        if (c.IsNotAccessible) parameters["IsNotAccesible"] = "T";
        if (c.IndexInSheet != 0) parameters["IndexInSheet"] = c.IndexInSheet.ToString(CultureInfo.InvariantCulture);
        if (c.OwnerPartId != 0) parameters["OwnerPartId"] = c.OwnerPartId.ToString(CultureInfo.InvariantCulture);
        SchLibWriter.AddCoordParam(parameters, "Location.X", c.Corner1.X);
        SchLibWriter.AddCoordParam(parameters, "Location.Y", c.Corner1.Y);
        SchLibWriter.AddCoordParam(parameters, "Corner.X", c.Corner2.X);
        SchLibWriter.AddCoordParam(parameters, "Corner.Y", c.Corner2.Y);
        if (c.Color != 0) parameters["Color"] = c.Color.ToString(CultureInfo.InvariantCulture);
        if (c.AreaColor != 0) parameters["AreaColor"] = c.AreaColor.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(c.UniqueId)) parameters["UniqueID"] = c.UniqueId;
        return WithUtf8(parameters);
    }

    private static List<KeyValuePair<string, string>> HarnessEntry(SchHarnessEntry e)
    {
        var parameters = new Dictionary<string, string> { ["RECORD"] = "216" };
        if (e.IsNotAccessible) parameters["IsNotAccesible"] = "T";
        if (e.IndexInSheet != 0) parameters["IndexInSheet"] = e.IndexInSheet.ToString(CultureInfo.InvariantCulture);
        if (e.OwnerPartId != 0) parameters["OwnerPartId"] = e.OwnerPartId.ToString(CultureInfo.InvariantCulture);
        if (e.Side != 0) parameters["Side"] = e.Side.ToString(CultureInfo.InvariantCulture);
        var dftRaw = e.DistanceFromTop.ToRaw();
        if (dftRaw / 100_000 != 0) parameters["DistanceFromTop"] = (dftRaw / 100_000).ToString(CultureInfo.InvariantCulture);
        if (dftRaw % 100_000 != 0) parameters["DistanceFromTop_Frac1"] = (dftRaw % 100_000).ToString(CultureInfo.InvariantCulture);
        parameters["Text"] = e.Text;
        if (e.Color != 0) parameters["Color"] = e.Color.ToString(CultureInfo.InvariantCulture);
        if (e.AreaColor != 0) parameters["AreaColor"] = e.AreaColor.ToString(CultureInfo.InvariantCulture);
        if (e.TextColor != 0) parameters["TextColor"] = e.TextColor.ToString(CultureInfo.InvariantCulture);
        if (e.TextFontId != 0) parameters["TextFontID"] = e.TextFontId.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(e.UniqueId)) parameters["UniqueID"] = e.UniqueId;
        return WithUtf8(parameters);
    }

    private static List<KeyValuePair<string, string>> HarnessType(SchHarnessType t)
    {
        var parameters = new Dictionary<string, string> { ["RECORD"] = "217" };
        if (t.IsNotAccessible) parameters["IsNotAccesible"] = "T";
        if (t.IndexInSheet != 0) parameters["IndexInSheet"] = t.IndexInSheet.ToString(CultureInfo.InvariantCulture);
        if (t.OwnerPartId != 0) parameters["OwnerPartId"] = t.OwnerPartId.ToString(CultureInfo.InvariantCulture);
        SchLibWriter.AddCoordParam(parameters, "Location.X", t.Location.X);
        SchLibWriter.AddCoordParam(parameters, "Location.Y", t.Location.Y);
        parameters["Text"] = t.Text;
        if (t.Color != 0) parameters["Color"] = t.Color.ToString(CultureInfo.InvariantCulture);
        if (t.TextColor != 0) parameters["TextColor"] = t.TextColor.ToString(CultureInfo.InvariantCulture);
        parameters["FontID"] = t.FontId.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(t.UniqueId)) parameters["UniqueID"] = t.UniqueId;
        return WithUtf8(parameters);
    }

    private static List<KeyValuePair<string, string>> CompileMask(SchCompileMask mask)
    {
        var parameters = new Dictionary<string, string> { ["RECORD"] = "211" };
        if (mask.IsNotAccessible) parameters["IsNotAccesible"] = "T";
        if (mask.IndexInSheet != 0) parameters["IndexInSheet"] = mask.IndexInSheet.ToString(CultureInfo.InvariantCulture);
        if (mask.OwnerPartId != 0) parameters["OwnerPartId"] = mask.OwnerPartId.ToString(CultureInfo.InvariantCulture);
        SchLibWriter.AddCoordParam(parameters, "Location.X", mask.Corner1.X);
        SchLibWriter.AddCoordParam(parameters, "Location.Y", mask.Corner1.Y);
        SchLibWriter.AddCoordParam(parameters, "Corner.X", mask.Corner2.X);
        SchLibWriter.AddCoordParam(parameters, "Corner.Y", mask.Corner2.Y);
        if (mask.Color != 0) parameters["Color"] = mask.Color.ToString(CultureInfo.InvariantCulture);
        if (mask.AreaColor != 0) parameters["AreaColor"] = mask.AreaColor.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(mask.UniqueId)) parameters["UniqueID"] = mask.UniqueId;
        return WithUtf8(parameters);
    }

    private static List<KeyValuePair<string, string>> Note(SchNote note)
    {
        var parameters = new Dictionary<string, string> { ["RECORD"] = "209" };
        if (note.IsNotAccessible) parameters["IsNotAccesible"] = "T";
        if (note.IndexInSheet != 0) parameters["IndexInSheet"] = note.IndexInSheet.ToString(CultureInfo.InvariantCulture);
        if (note.OwnerPartId != 0) parameters["OwnerPartId"] = note.OwnerPartId.ToString(CultureInfo.InvariantCulture);
        SchLibWriter.AddCoordParam(parameters, "Location.X", note.Corner1.X);
        SchLibWriter.AddCoordParam(parameters, "Location.Y", note.Corner1.Y);
        SchLibWriter.AddCoordParam(parameters, "Corner.X", note.Corner2.X);
        SchLibWriter.AddCoordParam(parameters, "Corner.Y", note.Corner2.Y);
        if (note.Color != 0) parameters["Color"] = note.Color.ToString(CultureInfo.InvariantCulture);
        if (note.AreaColor != 0) parameters["AreaColor"] = note.AreaColor.ToString(CultureInfo.InvariantCulture);
        if (note.TextColor != 0) parameters["TextColor"] = note.TextColor.ToString(CultureInfo.InvariantCulture);
        parameters["Text"] = note.Text;
        parameters["FontID"] = note.FontId.ToString(CultureInfo.InvariantCulture);
        if (note.Alignment != 0) parameters["Alignment"] = note.Alignment.ToString(CultureInfo.InvariantCulture);
        if (note.WordWrap) parameters["WordWrap"] = "T";
        if (note.ClipToRect) parameters["ClipToRect"] = "T";
        if (!string.IsNullOrEmpty(note.Author)) parameters["Author"] = note.Author;
        if (!string.IsNullOrEmpty(note.UniqueId)) parameters["UniqueID"] = note.UniqueId;
        return WithUtf8(parameters);
    }

    private static List<KeyValuePair<string, string>> Hyperlink(SchHyperlink hyperlink)
    {
        var parameters = new Dictionary<string, string> { ["RECORD"] = "226" };
        if (hyperlink.IsNotAccessible) parameters["IsNotAccesible"] = "T";
        if (hyperlink.IndexInSheet != 0) parameters["IndexInSheet"] = hyperlink.IndexInSheet.ToString(CultureInfo.InvariantCulture);
        if (hyperlink.OwnerPartId != 0) parameters["OwnerPartId"] = hyperlink.OwnerPartId.ToString(CultureInfo.InvariantCulture);
        SchLibWriter.AddCoordParam(parameters, "Location.X", hyperlink.Location.X);
        SchLibWriter.AddCoordParam(parameters, "Location.Y", hyperlink.Location.Y);
        if (hyperlink.Color != 0) parameters["Color"] = hyperlink.Color.ToString(CultureInfo.InvariantCulture);
        parameters["Text"] = hyperlink.Text;
        if (!string.IsNullOrEmpty(hyperlink.Url)) parameters["URL"] = hyperlink.Url;
        parameters["FontID"] = hyperlink.FontId.ToString(CultureInfo.InvariantCulture);
        if (hyperlink.Orientation != 0) parameters["Orientation"] = hyperlink.Orientation.ToString(CultureInfo.InvariantCulture);
        if (hyperlink.Justification != 0) parameters["Justification"] = hyperlink.Justification.ToString(CultureInfo.InvariantCulture);
        if (hyperlink.AreaColor != 0) parameters["AreaColor"] = hyperlink.AreaColor.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(hyperlink.UniqueId)) parameters["UniqueID"] = hyperlink.UniqueId;
        return WithUtf8(parameters);
    }

    #endregion
}
