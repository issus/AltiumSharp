using OriginalCircuit.Altium.Connectivity.Internal;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

public sealed partial class PcbDocument
{
    /// <summary>
    /// Places a schematic part on the board as Altium's Update PCB does: a copy of its footprint (see
    /// <see cref="PlaceFootprint"/>) with the part's designator and comment, the links back to the schematic
    /// (<see cref="PcbComponent.SourceDesignator"/>, <see cref="PcbComponent.SourceUniqueId"/>,
    /// <see cref="PcbComponent.SourceHierarchicalPath"/>, <see cref="PcbComponent.SourceLibReference"/>, the
    /// library names, <see cref="PcbComponent.ChannelOffset"/>) and the part's parameters. Its pads are left
    /// off nets and it joins no component class: <see cref="PcbUpdate"/> does both.
    /// </summary>
    /// <param name="component">The part, from a <see cref="ProjectHierarchy"/>.</param>
    /// <param name="footprint">Its footprint, from a library (left unchanged).</param>
    /// <param name="location">Where the reference point goes.</param>
    /// <param name="rotation">The rotation in degrees, counter-clockwise.</param>
    /// <param name="bottomSide">Place it on the bottom side, flipped.</param>
    /// <param name="footprintLibrary">The footprint library's path, recorded as <see cref="PcbComponent.SourceFootprintLibrary"/>.</param>
    /// <param name="copyParameters">Copy the part's parameters to the board (<see cref="GetComponentParameters"/>).</param>
    /// <returns>The placed part.</returns>
    public PcbComponent PlaceComponent(PhysicalComponent component, PcbComponent footprint, CoordPoint location,
        double rotation = 0, bool bottomSide = false, string? footprintLibrary = null, bool copyParameters = true)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(footprint);
        var schematic = component.Component;
        var part = PlaceFootprint(footprint, component.Designator, location, rotation, bottomSide, component.Comment);

        part.SourceDesignator = component.LogicalDesignator;
        part.SourceUniqueId = component.BoardUniqueIdPath;
        part.SourceHierarchicalPath = component.Sheet.HierarchicalPath;
        part.SourceLibReference = string.IsNullOrEmpty(schematic.DesignItemId) ? schematic.LibReference : schematic.DesignItemId;
        part.SourceComponentLibrary = schematic.SourceLibraryName;
        var table = schematic.DatabaseTableName;
        part.SourceCompLibraryIdentifier = string.IsNullOrEmpty(table) ? schematic.SourceLibraryName : $"{schematic.SourceLibraryName}/{table}";
        part.SourceCompLibIdentifierKind = string.IsNullOrEmpty(schematic.SourceLibraryName) ? null : string.IsNullOrEmpty(table) ? 1 : 2;
        part.SourceDescription = schematic.Description;
        part.SourceFootprintLibrary = footprintLibrary;
        part.FootprintDescription = footprint.Description;
        part.Description = null;
        part.ComponentKindVersion2 = schematic.ComponentKindVersion2;
        part.ComponentKind = schematic.ComponentKindVersion2 is null ? null : schematic.ComponentKind;
        part.ChannelOffset = ChannelOffset(component);

        if (copyParameters)
        {
            if (!string.IsNullOrEmpty(schematic.VaultGuid))
                SetComponentSystemParameters(part, new[]
                {
                    new PcbComponentParameter("Component.VaultGUID", schematic.VaultGuid),
                    new PcbComponentParameter("Component.ItemGUID", schematic.ItemGuid ?? string.Empty),
                    new PcbComponentParameter("Component.RevisionGUID", schematic.RevisionGuid ?? string.Empty),
                });
            SetComponentParameters(part, PcbUpdate.SchematicParameters(component));
        }
        return part;
    }

    // Altium's ChannelOffset: the part's place among its sheet's designators, in natural order (C2 before C10), when it
    // is placed. Altium does not renumber the parts already on a board, so a part added later can share its offset.
    private static int ChannelOffset(PhysicalComponent component)
    {
        var designators = component.Sheet.Parts.Select(p => p.LogicalDesignator)
            .Where(d => !string.IsNullOrEmpty(d)).Distinct(StringComparer.Ordinal)
            .Order(NaturalComparer.Instance).ToList();
        return Math.Max(0, designators.IndexOf(component.LogicalDesignator));
    }
}
