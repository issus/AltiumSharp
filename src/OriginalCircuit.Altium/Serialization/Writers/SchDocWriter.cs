using System.Globalization;
using OriginalCircuit.Altium.Models;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Compound;
using OriginalCircuit.Altium.Serialization.Binary;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Serialization.Writers;

/// <summary>
/// Writes schematic document (.SchDoc) files.
/// SchDoc files store all primitives in a flat list in the FileHeader stream.
/// Components own their children via OWNERINDEX.
/// </summary>
public sealed class SchDocWriter
{
    /// <summary>
    /// Writes a SchDoc file to the specified path.
    /// </summary>
    /// <param name="document">The schematic document to write.</param>
    /// <param name="path">Destination file path.</param>
    /// <param name="overwrite">If true, overwrites an existing file; otherwise throws if the file exists.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>This instance is stateless and thread-safe.</remarks>
    public async ValueTask WriteAsync(SchDocument document, string path, bool overwrite = false, CancellationToken cancellationToken = default)
    {
        // Written to a temporary file first, so a save that fails leaves any file already at the path untouched.
        await SafeFileWriter.WriteAsync(path, (stream, ct) => WriteAsync(document, stream, ct), overwrite, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a SchDoc file to a stream.
    /// </summary>
    /// <param name="document">The schematic document to write.</param>
    /// <param name="stream">Destination stream.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>This instance is stateless and thread-safe.</remarks>
    public async ValueTask WriteAsync(SchDocument document, Stream stream, CancellationToken cancellationToken = default)
    {
        using var ms = new MemoryStream();
        Write(document, ms, cancellationToken);
        ms.Position = 0;
        await ms.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a SchDoc file to a stream synchronously.
    /// </summary>
    /// <param name="document">The schematic document to write.</param>
    /// <param name="stream">Destination stream.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <remarks>This instance is stateless and thread-safe.</remarks>
    public void Write(SchDocument document, Stream stream, CancellationToken cancellationToken = default)
    {
        using var cf = CompoundFileAccessor.Create();

        var lastIndexInSheet = WriteFileHeader(cf, document, cancellationToken);
        WriteStorage(cf, document);
        WriteAdditional(cf, document, lastIndexInSheet);
        WriteAdditionalStreams(cf, document);

        cf.Save(stream);
    }

    /// <summary>Writes the FileHeader stream, and returns the highest IndexInSheet of the objects on the sheet in it.</summary>
    private static int WriteFileHeader(CompoundFileAccessor cf, SchDocument document, CancellationToken cancellationToken)
    {
        var (header, records) = CanWriteAsRead(document)
            ? WriteAsRead(document, cancellationToken)
            : new RecordBuilder(document, cancellationToken).Build();

        WriteStream(cf, "FileHeader", header, records);

        var last = -1;
        foreach (var record in records)
        {
            if (IndexInSheetOnSheet(record) is { } indexInSheet)
                last = Math.Max(last, indexInSheet);
        }
        return last;
    }

    private static void WriteStream(CompoundFileAccessor cf, string name, List<KeyValuePair<string, string>> header,
        List<List<KeyValuePair<string, string>>> records)
    {
        using var ms = new MemoryStream();
        using (var writer = new BinaryFormatWriter(ms, leaveOpen: true))
        {
            writer.WriteCStringParameterBlockRaw(SchDocRecords.ToText(header));
            foreach (var record in records)
                writer.WriteCStringParameterBlockRaw(SchDocRecords.ToText(record));
            writer.Flush();
        }
        cf.RootStorage.AddStream(name).SetData(ms.ToArray());
    }

    /// <summary>
    /// Writes the "Additional" stream, where Altium Designer keeps a sheet's harness connectors, each followed by its
    /// entries and its type label (owned by it, as records of this stream's list), and its signal harnesses. Every
    /// document has one, a document with none of these objects its header alone. A document read from a file keeps
    /// the records it was read with, in their order, each as read unless its object was edited; objects added follow,
    /// numbered on the sheet after <paramref name="lastIndexInSheet"/> and the objects read. A stream that could not
    /// be read is written as it was read.
    /// </summary>
    private static void WriteAdditional(CompoundFileAccessor cf, SchDocument document, int lastIndexInSheet)
    {
        if (document.AdditionalStreams?.ContainsKey("Additional") == true)
            return;

        var records = new AdditionalBuilder(document, lastIndexInSheet).Build();
        var header = document.AdditionalHeaderOrdered is { Count: > 0 } read
            ? new List<KeyValuePair<string, string>>(read)
            : new List<KeyValuePair<string, string>> { new("HEADER", SchDocRecords.FileHeader) };
        var weightAt = header.FindIndex(p => IsKey(p.Key, "Weight"));
        if (records.Count == 0)
        {
            if (weightAt >= 0) header.RemoveAt(weightAt);
        }
        else if (weightAt >= 0)
        {
            header[weightAt] = new(header[weightAt].Key, Text(records.Count));
        }
        else
        {
            header.Insert(Math.Min(1, header.Count), new("Weight", Text(records.Count)));
        }
        WriteStream(cf, "Additional", header, records);
    }

    /// <summary>Builds the records of the "Additional" stream (see <see cref="WriteAdditional"/>).</summary>
    private sealed class AdditionalBuilder
    {
        private readonly SchDocument _document;
        private readonly List<List<KeyValuePair<string, string>>> _records = new();
        private readonly Dictionary<object, SchOrderedRecord> _read = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int, int> _writtenAt = new();
        private readonly List<int> _ownedByIndex = new();
        private int _nextIndexInSheet;

        public AdditionalBuilder(SchDocument document, int lastIndexInSheet)
        {
            _document = document;
            _nextIndexInSheet = lastIndexInSheet + 1;
            foreach (var record in document.ReadAdditionalRecords ?? [])
            {
                if (record.Model is not SchRawRecord)
                    _read.TryAdd(record.Model, record);
                if (IndexInSheetOnSheet(record.OrderedParams) is { } indexInSheet)
                    _nextIndexInSheet = Math.Max(_nextIndexInSheet, indexInSheet + 1);
            }
        }

        public List<List<KeyValuePair<string, string>>> Build()
        {
            // The objects at the top of the list: those read, in the order read, then those added.
            var live = new HashSet<object>(ReferenceEqualityComparer.Instance);
            live.UnionWith(_document.HarnessConnectors);
            live.UnionWith(_document.SignalHarnesses);
            var units = new List<object>();
            foreach (var record in _document.ReadAdditionalRecords ?? [])
            {
                if (record.Model is SchRawRecord)
                {
                    // A record with no model goes with the object it belongs to.
                    if (OwnerRead(record) is not (SchHarnessConnector or SchSignalHarness) || live.Contains(OwnerRead(record)!))
                        units.Add(record);
                }
                else if (live.Contains(record.Model))
                    units.Add(record.Model);
            }
            foreach (var model in _document.HarnessConnectors.Cast<object>().Concat(_document.SignalHarnesses))
            {
                if (!_read.ContainsKey(model))
                    units.Add(model);
            }

            // Entries and type labels no connector holds go to the first connector, as Altium Designer reads an entry
            // stored with no owner; such a type label takes the place of the one it holds, a connector having just one.
            var held = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var connector in _document.HarnessConnectors)
            {
                held.UnionWith(connector.Entries);
                if (connector.TypeLabel is { } label)
                    held.Add(label);
            }
            // One read in a connector and since taken out of it is gone, not loose.
            var loose = _document.HarnessEntries.Where(e => !held.Contains(e)).Cast<object>()
                .Concat(_document.HarnessTypes.Where(t => !held.Contains(t)))
                .Where(o => !WasInConnector(o)).ToList();
            var first = units.OfType<SchHarnessConnector>().FirstOrDefault();

            foreach (var unit in units)
            {
                switch (unit)
                {
                    case SchHarnessConnector connector:
                        WriteConnector(connector, ReferenceEquals(connector, first) ? loose : []);
                        break;
                    case SchOrderedRecord raw:
                        if (raw.OrderedParams.Exists(p => IsKey(p.Key, "OwnerIndex")))
                            _ownedByIndex.Add(_records.Count);
                        Add(new List<KeyValuePair<string, string>>(raw.OrderedParams), raw);
                        break;
                    default:
                        Write(unit, null, SheetIndex(unit));
                        break;
                }
            }

            // Point the owner of each record kept without a model at where that owner is written now.
            foreach (var at in _ownedByIndex)
            {
                var record = _records[at];
                var ownerAt = record.FindIndex(p => IsKey(p.Key, "OwnerIndex"));
                if (int.TryParse(record[ownerAt].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var old)
                    && _writtenAt.TryGetValue(old, out var now))
                    record[ownerAt] = new(record[ownerAt].Key, Text(now));
            }
            return _records;
        }

        /// <summary>
        /// Writes a harness connector, then its entries (numbered within it) and its type label (IndexInSheet -1), each
        /// owned by it. A type label given in <paramref name="loose"/> is written in place of the connector's own.
        /// </summary>
        private void WriteConnector(SchHarnessConnector connector, List<object> loose)
        {
            var owner = Write(connector, null, SheetIndex(connector));
            var position = 0;
            foreach (var entry in connector.Entries.Concat(loose.OfType<SchHarnessEntry>()))
            {
                Write(entry, owner, _read.ContainsKey(entry) ? null : position);
                position++;
            }
            if ((loose.OfType<SchHarnessType>().LastOrDefault() ?? connector.TypeLabel) is { } label)
                Write(label, owner, _read.ContainsKey(label) ? null : -1);
        }

        // Whether an entry or type label was read as part of a harness connector.
        private bool WasInConnector(object model) => _read.TryGetValue(model, out var read)
            && (OwnerRead(read) ?? _document.ReadAdditionalRecords!.Find(r => r.RecordIndex == 0)?.Model) is SchHarnessConnector;

        // The object that owned a record when it was read; null for a record that names no owner.
        private object? OwnerRead(SchOrderedRecord record)
        {
            var owner = record.OrderedParams.Find(p => IsKey(p.Key, "OwnerIndex")).Value;
            return int.TryParse(owner, NumberStyles.Integer, CultureInfo.InvariantCulture, out var at)
                ? _document.ReadAdditionalRecords?.Find(r => r.RecordIndex == at)?.Model : null;
        }

        // The IndexInSheet of an object at the top of the list: the one it was read with (null), or the next free one.
        private int? SheetIndex(object model) => _read.ContainsKey(model) ? null : _nextIndexInSheet++;

        /// <summary>
        /// Writes an object's record, owned by the record at <paramref name="ownerIndex"/> (left out when that is the
        /// first record, as Altium leaves out a zero), and returns where it was written. An object read from a file
        /// keeps the record it was read with, with its edits written over it.
        /// </summary>
        private int Write(object model, int? ownerIndex, int? indexInSheet)
        {
            if (!_read.TryGetValue(model, out var read))
            {
                var built = SchDocRecords.Primitive(model, ownerIndex, indexInSheet)
                    ?? throw new InvalidOperationException($"A {model.GetType().Name} cannot be written to a schematic document.");
                return Add(built, null);
            }

            var record = new List<KeyValuePair<string, string>>(Current(read, _document));
            if (ownerIndex is { } owner)
            {
                var ownerAt = record.FindIndex(p => IsKey(p.Key, "OwnerIndex"));
                if (owner == 0)
                {
                    if (ownerAt >= 0) record.RemoveAt(ownerAt);
                }
                else if (ownerAt >= 0)
                {
                    record[ownerAt] = new(record[ownerAt].Key, Text(owner));
                }
                else
                {
                    record.Insert(record.Count > 0 && IsKey(record[0].Key, "RECORD") ? 1 : 0, new("OwnerIndex", Text(owner)));
                }
            }
            return Add(record, read);
        }

        private int Add(List<KeyValuePair<string, string>> record, SchOrderedRecord? read)
        {
            var at = _records.Count;
            _records.Add(record);
            if (read is { RecordIndex: >= 0 })
                _writtenAt[read.RecordIndex] = at;
            return at;
        }
    }

    /// <summary>
    /// Whether a document read from a file still has the records it was read with: none added, none taken away. Its
    /// records are then written in the order they were read, each as it was read unless its object was edited.
    /// </summary>
    private static bool CanWriteAsRead(SchDocument document)
    {
        if (document.ReadOrderedRecords is not { Count: > 0 } records
            || document.HeaderParametersOrdered is not { Count: > 0 }
            || document.LoadedPrimitiveCount != document.CountModeledPrimitives())
            return false;

        var live = LiveObjects(document);
        return records.TrueForAll(r => r.Model is SchRawRecord || live.Contains(r.Model));
    }

    private static (List<KeyValuePair<string, string>> Header, List<List<KeyValuePair<string, string>>> Records) WriteAsRead(
        SchDocument document, CancellationToken cancellationToken)
    {
        var records = new List<List<KeyValuePair<string, string>>>(document.ReadOrderedRecords!.Count);
        foreach (var record in document.ReadOrderedRecords)
        {
            cancellationToken.ThrowIfCancellationRequested();
            records.Add(Current(record, document));
        }
        return (WithDocumentId(new List<KeyValuePair<string, string>>(document.HeaderParametersOrdered!), document), records);
    }

    /// <summary>
    /// A record read from a file as it is now: as it was read, with the edits made to its object since written over it.
    /// </summary>
    private static List<KeyValuePair<string, string>> Current(SchOrderedRecord record, SchDocument document) =>
        record.Snapshot is { } before && SchDocRecords.Snapshot(record.Model, document) is { } after
            ? SchDocRecords.Merge(record.OrderedParams, before, after)
            : record.OrderedParams;

    /// <summary>The header with the document's UniqueID, when it has one and it was changed.</summary>
    private static List<KeyValuePair<string, string>> WithDocumentId(List<KeyValuePair<string, string>> header,
        SchDocument document)
    {
        if (string.IsNullOrEmpty(document.UniqueId))
            return header;
        var at = header.FindIndex(p => string.Equals(p.Key, "UniqueID", StringComparison.OrdinalIgnoreCase));
        if (at >= 0)
            header[at] = new(header[at].Key, document.UniqueId);
        else
            header.Add(new("UniqueID", document.UniqueId));
        return header;
    }

    /// <summary>Every object the document holds, at any depth.</summary>
    private static HashSet<object> LiveObjects(SchDocument document)
    {
        var live = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var o in TopLevelObjects(document))
        {
            live.Add(o);
            switch (o)
            {
                case SchComponent component:
                    foreach (var child in component.OrderedChildren)
                    {
                        live.Add(child);
                        if (child is SchPin pin)
                            live.UnionWith(pin.OwnedParameters);
                    }
                    foreach (var implementation in component.Implementations.OfType<SchImplementation>())
                    {
                        live.Add(implementation);
                        live.UnionWith(implementation.MapDefiners);
                        live.UnionWith(implementation.OwnedParameters);
                    }
                    break;
                case SchSheetSymbol sheetSymbol:
                    live.UnionWith(sheetSymbol.Entries);
                    if (sheetSymbol.NameLabel is { } name) live.Add(name);
                    if (sheetSymbol.FileNameLabel is { } fileName) live.Add(fileName);
                    break;
                case SchParameterSet parameterSet:
                    live.UnionWith(parameterSet.Parameters);
                    break;
                case SchBlanket blanket:
                    live.UnionWith(blanket.Parameters);
                    break;
                case SchTemplate template:
                    live.UnionWith(template.OwnedPrimitives);
                    break;
            }
        }
        return live;
    }

    /// <summary>
    /// The objects placed on the sheet itself, in the order a document built in code writes them: sheet templates,
    /// document parameters, components, then every other kind of object, each kind in the order it was added.
    /// </summary>
    private static IEnumerable<object> TopLevelObjects(SchDocument document)
    {
        IEnumerable<object> all = document.Templates;
        all = all.Concat(document.Parameters).Concat(document.Components);
        all = all.Concat(document.Wires).Concat(document.Buses).Concat(document.BusEntries).Concat(document.NetLabels)
            .Concat(document.PowerObjects).Concat(document.Ports).Concat(document.NoErcs).Concat(document.SheetSymbols)
            .Concat(document.SheetEntries).Concat(document.Labels).Concat(document.Lines).Concat(document.Rectangles)
            .Concat(document.Polygons).Concat(document.Polylines).Concat(document.Arcs).Concat(document.Beziers)
            .Concat(document.Ellipses).Concat(document.RoundedRectangles).Concat(document.Pies)
            .Concat(document.EllipticalArcs).Concat(document.TextFrames).Concat(document.Images).Concat(document.Symbols)
            .Concat(document.Notes).Concat(document.Hyperlinks).Concat(document.CompileMasks)
            .Concat(document.ParameterSets).Concat(document.Blankets);
        // Harness connectors (with their entries and type labels) and signal harnesses go in the Additional stream.
        // Junctions last: Altium Designer writes the junctions it places itself after every other object.
        return all.Concat(document.Junctions);
    }

    /// <summary>
    /// Builds the records of a document built in code, or of a document read from a file that objects were added to
    /// or taken from. A document built in code gets the records Altium Designer writes for a new sheet: the sheet's
    /// settings, the sheet's standard parameters, then its objects, each component followed by its children (each
    /// placed pin by the parameter that holds its UniqueID), its designator and comment, and its implementation
    /// list. A document read from a file keeps its records in the order they were read, each as read unless its object
    /// was edited; the objects added to it follow.
    /// </summary>
    private sealed class RecordBuilder
    {
        private readonly SchDocument _document;
        private readonly CancellationToken _cancellationToken;
        private readonly List<List<KeyValuePair<string, string>>> _records = new();

        // The records each object was read with, and where each record read from the file is written now.
        private readonly Dictionary<object, SchOrderedRecord> _read = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int, int> _writtenAt = new();

        // Records read from the file with an owner that is not one of their object's containers (a port's parameters,
        // a harness connector's entries): their OwnerIndex is pointed at where the owner is written now.
        private readonly List<int> _ownedByIndex = new();

        // The next IndexInSheet given to an object placed on the sheet.
        private int _nextIndexInSheet;

        public RecordBuilder(SchDocument document, CancellationToken cancellationToken)
        {
            _document = document;
            _cancellationToken = cancellationToken;
            foreach (var record in document.ReadOrderedRecords ?? [])
            {
                if (record.Model is not SchRawRecord)
                    _read.TryAdd(record.Model, record);
                if (IndexInSheetOnSheet(record.OrderedParams) is { } indexInSheet)
                    _nextIndexInSheet = Math.Max(_nextIndexInSheet, indexInSheet + 1);
            }
            // The objects in the Additional stream are numbered on the same sheet.
            foreach (var record in document.ReadAdditionalRecords ?? [])
            {
                if (IndexInSheetOnSheet(record.OrderedParams) is { } indexInSheet)
                    _nextIndexInSheet = Math.Max(_nextIndexInSheet, indexInSheet + 1);
            }
        }

        private bool IsLoaded => _document.ReadOrderedRecords is { Count: > 0 };

        public (List<KeyValuePair<string, string>> Header, List<List<KeyValuePair<string, string>>> Records) Build()
        {
            WriteSheetRecord();

            // The objects on the sheet: those read from the file in the order they were read, then those added, before
            // the junctions Altium Designer placed itself if the file ends with them (it writes those after every other
            // object). Read records sort at twice their index, so an added object can go just before one.
            var units = new List<(long Order, int Sequence, object Model)>();
            var sequence = 0;
            var placed = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var added = AutoJunctionsFrom() is { } junctions ? 2L * junctions - 1 : long.MaxValue;
            if (!IsLoaded)
            {
                foreach (var parameter in StandardParameters())
                {
                    units.Add((long.MaxValue, sequence++, parameter));
                    placed.Add(parameter);
                }
            }
            foreach (var model in TopLevelObjects(_document))
            {
                if (placed.Contains(model))
                    continue;
                var order = _read.TryGetValue(model, out var read) ? 2L * read.RecordIndex
                    : model is SchJunction { Locked: false } ? long.MaxValue : added;
                units.Add((order, sequence++, model));
            }
            foreach (var opaque in _document.OpaqueRecords)
            {
                var read = _document.ReadOrderedRecords?.Find(r =>
                    r.Model is SchRawRecord raw && ReferenceEquals(raw.Parameters, opaque));
                units.Add((read != null ? 2L * read.RecordIndex : added, sequence++, read ?? (object)opaque));
            }
            // Records of a kind with no model that belong to an object are kept after the object they were read with.
            foreach (var read in _document.ReadOrderedRecords ?? [])
            {
                if (read.Model is SchRawRecord && IsOwnedUnmodelled(read.OrderedParams))
                    units.Add((2L * read.RecordIndex, sequence++, new OwnedUnmodelled(read)));
            }
            if (!IsLoaded)
            {
                // A new sheet's templates come before its standard parameters.
                units.Sort((a, b) => Rank(a.Model).CompareTo(Rank(b.Model)) is var r && r != 0 ? r : a.Sequence.CompareTo(b.Sequence));
            }
            else
            {
                units.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Sequence.CompareTo(b.Sequence));
            }

            foreach (var (_, _, model) in units)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                WriteUnit(model);
            }

            // Point the owner of each record kept with its own owner at where that owner is written now.
            foreach (var at in _ownedByIndex)
            {
                var record = _records[at];
                var ownerAt = record.FindIndex(p => IsKey(p.Key, "OwnerIndex"));
                if (ownerAt < 0)
                    continue;
                if (int.TryParse(record[ownerAt].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var old)
                    && _writtenAt.TryGetValue(old, out var now))
                    record[ownerAt] = new(record[ownerAt].Key, now.ToString(CultureInfo.InvariantCulture));
                else
                    record.RemoveAt(ownerAt); // its owner is gone: the object stays, on the sheet
            }

            return (Header(), _records);

            int Rank(object model) => model switch
            {
                SchTemplate => 0,
                SchParameter => 1,
                _ => 2,
            };
        }

