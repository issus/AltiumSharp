using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;

namespace OriginalCircuit.Altium.Models.Project;

/// <summary>A footprint found for a schematic part, and the library file it came from.</summary>
/// <param name="Footprint">The footprint, in its library (it is copied when placed).</param>
/// <param name="LibraryPath">The library's path, which the board records as the part's <c>SourceFootprintLibrary</c>; null when unknown.</param>
public sealed record PcbFootprintSource(PcbComponent Footprint, string? LibraryPath = null);

/// <summary>
/// Finds the footprint a schematic part names (the model name of its current PCB footprint
/// implementation) in a set of PCB libraries: libraries already open, library files, and folders of
/// them. Files are opened only when needed, those whose file name contains the footprint name first.
/// Pass <see cref="Find(PhysicalComponent)"/> as <see cref="PcbUpdateOptions.FindFootprint"/>.
/// </summary>
public sealed class PcbFootprintFinder
{
    private readonly List<(PcbLibrary Library, string? Path)> _open = new();
    private readonly List<string> _unopened = new();

    /// <summary>Adds a library that is already open; <paramref name="path"/> is recorded on parts placed from it.</summary>
    public PcbFootprintFinder Add(PcbLibrary library, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(library);
        _open.Add((library, path));
        return this;
    }

    /// <summary>Adds a <c>.PcbLib</c> file, opened the first time a footprint is looked for in it.</summary>
    public PcbFootprintFinder AddFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        _unopened.Add(Path.GetFullPath(path));
        return this;
    }

    /// <summary>Adds every <c>.PcbLib</c> file in a folder and its subfolders, each opened only when needed.</summary>
    public PcbFootprintFinder AddFolder(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                     .Where(f => string.Equals(Path.GetExtension(f), ".PcbLib", StringComparison.OrdinalIgnoreCase))
                     .Order(StringComparer.OrdinalIgnoreCase))
            _unopened.Add(Path.GetFullPath(file));
        return this;
    }

    /// <summary>
    /// The footprint a part names, or null when no library has it (or the part names none). The name
    /// is the model name of the part's current PCB footprint implementation, matched ignoring case.
    /// </summary>
    public PcbFootprintSource? Find(PhysicalComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var name = FootprintName(component.Component);
        return name is null ? null : Find(name);
    }

    /// <summary>The footprint called <paramref name="name"/> (ignoring case), or null.</summary>
    public PcbFootprintSource? Find(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (Search(name) is { } found)
            return found;
        // Library files are usually named after what they hold: try those that mention it first.
        foreach (var file in _unopened.OrderBy(f => Path.GetFileNameWithoutExtension(f).Contains(name, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList())
        {
            _unopened.Remove(file);
            PcbLibrary library;
            try { library = (PcbLibrary)AltiumLibrary.OpenPcbLibAsync(file).AsTask().GetAwaiter().GetResult(); }
            catch (AltiumFileException) { continue; }
            _open.Add((library, file));
            if (Search(name, _open.Count - 1) is { } inFile)
                return inFile;
        }
        return null;
    }

    private PcbFootprintSource? Search(string name, int from = 0)
    {
        for (int i = from; i < _open.Count; i++)
            if (_open[i].Library.Components.OfType<PcbComponent>().FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) is { } footprint)
                return new PcbFootprintSource(footprint, _open[i].Path);
        return null;
    }

    /// <summary>The model name of a part's current PCB footprint implementation (or its first one), or null.</summary>
    public static string? FootprintName(SchComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        var footprints = component.Implementations
            .Where(i => string.Equals(i.ModelType, "PCBLIB", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(i.ModelName))
            .ToList();
        return (footprints.FirstOrDefault(i => i.IsCurrent) ?? footprints.FirstOrDefault())?.ModelName;
    }
}
