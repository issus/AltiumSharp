using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// The Layer Stack Manager's own copy of a board's stack (<c>V9_STACKCUSTOMDATA</c>): an XML document, zlib-compressed
/// and base64-encoded, whose layers carry the same GUIDs as the board's <c>V9_STACK_LAYERn_ID</c> entries. Altium writes
/// it with a leading <c>?</c> (a byte-order mark lost to a code page) and CRLF line ends.
/// </summary>
internal static class PcbStackupDocument
{
    public static readonly XNamespace Ns = "http://altium.com/ns/LayerStackManager";

    public const string OverlayType = "c7ef040e-8d00-490b-b00c-a7e7823ff174";
    public const string SolderMaskType = "7b384237-13d8-4318-8bcb-accd8d9a51e7";
    public const string SignalType = "f4eccd87-2cfb-4f37-be50-4f3a272b4d01";
    public const string PlaneType = "f59fab94-c5ed-467d-94cd-f60a323c5d5b";
    public const string PrepregType = "1a79611a-039d-4d40-a204-53c26c50f8b5";
    public const string CoreType = "136c62ef-1fa6-4897-ae71-7e797b632b92";
    public const string DielectricType = "92b02d5e-8d69-48a8-880e-ac4b77db099d";

    private const string PlacementType = "Altium.LayerStackManager.LayerSchema.ComponentPlacement, Altium.LayerStackManager.Abstractions, Version=1.0.0.0, Culture=neutral, PublicKeyToken=51600b9dd346ed18";

    /// <summary>One layer as the document holds it.</summary>
    public sealed record Layer(string Id, string TypeId, string Name, IReadOnlyList<(string Name, string Type, string? Value)> Properties);