        /// <summary>
        /// The index of the first of the junctions Altium Designer placed itself (not locked) that the file read ends
        /// with; null when it does not end with one.
        /// </summary>
        private int? AutoJunctionsFrom()
        {
            int? from = null;
            var records = _document.ReadOrderedRecords;
            for (var i = (records?.Count ?? 0) - 1; i >= 0 && records![i].Model is SchJunction { Locked: false }; i--)
                from = records[i].RecordIndex;
            return from;
        }

        /// <summary>A record of a kind with no model, read with an owner.</summary>
        private sealed record OwnedUnmodelled(SchOrderedRecord Read);

        // Whether a record is of a kind with no model (not the sheet record or a component's implementation list
        // markers, which are written anew) and has an owner.
        private static bool IsOwnedUnmodelled(List<KeyValuePair<string, string>> record)
        {
            var type = record.Find(p => IsKey(p.Key, "RECORD")).Value;
            return type is not (null or "31" or "44" or "46" or "48") && record.Exists(p => IsKey(p.Key, "OwnerIndex"));
        }

        /// <summary>
        /// Writes a record of a kind with no model as read, owned by where its owner is written now; it goes with its
        /// owner when that is no longer on the sheet. Its owner, read before it, has been written before it.
        /// </summary>
        private void WriteOwnedUnmodelled(SchOrderedRecord read)
        {
            var record = new List<KeyValuePair<string, string>>(read.OrderedParams);
            var ownerAt = record.FindIndex(p => IsKey(p.Key, "OwnerIndex"));
            if (!int.TryParse(record[ownerAt].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var old)
                || !_writtenAt.TryGetValue(old, out var now))
                return;
            record[ownerAt] = new(record[ownerAt].Key, Text(now));
            Add(record, read);
        }

