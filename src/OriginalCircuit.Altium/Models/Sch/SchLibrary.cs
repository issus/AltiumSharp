using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Serialization;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Implementation of a schematic symbol library.
/// </summary>
public sealed class SchLibrary : ISchLibrary
{
    private readonly List<ISchComponent> _components = new();
    private readonly Dictionary<string, ISchComponent> _componentsByName = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<IComponent>? _allComponentsCache;

    /// <summary>
    /// Diagnostics collected during file reading (warnings about skipped records, parse errors, etc.).
    /// </summary>
    public IReadOnlyList<AltiumDiagnostic> Diagnostics { get; internal set; } = Array.Empty<AltiumDiagnostic>();

    /// <summary>
    /// Section keys mapping preserved for round-trip fidelity.
    /// </summary>
    internal Dictionary<string, string>? SectionKeys { get; set; }

    /// <summary>
    /// Whether the library was read from the format earlier Altium Designer versions wrote (upper-case keys,
    /// <c>MINORVERSION=2</c>). Such a library is held as Altium Designer holds it once it has opened it (its header
    /// in the current format, and its own bookkeeping on every record), so saving it writes the current format, as
    /// Altium Designer does when it saves such a library.
    /// </summary>
    internal bool IsOlderFormat { get; set; }

    /// <summary>
    /// The component aliases a loaded library holds, in the order its header lists them: each is a root storage
    /// named after the alias whose <c>Redirection</c> stream names the component it stands for.
    /// </summary>
    internal List<SchLibAlias>? Aliases { get; set; }

    /// <summary>
    /// FileHeader parameters as an ordered, authorable key/value list (HEADER, MinorVersion, UniqueID,
    /// the font table, UseMBCS, SheetStyle, etc.) — the canonical representation of the library header.
    /// Emitted verbatim, except that the component listing (CompCount, LibRef, CompDescr, PartCount) and Weight
    /// are brought up to date when components were added, removed or renamed, and fonts added with
    /// <see cref="AddFont"/> are appended to the font table; null (a library built in code) gets the header Altium
    /// Designer writes for a new library. A library read from the older format holds the header Altium Designer writes
    /// when it saves such a library, not the one read. The font table is also surfaced typed via <see cref="Fonts"/>.
    /// </summary>
    public List<KeyValuePair<string, string>>? HeaderParameters { get; set; }

    /// <summary>
    /// The library's identifier (its FileHeader <c>UniqueID</c>): eight uppercase letters, fresh for a new library.
    /// A library read from a file in the older format without one is given a fresh one, as Altium Designer gives it
    /// one when it opens such a library; one read from a current-format file without one has none (empty). A new
    /// library's is made when first read or written: derived from <see cref="DeterministicSeed"/> when that is set by
    /// then, otherwise random.
    /// </summary>
    public string UniqueId
    {
        get => _uniqueId ??= new IdSource(DeterministicSeed).UniqueId("UniqueId");
        set => _uniqueId = value;
    }

    private string? _uniqueId;

    /// <summary>
    /// Makes writing this library deterministic: when set, every id the writer makes (the class id of each
    /// component's storage, the UniqueIDs of the Designator and Comment parameters it gives a component built in
    /// code, the library's own UniqueID) is derived from this seed and what the id is for, rather than random, and
    /// every storage's creation and modification time is written as zero, so the same library writes the same bytes
    /// whenever it is written. Ids already held (read from a file, set by the caller, or made by an earlier save) are
    /// kept. Null (the default) writes random ids and the current time, as Altium Designer does.
    /// </summary>
    /// <remarks>
    /// The UniqueIDs a primitive is given when it is built in code are random: set them to make them stable. Set the
    /// seed before <see cref="UniqueId"/> is first read, or that keeps the random id it was given.
    /// </remarks>
    public string? DeterministicSeed { get; set; }

    /// <summary>
    /// The library's font table (the FileHeader FontID table), shared by all components: text records refer to a
    /// font by its 1-based <see cref="SchFontDefinition.FontId"/>. A new library has Altium's single default font,
    /// Times New Roman 10 (FontId 1); <see cref="AddFont"/> adds more.
    /// </summary>
    public IReadOnlyList<SchFontDefinition> Fonts { get; internal set; } =
        new List<SchFontDefinition> { new(1, "Times New Roman", 10, false, false, false) };

