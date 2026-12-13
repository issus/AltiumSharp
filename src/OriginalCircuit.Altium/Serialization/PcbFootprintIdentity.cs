using System.Globalization;
using OriginalCircuit.Altium.Models;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Serialization;

/// <summary>
/// Keeps a PcbLib footprint's identity tables (<c>PrimitiveGuids</c> and <c>UniqueIDPrimitiveInformation</c>)
/// consistent with its primitives, and creates them for a footprint built in code.
/// <para>
/// Both tables address a primitive by its position in the footprint's Data stream (across all types, not
/// per type as in a PcbDoc). <see cref="Attach"/> runs once after a footprint is read and pins each record
/// to the primitive instance at that position. On save each record is re-numbered to its primitive's
/// current position, a record whose primitive was removed is dropped, and a primitive added since gets a
/// new record, so an unedited footprint writes back exactly as read.
/// </para>
/// <para>
/// Altium gives every footprint a <c>PrimitiveGuids</c> table with an entry for the footprint itself
/// (type 85, index 0) and one per primitive, and every pad an eight-letter short id. A footprint built in
/// code gets the same; a footprint read from an older library that has no tables keeps none.
/// </para>
/// </summary>
internal static class PcbFootprintIdentity
{
    /// <summary>The <c>PrimitiveGuids</c> type of the entry for the footprint itself.</summary>
    internal const uint FootprintTypeId = 85;

    /// <summary>The <c>PrimitiveGuids</c> type of a footprint primitive (its object id; 0 if none).</summary>
    internal static uint TypeIdOf(IPrimitive primitive) => primitive switch
    {
        PcbArc => 1,
        PcbPad => 2,
        PcbVia => 3,
        PcbTrack => 4,
        PcbText => 5,
        PcbFill => 6,
        PcbRegion => 89,
        PcbComponentBody => 90,
        _ => 0,
    };

    /// <summary>The <c>PRIMITIVEOBJECTID</c> name of a footprint primitive.</summary>
    internal static string? ObjectIdOf(IPrimitive primitive) => primitive switch
    {
        PcbArc => "Arc",
        PcbPad => "Pad",
        PcbVia => "Via",
        PcbTrack => "Track",
        PcbText => "Text",
        PcbFill => "Fill",
        PcbRegion => "Region",
        PcbComponentBody => "ComponentBody",
        _ => null,
    };

    /// <summary>
    /// Pins each identity record of a footprint just read to the primitive at its position, and gives each
    /// pad the short id its record holds. Records that do not match a primitive of their type stay unbound
    /// and are written back unchanged.
    /// </summary>
    public static void Attach(PcbComponent component)
    {
        var order = component.PrimitivesInOrder;
        component.PrimitivesAsRead = new HashSet<IPrimitive>(order, ReferenceEqualityComparer.Instance);
        foreach (var g in component.PrimitiveGuids)
        {
            if (g.TypeId != FootprintTypeId && g.Index < (uint)order.Count && TypeIdOf(order[(int)g.Index]) == g.TypeId)
                g.BoundPrimitive = order[(int)g.Index];
        }
        foreach (var u in component.PrimitiveUniqueIds)
        {
            if (u.PrimitiveIndex < 0 || u.PrimitiveIndex >= order.Count) continue;
            var primitive = order[u.PrimitiveIndex];
            if (!string.Equals(ObjectIdOf(primitive), u.ObjectId, StringComparison.OrdinalIgnoreCase)) continue;
            u.BoundPrimitive = primitive;
            if (primitive is PcbPad pad && string.IsNullOrEmpty(pad.UniqueId))
                pad.UniqueId = u.UniqueId;
        }
    }