        private List<KeyValuePair<string, string>> Header()
        {
            var weight = _records.Count.ToString(CultureInfo.InvariantCulture);
            List<KeyValuePair<string, string>> header;
            if (_document.HeaderParametersOrdered is { Count: > 0 } read)
            {
                header = new List<KeyValuePair<string, string>>(read);
            }
            else
            {
                header = new List<KeyValuePair<string, string>> { new("HEADER", SchDocRecords.FileHeader) };
                foreach (var (key, value) in _document.HeaderParameters ?? [])
                {
                    if (!IsKey(key, "HEADER"))
                        header.Add(new(key, value));
                }
                if (!header.Exists(p => IsKey(p.Key, "MinorVersion")))
                    header.Add(new("MinorVersion", "13"));
            }

            var weightAt = header.FindIndex(p => IsKey(p.Key, "Weight"));
            if (weightAt >= 0)
                header[weightAt] = new(header[weightAt].Key, weight);
            else
                header.Insert(Math.Min(1, header.Count), new("Weight", weight));
            return WithDocumentId(header, _document);
        }

        /// <summary>
        /// The sheet's settings (RECORD=31), always the first record: as read, the settings given to the document, or
        /// those Altium Designer gives a new sheet.
        /// </summary>
        private void WriteSheetRecord()
        {
            var read = _document.ReadOrderedRecords?.Find(r => r.Model is SchRawRecord raw && SchDocRecords.IsSheetRecord(raw));
            if (read != null)
            {
                Add(Current(read, _document), read);
                return;
            }

            if (_document.SheetSettings is { Count: > 0 } settings)
            {
                var record = new List<KeyValuePair<string, string>> { new("RECORD", "31") };
                foreach (var (key, value) in settings)
                {
                    if (!IsKey(key, "RECORD"))
                        record.Add(new(key, value));
                }
                Add(record, null);
                return;
            }

            Add(SchDocRecords.NewSheet(), null);
        }

