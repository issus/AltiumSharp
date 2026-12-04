using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Primitives;
using OriginalCircuit.Altium.Serialization.Binary;
using OriginalCircuit.Altium.Serialization.Compound;
using OriginalCircuit.Altium.Serialization.Dto.Sch;
using OriginalCircuit.Altium.Serialization.Writers;
using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using PinElectricalType = OriginalCircuit.Altium.Models.Sch.PinElectricalType;

namespace OriginalCircuit.Altium.Serialization.Readers;

/// <summary>
/// Record types used in schematic binary format.
/// </summary>
internal enum SchRecordType
{
    Component = 1,
    Pin = 2,
    Symbol = 3,
    Label = 4,
    Bezier = 5,
    Polyline = 6,
    Polygon = 7,
    Ellipse = 8,
    Pie = 9,
    RoundedRectangle = 10,
    EllipticalArc = 11,
    Arc = 12,
    Line = 13,
    Rectangle = 14,
    SheetSymbol = 15,
    SheetEntry = 16,
    PowerObject = 17,
    Port = 18,
    NoErc = 22,
    NetLabel = 25,
    Bus = 26,
    Wire = 27,
    TextFrame = 28,
    Junction = 29,
    Image = 30,
    SheetName = 32,
    SheetFileName = 33,
    Designator = 34,
    BusEntry = 37,
    Template = 39,
    Parameter = 41,
    ParameterSet = 43,
    ImplementationList = 44,
    Implementation = 45,
    MapDefinerList = 46,
    MapDefiner = 47,
    ImplementationParameters = 48,
    Note = 209,
    CompileMask = 211,
    HarnessConnector = 215,
    HarnessEntry = 216,
    HarnessType = 217,
    SignalHarness = 218,
    Blanket = 225,
    Hyperlink = 226
}

/// <summary>
/// Reads schematic symbol library (.SchLib) files.
/// </summary>
public sealed class SchLibReader
{
    private readonly Dictionary<string, string> _sectionKeys = new(StringComparer.OrdinalIgnoreCase);
    private List<AltiumDiagnostic> _diagnostics = new();
    private readonly AltiumReaderOptions _options;

    /// <summary>Creates a reader with <see cref="AltiumReaderOptions.Default"/>.</summary>
    public SchLibReader() : this(null)
    {
    }

    /// <summary>Creates a reader with the given options (<see cref="AltiumReaderOptions.Default"/> when <c>null</c>).</summary>
    public SchLibReader(AltiumReaderOptions? options)
    {
        _options = options ?? AltiumReaderOptions.Default;
    }