    /// <summary>
    /// Brings the footprint's <c>PrimitiveGuids</c> table up to date and returns it: records keep their order,
    /// each re-numbered to its primitive's position; records of removed primitives are dropped; primitives
    /// added since the footprint was read get a fresh GUID. A footprint built in code gets a full table,
    /// footprint entry first.
    /// </summary>
    /// <param name="component">The footprint.</param>
    /// <param name="ids">Makes the new GUIDs: random, or derived from the library's seed.</param>
    /// <param name="label">Names the footprint (its storage) in the labels of derived GUIDs.</param>
    public static List<PcbPrimitiveGuid> BuildPrimitiveGuids(PcbComponent component, IdSource ids = default, string label = "")
    {
        var table = component.PrimitiveGuids;
        var created = !component.IsLoadedFromLibrary && table.Count == 0;
        if (table.Count == 0 && !created)
            return table; // read from a library that has no table: keep it that way

        var used = new HashSet<Guid>(table.Select(g => g.Guid));
        if (created)
            table.Add(new PcbPrimitiveGuid { TypeId = FootprintTypeId, Index = 0, Guid = ids.Guid($"{label}/PrimitiveGuids/{FootprintTypeId}/0", used) });

        var position = PositionMap(component);
        var bound = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var result = new List<PcbPrimitiveGuid>(table.Count + position.Count);
        foreach (var g in table)
        {
            if (g.BoundPrimitive is null) { result.Add(g); continue; }
            if (!position.TryGetValue(g.BoundPrimitive, out var index)) continue; // primitive removed
            bound.Add(g.BoundPrimitive);
            g.Index = (uint)index;
            result.Add(g);
        }

        var order = component.PrimitivesInOrder;
        for (var i = 0; i < order.Count; i++)
        {
            var typeId = TypeIdOf(order[i]);
            if (typeId == 0 || bound.Contains(order[i])) continue;
            if (component.PrimitivesAsRead?.Contains(order[i]) == true) continue; // read without a record
            var guid = ids.Guid($"{label}/PrimitiveGuids/{typeId}/{i}", used);
            result.Add(new PcbPrimitiveGuid { TypeId = typeId, Index = (uint)i, Guid = guid, BoundPrimitive = order[i] });
        }

        table.Clear();
        table.AddRange(result);
        return table;
    }

    /// <summary>
    /// Brings the footprint's <c>UniqueIDPrimitiveInformation</c> records up to date and returns them:
    /// records keep their order, re-numbered to their primitive's position and carrying the pad's current
    /// <see cref="PcbPad.UniqueId"/>; records of removed primitives are dropped. A pad added since the
    /// footprint was read (or every pad of a footprint built in code) gets one, and a fresh short id if it has
    /// none, unless the footprint was read from a library too old to have identity tables. A pad that was
    /// read without a record keeps having none.
    /// </summary>
    /// <param name="component">The footprint.</param>
    /// <param name="ids">Makes the new short ids: random, or derived from the library's seed.</param>
    /// <param name="label">Names the footprint (its storage) in the labels of derived ids.</param>
    public static List<PcbPrimitiveUniqueId> BuildPrimitiveUniqueIds(PcbComponent component, IdSource ids = default, string label = "")
    {
        var records = component.PrimitiveUniqueIds;
        var addNew = !component.IsLoadedFromLibrary || records.Count > 0 || component.PrimitiveGuids.Count > 0;

        var position = PositionMap(component);
        var bound = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var result = new List<PcbPrimitiveUniqueId>(records.Count);
        foreach (var u in records)
        {
            if (u.BoundPrimitive is null) { result.Add(u); continue; }
            if (!position.TryGetValue(u.BoundPrimitive, out var index)) continue; // primitive removed
            bound.Add(u.BoundPrimitive);
            if (u.PrimitiveIndex != index)
            {
                u.PrimitiveIndex = index;
                SetValue(u.OrderedParameters, "PRIMITIVEINDEX", index.ToString(CultureInfo.InvariantCulture));
            }
            if (u.BoundPrimitive is PcbPad { UniqueId: { Length: > 0 } padId } && padId != u.UniqueId)
            {
                u.UniqueId = padId;
                SetValue(u.OrderedParameters, "UNIQUEID", padId);
            }
            result.Add(u);
        }

        if (addNew)
        {
            var order = component.PrimitivesInOrder;
            var used = new HashSet<string>(order.OfType<PcbPad>().Select(p => p.UniqueId).OfType<string>(), StringComparer.Ordinal);
            for (var i = 0; i < order.Count; i++)
            {
                if (order[i] is not PcbPad pad || bound.Contains(pad)) continue;
                if (component.PrimitivesAsRead?.Contains(pad) == true) continue;
                if (string.IsNullOrEmpty(pad.UniqueId)) pad.UniqueId = ids.UniqueId($"{label}/UniqueIDPrimitiveInformation/{i}", used);
                result.Add(new PcbPrimitiveUniqueId { PrimitiveIndex = i, ObjectId = "Pad", UniqueId = pad.UniqueId, BoundPrimitive = pad });
            }
        }

        records.Clear();
        records.AddRange(result);
        return records;
    }

    private static Dictionary<object, int> PositionMap(PcbComponent component)
    {
        var order = component.PrimitivesInOrder;
        var map = new Dictionary<object, int>(order.Count, ReferenceEqualityComparer.Instance);
        for (var i = 0; i < order.Count; i++) map[order[i]] = i;
        return map;
    }

    // Replaces the value of the first matching key in a captured ordered list, keeping its casing and place.
    private static void SetValue(List<KeyValuePair<string, string>>? ordered, string key, string value)
    {
        if (ordered is null) return;
        for (var i = 0; i < ordered.Count; i++)
        {
            if (!ordered[i].Key.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
            ordered[i] = new KeyValuePair<string, string>(ordered[i].Key, value);
            return;
        }
    }
}