        /// <summary>
        /// The parameters Altium Designer gives every new sheet (CurrentTime, Title, SheetNumber...), in its order,
        /// hidden and with no value; a parameter the document has of the same name takes its place.
        /// </summary>
        private IEnumerable<SchParameter> StandardParameters()
        {
            var ids = _document.StandardParameterUniqueIds ??= SchDocRecords.StandardParameterNames
                .Select(_ => AltiumUniqueId.New()).ToArray();
            for (var i = 0; i < SchDocRecords.StandardParameterNames.Length; i++)
            {
                var name = SchDocRecords.StandardParameterNames[i];
                if (_document.Parameters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                    is SchParameter own)
                {
                    yield return own;
                    continue;
                }
                yield return new SchParameter
                {
                    Name = name,
                    Value = "*",
                    IsVisible = false,
                    IsReadOnly = true,
                    UniqueId = ids[i],
                };
            }
        }

        private void WriteUnit(object model)
        {
            switch (model)
            {
                case SchComponent component:
                    WriteComponent(component);
                    break;
                case SchSheetSymbol sheetSymbol:
                    WriteSheetSymbol(sheetSymbol);
                    break;
                case SchParameterSet parameterSet:
                {
                    var owner = Write(parameterSet, null, SheetIndex(parameterSet));
                    foreach (var parameter in parameterSet.Parameters)
                        Write(parameter, owner, null);
                    break;
                }
                case SchBlanket blanket:
                {
                    var owner = Write(blanket, null, SheetIndex(blanket));
                    foreach (var parameter in blanket.Parameters)
                        Write(parameter, owner, null);
                    break;
                }
                case SchTemplate template:
                {
                    var owner = Write(template, null, SheetIndex(template));
                    var position = 0;
                    foreach (var owned in template.OwnedPrimitives)
                        Write(owned, owner, _read.ContainsKey(owned) ? null : position++);
                    break;
                }
                case SchOrderedRecord opaque:
                    Add(new List<KeyValuePair<string, string>>(opaque.OrderedParams), opaque);
                    break;
                case OwnedUnmodelled owned:
                    WriteOwnedUnmodelled(owned.Read);
                    break;
                case Dictionary<string, string> opaque:
                    Add(SchDocRecords.Primitive(new SchOpaqueRecord(opaque), null, null)!, null);
                    break;
                default:
                    Write(model, null, SheetIndex(model));
                    break;
            }
        }

