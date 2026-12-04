namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// The bookkeeping every record a schematic component owns carries: which part of the component it belongs to,
/// whether it can be selected apart from the component, and its drawing (z-) order among the component's
/// children.
/// </summary>
internal interface ISchComponentChild
{
    /// <summary>The part (1-based) the record belongs to; -1 for a record that belongs to the whole component.</summary>
    int OwnerPartId { get; set; }

    /// <summary>Whether the record cannot be selected apart from the component that owns it.</summary>
    bool IsNotAccessible { get; set; }

    /// <summary>The record's position in the drawing order of the component's children.</summary>
    int IndexInSheet { get; set; }

    /// <summary>The display mode (view) of the component the record is drawn in.</summary>
    int OwnerPartDisplayMode { get; set; }

    /// <summary>The record's identifier (eight uppercase letters); null or empty when it has none.</summary>
    string? UniqueId { get; set; }
}
