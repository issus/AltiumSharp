namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Represents a schematic implementation link (record type 45).
/// Links a schematic symbol to a PCB footprint, simulation model, or signal integrity model.
/// </summary>
public sealed class SchImplementation : ISchImplementation
{
    /// <summary>A copy of the implementation, with copies of its data file lists, map definers and parameters.</summary>
    internal SchImplementation Clone()
    {
        var copy = (SchImplementation)MemberwiseClone();
        copy.DataFileKinds = new List<string>(DataFileKinds);
        copy.DataFileEntities = new List<string>(DataFileEntities);
        copy.DataFileLocations = new List<string>(DataFileLocations);
        copy._mapDefiners = _mapDefiners.ConvertAll(d => d.Clone());
        copy.OwnedParameters = OwnedParameters.ConvertAll(p => p.Clone());
        return copy;
    }

    /// <summary>
    /// Creates an implementation link with the properties Altium Designer gives a new one: not the current
    /// implementation, outside the component's drawing order (<see cref="IndexInSheet"/> -1), and with a fresh
    /// <see cref="UniqueId"/>. Use <see cref="Footprint"/> for a PCB footprint link as Altium's library editor adds one.
    /// </summary>
    public SchImplementation()
    {
        IndexInSheet = -1;
        UniqueId = AltiumUniqueId.New();
    }

    /// <summary>Creates an implementation link with no defaults, for a reader to fill in from a file.</summary>
    internal SchImplementation(Loaded _)
    {
    }

    /// <summary>
    /// Creates a link to a PCB footprint, as Altium's library editor adds one: model type <c>PCBLIB</c> with one
    /// data file naming the footprint (kind <c>PCBLib</c>), found in <paramref name="libraryPath"/> when one is
    /// given, else in any library Altium has available.
    /// </summary>
    /// <param name="footprintName">The footprint's name in its PCB library.</param>
    /// <param name="libraryPath">The PcbLib to take it from (for example <c>MyFootprints.PcbLib</c>), or <c>null</c>.</param>
    /// <param name="description">An optional description of the link.</param>
    public static SchImplementation Footprint(string footprintName, string? libraryPath = null, string? description = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(footprintName);
        return new SchImplementation
        {
            Description = description,
            ModelName = footprintName,
            ModelType = "PCBLIB",
            DataFileKinds = { "PCBLib" },
            DataFileEntities = { footprintName },
            DataFileLocations = { libraryPath ?? string.Empty },
        };
    }

    /// <summary>
    /// Description of the implementation.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Name of the model (e.g., footprint name).
    /// </summary>
    public string? ModelName { get; set; }

    /// <summary>
    /// Type of the model (e.g., "PCBLIB", "SIM", "SI").
    /// </summary>
    public string? ModelType { get; set; }

    /// <summary>
    /// Whether the model is taken from the component's own library (Altium's <c>UseComponentLibrary</c>).
    /// </summary>
    public bool UseComponentLibrary { get; set; }

    /// <summary>
    /// The kind of each of the model's data files (for a footprint, <c>PCBLib</c>), stored 0-based as
    /// <c>ModelDatafileKind0</c>, <c>ModelDatafileKind1</c>... The data-file lists are parallel:
    /// entry <c>i</c> of <see cref="DataFileKinds"/>, <see cref="DataFileEntities"/> and
    /// <see cref="DataFileLocations"/> describe the same file.
    /// </summary>
    public List<string> DataFileKinds { get; set; } = new();

    /// <summary>
    /// The entity each data file provides (for a footprint, the footprint's name), stored as
    /// <c>ModelDatafileEntity0</c>, <c>ModelDatafileEntity1</c>...
    /// </summary>
    public List<string> DataFileEntities { get; set; } = new();

    /// <summary>
    /// The library each data file is taken from (for example <c>MyFootprints.PcbLib</c>), stored as
    /// <c>ModelDatafile0</c>, <c>ModelDatafile1</c>...; an empty string for a file Altium looks up in any available
    /// library. May be shorter than <see cref="DataFileKinds"/>: a missing entry means no library.
    /// </summary>
    public List<string> DataFileLocations { get; set; } = new();

    /// <summary>Vault GUID of a managed model (Altium's <c>ModelVaultGUID</c>).</summary>
    public string? ModelVaultGuid { get; set; }

    /// <summary>Item GUID of a managed model (Altium's <c>ModelItemGUID</c>).</summary>
    public string? ModelItemGuid { get; set; }

    /// <summary>Revision GUID of a managed model (Altium's <c>ModelRevisionGUID</c>).</summary>
    public string? ModelRevisionGuid { get; set; }

    /// <summary>Whether the model's data links are locked (Altium's <c>DatalinksLocked</c>).</summary>
    public bool DatalinksLocked { get; set; }

    /// <summary>Whether the model's database data links are locked (Altium's <c>DatabaseDatalinksLocked</c>).</summary>
    public bool DatabaseDatalinksLocked { get; set; }

    /// <summary>
    /// Whether this is the current (active) implementation.
    /// </summary>
    public bool IsCurrent { get; set; }

    /// <summary>
    /// Child map definers that map schematic pin designators to implementation pin names.
    /// </summary>
    public IReadOnlyList<ISchMapDefiner> MapDefiners => _mapDefiners;

    /// <inheritdoc />
    IReadOnlyList<string> ISchImplementation.DataFileKinds => DataFileKinds;
    private List<SchMapDefiner> _mapDefiners = new();

    /// <summary>
    /// Adds a map definer to this implementation.
    /// </summary>
    internal void AddMapDefiner(SchMapDefiner mapDefiner) => _mapDefiners.Add(mapDefiner);

    /// <summary>
    /// The parameters a schematic document keeps for the implementation (the records owned by its implementation
    /// parameters list, RECORD=48), as read; written back under the implementation.
    /// </summary>
    internal List<SchParameter> OwnedParameters { get; private set; } = new();

    // Standard ownership fields (used in SchDoc flat format)

    /// <summary>
    /// Index of the owning record in the schematic hierarchy.
    /// </summary>
    public int OwnerIndex { get; set; }

    /// <summary>
    /// Whether this primitive is not accessible for selection.
    /// </summary>
    public bool IsNotAccessible { get; set; }

    /// <summary>
    /// Index of this primitive within its parent sheet.
    /// </summary>
    public int IndexInSheet { get; set; }

    /// <summary>
    /// Part ID of the owning component.
    /// </summary>
    public int OwnerPartId { get; set; }

    /// <summary>
    /// Display mode of the owning part.
    /// </summary>
    public int OwnerPartDisplayMode { get; set; }

    /// <summary>
    /// Whether this primitive is graphically locked.
    /// </summary>
    public bool GraphicallyLocked { get; set; }

    /// <summary>
    /// Whether this primitive is disabled.
    /// </summary>
    public bool Disabled { get; set; }

    /// <summary>
    /// Whether this primitive is dimmed.
    /// </summary>
    public bool Dimmed { get; set; }

    /// <summary>
    /// Unique identifier for this primitive.
    /// </summary>
    public string? UniqueId { get; set; }
}