        /// <summary>
        /// The IndexInSheet of an object placed on the sheet: the one it was read with (null), or the next free one.
        /// A junction Altium Designer places itself (one not locked) has none (-1).
        /// </summary>
        private int? SheetIndex(object model)
        {
            if (_read.ContainsKey(model))
                return null;
            if (model is SchJunction { Locked: false })
                return -1;
            return _nextIndexInSheet++;
        }

        /// <summary>
        /// Writes a sheet symbol, its entries (numbered within it) and the labels that show its name and file name. A
        /// sheet symbol with a name or file name but no label for it gets the one Altium Designer places: the file name
        /// at its top left corner and its name 100 mil above that, in the document's first font.
        /// </summary>
        private void WriteSheetSymbol(SchSheetSymbol sheetSymbol)
        {
            var owner = Write(sheetSymbol, null, SheetIndex(sheetSymbol));
            var position = 0;
            foreach (var entry in sheetSymbol.Entries)
            {
                var read = _read.ContainsKey(entry);
                Write(entry, owner, read ? null : position);
                position++;
            }

            WriteLabel(sheetSymbol.NameLabel, isFileName: false, sheetSymbol.SheetName, sheetSymbol.NameLabelUniqueId,
                Coord.FromMils(100));
            WriteLabel(sheetSymbol.FileNameLabel, isFileName: true, sheetSymbol.FileName, sheetSymbol.FileNameLabelUniqueId,
                Coord.Zero);

            void WriteLabel(SchLabel? label, bool isFileName, string? text, string uniqueId, Coord above)
            {
                if (label != null && _read.ContainsKey(label))
                {
                    Write(label, owner, -1);
                    return;
                }
                label ??= string.IsNullOrEmpty(text) ? null : new SchLabel
                {
                    Text = text,
                    Location = new CoordPoint(sheetSymbol.Location.X, sheetSymbol.Location.Y + above),
                    UniqueId = uniqueId,
                };
                if (label != null)
                    Add(SchDocRecords.SheetSymbolLabel(label, isFileName, owner), null);
            }
        }

