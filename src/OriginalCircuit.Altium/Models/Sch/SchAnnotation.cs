using System.Globalization;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>How <see cref="SchDocument.Annotate"/> numbers a sheet's parts.</summary>
public sealed class SchAnnotateOptions
{
    /// <summary>
    /// Designators already taken elsewhere, on the project's other sheets, say: numbers they hold are not given out.
    /// </summary>
    public IEnumerable<string>? Taken { get; init; }

    /// <summary>The first number to give each prefix: 1 by default.</summary>
    public int StartIndex { get; init; } = 1;
}

/// <summary>Numbers a sheet's unannotated parts, as Altium's Annotate Schematics does with its default settings.</summary>
internal static class SchAnnotation
{
    public static IReadOnlyList<SchComponent> Annotate(SchDocument sheet, SchAnnotateOptions? options)
    {
        options ??= new SchAnnotateOptions();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var designator in sheet.Components.OfType<SchComponent>().Select(c => c.Designator).Concat(options.Taken ?? []))
            if (!string.IsNullOrEmpty(designator) && !designator.EndsWith('?'))
                taken.Add(designator);

        // Across then down: rows from the top of the sheet, each from left to right (Altium's default order).
        var unannotated = sheet.Components.OfType<SchComponent>()
            .Where(c => c.Designator is { Length: > 1 } d && d.EndsWith('?'))
            .OrderByDescending(c => c.Location.Y.ToRaw())
            .ThenBy(c => c.Location.X.ToRaw())
            .ToList();
        var next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in unannotated)
        {
            var prefix = component.Designator![..^1];
            var number = next.TryGetValue(prefix, out var n) ? n : options.StartIndex;
            while (taken.Contains(prefix + number.ToString(CultureInfo.InvariantCulture)))
                number++;
            var designator = prefix + number.ToString(CultureInfo.InvariantCulture);
            component.FindParameter("Designator")!.Value = designator;
            taken.Add(designator);
            next[prefix] = number + 1;
        }
        return unannotated;
    }
}
