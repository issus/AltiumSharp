using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Serialization;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// Makes a new sheet from a schematic template (<c>.SchDot</c>), as Altium Designer does. A template is itself a
/// schematic sheet, on which the border and title block are ordinary objects. A sheet that uses it holds them under a
/// template record (<see cref="SchTemplate"/>), takes the template's sheet settings (size, zones, grids, fonts), names
/// the template in them, and has the template's parameters as its own.
/// </summary>
internal static class SchSheetTemplates
{
    // The sheet settings that say which template a sheet uses. A template that was drawn on a sheet with a template of
    // its own has them too.
    private static readonly HashSet<string> TemplateKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ShowTemplateGraphics", "TemplateFileName", "%UTF8%TemplateFileName", "TemplateVaultGUID", "TemplateItemGUID",
        "TemplateRevisionGUID", "TemplateVaultHRID", "TemplateRevisionHRID",
    };

    // The settings that identify the template file itself as an item released to a vault, which the new sheet is not.
    private static readonly HashSet<string> ReleaseKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "ReleaseVaultGUID", "ReleaseItemGUID", "ItemRevisionGUID", "PropsVaultGUID", "PropsRevisionGUID",
    };

    // The settings Altium Designer writes after the template's.
    private static readonly HashSet<string> KeysAfterTemplate = new(StringComparer.OrdinalIgnoreCase)
    {
        "Display_Unit", "ReferenceZoneStyle", "FileVersionInfo",
    };

    /// <summary>
    /// Makes a new sheet from a template. The template's objects are moved to the sheet, so
    /// <paramref name="template"/> must not be used afterwards.
    /// </summary>
    /// <param name="template">The template, as read from its file.</param>
    /// <param name="templateFileName">The template's path, which the sheet records.</param>
    /// <exception cref="AltiumCorruptFileException">The file has no sheet settings, so it is not a sheet.</exception>
    public static SchDocument NewSheet(SchDocument template, string templateFileName)
    {
        if (template.SheetSettings is not { Count: > 0 } settings)
            throw new AltiumCorruptFileException("The file is not a schematic template: it has no sheet settings.",
                filePath: templateFileName);

        var sheet = new SchDocument
        {
            SheetSettings = Settings(settings, templateFileName),
            Fonts = template.Fonts,
            SystemFont = template.SystemFont,
            Diagnostics = template.Diagnostics,
        };

        var applied = new SchTemplate { FileName = templateFileName, IsNotAccessible = true };
        sheet.AddPrimitive(applied);
        foreach (var model in Objects(template))
        {
            GiveNewUniqueId(model);
            if (IsTemplateGraphic(model))
                applied.AddPrimitive(model);
            else
                sheet.AddPrimitive(model);
        }
        sheet.OpaqueRecords.AddRange(template.OpaqueRecords);
        return sheet;
    }

    private static Dictionary<string, string> Settings(Dictionary<string, string> template, string templateFileName)
    {
        var settings = template
            .Where(p => !TemplateKeys.Contains(p.Key.TrimStart('|')) && !ReleaseKeys.Contains(p.Key.TrimStart('|')))
            .ToList();

        var added = new List<KeyValuePair<string, string>> { new("ShowTemplateGraphics", "T") };
        if (SchDocRecords.NeedsUtf8(templateFileName))
            added.Add(new("%UTF8%TemplateFileName", AltiumEncoding.EncodeUtf8ParameterValue(templateFileName)));
        added.Add(new("TemplateFileName", templateFileName));

        var at = settings.FindIndex(p => KeysAfterTemplate.Contains(p.Key));
        settings.InsertRange(at >= 0 ? at : settings.Count, added);
        return new Dictionary<string, string>(settings, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The objects on a template, in the order of their records, which is the order they are drawn in. The graphics of
    /// a template it was itself drawn on count as its own.
    /// </summary>
    private static List<object> Objects(SchDocument template)
    {
        var objects = template.Templates.SelectMany(t => t.OwnedPrimitives)
            .Concat(SchDocWriter.TopLevelObjects(template).Where(o => o is not SchTemplate))
            .Concat(template.HarnessConnectors).Concat(template.SignalHarnesses)
            .ToList();
        if (template.ReadOrderedRecords is not { } records)
            return objects;

        var order = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        foreach (var record in records)
            order.TryAdd(record.Model, order.Count);
        return objects.OrderBy(o => order.GetValueOrDefault(o, int.MaxValue)).ToList();
    }

    // Parameters belong to the sheet. So do the objects that hold others, which a template record cannot own.
    private static bool IsTemplateGraphic(object model) => model is not (SchParameter or SchComponent or SchSheetSymbol
        or SchSheetEntry or SchParameterSet or SchBlanket or SchHarnessConnector or SchSignalHarness);

    // Two sheets made from one template must not share ids. An object stored without one stays without.
    private static void GiveNewUniqueId(object model)
    {
        switch (model)
        {
            case ISchComponentChild { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchComponent { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchBus { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchBusEntry { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchPort { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchNoErc { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchNote { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchHyperlink { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchCompileMask { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchSheetSymbol { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchParameterSet { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchBlanket { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchHarnessConnector { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
            case SchSignalHarness { UniqueId.Length: > 0 } o: o.UniqueId = AltiumUniqueId.New(); break;
        }
    }
}