        private void WriteComponent(SchComponent component)
        {
            var owner = Write(component, null, SheetIndex(component));
            foreach (var (child, indexInSheet) in OrderChildren(component))
            {
                // A pin placed in code is given a UniqueID, as Altium Designer gives each placed pin one.
                if (child is SchPin { UniqueId: null or "" } newPin && !component.IsLoadedChild(newPin))
                    newPin.UniqueId = AltiumUniqueId.New();

                var at = Write(child, owner, indexInSheet);
                if (child is not SchPin pin)
                    continue;
                foreach (var parameter in pin.OwnedParameters)
                    Write(parameter, at, null);
                if (!component.IsLoadedChild(pin)
                    && !pin.OwnedParameters.Exists(p => string.Equals(p.Name, "PinUniqueId", StringComparison.Ordinal)))
                    Write(PinUniqueIdParameter(pin), at, null);
            }

            Add(new List<KeyValuePair<string, string>> { new("RECORD", "44"), new("OwnerIndex", Text(owner)) }, null);
            var list = _records.Count - 1;
            foreach (var implementation in component.Implementations.OfType<SchImplementation>())
            {
                var implementationAt = Write(implementation, list, null);
                Add(new List<KeyValuePair<string, string>> { new("RECORD", "46"), new("OwnerIndex", Text(implementationAt)) }, null);
                var definers = _records.Count - 1;
                foreach (var definer in implementation.MapDefiners.OfType<SchMapDefiner>())
                    Write(definer, definers, null);
                Add(new List<KeyValuePair<string, string>> { new("RECORD", "48"), new("OwnerIndex", Text(implementationAt)) }, null);
                var parameters = _records.Count - 1;
                foreach (var parameter in implementation.OwnedParameters)
                    Write(parameter, parameters, null);
            }
        }

