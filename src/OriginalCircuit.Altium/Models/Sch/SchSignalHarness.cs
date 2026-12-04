using System.Collections.Generic;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic signal harness (record type 218): the bundle wire that connects harness
/// connectors. Its path is defined by a list of vertices.
/// </summary>
public sealed class SchSignalHarness
{
    /// <summary>
    /// Creates a signal harness with the properties Altium Designer gives one placed on a sheet: a medium-width
    /// grey-blue line, with a fresh UniqueID, owned by no part (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchSignalHarness()
    {
        LineWidth = 2;
        Color = 15187117;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a signal harness with no defaults, for a reader to fill in from a file.</summary>
    internal SchSignalHarness(Loaded _)
    {
    }

    /// <summary>The harness path vertices.</summary>
    public List<CoordPoint> Vertices { get; } = new();

    /// <summary>Line color (BGR integer).</summary>
    public int Color { get; set; }

    /// <summary>Line width index (0=Smallest, 1=Small, 2=Medium, 3=Large).</summary>
    public int LineWidth { get; set; }

    /// <summary>
    /// Color of the line drawn under the harness (BGR integer); 0 for none. Altium Designer clears it when it opens the
    /// sheet, so a value set here does not survive a re-save in Altium Designer.
    /// </summary>
    public int UnderlineColor { get; set; }

    /// <summary>The interface assigned to the harness, if any.</summary>
    public string? AssignedInterface { get; set; }

    /// <summary>The signal of <see cref="AssignedInterface"/> assigned to the harness, if any.</summary>
    public string? AssignedInterfaceSignal { get; set; }

    /// <summary>Owner index linking to a parent record (-1 for sheet-level).</summary>
    public int OwnerIndex { get; set; } = -1;

    /// <summary>Owner part ID (-1 for sheet-level).</summary>
    public int OwnerPartId { get; set; } = -1;

    /// <summary>Index of this object among the sheet's objects.</summary>
    public int IndexInSheet { get; set; }

    /// <summary>Whether the record is locked from selection.</summary>
    public bool IsNotAccessible { get; set; }

    /// <summary>Unique identifier.</summary>
    public string? UniqueId { get; set; }
}