    public static XDocument? Decode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try
        {
            using var input = new MemoryStream(Convert.FromBase64String(value.Trim()));
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            var text = Encoding.UTF8.GetString(output.ToArray()).TrimStart('\uFEFF', '?');
            return XDocument.Parse(text, LoadOptions.PreserveWhitespace);
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or XmlException)
        {
            return null;
        }
    }

    public static string Encode(XDocument document)
    {
        var settings = new XmlWriterSettings
        {
            OmitXmlDeclaration = true, Indent = true, IndentChars = "  ", NewLineChars = "\r\n",
            Encoding = new UTF8Encoding(false),
        };
        var builder = new StringBuilder("?");
        foreach (var node in document.DescendantNodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value)).ToList())
            node.Remove();                       // re-indent cleanly
        using (var writer = XmlWriter.Create(builder, settings)) document.Root!.WriteTo(writer);
        var bytes = Encoding.UTF8.GetBytes(builder.ToString());
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true)) zlib.Write(bytes);
        return Convert.ToBase64String(output.ToArray());
    }

    private static XElement? StackElement(XDocument document, string stackId) =>
        document.Descendants(Ns + "Stack").FirstOrDefault(s => Same((string?)s.Attribute("Id"), stackId))
        ?? document.Descendants(Ns + "Stack").FirstOrDefault();

    private static bool Same(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim('{', '}'), b.Trim('{', '}'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Renames the layer with GUID <paramref name="layerId"/>.</summary>
    public static void Rename(XDocument document, string layerId, string name)
    {
        foreach (var layer in document.Descendants(Ns + "Layer").Where(l => Same((string?)l.Attribute("Id"), layerId)))
            layer.SetAttributeValue("Name", name);
    }

    /// <summary>
    /// Replaces the stack's layers with <paramref name="layers"/> (top overlay to bottom overlay), keeping what Altium
    /// stored for a layer kept from before (its material library entry, weight and so on) unless it changed; runs its
    /// through span from <paramref name="topCopper"/> to <paramref name="bottomCopper"/>; and drops the via spans, drill
    /// spans and impedance profile lines that name a layer no longer there.
    /// </summary>
    public static void Update(XDocument document, string stackId, IReadOnlyList<Layer> layers, string topCopper, string bottomCopper, int copperCount, bool symmetric)
    {
        var stack = StackElement(document, stackId) ?? throw new InvalidOperationException("The stack document has no stack.");
        var layersElement = stack.Element(Ns + "Layers") ?? new XElement(Ns + "Layers");
        if (layersElement.Parent is null) stack.AddFirst(layersElement);
        var old = layersElement.Elements(Ns + "Layer").ToDictionary(l => ((string?)l.Attribute("Id") ?? "").ToLowerInvariant(), l => l);

        layersElement.RemoveNodes();
        foreach (var layer in layers)
        {
            var id = layer.Id.Trim('{', '}').ToLowerInvariant();
            var element = old.TryGetValue(id, out var kept) && (string?)kept.Attribute("TypeId") == layer.TypeId
                ? kept
                : new XElement(Ns + "Layer", new XAttribute("Id", id), new XAttribute("TypeId", layer.TypeId), new XAttribute("Name", layer.Name),
                    new XAttribute("IsShared", "True"), new XElement(Ns + "Properties"));
            element.SetAttributeValue("Name", layer.Name);
            var properties = element.Element(Ns + "Properties") ?? new XElement(Ns + "Properties");
            if (properties.Parent is null) element.Add(properties);
            // A layer whose physical values change loses what Altium's material library said of it (a foil's weight
            // and process, a prepreg's glass construction and resin): they no longer describe it.
            if (layer.Properties.Any(p => p.Name is "Thickness" or "Material" or "DielectricConstant" && !Matches(properties, p.Name, p.Value)))
            {
                var copper = layer.TypeId is SignalType or PlaneType;
                foreach (var stale in properties.Elements(Ns + "Property").Where(p => (string?)p.Attribute("Name") is { } n
                    && (n is "Weight" or "Process" || n.StartsWith("Material.", StringComparison.Ordinal) || copper && n == "Material")).ToList())
                    stale.Remove();
                if (properties.Elements(Ns + "Property").FirstOrDefault(p => (string?)p.Attribute("Name") == "Material") is { } material
                    && (string?)material.Attribute("Type") == "EntityReference")
                {
                    material.SetAttributeValue("Type", "String");
                    material.Value = material.Value[(material.Value.IndexOf(':') + 1)..];
                }
            }
            foreach (var (name, type, value) in layer.Properties) SetProperty(properties, name, type, value);
            layersElement.Add(element);
        }
        if (stack.Attribute("IsSymmetric") is not null) stack.SetAttributeValue("IsSymmetric", symmetric ? "True" : "False");

        var ids = layers.Select(l => l.Id.Trim('{', '}').ToLowerInvariant()).ToHashSet();
        var viaSpans = stack.Element(Ns + "ViaSpans") ?? new XElement(Ns + "ViaSpans");
        if (viaSpans.Parent is null) layersElement.AddAfterSelf(viaSpans);
        bool Known(XElement e) => e.Attributes().Where(a => a.Name.LocalName.EndsWith("LayerId", StringComparison.Ordinal))
            .All(a => ids.Contains(a.Value.ToLowerInvariant()));

        // The through span runs from the top copper to the bottom; other spans stay while their layers do.
        var through = viaSpans.Elements(Ns + "ViaSpan").FirstOrDefault(v => (string?)v.Attribute("Type") == "ThruVia");
        if (through is null) viaSpans.AddFirst(through = new XElement(Ns + "ViaSpan", new XAttribute("Id", Guid.NewGuid().ToString())));
        through.SetAttributeValue("AutoName", $"Thru 1:{copperCount}");
        through.SetAttributeValue("Type", "ThruVia");
        through.SetAttributeValue("StartLayerId", topCopper.Trim('{', '}').ToLowerInvariant());
        through.SetAttributeValue("StopLayerId", bottomCopper.Trim('{', '}').ToLowerInvariant());
        foreach (var span in viaSpans.Elements(Ns + "ViaSpan").Where(v => v != through && !Known(v)).ToList()) span.Remove();
        foreach (var span in stack.Element(Ns + "DrillSpans")?.Elements().ToList() ?? []) if (!Known(span)) span.Remove();
        foreach (var line in document.Descendants(Ns + "TransmissionLine").ToList()) if (!Known(line)) line.Remove();
        foreach (var profile in document.Descendants(Ns + "ImpedanceProfile").ToList())
            if (!profile.Descendants(Ns + "TransmissionLine").Any()) profile.Remove();

        var root = document.Root!;
        if (root.Attribute("RevisionId") is not null) root.SetAttributeValue("RevisionId", Guid.NewGuid().ToString());
        if (root.Attribute("RevisionDate") is not null)
            root.SetAttributeValue("RevisionDate", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture));
    }

    private static bool Matches(XElement properties, string name, string? value)
    {
        var existing = properties.Elements(Ns + "Property").FirstOrDefault(p => (string?)p.Attribute("Name") == name);
        return existing is null ? value is null : value is not null && SameValue(name, existing, value);
    }

    // Sets a property, keeping one stored as an entity reference to Altium's material library when it names the same
    // material; a changed material drops the library's other Material.* details. A null value removes the property.
    private static void SetProperty(XElement properties, string name, string type, string? value)
    {
        var existing = properties.Elements(Ns + "Property").FirstOrDefault(p => (string?)p.Attribute("Name") == name);
        if (value is null) { existing?.Remove(); return; }
        if (existing is not null && SameValue(name, existing, value)) return;
        if (existing is null) properties.Add(existing = new XElement(Ns + "Property", new XAttribute("Name", name)));
        existing.SetAttributeValue("Type", type);
        existing.Attribute("Dimension")?.Remove();
        existing.Value = value;
    }

    private static bool SameValue(string name, XElement existing, string value)
    {
        var stored = existing.Value;
        if (name == "Material" && (string?)existing.Attribute("Type") == "EntityReference")
            stored = stored[(stored.IndexOf(':') + 1)..];
        if (stored == value) return true;
        static bool HasUnit(string text) => text.Length > 0 && char.IsLetter(text[^1]);
        if (HasUnit(stored) || HasUnit(value))
            return PcbLayerStackIO.TryParseLength(stored, out var a) && PcbLayerStackIO.TryParseLength(value, out var b)
                && Math.Abs(a.ToRaw() - b.ToRaw()) <= 1;
        return double.TryParse(stored, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            && Math.Abs(x - y) <= 0.0005 + 1e-12;
    }

    public static (string Name, string Type, string? Value) Length(string name, OriginalCircuit.Eda.Primitives.Coord value) =>
        (name, "LengthValue", PcbLayerStackIO.Mils(value));

    public static (string Name, string Type, string? Value) Number(string name, double value) =>
        (name, "DimensionlessValue", value.ToString("0.#####", CultureInfo.InvariantCulture));

    public static (string Name, string Type, string? Value) Text(string name, string value) => (name, "String", value);

    public static (string Name, string Type, string? Value) Placement(string value) => ("ComponentPlacement", PlacementType, value);

    public static (string Name, string Type, string? Value) Int(string name, int value) =>
        (name, "Int32", value.ToString(CultureInfo.InvariantCulture));
}
