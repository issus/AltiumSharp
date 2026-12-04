using OriginalCircuit.Altium.Diagnostics;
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
    /// FileHeader parameters as an ordered, authorable key/value list (HEADER, MinorVersion, UniqueID,
    /// the font table, UseMBCS, SheetStyle, etc.) — the canonical representation of the library header.
    /// Emitted verbatim, except that the component listing (CompCount, LibRef, CompDescr, PartCount) and Weight
    /// are brought up to date when components were added, removed or renamed, and fonts added with
    /// <see cref="AddFont"/> are appended to the font table; null (a library built in code) gets the header Altium
    /// Designer writes for a new library. The font table is also surfaced typed via <see cref="Fonts"/>.
    /// </summary>
    public List<KeyValuePair<string, string>>? HeaderParameters { get; set; }

    /// <summary>
    /// The library's identifier (its FileHeader <c>UniqueID</c>): eight uppercase letters, fresh for a new library.
    /// Empty for a library read from a file that has none (saved by an older Altium Designer).
    /// </summary>
    public string UniqueId { get; set; } = AltiumUniqueId.New();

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
        if (component is SchComponent { Fonts.Count: 0 } schComponent)
            schComponent.Fonts = Fonts;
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
