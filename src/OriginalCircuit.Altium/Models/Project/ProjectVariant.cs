using System.Globalization;

namespace OriginalCircuit.Altium.Models.Project;

/// <summary>How a component is varied in a particular project variant.</summary>
public enum VariationKind
{
    /// <summary>The component is fitted as in the base design.</summary>
    Fitted = 0,

    /// <summary>The component is not fitted (depopulated) in this variant.</summary>
    NotFitted = 1,

    /// <summary>The component is replaced by an alternate part in this variant.</summary>
    Alternate = 2,
}

/// <summary>
/// A single component variation within a <see cref="ProjectVariant"/> (one <c>VariationN</c>
/// entry). Parsed read-only from the variant section; the raw pipe-delimited fields are kept
/// in <see cref="Fields"/> so alternate-part metadata (the <c>AltLibLink_*</c> keys) is available.
/// </summary>
public sealed class ProjectVariation
{
    internal ProjectVariation(IReadOnlyList<KeyValuePair<string, string>> fields)
    {
        Fields = fields;
    }

    /// <summary>The component designator this variation applies to (e.g. <c>"J3"</c>).</summary>
    public string Designator => Field("Designator") ?? string.Empty;

    /// <summary>The component's unique-id path within the design (e.g. <c>"\CWVLSYAN"</c>).</summary>
    public string? UniqueId => Field("UniqueId");

    /// <summary>The raw variation kind value.</summary>
    public int KindValue => int.TryParse(Field("Kind"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;

    /// <summary>The variation kind.</summary>
    public VariationKind Kind => Enum.IsDefined(typeof(VariationKind), KindValue) ? (VariationKind)KindValue : VariationKind.Fitted;

    /// <summary>For an alternate-part variation, the replacement description; empty otherwise.</summary>
    public string? AlternatePart => Field("AlternatePart");

    /// <summary>All pipe-delimited fields of the variation entry, in order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }

    /// <summary>Returns the first field with the given key, or <c>null</c>.</summary>
    public string? Field(string key)
    {
        foreach (var f in Fields)
            if (string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase))
                return f.Value;
        return null;
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Designator} ({Kind})";
}

/// <summary>
/// A parameter override applied to a component in a variant (a <c>ParamVariationN</c> entry
/// paired with its <c>ParamDesignatorN</c>).
/// </summary>
public sealed class ProjectParameterVariation
{
    internal ProjectParameterVariation(string designator, IReadOnlyList<KeyValuePair<string, string>> fields)
    {
        Designator = designator;
        Fields = fields;
    }

    /// <summary>The component designator the parameter override applies to.</summary>
    public string Designator { get; }

    /// <summary>The name of the overridden parameter.</summary>
    public string ParameterName => Field("ParameterName") ?? string.Empty;

    /// <summary>The parameter's value in this variant.</summary>
    public string VariantValue => Field("VariantValue") ?? string.Empty;

    /// <summary>All pipe-delimited fields of the entry, in order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }

    /// <summary>Returns the first field with the given key, or <c>null</c>.</summary>
    public string? Field(string key)
    {
        foreach (var f in Fields)
            if (string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase))
                return f.Value;
        return null;
    }

    /// <inheritdoc/>
    public override string ToString() => $"{Designator}.{ParameterName}={VariantValue}";
}

/// <summary>
/// A design variant, as described by a <c>[ProjectVariantN]</c> section. A variant captures
/// how the assembled board differs from the base design (depopulated parts, alternate parts and
/// parameter overrides). A typed view over the underlying <see cref="ProjectSection"/>;
/// <see cref="Variations"/> and <see cref="ParameterVariations"/> are parsed from the section, and
/// <see cref="SetNotFitted(PhysicalComponent)"/>, <see cref="SetAlternate(PhysicalComponent, ProjectAlternatePart)"/>,
/// <see cref="SetParameter(PhysicalComponent, string, string)"/> and <see cref="SetFitted(PhysicalComponent)"/> change
/// them. <see cref="AltiumProject.AddVariant"/> makes a new one.
/// </summary>
public sealed class ProjectVariant
{
    /// <summary>Wraps an existing <c>[ProjectVariantN]</c> section.</summary>
    public ProjectVariant(ProjectSection section)
    {
        Section = section ?? throw new ArgumentNullException(nameof(section));
    }

