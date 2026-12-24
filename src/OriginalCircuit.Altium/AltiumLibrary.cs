using OriginalCircuit.Altium.Models;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Project;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;

namespace OriginalCircuit.Altium;

/// <summary>
/// Main entry point for reading and creating Altium library files.
/// </summary>
public static class AltiumLibrary
{
    /// <summary>
    /// Opens an Altium library file asynchronously, automatically detecting the file type.
    /// </summary>
    /// <param name="path">Path to the library file.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The opened library.</returns>
    /// <exception cref="NotSupportedException">If the file type is not recognized.</exception>
    public static async ValueTask<ILibrary> OpenAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();

        return extension switch
        {
            ".pcblib" => await OpenPcbLibAsync(path, cancellationToken).ConfigureAwait(false),
            ".schlib" => await OpenSchLibAsync(path, cancellationToken).ConfigureAwait(false),
            ".prjpcb" => throw new NotSupportedException(
                "A .PrjPcb project is not a library; use OpenProjectAsync()."),
            _ => throw new NotSupportedException(
                $"Unsupported file type: {extension}. " +
                $"For .SchDoc use OpenSchDocAsync(), for .PcbDoc use OpenPcbDocAsync(), " +
                $"for .PrjPcb use OpenProjectAsync().")
        };
    }

    /// <summary>
    /// Opens a PCB footprint library file.
    /// </summary>
    public static async ValueTask<IPcbLibrary> OpenPcbLibAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var reader = new PcbLibReader();
        return await reader.ReadAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a PCB footprint library from a stream.
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    public static ValueTask<IPcbLibrary> OpenPcbLibAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new PcbLibReader();
        return new ValueTask<IPcbLibrary>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens a PCB footprint library from a stream with the given reader options, for example to skip embedded
    /// payloads (<see cref="AltiumReaderOptions.ReadEmbeddedPayloads"/>) or bound what they inflate to.
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    public static ValueTask<IPcbLibrary> OpenPcbLibAsync(
        Stream stream,
        AltiumReaderOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new PcbLibReader(options);
        return new ValueTask<IPcbLibrary>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens a schematic symbol library file.
    /// </summary>
    public static async ValueTask<ISchLibrary> OpenSchLibAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var reader = new SchLibReader();
        return await reader.ReadAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a schematic symbol library from a stream.
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    public static ValueTask<ISchLibrary> OpenSchLibAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new SchLibReader();
        return new ValueTask<ISchLibrary>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens a schematic library from a stream with the given reader options, for example to skip embedded
    /// payloads (<see cref="AltiumReaderOptions.ReadEmbeddedPayloads"/>) or bound what they inflate to.
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    public static ValueTask<ISchLibrary> OpenSchLibAsync(
        Stream stream,
        AltiumReaderOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new SchLibReader(options);
        return new ValueTask<ISchLibrary>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens a schematic document file.
    /// </summary>
    public static async ValueTask<ISchDocument> OpenSchDocAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var reader = new SchDocReader();
        return await reader.ReadAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a schematic document from a stream.
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    public static ValueTask<ISchDocument> OpenSchDocAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new SchDocReader();
        return new ValueTask<ISchDocument>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens a schematic document from a stream with the given reader options, for example to skip embedded
    /// payloads (<see cref="AltiumReaderOptions.ReadEmbeddedPayloads"/>) or bound what they inflate to.
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    public static ValueTask<ISchDocument> OpenSchDocAsync(
        Stream stream,
        AltiumReaderOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new SchDocReader(options);
        return new ValueTask<ISchDocument>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens a PCB document file.
    /// </summary>
    public static async ValueTask<IPcbDocument> OpenPcbDocAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var reader = new PcbDocReader();
        var document = await reader.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        if (document is Models.Pcb.PcbDocument pcb)
            pcb.SourcePath = System.IO.Path.GetFullPath(path);
        return document;
    }

    /// <summary>
    /// Opens a PCB document from a stream.
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    public static ValueTask<IPcbDocument> OpenPcbDocAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new PcbDocReader();
        return new ValueTask<IPcbDocument>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens a PCB document from a stream with the given reader options, for example to skip embedded
    /// payloads (<see cref="AltiumReaderOptions.ReadEmbeddedPayloads"/>) or bound what they inflate to.
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    public static ValueTask<IPcbDocument> OpenPcbDocAsync(
        Stream stream,
        AltiumReaderOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new PcbDocReader(options);
        return new ValueTask<IPcbDocument>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens an Altium project (.PrjPcb) file, also loading its sibling .PrjPcbStructure
    /// (the compiled logical sheet hierarchy) when present.
    /// </summary>
    public static async ValueTask<AltiumProject> OpenProjectAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var reader = new PrjPcbReader();
        return await reader.ReadAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens an Altium project from a stream of .PrjPcb text. The sibling .PrjPcbStructure
    /// hierarchy file cannot be located from a stream, so it is not loaded: supply it with
    /// <see cref="OpenProjectAsync(Stream, Stream?, CancellationToken)"/>, or set
    /// <see cref="AltiumProject.Structure"/> with <see cref="ProjectStructure.Parse(Stream)"/>.
    /// </summary>
    public static ValueTask<AltiumProject> OpenProjectAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new PrjPcbReader();
        return new ValueTask<AltiumProject>(reader.Read(stream, cancellationToken));
    }

    /// <summary>
    /// Opens an Altium project from a stream of .PrjPcb text together with a stream of its
    /// .PrjPcbStructure file (the compiled sheet hierarchy), for projects that are not on disk,
    /// such as an uploaded zip. <paramref name="structureStream"/> may be <c>null</c> when the
    /// structure file is not available. Neither stream is closed.
    /// </summary>
    public static ValueTask<AltiumProject> OpenProjectAsync(
        Stream stream,
        Stream? structureStream,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reader = new PrjPcbReader();
        return new ValueTask<AltiumProject>(reader.Read(stream, structureStream, cancellationToken));
    }

    /// <summary>
    /// Creates a new empty PCB project with the settings Altium Designer gives one (File » New » Project): its project
    /// options, error and connection checks, class generation, comparison and output settings, read from a blank
    /// project Altium Designer saved. Its outputs print to <c>Microsoft Print to PDF</c>; Altium uses the default
    /// printer when that one is missing.
    /// </summary>
    public static AltiumProject CreateProject()
    {
        const string name = "OriginalCircuit.Altium.Templates.Blank.PrjPcb";
        using var stream = typeof(AltiumLibrary).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The embedded blank '{name}' is missing.");
        return new PrjPcbReader().Read(stream);
    }

    /// <summary>
    /// Creates a new empty PCB footprint library.
    /// </summary>
    public static IPcbLibrary CreatePcbLib() => new PcbLibrary();

    /// <summary>
    /// Creates a new empty schematic symbol library.
    /// </summary>
    public static ISchLibrary CreateSchLib() => new SchLibrary();

    /// <summary>
    /// Creates a new empty schematic document.
    /// </summary>
    public static ISchDocument CreateSchDoc() => new SchDocument();

    /// <summary>
    /// Creates a new schematic sheet from an Altium template file (<c>.SchDot</c>), as Altium Designer does: the sheet
    /// has the template's size, zones, grids and fonts, its border, title block and logo (as
    /// <see cref="SchDocument.Templates"/>, apart from what is drawn on the sheet), and its parameters. The title
    /// block's fields show the sheet's parameters: set <c>Title</c>, <c>Revision</c> and the others in
    /// <see cref="SchDocument.Parameters"/> to fill them in. The template file is only read.
    /// </summary>
    /// <remarks>
    /// The sheet records the template's full path, by which Altium Designer finds the template again to update the
    /// sheet from it. Opening the sheet does not need the file.
    /// </remarks>
    /// <param name="templatePath">Path to the template. A <c>.SchDoc</c> can serve as one too.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="AltiumCorruptFileException">The file cannot be read, or is not a schematic template.</exception>
    public static async ValueTask<SchDocument> CreateSchDocFromTemplateAsync(
        string templatePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(templatePath);
        var template = await new SchDocReader().ReadAsync(templatePath, cancellationToken).ConfigureAwait(false);
        return SchSheetTemplates.NewSheet(template, Path.GetFullPath(templatePath));
    }

    /// <summary>
    /// Creates a new schematic sheet from a stream of an Altium template file (see
    /// <see cref="CreateSchDocFromTemplateAsync(string, CancellationToken)"/>).
    /// </summary>
    /// <remarks>The stream must be seekable. It is only read, never written to (even when writable), and is left open.</remarks>
    /// <param name="template">The template file's contents.</param>
    /// <param name="templateFileName">The template's path or file name, recorded in the sheet as given.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="AltiumCorruptFileException">The stream cannot be read, or is not a schematic template.</exception>
    public static ValueTask<SchDocument> CreateSchDocFromTemplateAsync(
        Stream template,
        string templateFileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentException.ThrowIfNullOrEmpty(templateFileName);
        cancellationToken.ThrowIfCancellationRequested();
        return new ValueTask<SchDocument>(
            SchSheetTemplates.NewSheet(new SchDocReader().Read(template, cancellationToken), templateFileName));
    }

    /// <summary>
    /// Creates a new empty PCB document.
    /// </summary>
    public static IPcbDocument CreatePcbDoc() => new PcbDocument();

    /// <summary>
    /// Creates a blank PCB document with Altium Designer's defaults, as Altium Designer saves a new PCB: its default
    /// design rules (35, each with its kind's record leader), object classes, board record (layer stack, layer sets,
    /// grids, view configuration and display settings; for 4 layers also the Layer Stack Manager's stack document, which
    /// Altium saved with that blank and not with the 2-layer one; for 6 layers JLCPCB's JLC06161H-3313 stack, as set in
    /// Altium with its published thicknesses, Dk and Df), and the settings storages Altium writes, with a 6000 × 4000 mil outline at (1000, 1000) mil and no nets or primitives. Unlike
    /// <see cref="CreatePcbDoc"/>, whose document holds only what is added to it, this one opens in Altium Designer as
    /// a new board does. Each call returns a new document.
    /// </summary>
    /// <param name="copperLayers">2, 4 or 6: the copper layer counts Altium Designer's blanks were saved for.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="copperLayers"/> is not 2, 4 or 6.</exception>
    public static PcbDocument CreateBlankPcbDoc(int copperLayers = 2) => PcbBlankDocuments.Create(copperLayers);
}
