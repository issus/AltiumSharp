using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Compound;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace OriginalCircuit.Altium.Serialization.Writers;

/// <summary>
/// Writes schematic symbol library (.SchLib) files.
/// </summary>
public sealed class SchLibWriter
{
    /// <summary>
    /// Writes a SchLib file to the specified path.
    /// </summary>
    /// <param name="library">The schematic library to write.</param>
    /// <param name="path">Destination file path.</param>
    /// <param name="overwrite">If true, overwrites an existing file; otherwise throws if the file exists.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>This instance is stateless and thread-safe.</remarks>
    public async ValueTask WriteAsync(SchLibrary library, string path, bool overwrite = false, CancellationToken cancellationToken = default)
    {
        // Written to a temporary file first, so a save that fails leaves any file already at the path untouched.
        await SafeFileWriter.WriteAsync(path, (stream, ct) => WriteAsync(library, stream, ct), overwrite, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a SchLib file to a stream.
    /// </summary>
    /// <param name="library">The schematic library to write.</param>
    /// <param name="stream">Destination stream.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>This instance is stateless and thread-safe.</remarks>
    public async ValueTask WriteAsync(SchLibrary library, Stream stream, CancellationToken cancellationToken = default)
    {
        // Write synchronously to memory, then copy to output stream
        using var ms = new MemoryStream();
        Write(library, ms, cancellationToken);
        ms.Position = 0;
        await ms.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a SchLib file to a stream synchronously.
    /// </summary>
    /// <param name="library">The schematic library to write.</param>
    /// <param name="stream">Destination stream.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <remarks>This instance is stateless and thread-safe.</remarks>
    public void Write(SchLibrary library, Stream stream, CancellationToken cancellationToken = default)
    {
        using var cf = CompoundFileAccessor.Create();
        var components = library.Components.Cast<SchComponent>().ToList();
        var ids = new IdSource(library.DeterministicSeed);
        var storageNames = AssignStorageNames(library, components);
        GiveIds(library, components, storageNames, ids);

        // Serialize every component first: the FileHeader's Weight counts the records they hold.
        var payloads = new List<ComponentPayload>(components.Count);
        foreach (var component in components)
        {
            cancellationToken.ThrowIfCancellationRequested();
            payloads.Add(SerializeComponent(component));
        }

        WriteFileHeader(cf, library, components, payloads.Sum(p => p.RecordCount));
        WriteSectionKeys(cf, library, components, storageNames);

        for (var i = 0; i < components.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteComponentStorage(cf, components[i], storageNames[i], payloads[i], library.Fonts.Count);
        }

        WriteAliases(cf, library, components, storageNames, ids);
        WriteStorage(cf, library);

        if (ids.IsDeterministic) cf.SetAllStorageTimes(IdSource.FixedTime);
        cf.Save(stream);
    }

    /// <summary>
    /// Gives each component the ids the writer makes for it that it does not have yet: the class id of its storage
    /// (a component built in code, or read from the older format), and for one built in code the UniqueIDs of the
    /// Designator and Comment parameters written for it. Each is kept, so every save of the component writes the same.
    /// </summary>
    private static void GiveIds(SchLibrary library, List<SchComponent> components, List<string> storageNames, IdSource ids)
    {
        for (var i = 0; i < components.Count; i++)
        {
            var component = components[i];
            if (component.StorageClsid == Guid.Empty && (!component.IsLoaded || library.IsOlderFormat))
                component.StorageClsid = ids.Guid(storageNames[i]);
            var pins = component.Pins.OfType<SchPin>().ToList();
            for (var p = 0; p < pins.Count; p++)
            {
                if (!string.IsNullOrEmpty(pins[p].HiddenNetName) && pins[p].HiddenNetNameParameter is null)
                    pins[p].HiddenNetNameParameter = NewHiddenNetNameParameter(pins[p], ids.UniqueId($"{storageNames[i]}/Pin{p}/HiddenNetName"));
            }
            if (component.IsLoaded) continue;
            component.DesignatorUniqueId ??= ids.UniqueId(storageNames[i] + "/Designator");
            component.CommentUniqueId ??= ids.UniqueId(storageNames[i] + "/Comment");
        }
    }

    /// <summary>
    /// A component's serialized Data stream, and its pins in the order it holds them: a pin's index there names its
    /// entries in the side streams written beside it.
    /// </summary>
    private sealed record ComponentPayload(byte[] Data, int RecordCount, List<SchPin> Pins);

    private const string FileHeaderText = "Protel for Windows - Schematic Library Editor Binary File Version 5.0";

    private static void WriteFileHeader(CompoundFileAccessor cf, SchLibrary library, List<SchComponent> components, int recordCount)
    {
        var headerStream = cf.RootStorage.AddStream("FileHeader");

        using var ms = new MemoryStream();
        using var writer = new BinaryFormatWriter(ms, leaveOpen: true);

        if (library.HeaderParameters is { Count: > 0 } headerParams)
        {
            // A loaded library's header (font table, UniqueID, sheet settings...) is written back as read. Real Altium
            // headers enumerate the components in CompCount/LibRef{i}, which is brought up to date when components
            // were added, removed or renamed; fonts added since loading are appended to the font table.
            var hasCompCount = headerParams.Exists(kvp => string.Equals(kvp.Key, "COMPCOUNT", StringComparison.OrdinalIgnoreCase));
            var parameters = AppendAddedFonts(headerParams, library.Fonts);
            if (hasCompCount)
                parameters = ReconcileComponentListing(parameters, components, recordCount, library.Aliases);
            writer.WriteCStringParameterBlockRaw(BuildOrderedParamString(parameters));

            // A library originally written from scratch by an earlier version of this library and reloaded has a
            // header with only HEADER + Weight and no CompCount. Without a discovery mechanism the reader would find
            // zero components, so append the binary count + name tail those headers used.
            if (!hasCompCount)
            {
                writer.Write(components.Count);
                foreach (var component in components)
                    writer.WriteStringBlock(component.Name);
            }
        }
        else
        {
            writer.WriteCStringParameterBlockRaw(BuildOrderedParamString(BuildNewFileHeader(library, components, recordCount)));
        }

        writer.Flush();
        headerStream.SetData(ms.ToArray());
    }

    /// <summary>
    /// The FileHeader Altium Designer writes for a library made in it: the header text, Weight (one more than the
    /// number of records in all the components' Data streams), MinorVersion 9, the library's UniqueID, its font
    /// table, the library editor's sheet settings, and the component listing.
    /// </summary>
    private static List<KeyValuePair<string, string>> BuildNewFileHeader(SchLibrary library, List<SchComponent> components, int recordCount)
    {
        var header = new List<KeyValuePair<string, string>>();
        void Add(string key, string value) => header.Add(new(key, value));

        Add("HEADER", FileHeaderText);
        Add("Weight", (recordCount + 1).ToString(CultureInfo.InvariantCulture));
        Add("MinorVersion", "9");
        Add("UniqueID", string.IsNullOrEmpty(library.UniqueId) ? new IdSource(library.DeterministicSeed).UniqueId("UniqueId") : library.UniqueId);
        var fonts = library.Fonts.Count > 0
            ? library.Fonts
            : new[] { new SchFontDefinition(1, "Times New Roman", 10, false, false, false) };
        Add("FontIdCount", fonts.Count.ToString(CultureInfo.InvariantCulture));
        for (var i = 0; i < fonts.Count; i++)
            AppendFont(header, i + 1, fonts[i]);
        Add("UseMBCS", "T");
        Add("IsBOC", "T");
        Add("SheetStyle", "9");
        Add("BorderOn", "T");
        Add("SheetNumberSpaceSize", "12");
        Add("AreaColor", "16317695");
        Add("SnapGridOn", "T");
        Add("SnapGridSize", "10");
        Add("VisibleGridOn", "T");
        Add("VisibleGridSize", "10");
        Add("CustomX", "18000");
        Add("CustomY", "18000");
        Add("UseCustomSheet", "T");
        Add("ReferenceZonesOn", "T");
        Add("Display_Unit", "0");
        header.AddRange(BuildComponentListing(components, upperCase: false, library.Aliases));
        return header;
    }

    /// <summary>
    /// The FileHeader Altium Designer writes when it saves a library it read from the older format, built from the
    /// header read (<see cref="SchLibrary.HeaderParameters"/>) when the library is read: the header it writes for any
    /// library (<see cref="BuildNewFileHeader"/>) with the library's UniqueID, font table and sheet settings. Of the
    /// settings it keeps the sheet style, area colour and grid sizes (none when 0) and the switches that are on; it
    /// always writes UseMBCS, IsBOC, SheetNumberSpaceSize 12 and an 18000 × 18000 custom sheet, and the unit only as
    /// imperial (0) or metric (1).
    /// </summary>
    internal static List<KeyValuePair<string, string>> ConvertedFileHeader(SchLibrary library)
    {
        var components = library.Components.Cast<SchComponent>().ToList();
        var recordCount = components.Sum(c => SerializeComponent(c).RecordCount);
        var stored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in library.HeaderParameters!)
            stored.TryAdd(kvp.Key, kvp.Value);
        string? Stored(string key) => stored.TryGetValue(key, out var value) ? value : null;
        int Number(string key) =>
            int.TryParse(Stored(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;

        var header = new List<KeyValuePair<string, string>>();
        void Add(string key, string value) => header.Add(new(key, value));
        void AddNumber(string key, int value)
        {
            if (value != 0) Add(key, value.ToString(CultureInfo.InvariantCulture));
        }
        void AddSwitch(string key, string storedKey)
        {
            if (string.Equals(Stored(storedKey), "T", StringComparison.OrdinalIgnoreCase)) Add(key, "T");
        }

        Add("HEADER", FileHeaderText);
        Add("Weight", (recordCount + 1).ToString(CultureInfo.InvariantCulture));
        Add("MinorVersion", "9");
        Add("UniqueID", string.IsNullOrEmpty(library.UniqueId) ? new IdSource(library.DeterministicSeed).UniqueId("UniqueId") : library.UniqueId);
        AppendStoredFonts(header, Stored, Number("FONTIDCOUNT"));
        Add("UseMBCS", "T");
        Add("IsBOC", "T");
        AddNumber("SheetStyle", Number("SHEETSTYLE"));
        AddSwitch("BorderOn", "BORDERON");
        Add("SheetNumberSpaceSize", "12");
        AddNumber("AreaColor", Number("AREACOLOR"));
        AddSwitch("SnapGridOn", "SNAPGRIDON");
        AddNumber("SnapGridSize", Number("SNAPGRIDSIZE"));
        AddSwitch("VisibleGridOn", "VISIBLEGRIDON");
        AddNumber("VisibleGridSize", Number("VISIBLEGRIDSIZE"));
        Add("CustomX", "18000");
        Add("CustomY", "18000");
        AddSwitch("UseCustomSheet", "USECUSTOMSHEET");
        AddSwitch("ReferenceZonesOn", "REFERENCEZONESON");
        // The stored unit is one of mil, mm, in, cm, DXP, m, auto-imperial, auto-metric (0-7); it is kept only as
        // imperial (even) or metric (odd).
        Add("Display_Unit", (Number("DISPLAY_UNIT") & 1).ToString(CultureInfo.InvariantCulture));
        header.AddRange(BuildComponentListing(components, upperCase: false, library.Aliases));
        return header;
    }

    /// <summary>
    /// The stored font table in the current format: each entry's keys in Altium's order, a rotation of 0 and switches
    /// that are off left out. A library without fonts gets Altium's default font, Times New Roman 10.
    /// </summary>
    private static void AppendStoredFonts(List<KeyValuePair<string, string>> header, Func<string, string?> stored,
        int storedCount)
    {
        if (storedCount <= 0)
        {
            header.Add(new("FontIdCount", "1"));
            AppendFont(header, 1, new SchFontDefinition(1, "Times New Roman", 10, false, false, false));
            return;
        }

        header.Add(new("FontIdCount", storedCount.ToString(CultureInfo.InvariantCulture)));
        for (var id = 1; id <= storedCount; id++)
        {
            var n = id.ToString(CultureInfo.InvariantCulture);
            void Copy(string key, string storedKey, bool isSwitch = false)
            {
                var value = stored(storedKey + n);
                if (value == null || (isSwitch ? !string.Equals(value, "T", StringComparison.OrdinalIgnoreCase) : value == "0"))
                    return;
                header.Add(new(key + n, isSwitch ? "T" : value));
            }

            Copy("Size", "SIZE");
            Copy("Rotation", "ROTATION");
            Copy("Underline", "UNDERLINE", isSwitch: true);
            Copy("Italic", "ITALIC", isSwitch: true);
            Copy("Bold", "BOLD", isSwitch: true);
            Copy("StrikeOut", "STRIKEOUT", isSwitch: true);
            header.Add(new("FontName" + n, stored("FONTNAME" + n) ?? string.Empty));
        }
    }

    /// <summary>
    /// Appends one font-table entry in Altium's key order: Size, then Underline, Italic and Bold when set, then
    /// FontName.
    /// </summary>
    private static void AppendFont(List<KeyValuePair<string, string>> header, int id, SchFontDefinition font)
    {
        var n = id.ToString(CultureInfo.InvariantCulture);
        header.Add(new("Size" + n, ((int)Math.Round(font.Size)).ToString(CultureInfo.InvariantCulture)));
        if (font.Underline) header.Add(new("Underline" + n, "T"));
        if (font.Italic) header.Add(new("Italic" + n, "T"));
        if (font.Bold) header.Add(new("Bold" + n, "T"));
        header.Add(new("FontName" + n, font.Name));
    }

    /// <summary>
    /// The component listing: CompCount, then for each component LibRef{i}, CompDescr{i} (when it has a
    /// description), PartCount{i} (the stored part count, one more than the number of parts) and, when it has
    /// aliases, AliasCount{i} and Comp{i}Alias{j}.
    /// </summary>
    private static List<KeyValuePair<string, string>> BuildComponentListing(List<SchComponent> components, bool upperCase,
        IReadOnlyList<SchLibAlias>? aliases)
    {
        string Key(string key) => upperCase ? key.ToUpperInvariant() : key;
        var listing = new List<KeyValuePair<string, string>>
        {
            new(Key("CompCount"), components.Count.ToString(CultureInfo.InvariantCulture)),
        };
        for (var i = 0; i < components.Count; i++)
        {
            var n = i.ToString(CultureInfo.InvariantCulture);
            var component = components[i];
            listing.Add(new(Key("LibRef") + n, component.Name));
            if (!string.IsNullOrEmpty(component.Description))
            {
                var description = new Dictionary<string, string>();
                AddText(description, Key("CompDescr") + n, component.Description);
                listing.AddRange(description);
            }
            listing.Add(new(Key("PartCount") + n, (component.PartCount + 1).ToString(CultureInfo.InvariantCulture)));
            var names = AliasesOf(component, aliases);
            if (names.Count > 0)
            {
                listing.Add(new(Key("AliasCount") + n, names.Count.ToString(CultureInfo.InvariantCulture)));
                for (var j = 0; j < names.Count; j++)
                    listing.Add(new(Key("Comp") + n + Key("Alias") + j.ToString(CultureInfo.InvariantCulture), names[j]));
            }
        }
        return listing;
    }

    /// <summary>The names of a component's aliases, in the order the library holds them.</summary>
    private static List<string> AliasesOf(SchComponent component, IReadOnlyList<SchLibAlias>? aliases) =>
        aliases?.Where(a => string.Equals(a.ComponentName, component.Name, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Name).ToList() ?? new List<string>();

    private static readonly System.Text.RegularExpressions.Regex ListingKey =
        new(@"^(CompCount|LibRef\d+|(%UTF8%|\|\|)?CompDescr\d+|PartCount\d+|AliasCount\d+|Comp\d+Alias\d+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Returns a loaded header unchanged when its component listing still names the library's components in order;
    /// otherwise replaces the listing (at the place it was) with one built from the components and brings Weight up
    /// to date, so the components added, removed or renamed since loading are found when the library is read again.
    /// </summary>
    private static List<KeyValuePair<string, string>> ReconcileComponentListing(
        List<KeyValuePair<string, string>> header, List<SchComponent> components, int recordCount,
        IReadOnlyList<SchLibAlias>? aliases)
    {
        var listed = header
            .Where(kvp => kvp.Key.StartsWith("LibRef", StringComparison.OrdinalIgnoreCase) && ListingKey.IsMatch(kvp.Key))
            .Select(kvp => kvp.Value)
            .ToList();
        if (listed.SequenceEqual(components.Select(c => c.Name), StringComparer.Ordinal))
            return header;

        var start = header.FindIndex(kvp => ListingKey.IsMatch(kvp.Key));
        var upperCase = header[start].Key == header[start].Key.ToUpperInvariant();
        var result = header.Where(kvp => !ListingKey.IsMatch(kvp.Key)).ToList();
        result.InsertRange(Math.Min(start, result.Count), BuildComponentListing(components, upperCase, aliases));
        var weight = result.FindIndex(kvp => string.Equals(kvp.Key, "WEIGHT", StringComparison.OrdinalIgnoreCase));
        if (weight >= 0)
            result[weight] = new(result[weight].Key, (recordCount + 1).ToString(CultureInfo.InvariantCulture));
        return result;
    }

    private static readonly System.Text.RegularExpressions.Regex FontKey =
        new(@"^(Size|Rotation|Italic|Bold|Underline|StrikeOut|FontName)\d+$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Returns a loaded header unchanged unless the library has more fonts than its font table lists (fonts added
    /// with <see cref="SchLibrary.AddFont"/>); those are then appended after the table's last entry, keeping every
    /// stored entry as it was, and FontIdCount is updated.
    /// </summary>
    private static List<KeyValuePair<string, string>> AppendAddedFonts(
        List<KeyValuePair<string, string>> header, IReadOnlyList<SchFontDefinition> fonts)
    {
        var countIndex = header.FindIndex(kvp => string.Equals(kvp.Key, "FONTIDCOUNT", StringComparison.OrdinalIgnoreCase));
        if (countIndex < 0
            || !int.TryParse(header[countIndex].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stored)
            || fonts.Count <= stored)
            return header;

        var result = new List<KeyValuePair<string, string>>(header);
        result[countIndex] = new(result[countIndex].Key, fonts.Count.ToString(CultureInfo.InvariantCulture));
        var insertAt = result.FindLastIndex(kvp => FontKey.IsMatch(kvp.Key)) + 1;
        if (insertAt == 0)
            insertAt = countIndex + 1;
        var added = new List<KeyValuePair<string, string>>();
        for (var i = stored; i < fonts.Count; i++)
            AppendFont(added, i + 1, fonts[i]);
        result.InsertRange(insertAt, added);
        return result;
    }

    /// <summary>
    /// The storage that holds each component: the one a loaded library recorded for it in SectionKeys (unless it was
    /// read from the older format, which Altium Designer names afresh), else Altium's choice: the component's name
    /// when it fits a storage name (31 characters), else its first 31 characters; when another component's storage
    /// already has that name, or the name would end with a space, the end is replaced with a counter (<c>…1</c>,
    /// <c>…2</c>).
    /// </summary>
    private static List<string> AssignStorageNames(SchLibrary library, List<SchComponent> components)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "FileHeader", "SectionKeys", "Storage" };
        var names = new List<string>(components.Count);
        foreach (var component in components)
        {
            string name;
            if (!library.IsOlderFormat && library.SectionKeys != null
                && library.SectionKeys.TryGetValue(component.Name, out var captured))
            {
                name = captured;
            }
            else
            {
                var basis = GetSectionKeyFromName(component.Name);
                name = basis;
                for (var n = 1; used.Contains(name) || name.EndsWith(' '); n++)
                {
                    var suffix = n.ToString(CultureInfo.InvariantCulture);
                    name = basis[..Math.Min(basis.Length, 31 - suffix.Length)] + suffix;
                }
            }

            used.Add(name);
            names.Add(name);
        }

        return names;
    }

    /// <summary>
    /// Writes the SectionKeys stream mapping component names to their storage names. Altium lists every component
    /// whose name is 31 characters or longer; a loaded library keeps the entries it had (one read from the older
    /// format gets Altium's entries instead); and any component whose storage name is not its own name needs one for
    /// the reader to find it.
    /// </summary>
    private static void WriteSectionKeys(CompoundFileAccessor cf, SchLibrary library, List<SchComponent> components, List<string> storageNames)
    {
        var authored = library.HeaderParameters is not { Count: > 0 } || library.IsOlderFormat;
        var entries = new List<(string Name, string Key)>();
        for (var i = 0; i < components.Count; i++)
        {
            var name = components[i].Name;
            var key = storageNames[i];
            if ((!library.IsOlderFormat && library.SectionKeys?.ContainsKey(name) == true)
                || !string.Equals(key, name, StringComparison.Ordinal)
                || (authored && name.Length >= 31))
                entries.Add((name, key));
        }

        if (entries.Count == 0)
            return;

        var parameters = new Dictionary<string, string>
        {
            ["KeyCount"] = entries.Count.ToString(CultureInfo.InvariantCulture)
        };
        for (var i = 0; i < entries.Count; i++)
        {
            parameters[$"LibRef{i}"] = entries[i].Name;
            parameters[$"SectionKey{i}"] = entries[i].Key;
        }

        var sectionKeysStream = cf.RootStorage.AddStream("SectionKeys");
        using var ms = new MemoryStream();
        using var writer = new BinaryFormatWriter(ms, leaveOpen: true);
        writer.WriteCStringParameterBlock(parameters);
        writer.Flush();
        sectionKeysStream.SetData(ms.ToArray());
    }

    /// <summary>
    /// Writes the component aliases: for each, a root storage named after the alias holding a <c>Redirection</c>
    /// stream that names the component it stands for (<c>SectionName</c>). A loaded library's aliases are written as
    /// read (one read from the older format with the current format's key); an alias whose component is no longer in
    /// the library is left out.
    /// </summary>
    private static void WriteAliases(CompoundFileAccessor cf, SchLibrary library, List<SchComponent> components, List<string> storageNames, IdSource ids)
    {
        if (library.Aliases is not { Count: > 0 } aliases)
            return;

        var used = new HashSet<string>(storageNames, StringComparer.OrdinalIgnoreCase) { "FileHeader", "SectionKeys", "Storage" };
        for (var i = 0; i < aliases.Count; i++)
        {
            var alias = aliases[i];
            if (!components.Exists(c => string.Equals(c.Name, alias.ComponentName, StringComparison.OrdinalIgnoreCase))
                || !used.Add(alias.Name))
                continue;

            var parameters = library.IsOlderFormat
                ? alias.RedirectionParameters.Select(kvp => string.Equals(kvp.Key, "SECTIONNAME", StringComparison.OrdinalIgnoreCase)
                    ? new KeyValuePair<string, string>("SectionName", kvp.Value) : kvp).ToList()
                : alias.RedirectionParameters;
            using var ms = new MemoryStream();
            using (var writer = new BinaryFormatWriter(ms, leaveOpen: true))
                writer.WriteCStringParameterBlockRaw(BuildOrderedParamString(parameters));

            // An alias read from the older format, which stores no class id, is given one, and keeps it.
            if (library.IsOlderFormat && alias.Clsid == Guid.Empty) aliases[i] = alias = alias with { Clsid = ids.Guid(alias.Name) };

            var storage = cf.RootStorage.AddStorage(alias.Name);
            storage.Clsid = alias.Clsid;
            storage.CreationTime = DateTime.UtcNow;
            storage.ModifiedTime = DateTime.FromFileTimeUtc(0);
            storage.AddStream("Redirection").SetData(ms.ToArray());
        }
    }

    /// <summary>Rebuilds a record's pipe-delimited parameter string from its captured ordered list.</summary>
    private static string BuildOrderedParamString(List<KeyValuePair<string, string>> ordered)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var kvp in ordered)
            sb.Append('|').Append(kvp.Key).Append('=').Append(kvp.Value);
        return sb.ToString();
    }

    private static void WriteComponentStorage(CompoundFileAccessor cf, SchComponent component, string storageName,
        ComponentPayload payload, int fontCount)
    {
        // Altium gives each component's storage a class id of its own and stamps it with the time it was saved.
        var componentStorage = cf.RootStorage.AddStorage(storageName);
        componentStorage.Clsid = component.StorageClsid;
        componentStorage.CreationTime = DateTime.UtcNow;
        componentStorage.ModifiedTime = DateTime.FromFileTimeUtc(0);

        componentStorage.AddStream("Data").SetData(payload.Data);

        // The pins' side streams, in Altium's order, each written only when some pin has an entry in it. A component
        // read without vertical margins keeps leaving them out until one is set.
        var settings = new SchPinSideStreams.Settings(
            FontCount: Math.Max(fontCount, 1),
            VerticalMargins: !component.OmitsPinVerticalMargins || payload.Pins.Exists(HasVerticalMargin));
        foreach (var streamName in SchPinSideStreams.Names)
        {
            var entries = new List<(int Index, byte[] Entry)>();
            for (var i = 0; i < payload.Pins.Count; i++)
            {
                if (SchPinSideStreams.Encode(streamName, payload.Pins[i], settings) is { } entry)
                    entries.Add((i, entry));
            }
            WritePinSideStream(componentStorage, streamName, entries);
        }

        static bool HasVerticalMargin(SchPin pin) =>
            (pin.NamePositionMode == SchPinSideStreams.Custom && pin.NameCustomPositionVerticalMargin.ToRaw() != 0) ||
            (pin.DesignatorPositionMode == SchPinSideStreams.Custom &&
             pin.DesignatorCustomPositionVerticalMargin.ToRaw() != 0);
    }

    private static ComponentPayload SerializeComponent(SchComponent component)
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryFormatWriter(ms, leaveOpen: true);

        // The pins in the order they are written, for the side streams.
        var pins = new List<SchPin>();

        var index = 0;

        // Write the component record (the root primitive) from the typed model. The typed serialization
        // is byte-exact for the whole corpus, so no captured-parameter replay is needed.
        WriteComponentRecord(writer, component, ref index);

        // Each child's record number as written, so a parameter a child owns names its owner's record.
        var recordOf = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var children = new HashSet<object>(component.OrderedChildren, ReferenceEqualityComparer.Instance);

        foreach (var (child, indexInSheet) in OrderChildren(component))
        {
            recordOf[child] = index;
            switch (child)
            {
                case SchPin pin:
                    WritePinRecord(writer, pin);
                    pins.Add(pin);
                    index++;
                    // A pin's hidden net name is a parameter it owns. One read with the pin is written where it
                    // was (below); a pin given a name in code gets one right after it.
                    if (!string.IsNullOrEmpty(pin.HiddenNetName)
                        && (pin.HiddenNetNameParameter is null || !children.Contains(pin.HiddenNetNameParameter)))
                    {
                        pin.HiddenNetNameParameter ??= NewHiddenNetNameParameter(pin, Models.AltiumUniqueId.New());
                        pin.HiddenNetNameParameter.Value = pin.HiddenNetName;
                        WriteParameterRecord(writer, pin.HiddenNetNameParameter, ref index, ownerIndex: recordOf[pin]);
                    }
                    break;
                case SchParameter owned when owned.OwnerRecord is { } owner && recordOf.TryGetValue(owner, out var ownerRecord):
                    if (owner is SchPin { HiddenNetNameParameter: { } hnn } namedPin && ReferenceEquals(hnn, owned))
                    {
                        if (string.IsNullOrEmpty(namedPin.HiddenNetName)) break;   // the name was cleared: no record
                        owned.Value = namedPin.HiddenNetName;
                    }
                    WriteParameterRecord(writer, owned, ref index, ownerIndex: ownerRecord, indexInSheet: indexInSheet);
                    break;
                case SchLine line: WriteLineRecord(writer, line, ref index, indexInSheet: indexInSheet); break;
                case SchRectangle rect: WriteRectangleRecord(writer, rect, ref index, indexInSheet: indexInSheet); break;
                case SchLabel label: WriteLabelRecord(writer, label, ref index, indexInSheet: indexInSheet); break;
                case SchArc arc: WriteArcRecord(writer, arc, ref index, indexInSheet: indexInSheet); break;
                case SchPolygon polygon: WritePolygonRecord(writer, polygon, ref index, indexInSheet: indexInSheet); break;
                case SchPolyline polyline: WritePolylineRecord(writer, polyline, ref index, indexInSheet: indexInSheet); break;
                case SchWire wire: WriteWireRecord(writer, wire, ref index, indexInSheet: indexInSheet); break;
                case SchBezier bezier: WriteBezierRecord(writer, bezier, ref index, indexInSheet: indexInSheet); break;
                case SchEllipse ellipse: WriteEllipseRecord(writer, ellipse, ref index, indexInSheet: indexInSheet); break;
                case SchRoundedRectangle roundedRect: WriteRoundedRectangleRecord(writer, roundedRect, ref index, indexInSheet: indexInSheet); break;
                case SchPie pie: WritePieRecord(writer, pie, ref index, indexInSheet: indexInSheet); break;
                case SchEllipticalArc ellipticalArc: WriteEllipticalArcRecord(writer, ellipticalArc, ref index, indexInSheet: indexInSheet); break;
                case SchParameter param: WriteParameterRecord(writer, param, ref index, indexInSheet: indexInSheet); break;
                case SchNetLabel netLabel: WriteNetLabelRecord(writer, netLabel, ref index, indexInSheet: indexInSheet); break;
                case SchJunction junction: WriteJunctionRecord(writer, junction, ref index, indexInSheet: indexInSheet); break;
                case SchTextFrame textFrame: WriteTextFrameRecord(writer, textFrame, ref index, indexInSheet: indexInSheet); break;
                case SchImage image: WriteImageRecord(writer, image, ref index, indexInSheet: indexInSheet); break;
                case SchSymbol symbol: WriteSymbolRecord(writer, symbol, ref index, indexInSheet: indexInSheet); break;
                case SchPowerObject powerObj: WritePowerObjectRecord(writer, powerObj, ref index, indexInSheet: indexInSheet); break;
                case SchOpaqueRecord opaque:
                    if (opaque.OrderedParameters is { Count: > 0 } op)
                        writer.WriteCStringParameterBlockRaw(BuildOrderedParamString(op));
                    else
                        writer.WriteCStringParameterBlock(opaque.Parameters);
                    index++;
                    break;
            }
        }

        // Write implementation records (records 44-48) — Altium writes these at the end
        WriteImplementationRecords(writer, component, ref index);

        writer.Flush();
        return new ComponentPayload(ms.ToArray(), index, pins);
    }

    /// <summary>The <c>HiddenNetName</c> parameter Altium gives a pin with a hidden net name.</summary>
    internal static SchParameter NewHiddenNetNameParameter(SchPin pin, string uniqueId) => new()
    {
        Name = SchPin.HiddenNetNameParameterName,
        Value = pin.HiddenNetName!,
        IsVisible = true,
        FontId = 1,
        Color = 0x800000,
        OwnerPartId = -1,
        IndexInSheet = 0,
        OwnerRecord = pin,
        UniqueId = uniqueId,
    };

    /// <summary>
    /// The component's children in the order they are written, each with the IndexInSheet to write for it (null
    /// keeps the stored value). A loaded component's records are written as read; children added to it through
    /// the API go before its trailing designator/comment parameters, numbered by their position. A component built
    /// in code gets the layout Altium writes: its children in the order they were added, numbered 0, 1, 2… in
    /// that order, then its Designator and Comment parameters (IndexInSheet -1), made from
    /// <see cref="SchComponent.DesignatorPrefix"/> and <see cref="SchComponent.Comment"/> when it has none of its own.
    /// </summary>
    private static IEnumerable<(object Child, int? IndexInSheet)> OrderChildren(SchComponent component)
    {
        var children = component.OrderedChildren;
        if (component.IsLoaded && children.TrueForAll(component.IsLoadedChild))
        {
            foreach (var child in children)
                yield return (child, null);
            yield break;
        }

        // The parameters Altium writes after every other child: a loaded component's trailing run of parameters
        // outside the drawing order (its designator and comment), and any Designator or Comment parameter added
        // through the API.
        var trailing = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (component.IsLoaded)
        {
            var loaded = children.Where(component.IsLoadedChild).ToList();
            for (var i = loaded.Count - 1; i >= 0 && loaded[i] is SchParameter { IndexInSheet: -1 }; i--)
                trailing.Add(loaded[i]);
        }
        foreach (var child in children)
        {
            if (!component.IsLoadedChild(child) && IsStandardParameter(child))
                trailing.Add(child);
        }

        var position = 0;
        foreach (var child in children)
        {
            if (trailing.Contains(child))
                continue;
            yield return (child, component.IsLoadedChild(child) ? null : position);
            position++;
        }

        if (component.IsLoaded)
        {
            foreach (var child in children)
            {
                if (trailing.Contains(child))
                    yield return (child, component.IsLoadedChild(child) ? null : -1);
            }
            yield break;
        }

        // A component built in code: its Designator, then its Comment, then any other standard parameter added.
        var added = children.Where(trailing.Contains).Cast<SchParameter>().ToList();
        var designator = added.Find(p => string.Equals(p.Name, "Designator", StringComparison.OrdinalIgnoreCase));
        var comment = added.Find(p => string.Equals(p.Name, "Comment", StringComparison.OrdinalIgnoreCase));
        yield return (designator ?? StandardParameter(component, "Designator"), -1);
        yield return (comment ?? StandardParameter(component, "Comment"), -1);
        foreach (var other in added)
        {
            if (!ReferenceEquals(other, designator) && !ReferenceEquals(other, comment))
                yield return (other, -1);
        }
    }

    private static bool IsStandardParameter(object child) =>
        child is SchParameter p
        && (string.Equals(p.Name, "Designator", StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Name, "Comment", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The Designator or Comment parameter Altium gives a new component, with the component's designator (a bare
    /// prefix such as <c>U</c> written as <c>U?</c>) or comment text (<c>*</c> when it has none): navy text in font 1, the designator 50 mil above and the comment
    /// 150 mil below a point 50 mil left of the origin, the designator read-only.
    /// </summary>
    private static SchParameter StandardParameter(SchComponent component, string name)
    {
        var isDesignator = name == "Designator";
        var text = isDesignator ? component.DesignatorPrefix : component.Comment;
        if (isDesignator && !string.IsNullOrEmpty(text) && text.All(char.IsLetter))
            text += "?"; // a bare prefix ("U") is written unannotated ("U?"), as Altium shows it
        return new SchParameter
        {
            Name = name,
            Value = string.IsNullOrEmpty(text) ? "*" : text,
            Location = new CoordPoint(Coord.FromMils(-50), Coord.FromMils(isDesignator ? 50 : -150)),
            IsVisible = true,
            IsReadOnly = isDesignator,
            IndexInSheet = -1,
            UniqueId = isDesignator ? component.DesignatorUniqueId : component.CommentUniqueId,
        };
    }

    internal static void WriteComponentRecord(BinaryFormatWriter writer, SchComponent component, ref int index, bool writeLocation = false)
    {
        // Parameter keys match Altium's exact mixed-case convention
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "1",
            ["LibReference"] = component.Name,
        };
        // Altium omits ComponentDescription entirely when a component has no description. Writing an
        // empty value perturbs the byte-faithful record and reads back as "" instead of null, so only
        // emit it (in its original position) when a description is actually present.
        if (component.Description != null)
            AddText(parameters, "ComponentDescription", component.Description);
        parameters["PartCount"] = (component.PartCount + 1).ToString(CultureInfo.InvariantCulture);
        parameters["DisplayModeCount"] = "1";
        parameters["IndexInSheet"] = "-1";
        parameters["OwnerPartId"] = "-1";
        parameters["CurrentPartId"] = "1";
        // Each only when it has a value: Altium Designer reads one that is missing as "*".
        AddIfNotEmpty(parameters, "LibraryPath", component.LibraryPath);
        AddIfNotEmpty(parameters, "SourceLibraryName", component.SourceLibraryName);
        AddIfNotEmpty(parameters, "SheetPartFileName", component.SheetPartFileName);
        AddIfNotEmpty(parameters, "TargetFileName", component.TargetFileName);

        if (component is SchComponent schComp)
        {
            if (!string.IsNullOrEmpty(schComp.UniqueId))
                parameters["UniqueID"] = schComp.UniqueId;

            if (schComp.DisplayModeCount > 1)
                parameters["DisplayModeCount"] = schComp.DisplayModeCount.ToString(CultureInfo.InvariantCulture);
            AddNonZero(parameters, "DisplayMode", schComp.DisplayMode);
            AddNonZero(parameters, "Orientation", schComp.Orientation);
            if (schComp.CurrentPartId > 1)
                parameters["CurrentPartId"] = schComp.CurrentPartId.ToString(CultureInfo.InvariantCulture);
            AddBool(parameters, "ShowHiddenPins", schComp.ShowHiddenPins);
            AddBool(parameters, "ShowHiddenFields", schComp.ShowHiddenFields);
            if (!string.IsNullOrEmpty(schComp.LibReference))
                parameters["LibReference"] = schComp.LibReference;
            // Note: DesignatorPrefix is NOT written to RECORD=1 (Altium derives it from the child Designator parameter text)
            AddNonZero(parameters, "ComponentKind", schComp.ComponentKind);
            AddBool(parameters, "OverideColors", schComp.OverrideColors);
            // Altium writes AreaColor before Color
            AddNonZero(parameters, "AreaColor", schComp.AreaColor);
            AddNonZero(parameters, "Color", schComp.Color);
            AddBool(parameters, "DesignatorLocked", schComp.DesignatorLocked);
            AddBool(parameters, "PartIDLocked", schComp.PartIdLocked);
            // Altium emits AliasList, then DesignItemId, after PartIDLocked (before SymbolReference).
            if (!string.IsNullOrEmpty(schComp.AliasList))
                parameters["AliasList"] = schComp.AliasList;
            if (!string.IsNullOrEmpty(schComp.DesignItemId))
                parameters["DesignItemId"] = schComp.DesignItemId;
            if (!string.IsNullOrEmpty(schComp.SymbolReference))
                parameters["SymbolReference"] = schComp.SymbolReference;
            // A component built in code counts its pins, as Altium does; a loaded one keeps the count it was stored with.
            AddNonZero(parameters, "AllPinCount",
                !schComp.IsLoaded && schComp.AllPinCount == 0 ? schComp.Pins.Count : schComp.AllPinCount);
            AddBool(parameters, "GraphicallyLocked", schComp.GraphicallyLocked);
            if (!string.IsNullOrEmpty(schComp.DatabaseLibraryName))
                parameters["DatabaseLibraryName"] = schComp.DatabaseLibraryName;
            if (!string.IsNullOrEmpty(schComp.DatabaseTableName))
                parameters["DatabaseTableName"] = schComp.DatabaseTableName;
            if (!string.IsNullOrEmpty(schComp.LibraryIdentifier))
                parameters["LibraryIdentifier"] = schComp.LibraryIdentifier;
            if (!string.IsNullOrEmpty(schComp.VaultGuid))
                parameters["VaultGUID"] = schComp.VaultGuid;
            if (!string.IsNullOrEmpty(schComp.ItemGuid))
                parameters["ItemGUID"] = schComp.ItemGuid;
            if (!string.IsNullOrEmpty(schComp.RevisionGuid))
                parameters["RevisionGUID"] = schComp.RevisionGuid;
            AddBool(parameters, "PinsMoveable", schComp.PinsMoveable);
            AddNonZero(parameters, "PinColor", schComp.PinColor);
            if (!string.IsNullOrEmpty(schComp.NotUsedBTableName))
                parameters["NotUsedBTableName"] = schComp.NotUsedBTableName;
            if (!string.IsNullOrEmpty(schComp.ConfigurationParameters))
                parameters["ConfigurationParameters"] = schComp.ConfigurationParameters;
            if (!string.IsNullOrEmpty(schComp.ConfiguratorName))
                parameters["ConfiguratorName"] = schComp.ConfiguratorName;
            AddBool(parameters, "Disabled", schComp.Disabled);
            AddBool(parameters, "Dimmed", schComp.Dimmed);
            AddBool(parameters, "DisplayFieldNames", schComp.DisplayFieldNames);
            AddBool(parameters, "IsMirrored", schComp.IsMirrored);
            AddBool(parameters, "IsUnmanaged", schComp.IsUnmanaged);
            AddBool(parameters, "IsUserConfigurable", schComp.IsUserConfigurable);
            AddNonZero(parameters, "LibIdentifierKind", schComp.LibIdentifierKind);
            AddNonZero(parameters, "OwnerPartDisplayMode", schComp.OwnerPartDisplayMode);
            if (!string.IsNullOrEmpty(schComp.RevisionDetails))
                parameters["RevisionDetails"] = schComp.RevisionDetails;
            if (!string.IsNullOrEmpty(schComp.RevisionHrid))
                parameters["RevisionHRID"] = schComp.RevisionHrid;
            if (!string.IsNullOrEmpty(schComp.RevisionState))
                parameters["RevisionState"] = schComp.RevisionState;
            if (!string.IsNullOrEmpty(schComp.RevisionStatus))
                parameters["RevisionStatus"] = schComp.RevisionStatus;
            if (!string.IsNullOrEmpty(schComp.SymbolItemGuid))
                parameters["SymbolItemGUID"] = schComp.SymbolItemGuid;
            if (!string.IsNullOrEmpty(schComp.SymbolItemsGuid))
                parameters["SymbolItemsGUID"] = schComp.SymbolItemsGuid;
            if (!string.IsNullOrEmpty(schComp.SymbolRevisionGuid))
                parameters["SymbolRevisionGUID"] = schComp.SymbolRevisionGuid;
            if (!string.IsNullOrEmpty(schComp.SymbolVaultGuid))
                parameters["SymbolVaultGUID"] = schComp.SymbolVaultGuid;
            AddBool(parameters, "UseDBTableName", schComp.UseDbTableName);
            AddBool(parameters, "UseLibraryName", schComp.UseLibraryName);
            AddNonZero(parameters, "VariantOption", schComp.VariantOption);
            if (!string.IsNullOrEmpty(schComp.VaultHrid))
                parameters["VaultHRID"] = schComp.VaultHrid;
            if (!string.IsNullOrEmpty(schComp.GenericComponentTemplateGuid))
                parameters["GenericComponentTemplateGUEID"] = schComp.GenericComponentTemplateGuid;
            // Altium writes Location for components in SchDoc but not SchLib
            if (writeLocation)
            {
                AddCoordParam(parameters, "Location.X", schComp.Location.X);
                AddCoordParam(parameters, "Location.Y", schComp.Location.Y);
            }
            // Altium writes ComponentKindVersion2 as the record's last key.
            if (schComp.ComponentKindVersion2 is { } kindVersion2)
                parameters["ComponentKindVersion2"] = kindVersion2.ToString(CultureInfo.InvariantCulture);
        }

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WritePinRecord(BinaryFormatWriter writer, SchPin pin)
    {
        // Convert coordinates to DXP format (internal units with fractional part); the fractions go in PinFrac.
        var locationX = CoordToDxpFrac(pin.Location.X);
        var locationY = CoordToDxpFrac(pin.Location.Y);
        var length = CoordToDxpFrac(pin.Length);

        writer.WriteBlock(w =>
        {
            w.Write(2); // Pin record type (Int32)
            w.Write((byte)0); // Unknown
            // OwnerPartId: which part of a multi-part component this pin belongs to. Parts are 1-based; part 0
            // holds pins shared by every part. A pin not yet placed in a component (-1) goes in part 1.
            w.Write((short)(pin.OwnerPartId < 0 ? 1 : pin.OwnerPartId));
            w.Write((byte)pin.OwnerPartDisplayMode); // which of the component's display modes (views) it is drawn in
            w.Write((byte)pin.SymbolInnerEdge);
            w.Write((byte)pin.SymbolOuterEdge);
            w.Write((byte)pin.SymbolInside);
            w.Write((byte)pin.SymbolOutside);
            // The record holds the first 254 characters of the description, name and designator, in ANSI; the
            // PinDesc and PinWideText side streams hold what it cannot.
            w.WritePascalShortString(BinaryText(pin.Description));
            w.Write((byte)pin.FormalType);
            w.Write((byte)pin.ElectricalType);
            w.Write((byte)GetPinConglomerate(pin));
            w.Write((short)length.num);
            w.Write((short)locationX.num);
            w.Write((short)locationY.num);
            w.Write(pin.Color);
            w.WritePascalShortString(BinaryText(pin.Name));
            w.WritePascalShortString(BinaryText(pin.Designator));
            w.WritePascalShortString(pin.SwapIdPin ?? string.Empty);
            // "{part}|&|{partpin}", or empty for a pin read without the field (vendor MCU pins omit it).
            w.WritePascalShortString(SchPinSideStreams.SwapIdPartAndPartPin(pin));
            w.WritePascalShortString(pin.DefaultValue ?? string.Empty);
        }, 0x01); // Flag = 1 for pin records

        static string BinaryText(string? text) =>
            text is { Length: > SchPinSideStreams.BinaryTextLimit } ? text[..SchPinSideStreams.BinaryTextLimit] : text ?? string.Empty;
    }

    internal static byte GetPinConglomerate(SchPin pin)
    {
        // Conglomerate byte: orientation in lower 2 bits, visibility flags in upper bits
        byte conglomerate = (byte)pin.Orientation;

        if (pin.IsHidden) conglomerate |= 0x04;
        // Bit 3: show name, Bit 4: show designator (set = visible)
        if (pin.ShowName) conglomerate |= 0x08;
        if (pin.ShowDesignator) conglomerate |= 0x10;
        // Bit 5: IsNotAccessible, Bit 6: graphically locked.
        if (pin.IsNotAccessible) conglomerate |= 0x20;
        if (pin.GraphicallyLocked) conglomerate |= 0x40;

        return conglomerate;
    }

    internal static void WriteLineRecord(BinaryFormatWriter writer, SchLine line, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "13",
        };

        AddCommonProperties(parameters, line.OwnerIndex, line.IsNotAccessible, indexInSheet ?? line.IndexInSheet,
            line.OwnerPartId, line.OwnerPartDisplayMode, line.GraphicallyLocked,
            line.Disabled, line.Dimmed, line.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", line.Start.X);
        AddCoordParam(parameters, "Location.Y", line.Start.Y);
        AddCoordParam(parameters, "Corner.X", line.End.X);
        AddCoordParam(parameters, "Corner.Y", line.End.Y);
        AddNonZero(parameters, "LineWidth", (int)line.Width);
        AddNonZero(parameters, "LineStyle", line.LineStyle);
        AddNonZero(parameters, "Color", line.Color);
        AddNonZero(parameters, "LineStyleExt", line.LineStyle); // Altium writes both, LineStyleExt after Color
        AddNonZero(parameters, "AreaColor", line.AreaColor);
        AddUniqueId(parameters, line.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteRectangleRecord(BinaryFormatWriter writer, SchRectangle rect, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "14",
        };

        AddCommonProperties(parameters, rect.OwnerIndex, rect.IsNotAccessible, indexInSheet ?? rect.IndexInSheet,
            rect.OwnerPartId, rect.OwnerPartDisplayMode, rect.GraphicallyLocked,
            rect.Disabled, rect.Dimmed, rect.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", rect.Corner1.X);
        AddCoordParam(parameters, "Location.Y", rect.Corner1.Y);
        AddCoordParam(parameters, "Corner.X", rect.Corner2.X);
        AddCoordParam(parameters, "Corner.Y", rect.Corner2.Y);
        AddNonZero(parameters, "LineStyleExt", rect.LineStyle); // rectangles store the style in LineStyleExt only, before LineWidth
        AddNonZero(parameters, "LineWidth", (int)rect.LineWidth); // omitted when 0 (Altium)
        AddNonZero(parameters, "Color", rect.Color);
        AddNonZero(parameters, "AreaColor", rect.FillColor); // omitted when 0
        AddBool(parameters, "IsSolid", rect.IsFilled);
        AddBool(parameters, "Transparent", rect.IsTransparent);
        AddUniqueId(parameters, rect.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteLabelRecord(BinaryFormatWriter writer, SchLabel label, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "4",
        };

        AddCommonProperties(parameters, label.OwnerIndex, label.IsNotAccessible, indexInSheet ?? label.IndexInSheet,
            label.OwnerPartId, label.OwnerPartDisplayMode, label.GraphicallyLocked,
            label.Disabled, label.Dimmed, label.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", label.Location.X);
        AddCoordParam(parameters, "Location.Y", label.Location.Y);
        AddNonZero(parameters, "Orientation", (int)(label.Rotation / 90) % 4); // Orientation precedes Justification
        AddNonZero(parameters, "Justification", (int)label.Justification);
        AddNonZero(parameters, "Color", label.Color); // Color precedes FontID
        parameters["FontID"] = label.FontId.ToString(CultureInfo.InvariantCulture);
        AddText(parameters, "Text", label.Text);
        AddNonZero(parameters, "AreaColor", label.AreaColor);
        AddBool(parameters, "IsHidden", label.IsHidden);
        AddBool(parameters, "IsMirrored", label.IsMirrored);
        AddUniqueId(parameters, label.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteArcRecord(BinaryFormatWriter writer, SchArc arc, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "12",
        };

        AddCommonProperties(parameters, arc.OwnerIndex, arc.IsNotAccessible, indexInSheet ?? arc.IndexInSheet,
            arc.OwnerPartId, arc.OwnerPartDisplayMode, arc.GraphicallyLocked,
            arc.Disabled, arc.Dimmed, arc.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", arc.Center.X);
        AddCoordParam(parameters, "Location.Y", arc.Center.Y);
        AddCoordParam(parameters, "Radius", arc.Radius);
        AddNonZero(parameters, "LineWidth", arc.LineWidth);
        if (arc.StartAngle != 0)
            parameters["StartAngle"] = FormatAngle(arc.StartAngle);
        if (arc.EndAngle != 0)
            parameters["EndAngle"] = FormatAngle(arc.EndAngle);
        AddNonZero(parameters, "Color", arc.Color);
        AddNonZero(parameters, "AreaColor", arc.AreaColor);
        AddUniqueId(parameters, arc.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WritePolygonRecord(BinaryFormatWriter writer, SchPolygon polygon, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "7",
        };

        AddCommonProperties(parameters, polygon.OwnerIndex, polygon.IsNotAccessible, indexInSheet ?? polygon.IndexInSheet,
            polygon.OwnerPartId, polygon.OwnerPartDisplayMode, polygon.GraphicallyLocked,
            polygon.Disabled, polygon.Dimmed, polygon.UniqueId, ownerIndex);

        AddNonZero(parameters, "LineWidth", polygon.LineWidth);
        AddNonZero(parameters, "Color", polygon.Color);
        parameters["AreaColor"] = polygon.FillColor.ToString(CultureInfo.InvariantCulture);
        AddBool(parameters, "IsSolid", polygon.IsFilled);
        AddBool(parameters, "Transparent", polygon.IsTransparent);
        parameters["LocationCount"] = polygon.Vertices.Count.ToString(CultureInfo.InvariantCulture);

        for (var i = 0; i < polygon.Vertices.Count; i++)
        {
            var v = polygon.Vertices[i];
            AddSchVertex(parameters, i + 1, v.X, v.Y);
        }
        AddUniqueId(parameters, polygon.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WritePolylineRecord(BinaryFormatWriter writer, SchPolyline polyline, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "6",
        };

        AddCommonProperties(parameters, polyline.OwnerIndex, polyline.IsNotAccessible, indexInSheet ?? polyline.IndexInSheet,
            polyline.OwnerPartId, polyline.OwnerPartDisplayMode, polyline.GraphicallyLocked,
            polyline.Disabled, polyline.Dimmed, polyline.UniqueId, ownerIndex);

        // Altium order: LineWidth, LineStyle, StartLineShape, EndLineShape, LineShapeSize, Color,
        // [Transparent, AreaColor, IsSolid], LocationCount, vertices, then LineStyleExt at the end.
        AddNonZero(parameters, "LineWidth", polyline.LineWidth);
        AddNonZero(parameters, "LineStyle", (int)polyline.LineStyle);
        AddNonZero(parameters, "StartLineShape", polyline.StartLineShape);
        AddNonZero(parameters, "EndLineShape", polyline.EndLineShape);
        AddNonZero(parameters, "LineShapeSize", polyline.LineShapeSize);
        AddNonZero(parameters, "Color", polyline.Color);
        AddBool(parameters, "Transparent", polyline.IsTransparent);
        AddNonZero(parameters, "AreaColor", polyline.AreaColor);
        AddBool(parameters, "IsSolid", polyline.IsSolid);
        parameters["LocationCount"] = polyline.Vertices.Count.ToString(CultureInfo.InvariantCulture);

        for (var i = 0; i < polyline.Vertices.Count; i++)
        {
            var v = polyline.Vertices[i];
            AddSchVertex(parameters, i + 1, v.X, v.Y);
        }
        AddNonZero(parameters, "LineStyleExt", (int)polyline.LineStyle); // LineStyleExt follows the vertices
        AddUniqueId(parameters, polyline.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteBezierRecord(BinaryFormatWriter writer, SchBezier bezier, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "5",
        };

        AddCommonProperties(parameters, bezier.OwnerIndex, bezier.IsNotAccessible, indexInSheet ?? bezier.IndexInSheet,
            bezier.OwnerPartId, bezier.OwnerPartDisplayMode, bezier.GraphicallyLocked,
            bezier.Disabled, bezier.Dimmed, bezier.UniqueId, ownerIndex);

        AddNonZero(parameters, "LineWidth", bezier.LineWidth);
        AddNonZero(parameters, "Color", bezier.Color);
        AddNonZero(parameters, "AreaColor", bezier.AreaColor);
        parameters["LocationCount"] = bezier.ControlPoints.Count.ToString(CultureInfo.InvariantCulture);

        for (var i = 0; i < bezier.ControlPoints.Count; i++)
        {
            var cp = bezier.ControlPoints[i];
            AddSchVertex(parameters, i + 1, cp.X, cp.Y);
        }
        AddUniqueId(parameters, bezier.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteEllipseRecord(BinaryFormatWriter writer, SchEllipse ellipse, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "8",
        };

        AddCommonProperties(parameters, ellipse.OwnerIndex, ellipse.IsNotAccessible, indexInSheet ?? ellipse.IndexInSheet,
            ellipse.OwnerPartId, ellipse.OwnerPartDisplayMode, ellipse.GraphicallyLocked,
            ellipse.Disabled, ellipse.Dimmed, ellipse.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", ellipse.Center.X);
        AddCoordParam(parameters, "Location.Y", ellipse.Center.Y);
        AddCoordParam(parameters, "Radius", ellipse.RadiusX);
        AddCoordParam(parameters, "SecondaryRadius", ellipse.RadiusY);
        AddNonZero(parameters, "LineWidth", ellipse.LineWidth);
        AddNonZero(parameters, "Color", ellipse.Color);
        parameters["AreaColor"] = ellipse.FillColor.ToString(CultureInfo.InvariantCulture);
        AddBool(parameters, "IsSolid", ellipse.IsFilled);
        AddBool(parameters, "Transparent", ellipse.IsTransparent);
        AddUniqueId(parameters, ellipse.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteRoundedRectangleRecord(BinaryFormatWriter writer, SchRoundedRectangle roundedRect, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "10",
        };

        AddCommonProperties(parameters, roundedRect.OwnerIndex, roundedRect.IsNotAccessible, indexInSheet ?? roundedRect.IndexInSheet,
            roundedRect.OwnerPartId, roundedRect.OwnerPartDisplayMode, roundedRect.GraphicallyLocked,
            roundedRect.Disabled, roundedRect.Dimmed, roundedRect.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", roundedRect.Corner1.X);
        AddCoordParam(parameters, "Location.Y", roundedRect.Corner1.Y);
        AddCoordParam(parameters, "Corner.X", roundedRect.Corner2.X);
        AddCoordParam(parameters, "Corner.Y", roundedRect.Corner2.Y);
        AddCoordParam(parameters, "CornerXRadius", roundedRect.CornerRadiusX);
        AddCoordParam(parameters, "CornerYRadius", roundedRect.CornerRadiusY);
        AddNonZero(parameters, "LineWidth", roundedRect.LineWidth);
        AddNonZero(parameters, "LineStyle", roundedRect.LineStyle);
        AddNonZero(parameters, "Color", roundedRect.Color);
        parameters["AreaColor"] = roundedRect.FillColor.ToString(CultureInfo.InvariantCulture);
        AddBool(parameters, "IsSolid", roundedRect.IsFilled);
        AddBool(parameters, "Transparent", roundedRect.IsTransparent);
        AddUniqueId(parameters, roundedRect.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WritePieRecord(BinaryFormatWriter writer, SchPie pie, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "9",
        };

        AddCommonProperties(parameters, pie.OwnerIndex, pie.IsNotAccessible, indexInSheet ?? pie.IndexInSheet,
            pie.OwnerPartId, pie.OwnerPartDisplayMode, pie.GraphicallyLocked,
            pie.Disabled, pie.Dimmed, pie.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", pie.Center.X);
        AddCoordParam(parameters, "Location.Y", pie.Center.Y);
        AddCoordParam(parameters, "Radius", pie.Radius);
        AddNonZero(parameters, "LineWidth", pie.LineWidth);
        if (pie.StartAngle != 0)
            parameters["StartAngle"] = FormatAngle(pie.StartAngle);
        if (pie.EndAngle != 0)
            parameters["EndAngle"] = FormatAngle(pie.EndAngle);
        AddNonZero(parameters, "Color", pie.Color);
        parameters["AreaColor"] = pie.FillColor.ToString(CultureInfo.InvariantCulture);
        AddBool(parameters, "IsSolid", pie.IsFilled);
        AddBool(parameters, "Transparent", pie.IsTransparent);
        AddUniqueId(parameters, pie.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteEllipticalArcRecord(BinaryFormatWriter writer, SchEllipticalArc ellipticalArc, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "11",
        };

        AddCommonProperties(parameters, ellipticalArc.OwnerIndex, ellipticalArc.IsNotAccessible, indexInSheet ?? ellipticalArc.IndexInSheet,
            ellipticalArc.OwnerPartId, ellipticalArc.OwnerPartDisplayMode, ellipticalArc.GraphicallyLocked,
            ellipticalArc.Disabled, ellipticalArc.Dimmed, ellipticalArc.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", ellipticalArc.Center.X);
        AddCoordParam(parameters, "Location.Y", ellipticalArc.Center.Y);
        AddCoordParam(parameters, "Radius", ellipticalArc.PrimaryRadius);
        AddCoordParam(parameters, "SecondaryRadius", ellipticalArc.SecondaryRadius);
        AddNonZero(parameters, "LineWidth", (int)ellipticalArc.LineWidth);
        if (ellipticalArc.StartAngle != 0)
            parameters["StartAngle"] = FormatAngle(ellipticalArc.StartAngle);
        if (ellipticalArc.EndAngle != 0)
            parameters["EndAngle"] = FormatAngle(ellipticalArc.EndAngle);
        AddNonZero(parameters, "Color", ellipticalArc.Color);
        AddNonZero(parameters, "AreaColor", ellipticalArc.AreaColor);
        AddUniqueId(parameters, ellipticalArc.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteParameterRecord(BinaryFormatWriter writer, SchParameter param, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        // Altium uses RECORD=34 for Designator only, RECORD=41 for all other parameters including Comment
        var recordType = param.Name == "Designator" ? "34" : "41";
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = recordType,
        };

        // Parameters owned by a pin (or other primitive) carry that owner's record index;
        // component-level parameters (Designator/Comment) have OwnerIndex 0 and omit it.
        var effectiveOwnerIndex = ownerIndex >= 0 ? ownerIndex : (param.OwnerIndex > 0 ? param.OwnerIndex : -1);
        AddCommonProperties(parameters, param.OwnerIndex, param.IsNotAccessible, indexInSheet ?? param.IndexInSheet,
            param.OwnerPartId, param.OwnerPartDisplayMode, param.GraphicallyLocked,
            param.Disabled, param.Dimmed, param.UniqueId, effectiveOwnerIndex);

        // Altium Designer's order: the location, orientation, justification, colour and font, then the text, name and
        // read-only state, the UniqueID, and after it the description and the switches.
        AddCoordParam(parameters, "Location.X", param.Location.X);
        AddCoordParam(parameters, "Location.Y", param.Location.Y);
        AddNonZero(parameters, "Orientation", param.Orientation);
        AddNonZero(parameters, "Justification", (int)param.Justification);
        AddNonZero(parameters, "Color", param.Color);
        parameters["FontID"] = param.FontId.ToString(CultureInfo.InvariantCulture);
        AddBool(parameters, "IsHidden", !param.IsVisible);
        // Altium omits the Text key entirely when the value is empty (e.g. a power port's designator). A value read
        // with the %UTF8% prefix keeps it.
        if (!string.IsNullOrEmpty(param.Value))
            AddText(parameters, "Text", param.Value, forceUtf8: param.TextIsUtf8);
        AddNonZero(parameters, "ParamType", param.ParamType);
        AddText(parameters, "Name", param.Name);
        AddBool(parameters, "ShowName", param.ShowName);
        AddNonZero(parameters, "ReadOnlyState", (int)param.ReadOnlyState);
        AddUniqueId(parameters, param.UniqueId);
        if (!string.IsNullOrEmpty(param.Description))
            parameters["Description"] = param.Description;
        AddBool(parameters, "NotAllowLibrarySynchronize", !param.AllowLibrarySynchronize);
        AddBool(parameters, "NotAllowDatabaseSynchronize", !param.AllowDatabaseSynchronize);
        // A designator keeps this as OverrideNotAutoPosition, at the end of its record.
        AddBool(parameters, "NotAutoPosition", !param.AutoPosition && recordType != "34");
        AddBool(parameters, "IsMirrored", param.IsMirrored);
        AddNonZero(parameters, "TextHorzAnchor", param.TextHorzAnchor);
        AddNonZero(parameters, "TextVertAnchor", param.TextVertAnchor);
        AddBool(parameters, "IsImageParameter", param.IsImageParameter);
        // Not ones Altium Designer writes: kept for a parameter that was given them.
        AddNonZero(parameters, "AreaColor", param.AreaColor);
        AddBool(parameters, "IsConfigurable", param.IsConfigurable);
        AddBool(parameters, "IsRule", param.IsRule);
        AddBool(parameters, "IsSystemParameter", param.IsSystemParameter);
        AddBool(parameters, "HideName", param.HideName);
        if (!string.IsNullOrEmpty(param.PhysicalDesignator))
            parameters["PhysicalDesignator"] = param.PhysicalDesignator;
        if (!string.IsNullOrEmpty(param.VariantOption))
            parameters["VariantOption"] = param.VariantOption;
        AddBool(parameters, "OverrideNotAutoPosition", !param.AutoPosition && recordType == "34");

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteWireRecord(BinaryFormatWriter writer, SchWire wire, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "27",
            ["LOCATIONCOUNT"] = wire.Vertices.Count.ToString(CultureInfo.InvariantCulture)
        };

        AddCommonProperties(parameters, wire.OwnerIndex, wire.IsNotAccessible, indexInSheet ?? wire.IndexInSheet,
            wire.OwnerPartId, wire.OwnerPartDisplayMode, wire.GraphicallyLocked,
            wire.Disabled, wire.Dimmed, wire.UniqueId, ownerIndex);

        for (var i = 0; i < wire.Vertices.Count; i++)
        {
            AddSchVertex(parameters, i + 1, wire.Vertices[i].X, wire.Vertices[i].Y, omitZero: false);
        }

        AddNonZero(parameters, "Color", wire.Color);
        AddNonZero(parameters, "LineWidth", wire.LineWidth);
        AddNonZero(parameters, "LineStyle", (int)wire.LineStyle);
        AddNonZero(parameters, "AreaColor", wire.AreaColor);
        AddBool(parameters, "IsSolid", wire.IsSolid);
        AddBool(parameters, "Transparent", wire.IsTransparent);
        AddBool(parameters, "AutoWire", wire.AutoWire);
        AddNonZero(parameters, "UnderlineColor", wire.UnderlineColor);
        AddUniqueId(parameters, wire.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteNetLabelRecord(BinaryFormatWriter writer, SchNetLabel netLabel, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "25",
        };

        AddCommonProperties(parameters, netLabel.OwnerIndex, netLabel.IsNotAccessible, indexInSheet ?? netLabel.IndexInSheet,
            netLabel.OwnerPartId, netLabel.OwnerPartDisplayMode, netLabel.GraphicallyLocked,
            netLabel.Disabled, netLabel.Dimmed, netLabel.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", netLabel.Location.X);
        AddCoordParam(parameters, "Location.Y", netLabel.Location.Y);
        AddNonZero(parameters, "Color", netLabel.Color);
        parameters["FontID"] = netLabel.FontId.ToString(CultureInfo.InvariantCulture);
        parameters["Text"] = netLabel.Text;
        AddNonZero(parameters, "Orientation", netLabel.Orientation);
        AddNonZero(parameters, "Justification", (int)netLabel.Justification);
        AddBool(parameters, "IsMirrored", netLabel.IsMirrored);
        AddNonZero(parameters, "AreaColor", netLabel.AreaColor);
        AddUniqueId(parameters, netLabel.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteJunctionRecord(BinaryFormatWriter writer, SchJunction junction, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "29",
        };

        AddCommonProperties(parameters, junction.OwnerIndex, junction.IsNotAccessible, indexInSheet ?? junction.IndexInSheet,
            junction.OwnerPartId, junction.OwnerPartDisplayMode, junction.GraphicallyLocked,
            junction.Disabled, junction.Dimmed, junction.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", junction.Location.X);
        AddCoordParam(parameters, "Location.Y", junction.Location.Y);
        AddNonZero(parameters, "Color", junction.Color);
        AddBool(parameters, "Locked", junction.Locked);
        var sizeRaw = junction.Size.ToRaw();
        var sizeDxp = (int)(sizeRaw / 100_000);
        AddNonZero(parameters, "Size", sizeDxp);
        AddUniqueId(parameters, junction.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteTextFrameRecord(BinaryFormatWriter writer, SchTextFrame textFrame, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "28",
        };

        AddCommonProperties(parameters, textFrame.OwnerIndex, textFrame.IsNotAccessible, indexInSheet ?? textFrame.IndexInSheet,
            textFrame.OwnerPartId, textFrame.OwnerPartDisplayMode, textFrame.GraphicallyLocked,
            textFrame.Disabled, textFrame.Dimmed, textFrame.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", textFrame.Corner1.X);
        AddCoordParam(parameters, "Location.Y", textFrame.Corner1.Y);
        AddCoordParam(parameters, "Corner.X", textFrame.Corner2.X);
        AddCoordParam(parameters, "Corner.Y", textFrame.Corner2.Y);
        // Altium order: [LineWidth] [Color] [LineStyle] AreaColor [TextColor] FontID IsSolid ShowBorder
        // [Orientation] Alignment WordWrap ClipToRect Text TextMargin[_Frac] [Transparent]. LineWidth
        // leads (before Color), and IsSolid follows FontID (both omitted when default).
        AddNonZero(parameters, "LineWidth", textFrame.LineWidth); // omitted when 0
        AddNonZero(parameters, "Color", textFrame.BorderColor);
        AddNonZero(parameters, "LineStyle", textFrame.LineStyle);
        parameters["AreaColor"] = textFrame.FillColor.ToString(CultureInfo.InvariantCulture);
        AddNonZero(parameters, "TextColor", textFrame.TextColor);
        parameters["FontID"] = textFrame.FontId.ToString(CultureInfo.InvariantCulture);
        AddBool(parameters, "IsSolid", textFrame.IsFilled);
        AddBool(parameters, "ShowBorder", textFrame.ShowBorder);
        AddNonZero(parameters, "Orientation", textFrame.Orientation);
        AddNonZero(parameters, "Alignment", (int)textFrame.Alignment);
        AddBool(parameters, "WordWrap", textFrame.WordWrap);
        AddBool(parameters, "ClipToRect", textFrame.ClipToRect);
        parameters["Text"] = textFrame.Text;
        AddNonZero(parameters, "TextMargin", textFrame.TextMargin);
        AddNonZero(parameters, "TextMargin_Frac", textFrame.TextMarginFrac);
        AddBool(parameters, "Transparent", textFrame.IsTransparent);
        AddUniqueId(parameters, textFrame.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteImageRecord(BinaryFormatWriter writer, SchImage image, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "30",
        };

        AddCommonProperties(parameters, image.OwnerIndex, image.IsNotAccessible, indexInSheet ?? image.IndexInSheet,
            image.OwnerPartId, image.OwnerPartDisplayMode, image.GraphicallyLocked,
            image.Disabled, image.Dimmed, image.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", image.Corner1.X);
        AddCoordParam(parameters, "Location.Y", image.Corner1.Y);
        AddCoordParam(parameters, "Corner.X", image.Corner2.X);
        AddCoordParam(parameters, "Corner.Y", image.Corner2.Y);
        AddNonZero(parameters, "Color", image.BorderColor);
        AddNonZero(parameters, "LineWidth", image.LineWidth);
        AddBool(parameters, "KeepAspect", image.KeepAspect);
        AddBool(parameters, "EmbedImage", image.EmbedImage);
        if (!string.IsNullOrEmpty(image.Filename))
            parameters["Filename"] = image.Filename;
        AddNonZero(parameters, "AreaColor", image.AreaColor);
        AddBool(parameters, "IsSolid", image.IsSolid);
        AddNonZero(parameters, "LineStyle", image.LineStyle);
        AddBool(parameters, "Transparent", image.IsTransparent);
        AddBool(parameters, "ShowBorder", image.ShowBorder);
        AddUniqueId(parameters, image.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteSymbolRecord(BinaryFormatWriter writer, SchSymbol symbol, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "3",
        };

        AddCommonProperties(parameters, symbol.OwnerIndex, symbol.IsNotAccessible, indexInSheet ?? symbol.IndexInSheet,
            symbol.OwnerPartId, symbol.OwnerPartDisplayMode, symbol.GraphicallyLocked,
            symbol.Disabled, symbol.Dimmed, symbol.UniqueId, ownerIndex);

        // Altium Designer's order: Symbol, Location, ScaleFactor (a coordinate), Orientation, LineWidth, Color, Mirror.
        AddNonZero(parameters, "Symbol", symbol.SymbolType);
        AddCoordParam(parameters, "Location.X", symbol.Location.X);
        AddCoordParam(parameters, "Location.Y", symbol.Location.Y);
        AddCoordParam(parameters, "ScaleFactor", symbol.ScaleFactor);
        AddNonZero(parameters, "Orientation", symbol.Orientation);
        AddNonZero(parameters, "LineWidth", symbol.LineWidth);
        AddNonZero(parameters, "Color", symbol.Color);
        AddBool(parameters, "Mirror", symbol.IsMirrored);
        AddUniqueId(parameters, symbol.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WritePowerObjectRecord(BinaryFormatWriter writer, SchPowerObject powerObj, ref int index, int ownerIndex = -1, int? indexInSheet = null)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "17",
        };

        AddCommonProperties(parameters, powerObj.OwnerIndex, powerObj.IsNotAccessible, indexInSheet ?? powerObj.IndexInSheet,
            powerObj.OwnerPartId, powerObj.OwnerPartDisplayMode, powerObj.GraphicallyLocked,
            powerObj.Disabled, powerObj.Dimmed, powerObj.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", powerObj.Location.X);
        AddCoordParam(parameters, "Location.Y", powerObj.Location.Y);
        AddNonZero(parameters, "Color", powerObj.Color);
        parameters["Text"] = powerObj.Text;
        parameters["Style"] = ((int)powerObj.Style).ToString(CultureInfo.InvariantCulture);
        parameters["Orientation"] = ((int)(powerObj.Rotation / 90.0)).ToString(CultureInfo.InvariantCulture);
        parameters["ShowNetName"] = powerObj.ShowNetName ? "T" : "F";
        parameters["IsCrossSheetConnector"] = powerObj.IsCrossSheetConnector ? "T" : "F";
        parameters["FontID"] = powerObj.FontId.ToString(CultureInfo.InvariantCulture);
        AddNonZero(parameters, "AreaColor", powerObj.AreaColor);
        AddBool(parameters, "IsCustomStyle", powerObj.IsCustomStyle);
        AddBool(parameters, "IsMirrored", powerObj.IsMirrored);
        AddNonZero(parameters, "Justification", powerObj.Justification);
        AddUniqueId(parameters, powerObj.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteNoErcRecord(BinaryFormatWriter writer, SchNoErc noErc, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "22",
        };

        AddCommonProperties(parameters, noErc.OwnerIndex, noErc.IsNotAccessible, noErc.IndexInSheet,
            noErc.OwnerPartId, noErc.OwnerPartDisplayMode, noErc.GraphicallyLocked,
            noErc.Disabled, noErc.Dimmed, noErc.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", noErc.Location.X);
        AddCoordParam(parameters, "Location.Y", noErc.Location.Y);
        AddNonZero(parameters, "Orientation", noErc.Orientation);
        AddNonZero(parameters, "Color", noErc.Color);
        if (noErc.IsActive) parameters["IsActive"] = "T";
        AddNonZero(parameters, "Symbol", noErc.Symbol);
        AddNonZero(parameters, "AreaColor", noErc.AreaColor);
        AddBool(parameters, "SuppressAll", noErc.SuppressAll);
        if (!string.IsNullOrEmpty(noErc.ErrorKindSetToSuppress))
            parameters["ErrorKindSet_ToSuppress"] = noErc.ErrorKindSetToSuppress;
        AddUniqueId(parameters, noErc.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteBusRecord(BinaryFormatWriter writer, SchBus bus, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "26",
        };

        AddCommonProperties(parameters, bus.OwnerIndex, bus.IsNotAccessible, bus.IndexInSheet,
            bus.OwnerPartId, bus.OwnerPartDisplayMode, bus.GraphicallyLocked,
            bus.Disabled, bus.Dimmed, bus.UniqueId, ownerIndex);

        AddNonZero(parameters, "LineWidth", bus.LineWidth);
        AddNonZero(parameters, "LineStyle", bus.LineStyle);
        AddNonZero(parameters, "Color", bus.Color);
        AddNonZero(parameters, "AreaColor", bus.AreaColor);
        parameters["LocationCount"] = bus.Vertices.Count.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < bus.Vertices.Count; i++)
        {
            AddSchVertex(parameters, i + 1, bus.Vertices[i].X, bus.Vertices[i].Y, omitZero: false);
        }
        AddUniqueId(parameters, bus.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteBusEntryRecord(BinaryFormatWriter writer, SchBusEntry busEntry, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "37",
        };

        AddCommonProperties(parameters, busEntry.OwnerIndex, busEntry.IsNotAccessible, busEntry.IndexInSheet,
            busEntry.OwnerPartId, busEntry.OwnerPartDisplayMode, busEntry.GraphicallyLocked,
            busEntry.Disabled, busEntry.Dimmed, busEntry.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", busEntry.Location.X);
        AddCoordParam(parameters, "Location.Y", busEntry.Location.Y);
        AddCoordParam(parameters, "Corner.X", busEntry.Corner.X);
        AddCoordParam(parameters, "Corner.Y", busEntry.Corner.Y);
        AddNonZero(parameters, "LineWidth", busEntry.LineWidth);
        AddNonZero(parameters, "Color", busEntry.Color);
        AddUniqueId(parameters, busEntry.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WritePortRecord(BinaryFormatWriter writer, SchPort port, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "18",
        };

        AddCommonProperties(parameters, port.OwnerIndex, port.IsNotAccessible, port.IndexInSheet,
            port.OwnerPartId, port.OwnerPartDisplayMode, port.GraphicallyLocked,
            port.Disabled, port.Dimmed, port.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", port.Location.X);
        AddCoordParam(parameters, "Location.Y", port.Location.Y);
        parameters["Name"] = port.Name;
        AddNonZero(parameters, "IOType", port.IoType);
        AddNonZero(parameters, "Style", port.Style);
        AddNonZero(parameters, "Alignment", port.Alignment);
        AddCoordParam(parameters, "Width", port.Width);
        AddCoordParam(parameters, "Height", port.Height);
        AddNonZero(parameters, "BorderWidth", port.BorderWidth);
        AddBool(parameters, "AutoSize", port.AutoSize);
        AddNonZero(parameters, "ConnectedEnd", port.ConnectedEnd);
        if (!string.IsNullOrEmpty(port.CrossReference))
            parameters["CrossReference"] = port.CrossReference;
        AddBool(parameters, "ShowNetName", port.ShowNetName);
        if (!string.IsNullOrEmpty(port.HarnessType))
            parameters["HarnessType"] = port.HarnessType;
        AddNonZero(parameters, "HarnessColor", port.HarnessColor);
        AddBool(parameters, "IsCustomStyle", port.IsCustomStyle);
        AddNonZero(parameters, "FontID", port.FontId);
        AddNonZero(parameters, "Color", port.Color);
        AddNonZero(parameters, "AreaColor", port.AreaColor);
        AddNonZero(parameters, "TextColor", port.TextColor);
        AddUniqueId(parameters, port.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteSheetSymbolRecord(BinaryFormatWriter writer, SchSheetSymbol sheetSymbol, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "15",
        };

        AddCommonProperties(parameters, sheetSymbol.OwnerIndex, sheetSymbol.IsNotAccessible, sheetSymbol.IndexInSheet,
            sheetSymbol.OwnerPartId, sheetSymbol.OwnerPartDisplayMode, sheetSymbol.GraphicallyLocked,
            sheetSymbol.Disabled, sheetSymbol.Dimmed, sheetSymbol.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", sheetSymbol.Location.X);
        AddCoordParam(parameters, "Location.Y", sheetSymbol.Location.Y);
        AddCoordParam(parameters, "XSize", sheetSymbol.XSize);
        AddCoordParam(parameters, "YSize", sheetSymbol.YSize);
        AddBool(parameters, "IsMirrored", sheetSymbol.IsMirrored);
        if (!string.IsNullOrEmpty(sheetSymbol.FileName))
            parameters["FileName"] = sheetSymbol.FileName;
        if (!string.IsNullOrEmpty(sheetSymbol.SheetName))
            parameters["SheetName"] = sheetSymbol.SheetName;
        AddNonZero(parameters, "LineWidth", sheetSymbol.LineWidth);
        AddNonZero(parameters, "Color", sheetSymbol.Color);
        AddNonZero(parameters, "AreaColor", sheetSymbol.AreaColor);
        AddBool(parameters, "IsSolid", sheetSymbol.IsSolid);
        AddBool(parameters, "ShowHiddenFields", sheetSymbol.ShowHiddenFields);
        AddNonZero(parameters, "SymbolType", sheetSymbol.SymbolType);
        if (!string.IsNullOrEmpty(sheetSymbol.DesignItemId))
            parameters["DesignItemId"] = sheetSymbol.DesignItemId;
        if (!string.IsNullOrEmpty(sheetSymbol.ItemGuid))
            parameters["ItemGUID"] = sheetSymbol.ItemGuid;
        AddNonZero(parameters, "LibIdentifierKind", sheetSymbol.LibIdentifierKind);
        if (!string.IsNullOrEmpty(sheetSymbol.LibraryIdentifier))
            parameters["LibraryIdentifier"] = sheetSymbol.LibraryIdentifier;
        if (!string.IsNullOrEmpty(sheetSymbol.RevisionGuid))
            parameters["RevisionGUID"] = sheetSymbol.RevisionGuid;
        if (!string.IsNullOrEmpty(sheetSymbol.SourceLibraryName))
            parameters["SOURCELIBNAME"] = sheetSymbol.SourceLibraryName;
        if (!string.IsNullOrEmpty(sheetSymbol.VaultGuid))
            parameters["VaultGUID"] = sheetSymbol.VaultGuid;
        AddUniqueId(parameters, sheetSymbol.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteSheetEntryRecord(BinaryFormatWriter writer, SchSheetEntry entry, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "16",
        };

        AddCommonProperties(parameters, entry.OwnerIndex, entry.IsNotAccessible, entry.IndexInSheet,
            entry.OwnerPartId, entry.OwnerPartDisplayMode, entry.GraphicallyLocked,
            entry.Disabled, entry.Dimmed, entry.UniqueId, ownerIndex);

        AddNonZero(parameters, "Side", entry.Side);
        // DistanceFromTop is stored in 100-mil steps (1 step = 100 mils = 1,000,000 raw units), with any
        // sub-step remainder in DistanceFromTop_Frac1 (raw coord units). NOT the DXP convention.
        var dftRaw = entry.DistanceFromTop.ToRaw();
        if (dftRaw / 1_000_000 != 0) parameters["DistanceFromTop"] = (dftRaw / 1_000_000).ToString(CultureInfo.InvariantCulture);
        if (dftRaw % 1_000_000 != 0) parameters["DistanceFromTop_Frac1"] = (dftRaw % 1_000_000).ToString(CultureInfo.InvariantCulture);
        parameters["Name"] = entry.Name;
        AddNonZero(parameters, "IOType", entry.IoType);
        AddNonZero(parameters, "Style", entry.Style);
        AddNonZero(parameters, "ArrowKind", entry.ArrowKind);
        if (!string.IsNullOrEmpty(entry.HarnessType))
            parameters["HarnessType"] = entry.HarnessType;
        AddNonZero(parameters, "HarnessColor", entry.HarnessColor);
        AddNonZero(parameters, "FontID", entry.FontId);
        AddNonZero(parameters, "Color", entry.Color);
        AddNonZero(parameters, "AreaColor", entry.AreaColor);
        AddNonZero(parameters, "TextColor", entry.TextColor);
        AddNonZero(parameters, "TextStyle", entry.TextStyle);
        AddUniqueId(parameters, entry.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteParameterSetRecord(BinaryFormatWriter writer, SchParameterSet paramSet, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "43",
        };

        AddCommonProperties(parameters, paramSet.OwnerIndex, paramSet.IsNotAccessible, paramSet.IndexInSheet,
            paramSet.OwnerPartId, paramSet.OwnerPartDisplayMode, paramSet.GraphicallyLocked,
            paramSet.Disabled, paramSet.Dimmed, paramSet.UniqueId, ownerIndex);

        AddCoordParam(parameters, "Location.X", paramSet.Location.X);
        AddCoordParam(parameters, "Location.Y", paramSet.Location.Y);
        AddNonZero(parameters, "Orientation", paramSet.Orientation);
        AddNonZero(parameters, "Style", paramSet.Style);
        AddNonZero(parameters, "Color", paramSet.Color);
        AddNonZero(parameters, "AreaColor", paramSet.AreaColor);
        if (!string.IsNullOrEmpty(paramSet.Name))
            parameters["Name"] = paramSet.Name;
        AddBool(parameters, "ShowHiddenFields", paramSet.ShowHiddenFields);
        AddNonZero(parameters, "BorderWidth", paramSet.BorderWidth);
        AddBool(parameters, "IsSolid", paramSet.IsSolid);
        AddUniqueId(parameters, paramSet.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteBlanketRecord(BinaryFormatWriter writer, SchBlanket blanket, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "225",
        };

        AddCommonProperties(parameters, blanket.OwnerIndex, blanket.IsNotAccessible, blanket.IndexInSheet,
            blanket.OwnerPartId, blanket.OwnerPartDisplayMode, blanket.GraphicallyLocked,
            blanket.Disabled, blanket.Dimmed, blanket.UniqueId, ownerIndex);

        AddBool(parameters, "IsCollapsed", blanket.IsCollapsed);
        AddNonZero(parameters, "LineWidth", blanket.LineWidth);
        AddNonZero(parameters, "LineStyle", blanket.LineStyle);
        AddBool(parameters, "IsSolid", blanket.IsSolid);
        AddBool(parameters, "Transparent", blanket.IsTransparent);
        AddNonZero(parameters, "Color", blanket.Color);
        AddNonZero(parameters, "AreaColor", blanket.AreaColor);
        parameters["LocationCount"] = blanket.Vertices.Count.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < blanket.Vertices.Count; i++)
        {
            AddSchVertex(parameters, i + 1, blanket.Vertices[i].X, blanket.Vertices[i].Y, omitZero: false);
        }
        AddUniqueId(parameters, blanket.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    /// <summary>
    /// Writes a component's implementation (model link) records as Altium does: an implementation list (record 44)
    /// owned by the component, then for each implementation its record (45, owned by the list) followed by its map
    /// definer list (46) and implementation parameters (48), both owned by the implementation. Each owner is the
    /// owning record's index in the stream. In a library the component is the stream's first record (index 0) and
    /// Altium leaves the list's owner index out.
    /// </summary>
    /// <param name="writer">The record writer.</param>
    /// <param name="component">The component whose implementations are written.</param>
    /// <param name="index">The index the next record takes; advanced past the records written.</param>
    /// <param name="componentIndex">The component record's index in a document, or <see langword="null"/> for a
    /// library's component stream.</param>
    internal static void WriteImplementationRecords(BinaryFormatWriter writer, SchComponent component, ref int index,
        int? componentIndex = null)
    {
        var implListIndex = index;
        WriteContainerRecord(writer, "44", componentIndex, ref index);

        foreach (var impl in component.Implementations.Cast<SchImplementation>())
        {
            var implIndex = index;
            WriteImplementationRecord(writer, impl, ref index, implListIndex);

            var mapDefinerListIndex = index;
            WriteContainerRecord(writer, "46", implIndex, ref index);
            foreach (var mapDefiner in impl.MapDefiners.Cast<SchMapDefiner>())
                WriteMapDefinerRecord(writer, mapDefiner, ref index, mapDefinerListIndex);

            WriteContainerRecord(writer, "48", implIndex, ref index);
        }
    }

    private static void WriteContainerRecord(BinaryFormatWriter writer, string record, int? ownerIndex, ref int index)
    {
        var parameters = new Dictionary<string, string> { ["RECORD"] = record };
        if (ownerIndex is { } owner)
            parameters["OwnerIndex"] = owner.ToString(CultureInfo.InvariantCulture);
        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    /// <summary>
    /// Writes an implementation record (45) in Altium's key order: owner, IndexInSheet, Description,
    /// UseComponentLibrary, ModelName, ModelType, DatafileCount, the managed-model GUIDs, then for each data file
    /// (numbered from 0) its library (ModelDatafile{i}, when it has one), entity and kind, then IsCurrent,
    /// DatalinksLocked, DatabaseDatalinksLocked and UniqueID.
    /// </summary>
    internal static void WriteImplementationRecord(BinaryFormatWriter writer, SchImplementation impl, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "45"
        };

        AddCommonProperties(parameters, impl.OwnerIndex, impl.IsNotAccessible, impl.IndexInSheet,
            impl.OwnerPartId, impl.OwnerPartDisplayMode, impl.GraphicallyLocked,
            impl.Disabled, impl.Dimmed, impl.UniqueId, ownerIndex);

        if (!string.IsNullOrEmpty(impl.Description))
            parameters["Description"] = impl.Description;
        AddBool(parameters, "UseComponentLibrary", impl.UseComponentLibrary);
        if (!string.IsNullOrEmpty(impl.ModelName))
            parameters["ModelName"] = impl.ModelName;
        if (!string.IsNullOrEmpty(impl.ModelType))
            parameters["ModelType"] = impl.ModelType;

        var dataFileCount = Math.Max(impl.DataFileKinds.Count, impl.DataFileEntities.Count);
        if (dataFileCount > 0)
            parameters["DatafileCount"] = dataFileCount.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(impl.ModelVaultGuid))
            parameters["ModelVaultGUID"] = impl.ModelVaultGuid;
        if (!string.IsNullOrEmpty(impl.ModelItemGuid))
            parameters["ModelItemGUID"] = impl.ModelItemGuid;
        if (!string.IsNullOrEmpty(impl.ModelRevisionGuid))
            parameters["ModelRevisionGUID"] = impl.ModelRevisionGuid;
        // An empty entry is left out, as Altium never writes one: the reader fills a missing key in as empty to keep
        // the lists parallel, so a record without it reads back and writes the same.
        for (var i = 0; i < dataFileCount; i++)
        {
            var n = i.ToString(CultureInfo.InvariantCulture);
            if (i < impl.DataFileLocations.Count && !string.IsNullOrEmpty(impl.DataFileLocations[i]))
                parameters["ModelDatafile" + n] = impl.DataFileLocations[i];
            if (i < impl.DataFileEntities.Count && !string.IsNullOrEmpty(impl.DataFileEntities[i]))
                parameters["ModelDatafileEntity" + n] = impl.DataFileEntities[i];
            if (i < impl.DataFileKinds.Count && !string.IsNullOrEmpty(impl.DataFileKinds[i]))
                parameters["ModelDatafileKind" + n] = impl.DataFileKinds[i];
        }

        AddBool(parameters, "IsCurrent", impl.IsCurrent);
        AddBool(parameters, "DatalinksLocked", impl.DatalinksLocked);
        AddBool(parameters, "DatabaseDatalinksLocked", impl.DatabaseDatalinksLocked);
        AddUniqueId(parameters, impl.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    internal static void WriteMapDefinerRecord(BinaryFormatWriter writer, SchMapDefiner mapDefiner, ref int index, int ownerIndex = -1)
    {
        var parameters = new Dictionary<string, string>
        {
            ["RECORD"] = "47"
        };

        AddCommonProperties(parameters, mapDefiner.OwnerIndex, mapDefiner.IsNotAccessible, mapDefiner.IndexInSheet,
            mapDefiner.OwnerPartId, mapDefiner.OwnerPartDisplayMode, mapDefiner.GraphicallyLocked,
            mapDefiner.Disabled, mapDefiner.Dimmed, mapDefiner.UniqueId, ownerIndex);

        if (!string.IsNullOrEmpty(mapDefiner.DesignatorInterface))
            parameters["DESINTF"] = mapDefiner.DesignatorInterface;

        parameters["DESIMPCOUNT"] = mapDefiner.DesignatorImplementations.Count.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < mapDefiner.DesignatorImplementations.Count; i++)
        {
            parameters[$"DESIMP{i}"] = mapDefiner.DesignatorImplementations[i];
        }

        if (mapDefiner.IsTrivial)
            parameters["ISTRIVIAL"] = "T";
        AddUniqueId(parameters, mapDefiner.UniqueId);

        writer.WriteCStringParameterBlock(parameters);
        index++;
    }

    /// <summary>
    /// Writes a pin side stream when it has entries: a header naming the stream and how many entries it holds, then
    /// each pin's entry, compressed and named by the pin's index.
    /// </summary>
    private static void WritePinSideStream(CompoundStorage storage, string streamName, List<(int Index, byte[] Entry)> entries)
    {
        if (entries.Count == 0) return;

        using var ms = new MemoryStream();
        using var writer = new BinaryFormatWriter(ms, leaveOpen: true);
        writer.WriteCStringParameterBlockRaw(
            $"|HEADER={streamName}|Weight={entries.Count.ToString(CultureInfo.InvariantCulture)}");
        foreach (var (index, entry) in entries)
            WriteCompressedStorage(writer, index.ToString(CultureInfo.InvariantCulture), w => w.Write(entry));

        writer.Flush();
        storage.AddStream(streamName).SetData(ms.ToArray());
    }

    private static void WriteCompressedStorage(BinaryFormatWriter writer, string name, Action<BinaryFormatWriter> writeContent)
    {
        // Altium compressed storage format:
        //   Int32: block size (of inner data)
        //   byte: 0xD0 tag
        //   byte: name length (Pascal string)
        //   bytes: name
        //   Int32: compressed data length
        //   bytes: compressed data

        // Prepare uncompressed content
        using var contentMs = new MemoryStream();
        using var contentWriter = new BinaryFormatWriter(contentMs, leaveOpen: true);
        writeContent(contentWriter);
        contentWriter.Flush();
        var uncompressed = contentMs.ToArray();

        // Compress
        using var compressedMs = new MemoryStream();
        using (var zlibStream = new ZLibStream(compressedMs, CompressionMode.Compress, leaveOpen: true))
        {
            zlibStream.Write(uncompressed, 0, uncompressed.Length);
        }
        var compressed = compressedMs.ToArray();

        // Calculate block size: tag(1) + nameLen(1) + name(N) + compressedSize(4) + compressed(N)
        var nameBytes = AltiumEncoding.Windows1252.GetBytes(name);
        var blockSize = 1 + 1 + nameBytes.Length + 4 + compressed.Length;

        // The size is a 3-byte little-endian value; the high byte is a flag set to 0x01 by Altium.
        // Guard the 24-bit limit: a larger block would overflow into the flag byte and corrupt both.
        if (blockSize > 0x00FFFFFF)
            throw new AltiumFileException(
                $"Embedded image '{name}' is too large ({blockSize} bytes) for the 3-byte storage size field (max {0x00FFFFFF}).");
        writer.Write(blockSize | 0x01000000);
        writer.Write((byte)0xD0);
        writer.Write((byte)nameBytes.Length);
        writer.Write(nameBytes);
        writer.Write(compressed.Length);
        writer.Write(compressed);
    }

    private static void WriteStorage(CompoundFileAccessor cf, SchLibrary library)
    {
        // Collect all embedded images across all components
        var embeddedImages = new List<byte[]>();
        foreach (var component in library.Components)
        {
            foreach (var image in component.Images)
            {
                if (image is SchImage img && img.EmbedImage && img.ImageData != null)
                    embeddedImages.Add(img.ImageData);
            }
        }

        WriteStorageStream(cf.RootStorage, embeddedImages);
    }

    internal static void WriteStorageStream(CompoundStorage rootStorage, List<byte[]> embeddedImages)
    {
        var storageStream = rootStorage.AddStream("Storage");

        using var ms = new MemoryStream();
        using var writer = new BinaryFormatWriter(ms, leaveOpen: true);

        // Header param block: "|HEADER=Icon storage" with "|Weight=N" only when images are present
        // (Altium omits Weight entirely when the storage is empty; the key is "Weight", not "WEIGHT").
        var parameters = new Dictionary<string, string> { ["HEADER"] = "Icon storage" };
        if (embeddedImages.Count > 0)
            parameters["Weight"] = embeddedImages.Count.ToString(CultureInfo.InvariantCulture);
        writer.WriteCStringParameterBlock(parameters);

        // Write each embedded image as a compressed storage entry
        for (var i = 0; i < embeddedImages.Count; i++)
        {
            WriteCompressedStorage(writer, i.ToString(CultureInfo.InvariantCulture), w =>
            {
                w.Write(embeddedImages[i]);
            });
        }

        writer.Flush();
        storageStream.SetData(ms.ToArray());
    }

    internal static (int num, int frac) CoordToDxpFrac(Coord coord)
    {
        // DXP units: 1 DXP unit = 10 mils = 100,000 raw internal units. The whole units are stored as Int16 and the
        // rest, below 10 mils, as a fraction. Altium splits with an integer division that truncates toward zero, so
        // a negative coordinate has a negative fraction.
        var raw = coord.ToRaw();
        return (raw / 100_000, raw % 100_000);
    }

    /// <summary>
    /// Writes a vertex's coordinates as Altium does: X{n}, X{n}_Frac, Y{n}, Y{n}_Frac, each value split into whole
    /// DXP units (10 mils) and a remainder in raw units, like a location. A zero whole part or remainder is left out
    /// (Altium does not write zero values) unless <paramref name="omitZero"/> is false, which keeps the whole parts.
    /// </summary>
    internal static void AddSchVertex(Dictionary<string, string> parameters, int index, Coord x, Coord y,
        bool omitZero = true)
    {
        AddVertexCoord(parameters, "X" + index.ToString(CultureInfo.InvariantCulture), x, omitZero);
        AddVertexCoord(parameters, "Y" + index.ToString(CultureInfo.InvariantCulture), y, omitZero);
    }

    private static void AddVertexCoord(Dictionary<string, string> parameters, string key, Coord value, bool omitZero)
    {
        var raw = value.ToRaw();
        var whole = raw / 100_000;
        var frac = raw % 100_000;
        if (whole != 0 || !omitZero)
            parameters[key] = whole.ToString(CultureInfo.InvariantCulture);
        if (frac != 0)
            parameters[key + "_Frac"] = frac.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Adds a coordinate parameter in DXP units with optional _FRAC suffix.
    /// DXP units: 1 DXP = 10 mils = 100,000 raw internal units.
    /// The reader uses CoordFromDxp(dxpValue, frac) = Coord.FromRaw(dxpValue * 100_000 + frac).
    /// </summary>
    internal static void AddCoordParam(Dictionary<string, string> parameters, string name, Coord coord)
    {
        var raw = coord.ToRaw();
        var dxp = raw / 100_000;
        var frac = raw % 100_000;
        // Altium omits zero coordinate values
        if (dxp != 0)
            parameters[name] = dxp.ToString(CultureInfo.InvariantCulture);
        if (frac != 0)
            parameters[name + "_Frac"] = frac.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats an angle value the way Altium does (e.g., "90.000", "360.000").
    /// </summary>
    private static string FormatAngle(double angle)
    {
        // Altium writes angles with 3 decimal places using period separator
        return angle.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Adds common Sch primitive properties (ownership, state, unique ID) to a parameter dictionary.
    /// Uses Altium's exact mixed-case key convention. Only adds non-default values.
    /// </summary>
    private static void AddCommonProperties(Dictionary<string, string> parameters,
        int ownerIdx, bool isNotAccessible, int indexInSheet,
        int ownerPartId, int ownerPartDisplayMode,
        bool graphicallyLocked, bool disabled, bool dimmed,
        string? uniqueId, int ownerIndexOverride = -1)
    {
        // Note: Altium spells this "IsNotAccesible" (single 's') - match their typo
        if (isNotAccessible) parameters["IsNotAccesible"] = "T";

        if (ownerIndexOverride >= 0)
            parameters["OwnerIndex"] = ownerIndexOverride.ToString(CultureInfo.InvariantCulture);
        // Note: when ownerIndexOverride is -1 (default), we intentionally do NOT write
        // the primitive's own OwnerIndex. All callers that need OWNERINDEX pass it explicitly.
        // Writing primitive.OwnerIndex would cause document-level primitives with leftover
        // values from reading to be re-parented on the next read (the SchDoc OWNERINDEX bug).

        AddNonZero(parameters, "IndexInSheet", indexInSheet);
        AddNonZero(parameters, "OwnerPartId", ownerPartId);
        AddNonZero(parameters, "OwnerPartDisplayMode", ownerPartDisplayMode);
        if (graphicallyLocked) parameters["GraphicallyLocked"] = "T";
        if (disabled) parameters["Disabled"] = "T";
        if (dimmed) parameters["Dimmed"] = "T";
        // Note: UniqueID is NOT added here - Altium puts it at the END of each record
    }

    private static void AddUniqueId(Dictionary<string, string> parameters, string? uniqueId)
    {
        if (!string.IsNullOrEmpty(uniqueId)) parameters["UniqueID"] = uniqueId;
    }

    /// <summary>
    /// Adds an integer parameter only if its value is non-zero.
    /// </summary>
    private static void AddNonZero(Dictionary<string, string> parameters, string key, int value)
    {
        if (value != 0) parameters[key] = value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Adds a text value as Altium Designer stores one: plain ASCII as it is; anything else (even a character ANSI
    /// has, such as µ or °) as UTF-8 under a <c>%UTF8%</c> key, followed by its ANSI form (best fit, '?' where there
    /// is none) under the plain key after an empty field: <c>|%UTF8%Text=…|||Text=…</c>.
    /// </summary>
    internal static void AddText(Dictionary<string, string> parameters, string key, string value, bool forceUtf8 = false)
    {
        if (!forceUtf8 && System.Text.Ascii.IsValid(value))
        {
            parameters[key] = value;
            return;
        }

        parameters["%UTF8%" + key] = AltiumEncoding.EncodeUtf8ParameterValue(value);
        parameters["||" + key] = value; // the block encoder writes Windows-1252 with Windows' best-fit mapping
    }

    /// <summary>
    /// Returns true when <paramref name="value"/> contains characters that Windows-1252 cannot
    /// represent (so the value must be written as a %UTF8% parameter to avoid lossy '?' substitution).
    /// </summary>
    internal static bool RequiresUtf8(string? value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        var enc = AltiumEncoding.Windows1252;
        return enc.GetString(enc.GetBytes(value)) != value;
    }

    /// <summary>
    /// Adds a boolean parameter only if true.
    /// </summary>
    private static void AddIfNotEmpty(Dictionary<string, string> parameters, string key, string? value)
    {
        if (!string.IsNullOrEmpty(value)) parameters[key] = value;
    }

    private static void AddBool(Dictionary<string, string> parameters, string key, bool value)
    {
        if (value) parameters[key] = "T";
    }

    private static string GetSectionKeyFromName(string name) =>
        WriterUtilities.GetSectionKeyFromName(name);
}
