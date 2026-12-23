using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Serialization;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Eda.Enums;

namespace OriginalCircuit.Altium.Models.Pcb;

// Whether the board's lists agree with one another.
public sealed partial class PcbDocument
{
    private object[][]? _objectsAsRead;

    private IReadOnlyList<object>[] IndexedObjects =>
        [_components, _nets, _polygons, _pads, _vias, _tracks, _arcs, _fills, _regions, _texts, _componentBodies, _rules];

    /// <summary>Remembers which objects the board has, and in which order, as it is read.</summary>
    internal void RecordObjectBaseline() => _objectsAsRead = IndexedObjects.Select(o => o.ToArray()).ToArray();

    // Whether an object read is now elsewhere in its list or gone, or others came after them.
    private bool ObjectsMoved()
    {
        if (_objectsAsRead is not { } before) return false;
        var now = IndexedObjects;
        for (var i = 0; i < now.Length; i++)
        {
            if (now[i].Count != before[i].Length) return true;
            for (var k = 0; k < before[i].Length; k++)
                if (!ReferenceEquals(before[i][k], now[i][k])) return true;
        }
        return false;
    }

    /// <summary>
    /// Checks that the board's lists agree with one another: that every net, component and polygon number names one there
    /// is, that the second copies Altium keeps of regions and bodies are complete, that no two nets have one name and no two
    /// components one unique id, and that the file as read did not name the wrong objects. For a board that was changed it
    /// also lists the storages of its file that this library keeps as they were without knowing what is in them.
    /// To check a file just saved use <see cref="VerifyFile(Stream)"/>, which reads it again.
    /// </summary>
    /// <returns>What is wrong: errors for what Altium would show wrongly, warnings for what it may. Empty when all agree.</returns>
    public IReadOnlyList<AltiumDiagnostic> VerifyIntegrity()
    {
        var found = new List<AltiumDiagnostic>();
        void Add(DiagnosticSeverity severity, string storage, int? record, string message) =>
            found.Add(new AltiumDiagnostic(severity, message, storage, record));

        void Number(string storage, int record, string what, int number, int count, string of)
        {
            if (number is -1 or 0xFFFF || number >= 0 && number < count) return;
            Add(DiagnosticSeverity.Error, storage, record, $"{what} {record} is of {of} {number}, and the board has {count}.");
        }
        void Check<T>(string storage, string what, IEnumerable<T> objects, Func<T, int> component, Func<T, int>? net, Func<T, int>? polygon = null)
        {
            var i = 0;
            foreach (var o in objects)
            {
                Number(storage, i, what, component(o), _components.Count, "component");
                if (net is not null) Number(storage, i, what, net(o), _nets.Count, "net");
                if (polygon is not null) Number(storage, i, what, polygon(o), _polygons.Count, "polygon");
                i++;
            }
        }
        Check("Tracks6", "Track", _tracks, t => t.ComponentIndex, t => t.NetIndex);
        Check("Arcs6", "Arc", _arcs, a => a.ComponentIndex, a => a.NetIndex);
        Check("Pads6", "Pad", _pads, p => p.ComponentIndex, p => p.NetIndex);
        Check("Vias6", "Via", _vias, v => v.ComponentIndex, v => v.NetIndex);
        Check("Fills6", "Fill", _fills, f => f.ComponentIndex, f => f.NetIndex);
        Check("Regions6", "Region", _regions, r => r.ComponentIndex, r => r.NetIndex, r => r.PolygonIndex);
        Check("Texts6", "Text", _texts, t => t.ComponentIndex, t => t.NetIndex);
        Check("ComponentBodies6", "Body", _componentBodies, b => b.ComponentIndex, b => b.NetIndex);

        if (!RegionTwinsAligned)
            Add(DiagnosticSeverity.Warning, "ShapeBasedRegions6", null, "The file's second copy of its regions does not match them one for one; it is written back as it was.");
        if (!BodyTwinsAligned)
            Add(DiagnosticSeverity.Warning, "ShapeBasedComponentBodies6", null, "The file's second copy of its 3D bodies does not match them; it is written back as it was.");
        if (!StoredIndexesUpToDate)
            Add(DiagnosticSeverity.Error, "ViaInstancing", null, "The file read has a second copy of its vias, or a list of their templates, that does not match the board. Altium shows the vias of the copy. Saving the board writes it again.");
        if (DrillTable is { Tools: null })
            Add(DiagnosticSeverity.Warning, "DrillManager", null, "The drill table of the file read lists the wrong pads and vias. Saving the board leaves it out, and Altium makes it again.");

        foreach (var (kind, index, count) in PrimitiveGuids.Where(g => g.BoundPrimitive is null)
                     .Select(g => (g.TypeId, g.Index, Count: PcbIdentityReconciler.CountOf(this, g.TypeId))))
            if (count is { } n && index >= n)
                Add(DiagnosticSeverity.Warning, "PrimitiveGuids", null, $"A GUID is kept for object {index} of kind 0x{kind:X4}, and the board has {n}.");

        foreach (var g in _nets.GroupBy(n => n.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            Add(DiagnosticSeverity.Error, "Nets6", null, $"{g.Count()} nets are named {g.Key}.");
        foreach (var g in _components.Where(c => !string.IsNullOrEmpty(c.UniqueId)).GroupBy(c => c.UniqueId, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            Add(DiagnosticSeverity.Warning, "Components6", null, $"{string.Join(", ", g.Select(c => c.Designator))} have one unique id, {g.Key}; an update from the schematic cannot tell them apart.");

        if (ObjectsMoved())
            foreach (var name in PcbStoredIndexes.UnknownStorages(this))
                Add(DiagnosticSeverity.Warning, name, null, $"Objects were added to the board, removed or put in another order, and {name}, which this library keeps as it was read, may name objects by their number.");
        return found;
    }

    /// <summary>Reads a saved board again and checks it, as <see cref="VerifyIntegrity"/> does.</summary>
    /// <param name="stream">The file. It is not closed.</param>
    /// <returns>What is wrong, with what the reader had to say of the file. Empty when all is well.</returns>
    public static IReadOnlyList<AltiumDiagnostic> VerifyFile(Stream stream)
    {
        var board = new PcbDocReader().Read(stream);
        // The reader's own notice of a stale copy says what VerifyIntegrity says.
        return board.Diagnostics.Where(d => d.Severity != DiagnosticSeverity.Info && (board.StoredIndexesUpToDate || d.StreamName != "ViaInstancing"))
            .Concat(board.VerifyIntegrity()).ToList();
    }

    /// <inheritdoc cref="VerifyFile(Stream)"/>
    /// <param name="path">The file's path.</param>
    public static IReadOnlyList<AltiumDiagnostic> VerifyFile(string path)
    {
        using var stream = File.OpenRead(path);
        return VerifyFile(stream);
    }
}