    /// <summary>
    /// Reads a SchLib file from the specified path.
    /// </summary>
    /// <param name="path">Path to the .SchLib file.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The parsed schematic library.</returns>
    /// <exception cref="AltiumCorruptFileException">Thrown when the file cannot be parsed.</exception>
    /// <remarks>This method is not thread-safe. Create a new reader instance per thread.</remarks>
    public async ValueTask<SchLibrary> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var accessor = await CompoundFileAccessor.OpenAsync(path, writable: false, cancellationToken).ConfigureAwait(false);
            return Read(accessor, cancellationToken);
        }
        catch (Exception ex) when (ex is not AltiumFileException and not OperationCanceledException
            and not OutOfMemoryException and not FileNotFoundException and not UnauthorizedAccessException
            and not DirectoryNotFoundException)
        {
            throw new AltiumCorruptFileException($"Failed to read SchLib file: {ex.Message}", filePath: path, innerException: ex);
        }
    }

    /// <summary>
    /// Reads a SchLib file from a stream.
    /// </summary>
    /// <param name="stream">A readable stream containing compound file data. The stream is not closed.</param>
    /// <returns>The parsed schematic library.</returns>
    /// <exception cref="AltiumCorruptFileException">Thrown when the stream cannot be parsed.</exception>
    /// <remarks>This method is not thread-safe. Create a new reader instance per thread.</remarks>
    public SchLibrary Read(Stream stream) => Read(stream, CancellationToken.None);

    /// <summary>
    /// Reads a SchLib file from a stream, checking <paramref name="cancellationToken"/> between
    /// streams and records.
    /// </summary>
    /// <param name="stream">A readable stream containing compound file data. The stream is not closed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="AltiumCorruptFileException">Thrown when the stream cannot be parsed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <remarks>This method is not thread-safe. Create a new reader instance per thread.</remarks>
    public SchLibrary Read(Stream stream, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var accessor = CompoundFileAccessor.Open(stream, leaveOpen: true);
            return Read(accessor, cancellationToken);
        }
        catch (Exception ex) when (ex is not AltiumFileException and not OutOfMemoryException and not OperationCanceledException)
        {
            throw new AltiumCorruptFileException($"Failed to read SchLib file: {ex.Message}", innerException: ex);
        }
    }

    private SchLibrary Read(CompoundFileAccessor accessor, CancellationToken cancellationToken = default)
    {
        _diagnostics = new List<AltiumDiagnostic>();

        var library = new SchLibrary();

        // Read section keys mapping
        cancellationToken.ThrowIfCancellationRequested();
        ReadSectionKeys(accessor, library);

        // Read file header to get component list
        cancellationToken.ThrowIfCancellationRequested();
        var componentNames = ReadFileHeader(accessor, library);

        // Read each component
        foreach (var componentName in componentNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sectionKey = GetSectionKeyFromRefName(componentName);
            var component = ReadComponent(accessor, sectionKey, cancellationToken);
            if (component != null)
            {
                component.Fonts = library.Fonts;
                if (library.IsOlderFormat)
                    HoldAsCurrentFormat(component);
                library.Add(component);
            }
        }

        ReadAliases(accessor, library);
        if (library.IsOlderFormat)
            HoldHeaderAsCurrentFormat(library);

        // Read embedded image data from Storage stream
        ReadStorageImageData(accessor, library);

        library.Diagnostics = _diagnostics;
        return library;
    }

    private void ReadStorageImageData(CompoundFileAccessor accessor, SchLibrary library)
    {
        var stream = accessor.TryGetStream("Storage");
        if (stream == null)
            return;

        var data = stream.GetData();
        if (data.Length == 0)
            return;

        var imageDataList = ParseStorageImageData(data, _diagnostics, budget: new PayloadBudget(_options, _diagnostics));
        if (imageDataList == null || imageDataList.Count == 0)
            return;

        // Match embedded image data to SchImage objects across all components in order
        var embeddedImages = new List<SchImage>();
        foreach (var component in library.Components)
        {
            foreach (var image in component.Images)
            {
                if (image is SchImage img && img.EmbedImage)
                    embeddedImages.Add(img);
            }
        }

        for (var i = 0; i < Math.Min(imageDataList.Count, embeddedImages.Count); i++)
        {
            embeddedImages[i].ImageData = imageDataList[i];
        }
    }

    private void ReadSectionKeys(CompoundFileAccessor accessor, SchLibrary library)
    {
        _sectionKeys.Clear();

        var stream = accessor.TryGetStream("SectionKeys");
        if (stream == null)
            return;

        var data = stream.GetData();
        if (data.Length == 0)
            return;

        using var ms = new MemoryStream(data);
        using var reader = new BinaryFormatReader(ms, leaveOpen: true);

        try
        {
            var parameters = ReadParameterBlock(reader);

            if (parameters.TryGetValue("KEYCOUNT", out var keyCountStr) &&
                int.TryParse(keyCountStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var keyCount))
            {
                for (var i = 0; i < keyCount; i++)
                {
                    if (parameters.TryGetValue($"LIBREF{i}", out var libRef) &&
                        parameters.TryGetValue($"SECTIONKEY{i}", out var sectionKey))
                    {
                        _sectionKeys[libRef] = sectionKey;
                    }
                }
            }
        }
        catch (EndOfStreamException)
        {
            // Section keys may be empty or malformed, continue without them
            _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning, "Unexpected end of stream while reading section keys", "SectionKeys"));
        }

        // Preserve section keys for round-trip fidelity
        if (_sectionKeys.Count > 0)
            library.SectionKeys = new Dictionary<string, string>(_sectionKeys, StringComparer.OrdinalIgnoreCase);
    }

    private List<string> ReadFileHeader(CompoundFileAccessor accessor, SchLibrary library)
    {
        var componentNames = new List<string>();

        var stream = accessor.TryGetStream("FileHeader");
        if (stream == null)
            return componentNames;

        var data = stream.GetData();
        using var ms = new MemoryStream(data);
        using var reader = new BinaryFormatReader(ms, leaveOpen: true);

        // Capture the full header parameter list (font table, UniqueID, SheetStyle, etc.) in order
        // so the writer can reproduce it instead of emitting only HEADER + Weight.
        var parameters = ReadParameterBlock(reader, out var rawHeader);
        library.HeaderParameters = ParseParametersOrdered(rawHeader);
        library.Fonts = ParseFontTable(parameters);
        // Earlier Altium Designer versions wrote every key in upper case (WEIGHT, MINORVERSION=2...); the current
        // format writes them in mixed case (Weight).
        library.IsOlderFormat = library.HeaderParameters.Exists(kvp => kvp.Key == "WEIGHT");
        // Most libraries in the older format have no UniqueID: Altium Designer gives such a library a fresh one when it
        // opens it. A current-format library without one has none.
        library.UniqueId = parameters.TryGetValue("UNIQUEID", out var libraryUniqueId) ? libraryUniqueId
            : library.IsOlderFormat ? AltiumUniqueId.New() : string.Empty;

        // Check if there's more data after parameters (binary component list)
        if (reader.HasMore)
        {
            var count = reader.ReadUInt32();
            for (var i = 0; i < count; i++)
            {
                var name = reader.ReadStringBlock();
                if (!string.IsNullOrEmpty(name))
                    componentNames.Add(name);
            }
        }
        else
        {
            // Read from parameters
            if (parameters.TryGetValue("COMPCOUNT", out var countStr) &&
                int.TryParse(countStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
            {
                for (var i = 0; i < count; i++)
                {
                    if (parameters.TryGetValue($"LIBREF{i}", out var name))
                        componentNames.Add(name);
                }
            }
        }

        return componentNames;
    }

    /// <summary>
    /// Reads the library's component aliases: root storages named after an alias, each holding a <c>Redirection</c>
    /// stream whose <c>SectionName</c> names the component the alias stands for. They are kept in the order the header
    /// lists them (<c>AliasCount{i}</c>, <c>Comp{i}Alias{j}</c> after component <c>i</c>), then any it does not list.
    /// </summary>
    private void ReadAliases(CompoundFileAccessor accessor, SchLibrary library)
    {
        var found = new Dictionary<string, (CompoundStorage Storage, List<KeyValuePair<string, string>> Parameters, string SectionName)>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var storage in accessor.RootStorage.EnumerateStorages())
        {
            if (!storage.TryGetStream("Redirection", out var stream))
                continue;
            using var ms = new MemoryStream(stream.GetData());
            using var reader = new BinaryFormatReader(ms, leaveOpen: true);
            try
            {
                var parameters = ReadParameterBlock(reader, out var raw);
                found[storage.Name] = (storage, ParseParametersOrdered(raw),
                    parameters.TryGetValue("SECTIONNAME", out var sectionName) ? sectionName : string.Empty);
            }
            catch (EndOfStreamException)
            {
                _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning,
                    "Unexpected end of stream while reading a component alias", storage.Name + "/Redirection"));
            }
        }

        if (found.Count == 0)
            return;

        var header = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in library.HeaderParameters ?? new List<KeyValuePair<string, string>>())
            header.TryAdd(kvp.Key, kvp.Value);
        var aliases = new List<SchLibAlias>();
        void Take(string name, string componentName)
        {
            // Like a component's storage, an alias's storage read from the older format (class id 0) gets a class id of
            // its own, as Altium Designer gives it when it opens the library.
            if (found.Remove(name, out var alias))
                aliases.Add(new SchLibAlias(alias.Storage.Name, componentName, alias.Parameters,
                    library.IsOlderFormat && alias.Storage.Clsid == Guid.Empty ? Guid.NewGuid() : alias.Storage.Clsid));
        }

        for (var i = 0; header.TryGetValue($"LIBREF{i}", out var componentName); i++)
        {
            if (!header.TryGetValue($"ALIASCOUNT{i}", out var countText)
                || !int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
                continue;
            for (var j = 0; j < count; j++)
            {
                if (header.TryGetValue($"COMP{i}ALIAS{j}", out var name))
                    Take(name, componentName);
            }
        }

        foreach (var name in found.Keys.ToList())
            Take(name, found[name].SectionName);

        library.Aliases = aliases;
    }

    /// <summary>
    /// Holds the header of a library read from the older format as Altium Designer holds it once it has opened the
    /// library: the header it writes when it saves the library, in the current format. A library without fonts gets
    /// the default font that header gives it.
    /// </summary>
    private static void HoldHeaderAsCurrentFormat(SchLibrary library)
    {
        library.HeaderParameters = SchLibWriter.ConvertedFileHeader(library);
        if (library.Fonts.Count > 0)
            return;

        var header = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in library.HeaderParameters)
            header.TryAdd(kvp.Key, kvp.Value);
        library.Fonts = ParseFontTable(header);
        foreach (var component in library.Components.Cast<SchComponent>())
            component.Fonts = library.Fonts;
    }

    /// <summary>
    /// Holds a component read from the older format as Altium Designer holds one once it has opened the library, so
    /// that saving it writes what Altium Designer writes when it saves the library. Its storage, and each of its
    /// records but the pins, gets an identity when it has none (a fresh class id, a fresh UniqueID). The children of
    /// the part that was shown when the library was saved (<see cref="SchComponent.CurrentPartId"/>, in the
    /// component's display mode) are drawn last, each keeping its own parameters (a pin's HiddenNetName...) right
    /// after it, before the designator and comment. IndexInSheet then numbers the children in that order (-1 for the
    /// designator and comment; a pin's parameters have none, and a pin, whose record does not hold it, keeps its own),
    /// and a pin's parameters name their pin's new record.
    /// </summary>
    private static void HoldAsCurrentFormat(SchComponent component)
    {
        if (component.StorageClsid == Guid.Empty)
            component.StorageClsid = Guid.NewGuid();

        // Each child with the parameters it owns: a parameter's OwnerIndex is its owner's record index (the
        // component's record is 0, so child i is record i + 1).
        var children = component.OrderedChildren;
        var units = new List<List<object>>();
        var unitAtRecord = new Dictionary<int, List<object>>();
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is SchParameter { OwnerIndex: > 0 } owned
                && unitAtRecord.TryGetValue(owned.OwnerIndex, out var ownerUnit))
            {
                ownerUnit.Add(owned);
                continue;
            }

            var unit = new List<object> { children[i] };
            units.Add(unit);
            unitAtRecord[i + 1] = unit;
        }

        static bool IsDesignatorOrComment(object child) =>
            child is SchParameter { OwnerIndex: <= 0 } p
            && (string.Equals(p.Name, "Designator", StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.Name, "Comment", StringComparison.OrdinalIgnoreCase));
        bool IsShown(object child) =>
            component.CurrentPartId >= 1
            && child is ISchComponentChild c
            && c.OwnerPartId == component.CurrentPartId && c.OwnerPartDisplayMode == component.DisplayMode;

        var ordered = units.Where(u => !IsDesignatorOrComment(u[0]) && !IsShown(u[0]))
            .Concat(units.Where(u => !IsDesignatorOrComment(u[0]) && IsShown(u[0])))
            .Concat(units.Where(u => IsDesignatorOrComment(u[0])))
            .ToList();
        var order = ordered.SelectMany(u => u).ToList();
        component.ReorderChildren(order);

        var record = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < order.Count; i++)
            record[order[i]] = i + 1;
        var position = 0;
        foreach (var unit in ordered)
        {
            var head = unit[0];
            if (IsDesignatorOrComment(head))
            {
                ((SchParameter)head).IndexInSheet = -1;
            }
            else
            {
                if (head is ISchComponentChild child and not SchPin)
                    child.IndexInSheet = position;
                position++;
            }

            foreach (var owned in unit.Skip(1).Cast<SchParameter>())
            {
                owned.IndexInSheet = 0;
                owned.OwnerIndex = record[head];
            }
        }

        foreach (var child in order)
        {
            if (child is ISchComponentChild { UniqueId: null or "" } identified and not SchPin)
                identified.UniqueId = AltiumUniqueId.New();
        }
    }

    private string GetSectionKeyFromRefName(string refName)
    {
        if (_sectionKeys.TryGetValue(refName, out var sectionKey))
            return sectionKey;

        // Fallback: mangle name to fit compound storage limitations
        var maxLength = Math.Min(refName.Length, 31);
        return refName.Substring(0, maxLength).Replace('/', '_');
    }

    private SchComponent? ReadComponent(CompoundFileAccessor accessor, string sectionKey, CancellationToken cancellationToken = default)
    {
        var storage = accessor.TryGetStorage(sectionKey);
        if (storage == null)
            return null;

        var component = new SchComponent(Loaded.FromFile) { StorageClsid = storage.Clsid };

        // Read data stream containing primitives
        if (!storage.TryGetStream("Data", out var dataStream))
            return null;

        var data = dataStream.GetData();

        // Read auxiliary streams for pin data
        byte[]? pinFracRawData = null;
        byte[]? pinSymLineWidthRawData = null;
        byte[]? pinFunctionRawData = null;
        if (storage.TryGetStream("PinFrac", out var pinFracStream))
            pinFracRawData = pinFracStream.GetData();
        if (storage.TryGetStream("PinSymbolLineWidth", out var pinSymLineWidthStream))
            pinSymLineWidthRawData = pinSymLineWidthStream.GetData();
        if (storage.TryGetStream("PinFunctionData", out var pinFunctionStream))
            pinFunctionRawData = pinFunctionStream.GetData();

        // Parse PinFrac data to get fractional coordinate values for binary pin records
        var pinFracData = ParsePinFracData(pinFracRawData);

        using var ms = new MemoryStream(data);
        using var reader = new BinaryFormatReader(ms, leaveOpen: true);

        var isFirstRecord = true;
        var pinIndex = 0;
        SchImplementation? currentImplementation = null;

        while (reader.HasMore)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parameters = ReadRecordParameters(reader, out var orderedParams, out _);
            if (parameters == null)
            {
                _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning,
                    "Skipped a malformed or truncated record while reading component primitives.", sectionKey));
                continue;
            }
            if (parameters.Count == 0)
                continue;

            if (!parameters.TryGetValue("RECORD", out var recordTypeStr) ||
                !int.TryParse(recordTypeStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var recordType))
                continue;

            if (isFirstRecord)
            {
                // First record should be the component definition
                if (recordType == (int)SchRecordType.Component)
                {
                    ApplyComponentParameters(component, parameters);
                }
                isFirstRecord = false;
            }
            else
            {
                // Apply PinFrac data to binary pin records
                if (recordType == (int)SchRecordType.Pin && pinFracData != null)
                {
                    if (pinFracData.TryGetValue(pinIndex, out var frac))
                    {
                        // Only set frac values if they're non-zero (binary records don't include frac)
                        if (frac.x != 0)
                            parameters["LOCATION.X_FRAC"] = frac.x.ToString(CultureInfo.InvariantCulture);
                        if (frac.y != 0)
                            parameters["LOCATION.Y_FRAC"] = frac.y.ToString(CultureInfo.InvariantCulture);
                        if (frac.length != 0)
                            parameters["PINLENGTH_FRAC"] = frac.length.ToString(CultureInfo.InvariantCulture);
                    }
                    pinIndex++;
                }

                // Subsequent records are primitives
                var primitive = CreatePrimitive((SchRecordType)recordType, parameters);
                if (primitive is SchImplementation impl)
                {
                    currentImplementation = impl;
                    component.AddImplementation(impl);
                }
                else if (primitive is SchMapDefiner mapDefiner)
                {
                    currentImplementation?.AddMapDefiner(mapDefiner);
                }
                else if (primitive != null && primitive is not string)
                {
                    // Skip string markers (ImplementationList, MapDefinerList, ImplementationParameters)
                    AddPrimitiveToComponent(component, primitive);
                }
                else if (primitive == null)
                {
                    // Record type is not modelled for SchLib (e.g. Note/Hyperlink/Harness): preserve it
                    // as an opaque record at its original position so it still round-trips, and note it.
                    var opaque = new SchOpaqueRecord(parameters) { OrderedParameters = orderedParams };
                    component.AddLoaded(opaque);
                    _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning,
                        $"Unsupported SchLib record type {recordType} preserved as an opaque record.", sectionKey));
                }
            }
        }

        // Extract Designator and Comment from child SchParameter records.
        // In Altium, these are stored as RECORD=41 child parameters with NAME=Designator/Comment.
        foreach (var param in component.Parameters)
        {
            if (string.Equals(param.Name, "Designator", StringComparison.OrdinalIgnoreCase))
                component.DesignatorPrefix = param.Value;
            else if (string.Equals(param.Name, "Comment", StringComparison.OrdinalIgnoreCase))
                component.Comment = param.Value;
        }

        // Parse PinSymbolLineWidth auxiliary stream to set per-pin SymbolLineWidth values.
        if (pinSymLineWidthRawData is { Length: > 0 })
            ApplyPinSymbolLineWidths(component, pinSymLineWidthRawData);
        if (pinFunctionRawData is { Length: > 0 })
            ApplyPinFunctions(component, pinFunctionRawData);

        return component;
    }

    /// <summary>
    /// Reads a single record from the data stream and returns it as a parameter dictionary.
    /// Handles both parameter-based (ASCII) records and binary pin records.
    /// </summary>
    internal static Dictionary<string, string>? ReadRecordParameters(BinaryFormatReader reader)
        => ReadRecordParameters(reader, out _, out _);

    /// <summary>
    /// Reads a record's parameters, additionally reporting the parameters as an ordered key/value
    /// list (for byte-faithful verbatim round-trip of text records) and whether the record was a
    /// binary pin record (which is decoded into the model and re-encoded by the writer, not replayed).
    /// </summary>
    internal static Dictionary<string, string>? ReadRecordParameters(BinaryFormatReader reader,
        out List<KeyValuePair<string, string>>? ordered, out bool isBinaryRecord)
    {
        ordered = null;
        isBinaryRecord = false;

        if (!reader.HasMore)
            return null;

        try
        {
            var sizeHeader = reader.ReadInt32();
            var flags = (byte)((sizeHeader >> 24) & 0xFF);
            var dataSize = sizeHeader & 0x00FFFFFF;

            if (dataSize <= 0 || dataSize > 1_000_000)
            {
                // Skip the declared payload when it lies within the stream so the record loop stays
                // aligned (returning after only the 4-byte header would mis-frame every later record);
                // a wild size beyond the remaining data is genuinely unrecoverable.
                if (dataSize > 0 && dataSize <= reader.Length - reader.Position)
                    reader.Skip(dataSize);
                return null;
            }

            if (flags == 0x01)
            {
                // Binary pin record — decoded into the typed model and re-encoded byte-exactly by
                // WritePinRecord (every field, incl. conglomerate flags and the part-and-sequence
                // field, is modeled), so no verbatim payload capture is needed.
                isBinaryRecord = true;
                return ReadBinaryPinRecord(reader, dataSize);
            }
            else
            {
                // Parameter-based (ASCII) record
                var dict = ReadParameterRecord(reader, dataSize, out var rawString);
                if (rawString != null)
                    ordered = ParseParametersOrdered(rawString);
                return dict;
            }
        }
        catch (EndOfStreamException)
        {
            return null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a binary pin record and converts it to a parameter dictionary
    /// matching the SchPinDto expected keys.
    /// </summary>
    private static Dictionary<string, string>? ReadBinaryPinRecord(BinaryFormatReader reader, int dataSize)
    {
        var startPos = reader.Position;

        var recordType = reader.ReadInt32(); // Should be 2 for pins
        if (recordType != 2)
        {
            // Not a pin, skip remaining data
            var remaining = dataSize - 4;
            if (remaining > 0) reader.Skip(remaining);
            return null;
        }

        var unknown1 = reader.ReadByte();
        var ownerPartId = reader.ReadInt16();
        var ownerPartDisplayMode = reader.ReadByte();
        var symbolInnerEdge = reader.ReadByte();
        var symbolOuterEdge = reader.ReadByte();
        var symbolInside = reader.ReadByte();
        var symbolOutside = reader.ReadByte();
        var description = reader.ReadPascalShortString();
        var formalType = reader.ReadByte();
        var electrical = reader.ReadByte();
        var pinConglomerate = reader.ReadByte();
        var pinLength = reader.ReadInt16();
        var locationX = reader.ReadInt16();
        var locationY = reader.ReadInt16();
        var color = reader.ReadInt32();
        var name = reader.ReadPascalShortString();
        var designator = reader.ReadPascalShortString();
        var swapIdGroup = reader.ReadPascalShortString();
        var partAndSequence = reader.ReadPascalShortString();
        var defaultValue = reader.ReadPascalShortString();

        // The part-and-sequence field is "{Part}|&|{Sequence}" when present, or an empty string when
        // the pin has no swap-id field. Decode all three (part, sequence, presence) so the writer can
        // reproduce the exact bytes without replaying the captured string.
        var hasSwapIdField = partAndSequence.Length > 0;
        var swapSepIndex = partAndSequence.IndexOf("|&|", StringComparison.Ordinal);
        var swapIdPart = swapSepIndex >= 0 ? partAndSequence[..swapSepIndex] : partAndSequence;
        var swapIdSequence = swapSepIndex >= 0 ? partAndSequence[(swapSepIndex + 3)..] : string.Empty;

        // Consume any remaining bytes in the block
        var consumed = (int)(reader.Position - startPos);
        if (consumed < dataSize)
            reader.Skip(dataSize - consumed);

        // Store values in DXP units (same as parameter-based records).
        // The DXP-to-raw conversion happens later in the Create* methods.
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["RECORD"] = "2",
            ["OWNERPARTID"] = ownerPartId.ToString(CultureInfo.InvariantCulture),
            ["OWNERPARTDISPLAYMODE"] = ownerPartDisplayMode.ToString(CultureInfo.InvariantCulture),
            ["SYMBOL_INNEREDGE"] = symbolInnerEdge.ToString(CultureInfo.InvariantCulture),
            ["SYMBOL_OUTEREDGE"] = symbolOuterEdge.ToString(CultureInfo.InvariantCulture),
            ["SYMBOL_INSIDE"] = symbolInside.ToString(CultureInfo.InvariantCulture),
            ["SYMBOL_OUTSIDE"] = symbolOutside.ToString(CultureInfo.InvariantCulture),
            ["DESCRIPTION"] = description,
            ["FORMALTYPE"] = formalType.ToString(CultureInfo.InvariantCulture),
            ["ELECTRICAL"] = electrical.ToString(CultureInfo.InvariantCulture),
            ["PINCONGLOMERATE"] = pinConglomerate.ToString(CultureInfo.InvariantCulture),
            ["PINLENGTH"] = pinLength.ToString(CultureInfo.InvariantCulture),
            ["LOCATION.X"] = locationX.ToString(CultureInfo.InvariantCulture),
            ["LOCATION.Y"] = locationY.ToString(CultureInfo.InvariantCulture),
            ["COLOR"] = color.ToString(CultureInfo.InvariantCulture),
            ["NAME"] = name,
            ["DESIGNATOR"] = designator,
            ["SWAPIDGROUP"] = swapIdGroup,
            ["DEFAULTVALUE"] = defaultValue
        };

        if (!string.IsNullOrEmpty(swapIdPart))
            parameters["SWAPIDPART"] = swapIdPart;
        if (!string.IsNullOrEmpty(swapIdSequence))
            parameters["__SWAPIDSEQUENCE"] = swapIdSequence;
        // Mark whether the |&| block was present (distinguishes "" from "|&|" on an empty pin).
        parameters["__HASSWAPIDFIELD"] = hasSwapIdField ? "1" : "0";

        return parameters;
    }

    /// <summary>
    /// Reads a parameter-based (ASCII) record from the data stream.
    /// Records are C-strings (null-terminated, no length prefix).
    /// </summary>
    private static Dictionary<string, string>? ReadParameterRecord(BinaryFormatReader reader, int dataSize)
        => ReadParameterRecord(reader, dataSize, out _);

    private static Dictionary<string, string>? ReadParameterRecord(BinaryFormatReader reader, int dataSize, out string? rawString)
    {
        rawString = null;
        if (dataSize <= 0)
            return null;

        // C-string (null-terminated) record. Decode directly from the read buffer with no
        // intermediate copy: the common small case stays on the stack, larger blocks use a pool.
        string paramString;
        if (dataSize <= 512)
        {
            Span<byte> stackBuffer = stackalloc byte[dataSize];
            reader.ReadExact(stackBuffer);
            var nullIndex = stackBuffer.IndexOf((byte)0);
            var length = nullIndex >= 0 ? nullIndex : dataSize;
            if (length == 0)
                return null;
            paramString = AltiumEncoding.Windows1252.GetString(stackBuffer[..length]);
        }
        else
        {
            var rented = ArrayPool<byte>.Shared.Rent(dataSize);
            try
            {
                var span = rented.AsSpan(0, dataSize);
                reader.ReadExact(span);
                var nullIndex = span.IndexOf((byte)0);
                var length = nullIndex >= 0 ? nullIndex : dataSize;
                if (length == 0)
                    return null;
                paramString = AltiumEncoding.Windows1252.GetString(span[..length]);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        rawString = paramString;
        return ParseParameters(paramString);
    }

    private static Dictionary<string, string> ReadParameterBlock(BinaryFormatReader reader)
        => ReadParameterBlock(reader, out _);

    /// <summary>
    /// Parses the FontID table (FONTIDCOUNT, FONTNAMEi, SIZEi, BOLDi, ITALICi, UNDERLINEi) from a
    /// schematic FileHeader parameter block into a list of font definitions for rendering.
    /// </summary>
    internal static List<OriginalCircuit.Altium.Models.Sch.SchFontDefinition> ParseFontTable(
        Dictionary<string, string> parameters)
    {
        var fonts = new List<OriginalCircuit.Altium.Models.Sch.SchFontDefinition>();
        if (!parameters.TryGetValue("FONTIDCOUNT", out var countStr) ||
            !int.TryParse(countStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
            return fonts;

        // Guard against a corrupt/hostile FONTIDCOUNT driving an unbounded allocation loop; real
        // font tables hold a handful of entries, far below this bound.
        const int maxFonts = 1000;
        if (count > maxFonts) count = maxFonts;

        for (var i = 1; i <= count; i++)
        {
            var name = parameters.TryGetValue($"FONTNAME{i}", out var n) && !string.IsNullOrWhiteSpace(n)
                ? n
                : "Times New Roman";

            double size = 10;
            if (parameters.TryGetValue($"SIZE{i}", out var s) &&
                double.TryParse(s, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var sv) && sv > 0)
                size = sv;

            fonts.Add(new OriginalCircuit.Altium.Models.Sch.SchFontDefinition(
                i, name, size,
                ParamIsTrue(parameters, $"BOLD{i}"),
                ParamIsTrue(parameters, $"ITALIC{i}"),
                ParamIsTrue(parameters, $"UNDERLINE{i}")));
        }
        return fonts;
    }

    private static bool ParamIsTrue(Dictionary<string, string> p, string key)
        => p.TryGetValue(key, out var v) && v.Length > 0 && (v[0] is 'T' or 't' or '1');

    private static Dictionary<string, string> ReadParameterBlock(BinaryFormatReader reader, out string rawString)
    {
        rawString = string.Empty;
        var size = reader.ReadInt32();
        var sanitizedSize = size & 0x00FFFFFF;

        if (sanitizedSize <= 0)
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // SchLib parameter blocks (FileHeader, SectionKeys) are C-strings
        // (null-terminated, no length prefix) — same as PCB format.
        byte[] buffer;
        if (sanitizedSize <= 512)
        {
            Span<byte> stackBuffer = stackalloc byte[sanitizedSize];
            reader.ReadExact(stackBuffer);
            buffer = stackBuffer.ToArray();
        }
        else
        {
            buffer = new byte[sanitizedSize];
            reader.ReadExact(buffer);
        }

        // Find the null terminator (if present) and decode the string
        var nullIndex = Array.IndexOf(buffer, (byte)0);
        var length = nullIndex >= 0 ? nullIndex : sanitizedSize;
        var paramString = AltiumEncoding.Windows1252.GetString(buffer, 0, length);

        rawString = paramString;
        return ParseParameters(paramString);
    }

    /// <summary>
    /// Parses a pipe-delimited parameter string into an ordered list, preserving key order and
    /// duplicate keys.
    /// </summary>
    internal static List<KeyValuePair<string, string>> ParseParametersOrdered(string paramString)
    {
        var result = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrEmpty(paramString))
            return result;

        var span = paramString.AsSpan();
        var start = 0;
        while (start < span.Length)
        {
            if (span[start] == '|')
                start++;
            if (start >= span.Length)
                break;
            var equalsIndex = span.Slice(start).IndexOf('=');
            if (equalsIndex < 0)
                break;
            var key = span.Slice(start, equalsIndex).ToString();
            start += equalsIndex + 1;
            var pipeIndex = span.Slice(start).IndexOf('|');
            string value;
            if (pipeIndex < 0)
            {
                value = span.Slice(start).ToString();
                start = span.Length;
            }
            else
            {
                value = span.Slice(start, pipeIndex).ToString();
                start += pipeIndex;
            }
            result.Add(new KeyValuePair<string, string>(key, value));
        }
        return result;
    }

    internal static Dictionary<string, string> ParseParameters(string paramString)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrEmpty(paramString))
            return result;

        var span = paramString.AsSpan();
        var start = 0;

        while (start < span.Length)
        {
            if (span[start] == '|')
                start++;

            if (start >= span.Length)
                break;

            var equalsIndex = span.Slice(start).IndexOf('=');
            if (equalsIndex < 0)
                break;

            var key = span.Slice(start, equalsIndex).ToString();
            start += equalsIndex + 1;

            var pipeIndex = span.Slice(start).IndexOf('|');
            string value;
            if (pipeIndex < 0)
            {
                value = span.Slice(start).ToString();
                start = span.Length;
            }
            else
            {
                value = span.Slice(start, pipeIndex).ToString();
                start += pipeIndex;
            }

            result[key] = value;
        }

        return result;
    }

    /// <summary>
    /// A text value as Altium stored it: a value that is not plain ASCII is stored as UTF-8 under a <c>%UTF8%</c> key
    /// (followed by its ANSI form under the plain key), and is decoded from it here.
    /// </summary>
    internal static string? DecodeText(Dictionary<string, string> parameters, string key, string? value) =>
        value != null && parameters.ContainsKey("%UTF8%" + key) ? AltiumEncoding.DecodeUtf8ParameterValue(value) : value;

    private static void ApplyComponentParameters(SchComponent component, Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchComponentDto.FromParameters(paramCollection);

        component.Name = dto.LibReference ?? dto.DesignItemId ?? string.Empty;
        component.Description = DecodeText(parameters, "ComponentDescription", dto.ComponentDescription);
        component.DesignatorPrefix = dto.DesignatorPrefix;
        // PARTCOUNT in binary includes part 0 (common part); user-facing count is PARTCOUNT - 1
        component.PartCount = Math.Max(0, dto.PartCount - 1);
        component.UniqueId = dto.UniqueId;
        component.Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac));
        component.Orientation = dto.Orientation;
        component.CurrentPartId = dto.CurrentPartId;
        component.DisplayModeCount = dto.DisplayModeCount;
        component.DisplayMode = dto.DisplayMode;
        component.ShowHiddenPins = dto.ShowHiddenPins;
        component.ShowHiddenFields = dto.ShowHiddenFields;
        component.LibraryPath = dto.LibraryPath;
        component.SourceLibraryName = dto.SourceLibraryName;
        component.LibReference = dto.LibReference;
        component.DesignItemId = dto.DesignItemId;
        component.ComponentKind = dto.ComponentKind;
        component.ComponentKindVersion2 = ReadComponentKindVersion2(parameters);
        component.OverrideColors = dto.OverrideColors;
        component.Color = dto.Color;
        component.AreaColor = dto.AreaColor;
        component.DesignatorLocked = dto.DesignatorLocked;
        component.PartIdLocked = dto.PartIdLocked;
        component.SymbolReference = dto.SymbolReference;
        component.SheetPartFileName = dto.SheetPartFileName;
        component.TargetFileName = dto.TargetFileName;
        component.AliasList = dto.AliasList;
        component.AllPinCount = dto.AllPinCount;
        component.GraphicallyLocked = dto.GraphicallyLocked;
        component.PinsMoveable = dto.PinsMoveable;
        component.PinColor = dto.PinColor;
        component.DatabaseLibraryName = dto.DatabaseLibraryName;
        component.DatabaseTableName = dto.DatabaseTableName;
        component.LibraryIdentifier = dto.LibraryIdentifier;
        component.VaultGuid = dto.VaultGuid;
        component.ItemGuid = dto.ItemGuid;
        component.RevisionGuid = dto.RevisionGuid;
        component.Disabled = dto.Disabled;
        component.Dimmed = dto.Dimmed;
        component.ConfigurationParameters = dto.ConfigurationParameters;
        component.ConfiguratorName = dto.ConfiguratorName;
        component.NotUsedBTableName = dto.NotUsedBTableName;
        component.OwnerPartId = dto.OwnerPartId;
        component.DisplayFieldNames = dto.DisplayFieldNames;
        component.IsMirrored = dto.IsMirrored;
        component.IsUnmanaged = dto.IsUnmanaged;
        component.IsUserConfigurable = dto.IsUserConfigurable;
        component.LibIdentifierKind = dto.LibIdentifierKind;
        component.OwnerPartDisplayMode = dto.OwnerPartDisplayMode;
        component.RevisionDetails = dto.RevisionDetails;
        component.RevisionHrid = dto.RevisionHrid;
        component.RevisionState = dto.RevisionState;
        component.RevisionStatus = dto.RevisionStatus;
        component.SymbolItemGuid = dto.SymbolItemGuid;
        component.SymbolItemsGuid = dto.SymbolItemsGuid;
        component.SymbolRevisionGuid = dto.SymbolRevisionGuid;
        component.SymbolVaultGuid = dto.SymbolVaultGuid;
        component.UseDbTableName = dto.UseDbTableName;
        component.UseLibraryName = dto.UseLibraryName;
        component.VariantOption = dto.VariantOption;
        component.VaultHrid = dto.VaultHrid;
        component.GenericComponentTemplateGuid = dto.GenericComponentTemplateGuid;
    }

    /// <summary>
    /// Parses the PinSymbolLineWidth auxiliary stream and applies SYMBOL_LINEWIDTH
    /// values to the corresponding pins in the component.
    /// Format: header block + per-pin compressed storage entries.
    /// Each entry: int32 size header (low 24 bits = size, high byte = flags),
    ///   0xD0 tag, Pascal string (pin index), int32 compressed size, zlib data.
    /// </summary>
    /// <summary>
    /// Parses the PinFrac auxiliary stream data to extract fractional coordinate values.
    /// Returns a dictionary keyed by pin index with (x, y, length) fractional values.
    /// </summary>
    // The most a per-pin record (fractional coordinates, symbol line widths) may inflate to.
    private const int MaxPinRecordBytes = 1024 * 1024;

    private Dictionary<int, (int x, int y, int length)>? ParsePinFracData(byte[]? rawData)
    {
        if (rawData == null || rawData.Length == 0)
            return null;

        try
        {
            var result = new Dictionary<int, (int x, int y, int length)>();
            using var ms = new MemoryStream(rawData);
            using var reader = new BinaryFormatReader(ms, leaveOpen: true);

            // Skip header block (C-string parameter block with HEADER=PinFrac and WEIGHT=N)
            var headerSize = reader.ReadInt32();
            if (headerSize > 0) reader.Skip(headerSize);

            // Read per-pin compressed storage entries
            while (reader.HasMore)
            {
                var sizeHeader = reader.ReadInt32();
                var blockSize = sizeHeader & 0x00FFFFFF;
                if (blockSize <= 0) break;

                var blockStart = reader.Position;

                // 0xD0 tag
                var tag = reader.ReadByte();
                if (tag != 0xD0) break;

                // Pascal string: pin index
                var nameLen = reader.ReadByte();
                var nameBytes = new byte[nameLen];
                reader.ReadExact(nameBytes);
                var pinIndexStr = AltiumEncoding.Windows1252.GetString(nameBytes);

                // Compressed data block: int32 size + zlib data
                var compressedSize = reader.ReadInt32();
                if (compressedSize <= 0 || compressedSize > 1_000_000)
                {
                    reader.Skip((int)(blockSize - (reader.Position - blockStart)));
                    continue;
                }

                var compressedData = new byte[compressedSize];
                reader.ReadExact(compressedData);

                // Decompress zlib data → 12 bytes: 3 × Int32 (fracX, fracY, fracLength)
                if (compressedData.Length >= 2)
                {
                    try
                    {
                        // Three Int32s; a record that inflates to far more is damaged.
                        var decompressed = Inflater.Inflate(compressedData, MaxPinRecordBytes)
                            ?? throw new InvalidDataException("Pin record inflates past its limit.");

                        if (decompressed.Length >= 12 && int.TryParse(pinIndexStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
                        {
                            var fracX = BitConverter.ToInt32(decompressed, 0);
                            var fracY = BitConverter.ToInt32(decompressed, 4);
                            var fracLength = BitConverter.ToInt32(decompressed, 8);
                            result[idx] = (fracX, fracY, fracLength);
                        }
                    }
                    catch (InvalidDataException)
                    {
                        // Corrupted compressed data; skip this entry
                        _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning, $"Corrupted compressed data at entry {pinIndexStr}", "PinFrac"));
                    }
                }

                // Ensure we advance to end of block
                var consumed = reader.Position - blockStart;
                if (consumed < blockSize)
                    reader.Skip((int)(blockSize - consumed));
            }

            return result.Count > 0 ? result : null;
        }
        catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or IOException
            or FormatException or OverflowException or ArgumentOutOfRangeException)
        {
            // Non-critical: if parsing fails, pins use integer-only coordinates
            _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning, "Failed to parse pin fractional coordinates", "PinFrac"));
            return null;
        }
    }

    private void ApplyPinSymbolLineWidths(SchComponent component, byte[] data) =>
        ReadPinParameterEntries(component, data, "PinSymbolLineWidth", (pin, parameters) =>
        {
            if (parameters.TryGetValue("SYMBOL_LINEWIDTH", out var lwStr) &&
                int.TryParse(lwStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lineWidth))
                pin.SymbolLineWidth = lineWidth;
        });

    /// <summary>
    /// Parses the PinFunctionData auxiliary stream (a pin's "Functions" property) and applies the functions, in
    /// order, to the corresponding pins: <c>PINDEFINEDFUNCTIONSCOUNT=n</c> then <c>PINDEFINEDFUNCTION1..n</c>.
    /// </summary>
    private void ApplyPinFunctions(SchComponent component, byte[] data) =>
        ReadPinParameterEntries(component, data, "PinFunctionData",
            (pin, parameters) => pin.Functions = ReadPinFunctions(parameters));

    /// <summary>
    /// A pin's functions from its parameters: <c>PINDEFINEDFUNCTIONSCOUNT</c>, then <c>PINDEFINEDFUNCTION1..n</c>.
    /// A schematic document stores a function that is not plain ANSI twice, as UTF-8 under a <c>%UTF8%</c> key and
    /// as an ANSI fallback; the UTF-8 form is used.
    /// </summary>
    internal static List<string> ReadPinFunctions(Dictionary<string, string> parameters)
    {
        if (!parameters.TryGetValue("PINDEFINEDFUNCTIONSCOUNT", out var countStr) ||
            !int.TryParse(countStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count <= 0)
            return [];
        var functions = new List<string>(Math.Min(count, 1024));
        for (var i = 1; i <= count; i++)
        {
            var key = "PINDEFINEDFUNCTION" + i.ToString(CultureInfo.InvariantCulture);
            if (parameters.TryGetValue("%UTF8%" + key, out var utf8))
                functions.Add(AltiumEncoding.DecodeUtf8ParameterValue(utf8));
            else if (parameters.TryGetValue(key, out var function))
                functions.Add(function);
            else
                break;
        }
        return functions;
    }

    /// <summary>
    /// Reads a per-pin auxiliary stream (PinSymbolLineWidth, PinFunctionData): a header parameter block, then
    /// one compressed entry per pin, named by the pin's index among the component's pins, holding a UTF-16
    /// parameter block that <paramref name="apply"/> applies to that pin.
    /// </summary>
    private void ReadPinParameterEntries(SchComponent component, byte[] data, string streamName,
        Action<SchPin, Dictionary<string, string>> apply)
    {
        if (data.Length == 0) return;

        try
        {
            using var ms = new MemoryStream(data);
            using var reader = new BinaryFormatReader(ms, leaveOpen: true);

            // Skip header block (C-string parameter block with HEADER and WEIGHT)
            var headerSize = reader.ReadInt32();
            if (headerSize > 0) reader.Skip(headerSize);

            // Read per-pin compressed storage entries
            while (reader.HasMore)
            {
                // Read block size header (same format as SchLib record: low 24 bits = size)
                var sizeHeader = reader.ReadInt32();
                var blockSize = sizeHeader & 0x00FFFFFF;
                if (blockSize <= 0) break;

                var blockStart = reader.Position;

                // 0xD0 tag
                var tag = reader.ReadByte();
                if (tag != 0xD0) break;

                // Pascal string: pin index (1 byte length + chars)
                var nameLen = reader.ReadByte();
                var nameBytes = new byte[nameLen];
                reader.ReadExact(nameBytes);
                var pinIndexStr = AltiumEncoding.Windows1252.GetString(nameBytes);

                // Compressed data block: int32 size + zlib data
                var compressedSize = reader.ReadInt32();
                if (compressedSize <= 0 || compressedSize > 1_000_000)
                {
                    reader.Skip((int)(blockSize - (reader.Position - blockStart)));
                    continue;
                }

                var compressedData = new byte[compressedSize];
                reader.ReadExact(compressedData);

                if (compressedData.Length >= 2)
                {
                    try
                    {
                        // A small parameter block; a record that inflates to far more is damaged.
                        var decompressed = Inflater.Inflate(compressedData, MaxPinRecordBytes)
                            ?? throw new InvalidDataException("Pin record inflates past its limit.");

                        // Parse decompressed data as Unicode parameter block:
                        // int32 innerSize + UTF-16LE string data
                        if (decompressed.Length >= 4)
                        {
                            var innerSize = BitConverter.ToInt32(decompressed, 0);
                            if (innerSize > 0 && decompressed.Length >= 4 + innerSize &&
                                int.TryParse(pinIndexStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) &&
                                idx >= 0 && idx < component.Pins.Count)
                            {
                                var paramString = Encoding.Unicode.GetString(decompressed, 4, innerSize);
                                apply((SchPin)component.Pins[idx], ParseParameters(paramString));
                            }
                        }
                    }
                    catch (InvalidDataException)
                    {
                        // Corrupted compressed data; skip this entry
                        _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning, $"Corrupted compressed data at entry {pinIndexStr}", streamName));
                    }
                }

                // Ensure we advance to end of block
                var consumed = reader.Position - blockStart;
                if (consumed < blockSize)
                    reader.Skip((int)(blockSize - consumed));
            }
        }
        catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or IOException
            or FormatException or OverflowException or ArgumentOutOfRangeException)
        {
            // Non-critical: if parsing fails, the pins keep their defaults
            _diagnostics.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning, $"Failed to parse the {streamName} stream", streamName));
        }
    }

    private static object? CreatePrimitive(SchRecordType recordType, Dictionary<string, string> parameters)
    {
        return recordType switch
        {
            SchRecordType.Pin => CreatePin(parameters),
            SchRecordType.Line => CreateLine(parameters),
            SchRecordType.Rectangle => CreateRectangle(parameters),
            SchRecordType.Label => CreateLabel(parameters),
            SchRecordType.Wire => CreateWire(parameters),
            SchRecordType.Polyline => CreatePolyline(parameters),
            SchRecordType.Polygon => CreatePolygon(parameters),
            SchRecordType.Arc => CreateArc(parameters),
            SchRecordType.Bezier => CreateBezier(parameters),
            SchRecordType.Ellipse => CreateEllipse(parameters),
            SchRecordType.RoundedRectangle => CreateRoundedRectangle(parameters),
            SchRecordType.Pie => CreatePie(parameters),
            SchRecordType.NetLabel => CreateNetLabel(parameters),
            SchRecordType.Junction => CreateJunction(parameters),
            SchRecordType.Designator => CreateParameter(parameters),
            SchRecordType.Parameter => CreateParameter(parameters),
            SchRecordType.TextFrame => CreateTextFrame(parameters),
            SchRecordType.Image => CreateImage(parameters),
            SchRecordType.Symbol => CreateSymbol(parameters),
            SchRecordType.EllipticalArc => CreateEllipticalArc(parameters),
            SchRecordType.PowerObject => CreatePowerObject(parameters),
            SchRecordType.NoErc => CreateNoErc(parameters),
            SchRecordType.BusEntry => CreateBusEntry(parameters),
            SchRecordType.Bus => CreateBus(parameters),
            SchRecordType.Port => CreatePort(parameters),
            SchRecordType.SheetSymbol => CreateSheetSymbol(parameters),
            SchRecordType.SheetEntry => CreateSheetEntry(parameters),
            SchRecordType.Blanket => CreateBlanket(parameters),
            SchRecordType.ParameterSet => CreateParameterSet(parameters),
            SchRecordType.ImplementationList => "ImplementationList", // Container marker
            SchRecordType.Implementation => CreateImplementation(parameters),
            SchRecordType.MapDefinerList => "MapDefinerList", // Container marker
            SchRecordType.MapDefiner => CreateMapDefiner(parameters),
            SchRecordType.ImplementationParameters => "ImplementationParameters", // Empty container
            SchRecordType.Template => CreateTemplate(parameters),
            _ => null // Other primitives not yet implemented
        };
    }

    private static SchTemplate CreateTemplate(Dictionary<string, string> parameters)
    {
        var dto = SchTemplateDto.FromParameters(ToParameterCollection(parameters));
        return new SchTemplate
        {
            FileName = dto.FileName,
            IsNotAccessible = dto.IsNotAccessible,
            OwnerPartId = dto.OwnerPartId,
            OwnerIndex = dto.OwnerIndex,
            IndexInSheet = dto.IndexInSheet,
        };
    }

    /// <summary>
    /// Parses the Storage stream to extract embedded image data.
    /// The Storage stream uses the Altium compressed storage format:
    /// header block (C-string params) + entries (0xD0 tag, name, zlib data).
    /// Returns a list of raw image byte arrays in order.
    /// </summary>
    // One entry per embedded image, in order; null for an image whose data was left out (skipped,
    // past a limit, or damaged), so the images after it still get their own data.
    internal static List<byte[]?>? ParseStorageImageData(byte[] rawData, List<AltiumDiagnostic>? diagnostics = null,
        CancellationToken cancellationToken = default, PayloadBudget? budget = null)
    {
        if (rawData.Length == 0)
            return null;
        budget ??= new PayloadBudget(AltiumReaderOptions.Default, diagnostics);

        try
        {
            var result = new List<byte[]?>();
            using var ms = new MemoryStream(rawData);
            using var reader = new BinaryFormatReader(ms, leaveOpen: true);

            // Skip header block (C-string parameter block with HEADER=Icon storage)
            var headerSize = reader.ReadInt32();
            if (headerSize > 0) reader.Skip(headerSize);

            // Read compressed storage entries
            var entryIndex = 0;
            while (reader.HasMore)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sizeHeader = reader.ReadInt32();
                var blockSize = sizeHeader & 0x00FFFFFF;
                if (blockSize <= 0) break;

                var blockStart = reader.Position;

                // 0xD0 tag
                var tag = reader.ReadByte();
                if (tag != 0xD0) break;

                // Pascal string: entry name/index
                var nameLen = reader.ReadByte();
                var nameBytes = new byte[nameLen];
                reader.ReadExact(nameBytes);

                // Compressed data block: int32 size + zlib data
                var compressedSize = reader.ReadInt32();
                if (compressedSize <= 0 || compressedSize > 100_000_000 || compressedSize > reader.Length - reader.Position)
                {
                    reader.Skip((int)Math.Min(blockSize - (reader.Position - blockStart), reader.Length - reader.Position));
                    result.Add(null);
                    entryIndex++;
                    continue;
                }

                if (!budget.ReadsPayloads)
                {
                    reader.Skip(compressedSize);
                    result.Add(null);
                }
                else
                {
                    var compressedData = new byte[compressedSize];
                    reader.ReadExact(compressedData);

                    // Decompress zlib data → raw image bytes
                    try
                    {
                        result.Add(budget.Inflate(compressedData, $"Embedded image {entryIndex}", "Storage"));
                    }
                    catch (InvalidDataException)
                    {
                        // Corrupted compressed data; skip this entry
                        result.Add(null);
                        diagnostics?.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning, $"Corrupted compressed data at entry {entryIndex}", "Storage"));
                    }
                }

                // Ensure we advance to end of block
                var consumed = reader.Position - blockStart;
                if (consumed < blockSize)
                    reader.Skip((int)(blockSize - consumed));

                entryIndex++;
            }

            return result.Count > 0 ? result : null;
        }
        catch (Exception ex) when (ex is EndOfStreamException or InvalidDataException or IOException
            or FormatException or OverflowException or ArgumentOutOfRangeException)
        {
            diagnostics?.Add(new AltiumDiagnostic(DiagnosticSeverity.Warning, "Failed to parse pin image data", "PinTextData"));
            return null;
        }
    }

    /// <summary>
    /// Converts a Dictionary to a ParameterCollection for DTO deserialization.
    /// </summary>
    internal static ParameterCollection ToParameterCollection(Dictionary<string, string> parameters)
    {
        var sb = new StringBuilder();
        foreach (var kvp in parameters)
        {
            sb.Append('|');
            sb.Append(kvp.Key);
            sb.Append('=');
            sb.Append(kvp.Value);
        }
        return ParameterCollection.Parse(sb.ToString());
    }

    /// <summary>
    /// Reads a component record's optional <c>COMPONENTKINDVERSION2</c> key, or <c>null</c> when absent.
    /// Read here rather than through the DTO because the generator maps a missing int to 0, and
    /// absence must stay distinguishable so the writer can leave the key out.
    /// </summary>
    internal static int? ReadComponentKindVersion2(Dictionary<string, string> parameters) =>
        parameters.TryGetValue("COMPONENTKINDVERSION2", out var value) &&
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kind) ? kind : null;

    private static SchPin CreatePin(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchPinDto.FromParameters(paramCollection);

        var pin = new SchPin(Loaded.FromFile)
        {
            Name = dto.Name,
            Designator = dto.Designator,
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Length = CoordFromDxp(dto.PinLength, dto.PinLengthFrac),
            ElectricalType = (PinElectricalType)dto.Electrical
        };

        // Decode PinConglomerate flags
        var cong = dto.PinConglomerate;
        pin.Orientation = (PinOrientation)(cong & 0x03);
        pin.ShowName = (cong & 0x08) != 0;
        pin.ShowDesignator = (cong & 0x10) != 0;
        pin.Description = dto.Description;
        pin.FormalType = dto.FormalType;
        pin.SymbolInnerEdge = dto.SymbolInnerEdge;
        pin.SymbolOuterEdge = dto.SymbolOuterEdge;
        pin.SymbolInside = dto.SymbolInside;
        pin.SymbolOutside = dto.SymbolOutside;
        pin.SymbolLineWidth = dto.SymbolLineWidth;
        pin.SwapIdPart = dto.SwapIdPart.ToString(CultureInfo.InvariantCulture);
        pin.PinPropagationDelay = (int)dto.PinPropagationDelay;
        pin.DesignatorCustomFontId = dto.DesignatorCustomFontId;
        pin.NameCustomFontId = dto.NameCustomFontId;
        pin.Width = dto.Width;
        pin.Color = dto.Color;
        pin.AreaColor = dto.AreaColor;
        pin.DefaultValue = dto.DefaultValue;
        pin.IsHidden = dto.IsHidden || (cong & 0x04) != 0; // hidden flag lives in the conglomerate for binary pins
        pin.DesignatorCustomColor = dto.DesignatorCustomColor;
        pin.DesignatorCustomPositionMargin = dto.DesignatorCustomPositionMargin;
        pin.DesignatorCustomPositionRotationAnchor = dto.DesignatorCustomPositionRotationAnchor;
        pin.DesignatorCustomPositionRotationRelative = dto.DesignatorCustomPositionRotationRelative;
        pin.DesignatorFontMode = dto.DesignatorFontMode;
        pin.DesignatorPositionMode = dto.DesignatorPositionMode;
        pin.NameCustomColor = dto.NameCustomColor;
        pin.NameCustomPositionMargin = dto.NameCustomPositionMargin;
        pin.NameCustomPositionRotationAnchor = dto.NameCustomPositionRotationAnchor;
        pin.NameCustomPositionRotationRelative = dto.NameCustomPositionRotationRelative;
        pin.NameFontMode = dto.NameFontMode;
        pin.NamePositionMode = dto.NamePositionMode;
        pin.SwapIdPair = dto.SwapIdPair;
        pin.SwapIdPartPin = dto.SwapIdPartPin;
        pin.SwapIdPin = dto.SwapIdPin;
        pin.HiddenNetName = dto.HiddenNetName;
        pin.PinPackageLength = CoordFromDxp(dto.PinPackageLength, 0);
        pin.OwnerIndex = dto.OwnerIndex;
        // For binary pins these flags live in the conglomerate byte (like IsHidden at 0x04 above),
        // not in separate params, so OR them in so the writer re-encodes the exact byte.
        pin.IsNotAccessible = dto.IsNotAccessible || (cong & 0x20) != 0;
        pin.IndexInSheet = dto.IndexInSheet;
        pin.OwnerPartId = dto.OwnerPartId;
        pin.OwnerPartDisplayMode = dto.OwnerPartDisplayMode;
        pin.GraphicallyLocked = dto.GraphicallyLocked || (cong & 0x40) != 0;
        pin.Disabled = dto.Disabled;
        pin.Dimmed = dto.Dimmed;
        pin.UniqueId = dto.UniqueId;
        if (parameters.TryGetValue("__SWAPIDSEQUENCE", out var swapSeq))
            pin.SwapIdSequence = swapSeq;
        if (parameters.TryGetValue("__HASSWAPIDFIELD", out var hasSwap))
            pin.HasSwapIdField = hasSwap == "1";

        return pin;
    }

    private static SchLine CreateLine(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchLineDto.FromParameters(paramCollection);

        return new SchLine(Loaded.FromFile)
        {
            Start = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            End = new CoordPoint(CoordFromDxp(dto.CornerX, dto.CornerXFrac), CoordFromDxp(dto.CornerY, dto.CornerYFrac)),
            Width = LineWidthFromIndex(dto.LineWidth),
            Color = dto.Color,
            LineStyle = dto.LineStyle,
            AreaColor = dto.AreaColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchRectangle CreateRectangle(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchRectangleDto.FromParameters(paramCollection);

        return new SchRectangle(Loaded.FromFile)
        {
            Corner1 = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Corner2 = new CoordPoint(CoordFromDxp(dto.CornerX, dto.CornerXFrac), CoordFromDxp(dto.CornerY, dto.CornerYFrac)),
            LineWidth = LineWidthFromIndex(dto.LineWidth),
            IsFilled = dto.IsSolid,
            IsTransparent = dto.Transparent,
            LineStyle = dto.LineStyleExt != 0 ? dto.LineStyleExt : dto.LineStyle,
            Color = dto.Color,
            FillColor = dto.AreaColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchLabel CreateLabel(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchLabelDto.FromParameters(paramCollection);

        return new SchLabel(Loaded.FromFile)
        {
            Text = DecodeText(parameters, "Text", dto.Text) ?? string.Empty,
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            FontId = dto.FontId,
            Justification = (TextJustification)dto.Justification,
            Rotation = dto.Orientation * 90.0,
            Color = dto.Color,
            IsMirrored = dto.IsMirrored,
            IsHidden = dto.IsHidden,
            AreaColor = dto.AreaColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchWire CreateWire(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchWireDto.FromParameters(paramCollection);

        var wire = SchWire.Create()
            .LineWidth(dto.LineWidth)
            .Color(dto.Color)
            .Style((SchLineStyle)dto.LineStyle);

        // Read vertices from raw parameters. Altium omits coordinates with value 0.
        var vertexCount = dto.LocationCount;
        for (var i = 1; i <= Math.Max(vertexCount, 10); i++)
        {
            Coord x = default, y = default;
            var hasX = TryGetVertexCoord(parameters, $"X{i}", out x);
            var hasY = TryGetVertexCoord(parameters, $"Y{i}", out y);
            if (hasX || hasY || i <= vertexCount)
            {
                if (i == 1)
                    wire.From(hasX ? x : default, hasY ? y : default);
                else
                    wire.To(hasX ? x : default, hasY ? y : default);
            }
            else
            {
                break;
            }
        }

        var result = wire.Build();
        result.AreaColor = dto.AreaColor;
        result.IsSolid = dto.IsSolid;
        result.IsTransparent = dto.Transparent;
        result.AutoWire = dto.AutoWire;
        result.UnderlineColor = dto.UnderlineColor;
        result.OwnerIndex = dto.OwnerIndex;
        result.IsNotAccessible = dto.IsNotAccessible;
        result.IndexInSheet = dto.IndexInSheet;
        result.OwnerPartId = dto.OwnerPartId;
        result.OwnerPartDisplayMode = dto.OwnerPartDisplayMode;
        result.GraphicallyLocked = dto.GraphicallyLocked;
        result.Disabled = dto.Disabled;
        result.Dimmed = dto.Dimmed;
        result.UniqueId = dto.UniqueId;
        return result;
    }

    private static SchPolyline CreatePolyline(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchPolylineDto.FromParameters(paramCollection);

        var polyline = SchPolyline.CreateLoaded()
            .LineWidth(dto.LineWidth)
            .Color(dto.Color)
            .Style((SchLineStyle)dto.LineStyle);

        // Read vertices from raw parameters. Altium omits coordinates with value 0.
        var vertexCount = dto.LocationCount;
        for (var i = 1; i <= Math.Max(vertexCount, 50); i++)
        {
            Coord x = default, y = default;
            var hasX = TryGetVertexCoord(parameters, $"X{i}", out x);
            var hasY = TryGetVertexCoord(parameters, $"Y{i}", out y);
            if (hasX || hasY || i <= vertexCount)
            {
                if (i == 1)
                    polyline.From(hasX ? x : default, hasY ? y : default);
                else
                    polyline.To(hasX ? x : default, hasY ? y : default);
            }
            else
            {
                break;
            }
        }

        var polylineResult = polyline.Build();
        polylineResult.StartLineShape = dto.StartLineShape;
        polylineResult.EndLineShape = dto.EndLineShape;
        polylineResult.LineShapeSize = dto.LineShapeSize;
        polylineResult.AreaColor = dto.AreaColor;
        polylineResult.IsTransparent = dto.Transparent;
        polylineResult.IsSolid = dto.IsSolid;
        polylineResult.OwnerIndex = dto.OwnerIndex;
        polylineResult.IsNotAccessible = dto.IsNotAccessible;
        polylineResult.IndexInSheet = dto.IndexInSheet;
        polylineResult.OwnerPartId = dto.OwnerPartId;
        polylineResult.OwnerPartDisplayMode = dto.OwnerPartDisplayMode;
        polylineResult.GraphicallyLocked = dto.GraphicallyLocked;
        polylineResult.Disabled = dto.Disabled;
        polylineResult.Dimmed = dto.Dimmed;
        polylineResult.UniqueId = dto.UniqueId;
        return polylineResult;
    }

    private static SchPolygon CreatePolygon(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchPolygonDto.FromParameters(paramCollection);

        var polygon = SchPolygon.CreateLoaded()
            .LineWidth(dto.LineWidth)
            .Color(dto.Color)
            .FillColor(dto.AreaColor)
            .Filled(dto.IsSolid)
            .Transparent(dto.Transparent);

        // Read vertices from raw parameters. Altium omits coordinates with value 0,
        // so we treat missing X or Y as 0. Within declared LocationCount, always add vertex.
        // Beyond LocationCount, discover extra vertices only if at least one coord is present.
        var vertexCount = dto.LocationCount;
        for (var i = 1; i <= Math.Max(vertexCount, 50); i++)
        {
            Coord x = default, y = default;
            var hasX = TryGetVertexCoord(parameters, $"X{i}", out x);
            var hasY = TryGetVertexCoord(parameters, $"Y{i}", out y);
            if (hasX || hasY || i <= vertexCount)
            {
                polygon.AddVertex(hasX ? x : default, hasY ? y : default);
            }
            else
            {
                break;
            }
        }

        var polygonResult = polygon.Build();
        polygonResult.OwnerIndex = dto.OwnerIndex;
        polygonResult.IsNotAccessible = dto.IsNotAccessible;
        polygonResult.IndexInSheet = dto.IndexInSheet;
        polygonResult.OwnerPartId = dto.OwnerPartId;
        polygonResult.OwnerPartDisplayMode = dto.OwnerPartDisplayMode;
        polygonResult.GraphicallyLocked = dto.GraphicallyLocked;
        polygonResult.Disabled = dto.Disabled;
        polygonResult.Dimmed = dto.Dimmed;
        polygonResult.UniqueId = dto.UniqueId;
        return polygonResult;
    }

    private static SchArc CreateArc(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchArcDto.FromParameters(paramCollection);

        return new SchArc(Loaded.FromFile)
        {
            Center = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Radius = CoordFromDxp(dto.Radius, dto.RadiusFrac),
            StartAngle = dto.StartAngle,
            EndAngle = dto.EndAngle,
            LineWidth = dto.LineWidth,
            Color = dto.Color,
            AreaColor = dto.AreaColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchBezier CreateBezier(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchBezierDto.FromParameters(paramCollection);

        var bezier = SchBezier.CreateLoaded()
            .LineWidth(dto.LineWidth)
            .Color(dto.Color);

        // Read control points from raw parameters
        var pointCount = dto.LocationCount;
        for (var i = 1; i <= Math.Max(pointCount, 50); i++)
        {
            Coord x = default, y = default;
            var hasX = TryGetVertexCoord(parameters, $"X{i}", out x);
            var hasY = TryGetVertexCoord(parameters, $"Y{i}", out y);
            if (hasX || hasY || i <= pointCount)
            {
                bezier.AddPoint(hasX ? x : default, hasY ? y : default);
            }
            else
            {
                break;
            }
        }

        var bezierResult = bezier.Build();
        bezierResult.AreaColor = dto.AreaColor;
        bezierResult.OwnerIndex = dto.OwnerIndex;
        bezierResult.IsNotAccessible = dto.IsNotAccessible;
        bezierResult.IndexInSheet = dto.IndexInSheet;
        bezierResult.OwnerPartId = dto.OwnerPartId;
        bezierResult.OwnerPartDisplayMode = dto.OwnerPartDisplayMode;
        bezierResult.GraphicallyLocked = dto.GraphicallyLocked;
        bezierResult.Disabled = dto.Disabled;
        bezierResult.Dimmed = dto.Dimmed;
        bezierResult.UniqueId = dto.UniqueId;
        return bezierResult;
    }

    private static SchEllipse CreateEllipse(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchEllipseDto.FromParameters(paramCollection);

        return new SchEllipse(Loaded.FromFile)
        {
            Center = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            RadiusX = CoordFromDxp(dto.Radius, dto.RadiusFrac),
            RadiusY = dto.SecondaryRadius != 0 ? CoordFromDxp(dto.SecondaryRadius, dto.SecondaryRadiusFrac) : CoordFromDxp(dto.Radius, dto.RadiusFrac),
            LineWidth = dto.LineWidth,
            Color = dto.Color,
            FillColor = dto.AreaColor,
            IsFilled = dto.IsSolid,
            IsTransparent = dto.Transparent,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchRoundedRectangle CreateRoundedRectangle(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchRoundedRectangleDto.FromParameters(paramCollection);

        return new SchRoundedRectangle(Loaded.FromFile)
        {
            Corner1 = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Corner2 = new CoordPoint(CoordFromDxp(dto.CornerX, dto.CornerXFrac), CoordFromDxp(dto.CornerY, dto.CornerYFrac)),
            CornerRadiusX = CoordFromDxp(dto.CornerXRadius, dto.CornerXRadiusFrac),
            CornerRadiusY = CoordFromDxp(dto.CornerYRadius, dto.CornerYRadiusFrac),
            LineWidth = dto.LineWidth,
            LineStyle = dto.LineStyle,
            Color = dto.Color,
            FillColor = dto.AreaColor,
            IsFilled = dto.IsSolid,
            IsTransparent = dto.Transparent,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchPie CreatePie(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchPieDto.FromParameters(paramCollection);

        return new SchPie(Loaded.FromFile)
        {
            Center = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Radius = CoordFromDxp(dto.Radius, dto.RadiusFrac),
            StartAngle = dto.StartAngle,
            EndAngle = dto.EndAngle,
            LineWidth = dto.LineWidth,
            Color = dto.Color,
            FillColor = dto.AreaColor,
            IsFilled = dto.IsSolid,
            IsTransparent = dto.Transparent,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchNetLabel CreateNetLabel(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchNetLabelDto.FromParameters(paramCollection);

        return new SchNetLabel
        {
            Text = dto.Text ?? string.Empty,
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Orientation = dto.Orientation,
            Justification = (TextJustification)dto.Justification,
            FontId = dto.FontId,
            Color = dto.Color,
            IsMirrored = dto.IsMirrored,
            AreaColor = dto.AreaColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchJunction CreateJunction(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchJunctionDto.FromParameters(paramCollection);

        return new SchJunction
        {
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Color = dto.Color,
            Locked = dto.Locked,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchParameter CreateParameter(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchParameterDto.FromParameters(paramCollection);

        // The Text value is UTF-8 when its key carried the %UTF8% prefix; the dictionary keeps the
        // raw key, so detect it here and decode the (otherwise Windows-1252-mis-decoded) value.
        var isUtf8 = parameters.ContainsKey("%UTF8%Text");
        var value = dto.Text ?? string.Empty;
        if (isUtf8) value = AltiumEncoding.DecodeUtf8ParameterValue(value);

        return new SchParameter(Loaded.FromFile)
        {
            Name = DecodeText(parameters, "Name", dto.Name) ?? string.Empty,
            Value = value,
            TextIsUtf8 = isUtf8,
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Orientation = dto.Orientation,
            Justification = (TextJustification)dto.Justification,
            FontId = dto.FontId,
            Color = dto.Color,
            IsVisible = !dto.IsHidden,
            ParamType = dto.ParamType,
            ShowName = dto.ShowName,
            IsMirrored = dto.IsMirrored,
            IsReadOnly = dto.ReadOnlyState != 0,
            Description = dto.Description,
            AreaColor = dto.AreaColor,
            AutoPosition = dto.AutoPosition,
            IsConfigurable = dto.IsConfigurable,
            IsRule = dto.IsRule,
            IsSystemParameter = dto.IsSystemParameter,
            TextHorzAnchor = dto.TextHorzAnchor,
            TextVertAnchor = dto.TextVertAnchor,
            HideName = dto.HideName,
            AllowDatabaseSynchronize = dto.AllowDatabaseSynchronize,
            AllowLibrarySynchronize = dto.AllowLibrarySynchronize,
            NameIsReadOnly = dto.NameIsReadOnly,
            PhysicalDesignator = dto.PhysicalDesignator,
            ValueIsReadOnly = dto.ValueIsReadOnly,
            VariantOption = dto.VariantOption,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchTextFrame CreateTextFrame(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchTextFrameDto.FromParameters(paramCollection);

        return new SchTextFrame(Loaded.FromFile)
        {
            Text = dto.Text ?? string.Empty,
            Corner1 = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Corner2 = new CoordPoint(CoordFromDxp(dto.CornerX, dto.CornerXFrac), CoordFromDxp(dto.CornerY, dto.CornerYFrac)),
            Orientation = dto.Orientation,
            Alignment = (SchTextFrameAlignment)dto.Alignment,
            FontId = dto.FontId,
            TextColor = dto.TextColor,
            BorderColor = dto.Color,
            FillColor = dto.AreaColor,
            LineWidth = dto.LineWidth,
            LineStyle = dto.LineStyle,
            TextMargin = dto.TextMargin,
            TextMarginFrac = dto.TextMarginFrac,
            IsFilled = dto.IsSolid,
            IsTransparent = dto.Transparent,
            ShowBorder = dto.ShowBorder,
            WordWrap = dto.WordWrap,
            ClipToRect = dto.ClipToRect,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchImage CreateImage(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchImageDto.FromParameters(paramCollection);

        return new SchImage
        {
            Corner1 = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Corner2 = new CoordPoint(CoordFromDxp(dto.CornerX, dto.CornerXFrac), CoordFromDxp(dto.CornerY, dto.CornerYFrac)),
            KeepAspect = dto.KeepAspect,
            EmbedImage = dto.EmbedImage,
            Filename = dto.FileName,
            BorderColor = dto.Color,
            LineWidth = dto.LineWidth,
            AreaColor = dto.AreaColor,
            IsSolid = dto.IsSolid,
            LineStyle = dto.LineStyle,
            IsTransparent = dto.Transparent,
            ShowBorder = dto.ShowBorder,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchSymbol CreateSymbol(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchSymbolDto.FromParameters(paramCollection);

        return new SchSymbol
        {
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            SymbolType = dto.Symbol,
            IsMirrored = dto.IsMirrored,
            Orientation = dto.Orientation,
            LineWidth = dto.LineWidth,
            ScaleFactor = dto.ScaleFactor != 0 ? dto.ScaleFactor : 1,
            Color = dto.Color,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchEllipticalArc CreateEllipticalArc(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchEllipticalArcDto.FromParameters(paramCollection);

        return new SchEllipticalArc(Loaded.FromFile)
        {
            Center = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            PrimaryRadius = CoordFromDxp(dto.Radius, dto.RadiusFrac),
            SecondaryRadius = CoordFromDxp(dto.SecondaryRadius, dto.SecondaryRadiusFrac),
            StartAngle = dto.StartAngle,
            EndAngle = dto.EndAngle,
            LineWidth = CoordFromDxp(dto.LineWidth, dto.LineWidthFrac),
            Color = dto.Color,
            AreaColor = dto.AreaColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchPowerObject CreatePowerObject(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchPowerObjectDto.FromParameters(paramCollection);

        return new SchPowerObject
        {
            Text = dto.Text ?? string.Empty,
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Style = (PowerPortStyle)dto.Style,
            Rotation = dto.Orientation * 90.0,
            ShowNetName = dto.ShowNetName,
            IsCrossSheetConnector = dto.IsCrossSheetConnector,
            Color = dto.Color,
            FontId = dto.FontId,
            AreaColor = dto.AreaColor,
            IsCustomStyle = dto.IsCustomStyle,
            IsMirrored = dto.IsMirrored,
            Justification = dto.Justification,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchNoErc CreateNoErc(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchNoErcDto.FromParameters(paramCollection);

        return new SchNoErc
        {
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Orientation = dto.Orientation,
            Color = dto.Color,
            IsActive = dto.IsActive,
            Symbol = dto.Symbol,
            AreaColor = dto.AreaColor,
            SuppressAll = dto.SuppressAll,
            ErrorKindSetToSuppress = dto.ErrorKindSetToSuppress,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchBusEntry CreateBusEntry(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchBusEntryDto.FromParameters(paramCollection);

        return new SchBusEntry
        {
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Corner = new CoordPoint(CoordFromDxp(dto.CornerX, dto.CornerXFrac), CoordFromDxp(dto.CornerY, dto.CornerYFrac)),
            LineWidth = dto.LineWidth,
            Color = dto.Color,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchBus CreateBus(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchBusDto.FromParameters(paramCollection);

        var bus = new SchBus
        {
            LineWidth = dto.LineWidth,
            LineStyle = dto.LineStyle,
            Color = dto.Color,
            AreaColor = dto.AreaColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };

        // Read vertices (same pattern as Wire)
        var vertexCount = dto.LocationCount;
        for (var i = 1; i <= Math.Max(vertexCount, 10); i++)
        {
            Coord x = default, y = default;
            var hasX = TryGetVertexCoord(parameters, $"X{i}", out x);
            var hasY = TryGetVertexCoord(parameters, $"Y{i}", out y);
            if (hasX || hasY || i <= vertexCount)
            {
                bus.AddVertex(new CoordPoint(hasX ? x : default, hasY ? y : default));
            }
            else break;
        }

        return bus;
    }

    private static SchPort CreatePort(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchPortDto.FromParameters(paramCollection);

        return new SchPort
        {
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Name = dto.Name ?? string.Empty,
            IoType = dto.IoType,
            Style = dto.Style,
            Alignment = dto.Alignment,
            Width = CoordFromDxp(dto.Width),
            Height = CoordFromDxp(dto.Height),
            BorderWidth = dto.BorderWidth,
            AutoSize = dto.AutoSize,
            ConnectedEnd = dto.ConnectedEnd,
            CrossReference = dto.CrossReference,
            ShowNetName = dto.ShowNetName,
            HarnessType = dto.HarnessType,
            HarnessColor = dto.HarnessColor,
            IsCustomStyle = dto.IsCustomStyle,
            FontId = dto.FontId,
            Color = dto.Color,
            AreaColor = dto.AreaColor,
            TextColor = dto.TextColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchSheetSymbol CreateSheetSymbol(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchSheetSymbolDto.FromParameters(paramCollection);

        return new SchSheetSymbol
        {
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            XSize = CoordFromDxp(dto.XSize),
            YSize = CoordFromDxp(dto.YSize),
            IsMirrored = dto.IsMirrored,
            FileName = dto.FileName,
            SheetName = dto.SheetName,
            LineWidth = dto.LineWidth,
            Color = dto.Color,
            AreaColor = dto.AreaColor,
            IsSolid = dto.IsSolid,
            ShowHiddenFields = dto.ShowHiddenFields,
            SymbolType = dto.SymbolType,
            DesignItemId = dto.DesignItemId,
            ItemGuid = dto.ItemGuid,
            LibIdentifierKind = dto.LibIdentifierKind,
            LibraryIdentifier = dto.LibraryIdentifier,
            RevisionGuid = dto.RevisionGuid,
            SourceLibraryName = dto.SourceLibraryName,
            VaultGuid = dto.VaultGuid,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchSheetEntry CreateSheetEntry(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchSheetEntryDto.FromParameters(paramCollection);

        return new SchSheetEntry
        {
            Side = dto.Side,
            // DistanceFromTop is stored in 100-mil steps (1 = 100 mils, = 10 DXP), not DXP.
            DistanceFromTop = CoordFromDxp(dto.DistanceFromTop * 10, dto.DistanceFromTopFrac1),
            Name = dto.Name ?? string.Empty,
            IoType = dto.IoType,
            Style = dto.Style,
            ArrowKind = dto.ArrowKind,
            HarnessType = dto.HarnessType,
            HarnessColor = dto.HarnessColor,
            FontId = dto.FontId,
            Color = dto.Color,
            AreaColor = dto.AreaColor,
            TextColor = dto.TextColor,
            TextStyle = dto.TextStyle,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    private static SchBlanket CreateBlanket(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchBlanketDto.FromParameters(paramCollection);

        var blanket = new SchBlanket
        {
            IsCollapsed = dto.IsCollapsed,
            LineWidth = dto.LineWidth,
            LineStyle = dto.LineStyle,
            IsSolid = dto.IsSolid,
            IsTransparent = dto.Transparent,
            Color = dto.Color,
            AreaColor = dto.AreaColor,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };

        var vertexCount = dto.LocationCount;
        for (var i = 1; i <= Math.Max(vertexCount, 50); i++)
        {
            Coord x = default, y = default;
            var hasX = TryGetVertexCoord(parameters, $"X{i}", out x);
            var hasY = TryGetVertexCoord(parameters, $"Y{i}", out y);
            if (hasX || hasY || i <= vertexCount)
            {
                blanket.AddVertex(new CoordPoint(hasX ? x : default, hasY ? y : default));
            }
            else break;
        }

        return blanket;
    }

    private static SchParameterSet CreateParameterSet(Dictionary<string, string> parameters)
    {
        var paramCollection = ToParameterCollection(parameters);
        var dto = SchParameterSetDto.FromParameters(paramCollection);

        return new SchParameterSet
        {
            Location = new CoordPoint(CoordFromDxp(dto.LocationX, dto.LocationXFrac), CoordFromDxp(dto.LocationY, dto.LocationYFrac)),
            Orientation = dto.Orientation,
            Style = dto.Style,
            Color = dto.Color,
            AreaColor = dto.AreaColor,
            Name = dto.Name,
            ShowHiddenFields = dto.ShowHiddenFields,
            BorderWidth = dto.BorderWidth,
            IsSolid = dto.IsSolid,
            OwnerIndex = dto.OwnerIndex,
            IsNotAccessible = dto.IsNotAccessible,
            IndexInSheet = dto.IndexInSheet,
            OwnerPartId = dto.OwnerPartId,
            OwnerPartDisplayMode = dto.OwnerPartDisplayMode,
            GraphicallyLocked = dto.GraphicallyLocked,
            Disabled = dto.Disabled,
            Dimmed = dto.Dimmed,
            UniqueId = dto.UniqueId
        };
    }

    internal static SchImplementation CreateImplementation(Dictionary<string, string> parameters)
    {
        var impl = new SchImplementation(Loaded.FromFile)
        {
            Description = TryGetString(parameters, "DESCRIPTION"),
            UseComponentLibrary = TryGetBool(parameters, "USECOMPONENTLIBRARY"),
            ModelName = TryGetString(parameters, "MODELNAME"),
            ModelType = TryGetString(parameters, "MODELTYPE"),
            ModelVaultGuid = TryGetString(parameters, "MODELVAULTGUID"),
            ModelItemGuid = TryGetString(parameters, "MODELITEMGUID"),
            ModelRevisionGuid = TryGetString(parameters, "MODELREVISIONGUID"),
            IsCurrent = TryGetBool(parameters, "ISCURRENT"),
            DatalinksLocked = TryGetBool(parameters, "DATALINKSLOCKED"),
            DatabaseDatalinksLocked = TryGetBool(parameters, "DATABASEDATALINKSLOCKED"),
            OwnerIndex = TryGetInt(parameters, "OWNERINDEX"),
            IsNotAccessible = TryGetBool(parameters, "ISNOTACCESIBLE"),
            IndexInSheet = TryGetInt(parameters, "INDEXINSHEET"),
            OwnerPartId = TryGetInt(parameters, "OWNERPARTID"),
            OwnerPartDisplayMode = TryGetInt(parameters, "OWNERPARTDISPLAYMODE"),
            GraphicallyLocked = TryGetBool(parameters, "GRAPHICALLYLOCKED"),
            Disabled = TryGetBool(parameters, "DISABLED"),
            Dimmed = TryGetBool(parameters, "DIMMED"),
            UniqueId = TryGetString(parameters, "UNIQUEID")
        };

        // Altium numbers the data files from 0 (ModelDatafileEntity0, ModelDatafileKind0, ModelDatafile0 for the
        // library); files written by earlier versions of this library numbered them from 1.
        var dataFileCount = TryGetInt(parameters, "DATAFILECOUNT");
        var first = parameters.ContainsKey("MODELDATAFILEKIND0") || parameters.ContainsKey("MODELDATAFILEENTITY0")
            || !(parameters.ContainsKey("MODELDATAFILEKIND1") || parameters.ContainsKey("MODELDATAFILEENTITY1")) ? 0 : 1;
        for (var i = first; i < first + dataFileCount; i++)
        {
            impl.DataFileLocations.Add(TryGetString(parameters, $"MODELDATAFILE{i}") ?? string.Empty);
            impl.DataFileEntities.Add(TryGetString(parameters, $"MODELDATAFILEENTITY{i}") ?? string.Empty);
            impl.DataFileKinds.Add(TryGetString(parameters, $"MODELDATAFILEKIND{i}") ?? string.Empty);
        }
        if (impl.DataFileLocations.TrueForAll(string.IsNullOrEmpty))
            impl.DataFileLocations.Clear();

        return impl;
    }

    private static SchMapDefiner CreateMapDefiner(Dictionary<string, string> parameters)
    {
        var mapDefiner = new SchMapDefiner
        {
            DesignatorInterface = TryGetString(parameters, "DESINTF"),
            IsTrivial = TryGetBool(parameters, "ISTRIVIAL"),
            OwnerIndex = TryGetInt(parameters, "OWNERINDEX"),
            IsNotAccessible = TryGetBool(parameters, "ISNOTACCESIBLE"),
            IndexInSheet = TryGetInt(parameters, "INDEXINSHEET"),
            OwnerPartId = TryGetInt(parameters, "OWNERPARTID"),
            OwnerPartDisplayMode = TryGetInt(parameters, "OWNERPARTDISPLAYMODE"),
            GraphicallyLocked = TryGetBool(parameters, "GRAPHICALLYLOCKED"),
            Disabled = TryGetBool(parameters, "DISABLED"),
            Dimmed = TryGetBool(parameters, "DIMMED"),
            UniqueId = TryGetString(parameters, "UNIQUEID")
        };

        var desImpCount = TryGetInt(parameters, "DESIMPCOUNT");
        for (var i = 0; i < desImpCount; i++)
        {
            var imp = TryGetString(parameters, $"DESIMP{i}");
            if (imp != null)
                mapDefiner.DesignatorImplementations.Add(imp);
        }

        return mapDefiner;
    }

    private static string? TryGetString(Dictionary<string, string> parameters, string key) =>
        parameters.TryGetValue(key, out var value) ? value : null;

    private static int TryGetInt(Dictionary<string, string> parameters, string key) =>
        parameters.TryGetValue(key, out var value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;

    private static bool TryGetBool(Dictionary<string, string> parameters, string key) =>
        parameters.TryGetValue(key, out var value) && string.Equals(value, "T", StringComparison.OrdinalIgnoreCase);

    private static void AddPrimitiveToComponent(SchComponent component, object primitive)
    {
        // Keeps the child in its typed collection and in on-disk record order, as stored (no API placement).
        if (primitive is SchImplementation or SchPin or SchLine or SchRectangle or SchLabel or SchWire or SchPolyline
            or SchPolygon or SchArc or SchBezier or SchEllipse or SchRoundedRectangle or SchPie or SchNetLabel
            or SchJunction or SchParameter or SchTextFrame or SchImage or SchSymbol or SchEllipticalArc
            or SchPowerObject)
            component.AddLoaded(primitive);
    }

    /// <summary>
    /// Converts a DXP coordinate value to raw internal units.
    /// DXP units are 10-mil increments; 1 mil = 10,000 raw units.
    /// So 1 DXP = 100,000 raw. The optional frac parameter adds sub-DXP precision.
    /// </summary>
    private static Coord CoordFromDxp(int dxpValue, int frac = 0) => Coord.FromRaw(dxpValue * 100_000 + frac);

    // Line width values in internal units
    // These correspond to Small (0), Medium (1), Large (2) line styles
    private static readonly Coord[] LineWidths =
    {
        Coord.FromMils(1),   // 0 = Small
        Coord.FromMils(2),   // 1 = Medium
        Coord.FromMils(4),   // 2 = Large
        Coord.FromMils(6)    // 3 = Largest
    };

    private static Coord LineWidthFromIndex(int index)
    {
        return index >= 0 && index < LineWidths.Length
            ? LineWidths[index]
            : LineWidths[0];
    }

    /// <summary>
    /// Reads one vertex coordinate (X{n} or Y{n}) as Altium stores it: whole DXP units (10 mils) under the key and a
    /// remainder in raw units under key_Frac, each left out when zero — the same scale as a location. Returns
    /// <see langword="false"/> when neither is present.
    /// </summary>
    internal static bool TryGetVertexCoord(IReadOnlyDictionary<string, string> parameters, string key, out Coord value)
    {
        long raw = 0;
        var found = false;
        if (parameters.TryGetValue(key, out var wholeText)
            && int.TryParse(wholeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole))
        {
            raw += whole * 100_000L;
            found = true;
        }

        if (parameters.TryGetValue(key + "_Frac", out var fracText)
            && int.TryParse(fracText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frac))
        {
            raw += frac;
            found = true;
        }

        value = found ? Coord.FromRaw(checked((int)raw)) : default;
        return found;
    }
}
