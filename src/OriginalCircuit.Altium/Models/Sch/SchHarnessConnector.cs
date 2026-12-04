using System.Collections.Generic;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic harness connector (record type 215): the harness box that groups signals.
/// It holds its entries (216) and its harness type label (217). Altium Designer stores a sheet's
/// harness objects apart from its other objects, in the document's Additional stream.
/// </summary>
public sealed class SchHarnessConnector
{
    /// <summary>
    /// Creates a harness connector with the properties Altium Designer gives one placed on a sheet: 800 by 200 mil, its
    /// harness connecting on the right 100 mil below its top, a thin grey-blue border on a pale blue fill, a type label
    /// with no harness type set ("*") at its top-left corner, with a fresh UniqueID, owned by no part
    /// (<see cref="OwnerPartId"/> -1).
    /// </summary>
    public SchHarnessConnector()
    {
        TypeLabel = new SchHarnessType();
        XSize = Coord.FromMils(800);
        YSize = Coord.FromMils(200);
        PrimaryConnectionPosition = Coord.FromMils(100);
        Side = 1;
        LineWidth = 1;
        Color = 13213327;
        AreaColor = 16511725;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates a harness connector with no defaults, for a reader to fill in from a file.</summary>
    internal SchHarnessConnector(Loaded _)
    {
    }

    /// <summary>
    /// Bottom-left corner of the connector body, from <see cref="Location"/>, <see cref="XSize"/> and
    /// <see cref="YSize"/>. Setting it moves that corner and keeps the opposite one where it is.
    /// </summary>
    public CoordPoint Corner1
    {
        get => new(Location.X, Location.Y - YSize);
        set
        {
            var right = Location.X + XSize;
            var top = Location.Y;
            Location = new CoordPoint(value.X, top);
            XSize = right - value.X;
            YSize = top - value.Y;
        }
    }

    /// <summary>
    /// Top-right corner of the connector body, from <see cref="Location"/>, <see cref="XSize"/> and
    /// <see cref="YSize"/>. Setting it moves that corner and keeps the opposite one where it is.
    /// </summary>
    public CoordPoint Corner2
    {
        get => new(Location.X + XSize, Location.Y);
        set
        {
            var left = Location.X;
            var bottom = Location.Y - YSize;
            Location = new CoordPoint(left, value.Y);
            XSize = value.X - left;
            YSize = value.Y - bottom;
        }
    }

    /// <summary>
    /// Top-left anchor of the connector body (Altium <c>Location</c>); the body extends right by <see cref="XSize"/> and
    /// down by <see cref="YSize"/>. Setting it moves the connector's <see cref="TypeLabel"/> with it.
    /// </summary>
    public CoordPoint Location
    {
        get => _location;
        set
        {
            if (TypeLabel is { } label)
            {
                label.Location = new CoordPoint(
                    label.Location.X + (value.X - _location.X),
                    label.Location.Y + (value.Y - _location.Y));
            }

            _location = value;
        }
    }

    private CoordPoint _location;

    /// <summary>Width of the connector body.</summary>
    public Coord XSize { get; set; }

    /// <summary>Height of the connector body.</summary>
    public Coord YSize { get; set; }

    /// <summary>Distance from the top of the body to the bundle (signal-harness) connection point.</summary>
    public Coord PrimaryConnectionPosition { get; set; }

    /// <summary>
    /// The side of the body the bundle (signal harness) connects to: 0=Left, 1=Right. Its entries are on the other
    /// side.
    /// </summary>
    public int Side { get; set; }

    /// <summary>Line width index (0=Smallest, 1=Small, 2=Medium, 3=Large).</summary>
    public int LineWidth { get; set; }

    /// <summary>The harness entries belonging to this connector (the bundle members).</summary>
    public List<SchHarnessEntry> Entries { get; } = new();

    /// <summary>
    /// The harness type label (e.g. "ETH_RGMII") shown on the connector. Altium Designer gives every connector one, and
    /// adds one with no harness type set ("*") to a connector it opens without one.
    /// </summary>
    public SchHarnessType? TypeLabel { get; set; }

    /// <summary>Border color (BGR integer).</summary>
    public int Color { get; set; }

    /// <summary>Fill (area) color.</summary>
    public int AreaColor { get; set; }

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