    /// <summary>
    /// Returns the id of a font in the library's font table, adding it when the table does not have it yet, for use as
    /// the <c>FontId</c> of a label, parameter, text frame or pin.
    /// </summary>
    /// <param name="name">The font family, for example <c>Arial</c>.</param>
    /// <param name="size">The size in points.</param>
    /// <param name="bold">Whether the font is bold.</param>
    /// <param name="italic">Whether the font is italic.</param>
    /// <param name="underline">Whether the font is underlined.</param>
    /// <returns>The font's 1-based id.</returns>
    public int AddFont(string name, double size, bool bold = false, bool italic = false, bool underline = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        foreach (var font in Fonts)
        {
            if (string.Equals(font.Name, name, StringComparison.OrdinalIgnoreCase) && font.Size == size
                && font.Bold == bold && font.Italic == italic && font.Underline == underline)
                return font.FontId;
        }

        var fonts = Fonts as List<SchFontDefinition> ?? new List<SchFontDefinition>(Fonts);
        var id = fonts.Count + 1;
        fonts.Add(new SchFontDefinition(id, name, size, bold, italic, underline));
        if (!ReferenceEquals(fonts, Fonts))
        {
            Fonts = fonts;
            foreach (var component in _components.OfType<SchComponent>())
                component.Fonts = fonts;
        }
        return id;
    }

    /// <inheritdoc />
    public IReadOnlyList<ISchComponent> Components => _components;

    /// <inheritdoc />
    public IReadOnlyList<IComponent> AllComponents =>
        _allComponentsCache ??= _components.Cast<IComponent>().ToList();

    /// <inheritdoc />
    public int Count => _components.Count;

    /// <inheritdoc />
    public ISchComponent? this[string name] =>
        _componentsByName.TryGetValue(name, out var component) ? component : null;

    /// <inheritdoc />
    public bool Contains(string name) => _componentsByName.ContainsKey(name);

    /// <inheritdoc />
    public void Add(ISchComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);

        if (string.IsNullOrEmpty(component.Name))
            throw new ArgumentException("Component must have a name", nameof(component));

        if (_componentsByName.ContainsKey(component.Name))
            throw new ArgumentException($"A component named '{component.Name}' already exists", nameof(component));

        _components.Add(component);
        _componentsByName[component.Name] = component;
        _allComponentsCache = null; // Invalidate cache
        if (component is SchComponent schComponent && !ReferenceEquals(schComponent.Fonts, Fonts))
        {
            // A component from another library names that library's fonts: give its text the same fonts
            // from this library's table, adding the ones it lacks.
            if (schComponent.Fonts.Count > 0)
            {
                var map = new Dictionary<int, int>();
                foreach (var font in schComponent.Fonts)
                    map[font.FontId] = AddFont(font.Name, font.Size, font.Bold, font.Italic, font.Underline);
                RemapFonts(schComponent, id => map.TryGetValue(id, out var mapped) ? mapped : id);
            }
            schComponent.Fonts = Fonts;
        }
    }

    /// <summary>Gives every font id the component's text uses the id <paramref name="map"/> returns for it.</summary>
    private static void RemapFonts(SchComponent component, Func<int, int> map)
    {
        int Map(int id) => id > 0 ? map(id) : id;
        foreach (var child in component.OrderedChildren)
        {
            switch (child)
            {
                case SchPin pin:
                    pin.NameCustomFontId = Map(pin.NameCustomFontId);
                    pin.DesignatorCustomFontId = Map(pin.DesignatorCustomFontId);
                    foreach (var owned in pin.OwnedParameters) owned.FontId = Map(owned.FontId);
                    break;
                case SchParameter parameter: parameter.FontId = Map(parameter.FontId); break;
                case SchLabel label: label.FontId = Map(label.FontId); break;
                case SchTextFrame frame: frame.FontId = Map(frame.FontId); break;
                case SchNetLabel netLabel: netLabel.FontId = Map(netLabel.FontId); break;
                case SchPowerObject power: power.FontId = Map(power.FontId); break;
            }
        }
        foreach (var implementation in component.Implementations.OfType<SchImplementation>())
            foreach (var parameter in implementation.OwnedParameters)
                parameter.FontId = Map(parameter.FontId);
    }

    /// <inheritdoc />
    public bool Remove(string name)
    {
        if (!_componentsByName.TryGetValue(name, out var component))
            return false;

        _components.Remove(component);
        _componentsByName.Remove(name);
        _allComponentsCache = null; // Invalidate cache
        return true;
    }

    /// <inheritdoc />
    public async ValueTask SaveAsync(string path, OriginalCircuit.Eda.Models.SaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true);
        await SaveAsync(stream, options, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask SaveAsync(Stream stream, OriginalCircuit.Eda.Models.SaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        var writer = new SchLibWriter();
        await writer.WriteAsync(this, stream, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        // No unmanaged resources to dispose
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// A component alias in a library: another name the component can be placed by, stored as a root storage named
/// after the alias whose <c>Redirection</c> stream holds the component's name (<c>SectionName</c>).
/// </summary>
/// <param name="Name">The alias, which is also the name of its storage.</param>
/// <param name="ComponentName">The name of the component the alias stands for.</param>
/// <param name="RedirectionParameters">The Redirection stream's parameters as read, in order.</param>
/// <param name="Clsid">The class id of the alias's storage.</param>
internal sealed record SchLibAlias(
    string Name, string ComponentName, List<KeyValuePair<string, string>> RedirectionParameters, Guid Clsid);