    /// <summary>The raw section backing this variant.</summary>
    public ProjectSection Section { get; }

    /// <summary>The human-readable variant name (e.g. <c>"MALE"</c>).</summary>
    public string? Description
    {
        get => Section.Get("Description");
        set => Section.Set("Description", value);
    }

    /// <summary>The variant's persistent unique id.</summary>
    public string? UniqueId
    {
        get => Section.Get("UniqueId");
        set => Section.Set("UniqueId", value);
    }

    /// <summary>Whether this variant is allowed to be fabricated.</summary>
    public bool AllowFabrication
    {
        get => Section.GetBool("AllowFabrication");
        set => Section.SetBool("AllowFabrication", value);
    }

    /// <summary>
    /// The component variations (depopulated/alternate parts) defined by this variant: the
    /// <c>VariationN</c> entries for N from 1 to <c>VariationCount</c> that the section has, in order of N.
    /// </summary>
    public IReadOnlyList<ProjectVariation> Variations
    {
        get
        {
            var first = FirstValues();
            var count = Section.GetInt("VariationCount");
            return Numbered(first, "Variation", count).Select(v => new ProjectVariation(ParseFields(v.Value))).ToList();
        }
    }

    /// <summary>
    /// The per-component parameter overrides defined by this variant: the <c>ParamVariationN</c>
    /// entries for N from 1 to <c>ParamVariationCount</c> that the section has, in order of N, each with
    /// its <c>ParamDesignatorN</c>.
    /// </summary>
    public IReadOnlyList<ProjectParameterVariation> ParameterVariations
    {
        get
        {
            var first = FirstValues();
            var count = Section.GetInt("ParamVariationCount");
            return Numbered(first, "ParamVariation", count)
                .Select(v => new ProjectParameterVariation(
                    first.GetValueOrDefault("ParamDesignator" + v.Index.ToString(CultureInfo.InvariantCulture)) ?? string.Empty,
                    ParseFields(v.Value)))
                .ToList();
        }
    }

    // ---- Changing the variant ------------------------------------------------------------------

    /// <summary>Leaves a component out of the variant (not fitted), dropping any alternate part and parameter changes it had.</summary>
    /// <param name="component">The component, from the project's compiled hierarchy: one channel's own on a repeated sheet.</param>
    public void SetNotFitted(PhysicalComponent component) => SetNotFitted(Designator(component), component.BoardUniqueIdPath);

    /// <summary>Leaves a component out of the variant (not fitted), dropping any alternate part and parameter changes it had.</summary>
    /// <param name="designator">The component's designator on the board.</param>
    /// <param name="uniqueIdPath">Its instance path: the unique ids of the sheet symbols above it, then its own, each after a <c>\</c>.</param>
    public void SetNotFitted(string designator, string uniqueIdPath) =>
        SetVariation(designator, uniqueIdPath, VariationKind.NotFitted, [new("AlternatePart", string.Empty)], []);

    /// <summary>Fits a component as designed: takes its variation and its parameter changes out of the variant.</summary>
    /// <returns><c>true</c> when the variant changed the component.</returns>
    public bool SetFitted(PhysicalComponent component) => SetFitted(Designator(component), component.BoardUniqueIdPath);

    /// <inheritdoc cref="SetFitted(PhysicalComponent)"/>
    /// <param name="designator">The component's designator on the board.</param>
    /// <param name="uniqueIdPath">Its instance path.</param>
    public bool SetFitted(string designator, string uniqueIdPath)
    {
        var groups = Groups();
        var removed = Find(groups, designator, uniqueIdPath) is { } group && groups.Remove(group);
        removed |= RemoveLoose(groups, designator);
        if (removed)
            Write(groups);
        return removed;
    }

