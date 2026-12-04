namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// One entry of a <c>PrimitiveGuids</c> table — the editor's per-primitive object-GUID cache. Each
/// record binds a primitive (identified by its type tag and ordinal) to a stable GUID. In a PcbDoc the
/// ordinal counts primitives of that type; in a PcbLib footprint it is the primitive's position in the
/// footprint's Data stream, and the footprint itself has an entry (type 85, index 0).
/// Modeled as a typed record (24 bytes on disk: <c>[u32 typeId][u32 index][16-byte GUID]</c>) rather
/// than an opaque blob. See docs/decompile/identity-streams.md.
/// </summary>
public sealed class PcbPrimitiveGuid
{
    /// <summary>Primitive type tag: in a PcbDoc Pad=0x0E02, Via=0x0F03, Track=0x1004, Text=0x1105, etc.; in a
    /// PcbLib footprint the bare object id (Arc=1, Pad=2, Via=3, Track=4, Text=5, Fill=6, Region=89,
    /// ComponentBody=90, the footprint=85).</summary>
    public uint TypeId { get; set; }

    /// <summary>Per-type ordinal (PcbDoc) or position in the footprint's Data stream (PcbLib).</summary>
    public uint Index { get; set; }

    /// <summary>The primitive's object GUID (random; Altium regenerates these on demand).</summary>
    public Guid Guid { get; set; }

    /// <summary>
    /// The primitive instance this entry was bound to when the document was read (by its then-valid
    /// ordinal), or null for an unmanaged entry / from-scratch record. Lets the writer re-ordinal and
    /// drop/keep the entry as its primitive moves, is removed or survives an edit. See
    /// <see cref="Serialization.PcbIdentityReconciler"/>.
    /// </summary>
    internal object? BoundPrimitive { get; set; }
}

/// <summary>
/// One <c>UniqueIDPrimitiveInformation</c> record: an 8-char short-id token bound to a primitive by
/// its source-stream ordinal and type. Stored as a length-prefixed <c>|KEY=VALUE|</c> text record.
/// See docs/decompile/identity-streams.md.
/// </summary>
public sealed class PcbPrimitiveUniqueId
{
    /// <summary>0-based ordinal of the primitive: per type in a PcbDoc, its position in the footprint's Data
    /// stream in a PcbLib.</summary>
    public int PrimitiveIndex { get; set; }

    /// <summary>Primitive type name ("Pad", "Via", "Track", "Text", ...).</summary>
    public string ObjectId { get; set; } = "Pad";

    /// <summary>The 8-char short-id token.</summary>
    public string UniqueId { get; set; } = string.Empty;

    /// <summary>
    /// The parameter block as an ordered, authorable key/value list — the canonical representation,
    /// preserving key order/duplicates. Written verbatim when set; null falls back to the typed fields.
    /// </summary>
    public List<KeyValuePair<string, string>>? OrderedParameters { get; set; }

    /// <summary>
    /// The primitive instance this record was bound to when the document was read; null for an unbound /
    /// from-scratch record. See <see cref="Serialization.PcbIdentityReconciler"/>.
    /// </summary>
    internal object? BoundPrimitive { get; set; }

    /// <summary>The canonical record text (used when no captured order exists).</summary>
    internal string ToText() =>
        $"|PRIMITIVEINDEX={PrimitiveIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)}" +
        $"|PRIMITIVEOBJECTID={ObjectId}|UNIQUEID={UniqueId}";
}