        /// <summary>
        /// The parameter Altium Designer gives each pin of a placed component, holding the pin's UniqueID: hidden, at
        /// the pin's location.
        /// </summary>
        private static SchParameter PinUniqueIdParameter(SchPin pin) => new()
        {
            Name = "PinUniqueId",
            Value = pin.UniqueId ?? string.Empty,
            Location = pin.Location,
            IsVisible = false,
            UniqueId = pin.PinUniqueIdParameterId,
        };

        /// <summary>
        /// A component's children in the order they are written, each with the IndexInSheet to write for it (null keeps
        /// the one it was read with): as the library writer orders a component's children, numbered within the
        /// component, a component built in code getting its Designator and Comment parameters last (IndexInSheet -1)
        /// at the places Altium Designer puts them: 50 mil left of the component and 50 mil above it and 150 mil below.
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
                Location = new CoordPoint(component.Location.X + Coord.FromMils(-50),
                    component.Location.Y + Coord.FromMils(isDesignator ? 50 : -150)),
                IsVisible = true,
                IsReadOnly = isDesignator,
                IndexInSheet = -1,
                UniqueId = isDesignator
                    ? component.DesignatorUniqueId ??= Models.AltiumUniqueId.New()
                    : component.CommentUniqueId ??= Models.AltiumUniqueId.New(),
            };
        }

        /// <summary>
        /// Writes an object's record, owned by the record at <paramref name="ownerIndex"/>, and returns where it was
        /// written. An object read from a file keeps the record it was read with, with its edits written over it.
        /// </summary>
        private int Write(object model, int? ownerIndex, int? indexInSheet)
        {
            if (_read.TryGetValue(model, out var read))
            {
                var record = Current(read, _document);
                if (ReferenceEquals(record, read.OrderedParams))
                    record = new List<KeyValuePair<string, string>>(record);
                var ownerAt = record.FindIndex(p => IsKey(p.Key, "OwnerIndex"));
                if (ownerIndex is { } owner)
                {
                    if (ownerAt >= 0)
                        record[ownerAt] = new(record[ownerAt].Key, Text(owner));
                    else
                        record.Insert(record.Count > 0 && IsKey(record[0].Key, "RECORD") ? 1 : 0, new("OwnerIndex", Text(owner)));
                }
                else if (ownerAt >= 0)
                {
                    _ownedByIndex.Add(_records.Count);
                }
                return Add(record, read);
            }

            var built = SchDocRecords.Primitive(model, ownerIndex, indexInSheet)
                ?? throw new InvalidOperationException($"A {model.GetType().Name} cannot be written to a schematic document.");
            return Add(built, null);
        }

        private int Add(List<KeyValuePair<string, string>> record, SchOrderedRecord? read)
        {
            var at = _records.Count;
            _records.Add(record);
            if (read is { RecordIndex: >= 0 })
                _writtenAt[read.RecordIndex] = at;
            return at;
        }

    }

    // The IndexInSheet of a record that sits on the sheet itself (has no owner); null for one that has an owner.
    private static int? IndexInSheetOnSheet(List<KeyValuePair<string, string>> record)
    {
        int? indexInSheet = 0;
        foreach (var (key, value) in record)
        {
            if (IsKey(key, "OwnerIndex") || IsKey(key, "OwnerIndexAdditionalList"))
                return null;
            if (IsKey(key, "IndexInSheet"))
                indexInSheet = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
        }
        return indexInSheet;
    }

    private static bool IsKey(string key, string name) =>
        string.Equals(key.TrimStart('|'), name, StringComparison.OrdinalIgnoreCase);

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void WriteStorage(CompoundFileAccessor cf, SchDocument document)
    {
        // Collect all embedded images from template-, document- and component-level, in the SAME order the
        // reader collects them (templates first) so blobs pair with the right image on the next read.
        var embeddedImages = new List<byte[]>();

        foreach (var template in document.Templates)
        {
            foreach (var primitive in template.OwnedPrimitives)
            {
                if (primitive is SchImage timg && timg.EmbedImage && timg.ImageData != null)
                    embeddedImages.Add(timg.ImageData);
            }
        }

        foreach (var image in document.Images)
        {
            if (image is SchImage img && img.EmbedImage && img.ImageData != null)
                embeddedImages.Add(img.ImageData);
        }

        foreach (var component in document.Components)
        {
            foreach (var image in component.Images)
            {
                if (image is SchImage img && img.EmbedImage && img.ImageData != null)
                    embeddedImages.Add(img.ImageData);
            }
        }

        SchLibWriter.WriteStorageStream(cf.RootStorage, embeddedImages);
    }

    private static void WriteAdditionalStreams(CompoundFileAccessor cf, SchDocument document)
    {
        var streams = document.AdditionalStreams;
        if (streams == null || streams.Count == 0)
            return;

        // Group entries by storage name
        var storageGroups = new Dictionary<string, List<(string StreamName, byte[] Data)>>(StringComparer.OrdinalIgnoreCase);

        foreach (var kvp in streams)
        {
            var slashIndex = kvp.Key.IndexOf('/');
            if (slashIndex > 0)
            {
                var storageName = kvp.Key[..slashIndex];
                var streamName = kvp.Key[(slashIndex + 1)..];
                if (!storageGroups.TryGetValue(storageName, out var list))
                {
                    list = new List<(string, byte[])>();
                    storageGroups[storageName] = list;
                }
                list.Add((streamName, kvp.Value));
            }
            else
            {
                // Root-level stream
                var rootStream = cf.RootStorage.AddStream(kvp.Key);
                rootStream.SetData(kvp.Value);
            }
        }

        foreach (var group in storageGroups)
        {
            var storage = cf.RootStorage.AddStorage(group.Key);
            foreach (var (streamName, data) in group.Value)
            {
                var stream = storage.AddStream(streamName);
                stream.SetData(data);
            }
        }
    }
}