    /// <summary>
    /// Fits another part in place of a component's own, with that part's parameter values, replacing any variation and
    /// parameter changes the component had.
    /// </summary>
    /// <param name="component">The component, from the project's compiled hierarchy: one channel's own on a repeated sheet.</param>
    /// <param name="part">The part fitted in its place.</param>
    public void SetAlternate(PhysicalComponent component, ProjectAlternatePart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        var designator = Designator(component);
        var footprint = component.Component.Implementations.OfType<Sch.SchImplementation>()
            .FirstOrDefault(i => i.IsCurrent && string.Equals(i.ModelType, "PCBLIB", StringComparison.OrdinalIgnoreCase))?.ModelName;
        SetAlternate(designator, component.BoardUniqueIdPath, part,
            part.Footprint.Length > 0 && string.Equals(part.Footprint, footprint, StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc cref="SetAlternate(PhysicalComponent, ProjectAlternatePart)"/>
    /// <param name="designator">The component's designator on the board.</param>
    /// <param name="uniqueIdPath">Its instance path.</param>
    /// <param name="part">The part fitted in its place; its <see cref="ProjectAlternatePart.IsSameFootprint"/> is taken as false when not set.</param>
    public void SetAlternate(string designator, string uniqueIdPath, ProjectAlternatePart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        SetAlternate(designator, uniqueIdPath, part, sameFootprint: false);
    }

    private void SetAlternate(string designator, string uniqueIdPath, ProjectAlternatePart part, bool sameFootprint)
    {
        var parameters = part.Parameters.ToList();
        if (!parameters.Exists(p => string.Equals(p.Key, "Comment", StringComparison.OrdinalIgnoreCase)))
            parameters.Insert(0, new("Comment", part.Comment));
        SetVariation(designator, uniqueIdPath, VariationKind.Alternate, part.Fields(sameFootprint), parameters);
    }

    /// <summary>
    /// Gives a parameter of a component another value in the variant. A component the variant fits as designed is then
    /// listed as fitted, with this change.
    /// </summary>
    /// <param name="component">The component, from the project's compiled hierarchy: one channel's own on a repeated sheet.</param>
    /// <param name="name">The parameter's name; <c>Comment</c> changes the component's comment.</param>
    /// <param name="value">Its value in the variant, as text or as a reference (<c>=Value</c>); null to take the change out.</param>
    public void SetParameter(PhysicalComponent component, string name, string? value) =>
        SetParameter(Designator(component), component.BoardUniqueIdPath, name, value);

    /// <inheritdoc cref="SetParameter(PhysicalComponent, string, string)"/>
    /// <param name="designator">The component's designator on the board.</param>
    /// <param name="uniqueIdPath">Its instance path.</param>
    /// <param name="name">The parameter's name.</param>
    /// <param name="value">Its value in the variant; null to take the change out.</param>
    public void SetParameter(string designator, string uniqueIdPath, string name, string? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        CheckNames(designator, uniqueIdPath);
        var change = value is null ? null : Parameter(name, value);

        var groups = Groups();
        var group = Find(groups, designator, uniqueIdPath) ?? groups.Find(g => IsLoose(g, designator));
        if (group is null)
        {
            if (change is null)
                return;
            group = new Group(Variation(designator, uniqueIdPath, VariationKind.Fitted, [new("AlternatePart", string.Empty)]));
            groups.Add(group);
        }
        var at = group.Parameters.FindIndex(p => string.Equals(
            new ProjectParameterVariation(p.Designator, ParseFields(p.Text)).ParameterName, name, StringComparison.OrdinalIgnoreCase));
        if (change is null)
        {
            if (at < 0)
                return;
            group.Parameters.RemoveAt(at);
            // A component left with no change at all is fitted as designed again.
            if (group.Parameters.Count == 0 && (group.Variation is not { } text || new ProjectVariation(ParseFields(text)).KindValue == 0))
                groups.Remove(group);
        }
        else if (at >= 0)
        {
            group.Parameters[at] = (group.Parameters[at].Designator, change);
        }
        else
        {
            group.Parameters.Add((designator, change));
        }
        Write(groups);
    }

    // A variation and the parameter changes Altium lists under it, as the text the file holds. Changes listed under no
    // variation make a group without one.
    private sealed class Group(string? variation)
    {
        public string? Variation { get; set; } = variation;
        public List<(string Designator, string Text)> Parameters { get; } = new();
    }

    private void SetVariation(string designator, string uniqueIdPath, VariationKind kind,
        IEnumerable<KeyValuePair<string, string>> fields, IEnumerable<KeyValuePair<string, string>> parameters)
    {
        CheckNames(designator, uniqueIdPath);
        var group = new Group(Variation(designator, uniqueIdPath, kind, fields));
        foreach (var (name, value) in parameters)
            group.Parameters.Add((designator, Parameter(name, value)));

        var groups = Groups();
        RemoveLoose(groups, designator);
        if (Find(groups, designator, uniqueIdPath) is { } before)
            groups[groups.IndexOf(before)] = group;
        else
            groups.Add(group);
        Write(groups);
    }

    // The component's variation: the one with its path, whatever designator it had then; or else, when its variation has
    // no path or the path of a component since replaced, the one with its designator (as VariantView finds them).
    private static Group? Find(List<Group> groups, string designator, string uniqueIdPath)
    {
        var varied = groups.Where(g => g.Variation is not null)
            .Select(g => (Group: g, Variation: new ProjectVariation(ParseFields(g.Variation!)))).ToList();
        return varied.Find(v => Same(v.Variation.UniqueId ?? string.Empty, uniqueIdPath)).Group
            ?? varied.Find(v => Same(v.Variation.Designator, designator)).Group;
    }

    // Changes to the component that are listed under no variation.
    private static bool IsLoose(Group group, string designator) =>
        group.Variation is null && Same(group.Parameters[0].Designator, designator);

    private static bool RemoveLoose(List<Group> groups, string designator) => groups.RemoveAll(g => IsLoose(g, designator)) > 0;

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Variation(string designator, string uniqueIdPath, VariationKind kind, IEnumerable<KeyValuePair<string, string>> fields) =>
        Text([new("Designator", designator), new("UniqueId", uniqueIdPath),
            new("Kind", ((int)kind).ToString(CultureInfo.InvariantCulture)), .. fields]);

    private static string Parameter(string name, string value) => Text([new("ParameterName", name), new("VariantValue", value)]);

    private static string Text(IEnumerable<KeyValuePair<string, string>> fields) => string.Join('|', fields.Select(f =>
        f.Value.AsSpan().IndexOfAny('|', '\r', '\n') < 0
            ? $"{f.Key}={f.Value}"
            : throw new ArgumentException($"{f.Key} cannot hold a '|' or a line break in a project file: \"{f.Value}\".")));

    private static string Designator(PhysicalComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        return component.Designator;
    }

    private static void CheckNames(string designator, string uniqueIdPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(designator);
        ArgumentException.ThrowIfNullOrWhiteSpace(uniqueIdPath);
    }

    // The variations in order, each with the parameter changes listed after it (Altium's order) or for its designator.
    private List<Group> Groups()
    {
        var first = FirstValues();
        var variations = Numbered(first, "Variation", Section.GetInt("VariationCount"));
        var parameters = Numbered(first, "ParamVariation", Section.GetInt("ParamVariationCount"));
        var groups = variations.Select(v => new Group(v.Value)).ToList();
        var loose = new List<Group>();
        foreach (var (index, text) in parameters)
        {
            var designator = first.GetValueOrDefault("ParamDesignator" + index.ToString(CultureInfo.InvariantCulture)) ?? string.Empty;
            var owner = groups.Find(g => Same(new ProjectVariation(ParseFields(g.Variation!)).Designator, designator))
                ?? loose.Find(g => IsLoose(g, designator));
            if (owner is null)
                loose.Add(owner = new Group(null));
            owner.Parameters.Add((designator, text));
        }
        groups.AddRange(loose);
        return groups;
    }

    // Writes the variations back as Altium lays them out: the count, each variation followed by its parameter changes,
    // then the count of those. The section's other entries stay where they are around them.
    private void Write(List<Group> groups)
    {
        static bool IsNumbered(string key, string prefix) => key.Length > prefix.Length
            && key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && CanonicalNumber(key.AsSpan(prefix.Length)) is not null;
        static bool IsListed(string key) => IsNumbered(key, "Variation") || IsNumbered(key, "ParamVariation")
            || IsNumbered(key, "ParamDesignator") || string.Equals(key, "ParamVariationCount", StringComparison.OrdinalIgnoreCase);

        var entries = Section.Entries;
        Section.SetInt("VariationCount", groups.Count(g => g.Variation is not null));
        var at = entries.FindIndex(e => IsListed(e.Key));
        if (at < 0)
            at = entries.FindIndex(e => string.Equals(e.Key, "VariationCount", StringComparison.OrdinalIgnoreCase)) + 1;
        entries.RemoveAll(e => IsListed(e.Key));

        var written = new List<KeyValuePair<string, string>>();
        int variation = 0, parameter = 0;
        foreach (var group in groups)
        {
            if (group.Variation is not null)
                written.Add(new(string.Create(CultureInfo.InvariantCulture, $"Variation{++variation}"), group.Variation));
            foreach (var (designator, text) in group.Parameters)
            {
                written.Add(new(string.Create(CultureInfo.InvariantCulture, $"ParamVariation{++parameter}"), text));
                written.Add(new(string.Create(CultureInfo.InvariantCulture, $"ParamDesignator{parameter}"), designator));
            }
        }
        written.Add(new("ParamVariationCount", parameter.ToString(CultureInfo.InvariantCulture)));
        entries.InsertRange(at, written);
    }

    /// <summary>Writes the variations back unchanged, as any edit writes them.</summary>
    internal void Rewrite() => Write(Groups());

    // The first value of each key in the section, as ProjectSection.Get gives it (keys ignore case).
    private Dictionary<string, string> FirstValues()
    {
        var first = new Dictionary<string, string>(Section.Entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Section.Entries)
            first.TryAdd(entry.Key, entry.Value);
        return first;
    }

    // The values of the keys prefix1 .. prefix{count} that the section has, in order of their number:
    // the keys that exist are looked at, not every number up to a count read from the file.
    private static List<(int Index, string Value)> Numbered(Dictionary<string, string> first, string prefix, int count)
    {
        var numbered = new List<(int Index, string Value)>();
        if (count <= 0)
            return numbered;
        foreach (var (key, value) in first)
        {
            if (key.Length <= prefix.Length || !key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || CanonicalNumber(key.AsSpan(prefix.Length)) is not { } index || index > count)
                continue;
            numbered.Add((index, value));
        }
        numbered.Sort((a, b) => a.Index.CompareTo(b.Index));
        return numbered;
    }

    // A positive whole number written as int.ToString writes it (ASCII digits, no sign or leading zero).
    private static int? CanonicalNumber(ReadOnlySpan<char> digits)
    {
        if (digits.IsEmpty || digits[0] == '0' || digits.Length > 10)
            return null;
        long value = 0;
        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
                return null;
            value = value * 10 + (c - '0');
        }
        return value <= int.MaxValue ? (int)value : null;
    }

    // Splits a "Key=Value|Key=Value|..." entry value into ordered fields (split each segment on the
    // first '=' only, since values may themselves contain '=' — e.g. AlternatePart==Value).
    private static List<KeyValuePair<string, string>> ParseFields(string raw)
    {
        var fields = new List<KeyValuePair<string, string>>();
        foreach (var segment in raw.Split('|'))
        {
            var eq = segment.IndexOf('=');
            fields.Add(eq < 0
                ? new KeyValuePair<string, string>(segment, string.Empty)
                : new KeyValuePair<string, string>(segment[..eq], segment[(eq + 1)..]));
        }
        return fields;
    }

    /// <inheritdoc/>
    public override string ToString() => $"Variant: {Description}";
}
