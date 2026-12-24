using System.Text;
using OpenMcdf;
using OriginalCircuit.Altium.Diagnostics;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Rendering;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// Sheets made from a template (<c>.SchDot</c>). The expected records are those of sheets Altium Designer made from a
/// template with the same kinds of object: the template record, the template's objects owned by it and numbered within
/// it, then the template's parameters, numbered on the sheet after the template.
/// </summary>
public sealed class SchSheetTemplateTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("schdot");

    public void Dispose() => _folder.Delete(recursive: true);

    private static CoordPoint Mils(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));

    // A template drawn as one is in Altium: a border, a title field, a logo and a caption, in that drawing order, on a
    // sheet with a size and fonts of its own.
    private static SchDocument Template()
    {
        var template = new SchDocument();
        var font = template.AddFont("Arial", 24, bold: true);
        template.SheetSettings!["UseCustomSheet"] = "T";
        template.SheetSettings["CustomX"] = "1653";
        template.SheetSettings["CustomY"] = "1169";
        template.SheetSettings.Remove("BorderOn");
        template.SheetSettings.Remove("TitleBlockOn");
        template.AddPrimitive(new SchLine { Start = Mils(200, 200), End = Mils(16300, 200) });
        template.AddPrimitive(new SchLabel { Text = "=Title", Location = Mils(12790, 700), FontId = font });
        template.AddPrimitive(new SchLabel { Text = "TITLE", Location = Mils(12760, 1000) });
        template.AddPrimitive(new SchImage
        {
            Corner1 = Mils(15200, 1240), Corner2 = Mils(16300, 1570), Filename = @"\\server\Logo\Logo.png",
            EmbedImage = true, ImageData = [1, 2, 3, 4],
        });
        template.AddPrimitive(new SchParameter { Name = "Engineer", Value = "J. SMITH", IsVisible = false });
        template.AddPrimitive(new SchParameter { Name = "Title", Value = "*", IsVisible = false });
        template.AddPrimitive(new SchParameter { Name = "CHK_DATE", Value = "--/--/--", IsVisible = false });
        return template;
    }

    private async Task<string> Save(SchDocument document, string name = "Company A3.SchDot")
    {
        var path = Path.Combine(_folder.FullName, name);
        await document.SaveAsync(path);
        return path;
    }

    private static async Task<SchDocument> Resave(SchDocument document)
    {
        using var ms = new MemoryStream();
        await document.SaveAsync(ms);
        ms.Position = 0;
        return (SchDocument)await AltiumLibrary.OpenSchDocAsync(ms);
    }

    // The records of a sheet's FileHeader, read without the library.
    private static async Task<List<Dictionary<string, string>>> Records(SchDocument document)
    {
        using var ms = new MemoryStream();
        await document.SaveAsync(ms);
        ms.Position = 0;
        using var root = RootStorage.Open(ms, StorageModeFlags.LeaveOpen);
        using var stream = root.OpenStream("FileHeader");
        using var reader = new BinaryReader(stream);
        var records = new List<Dictionary<string, string>>();
        while (stream.Position < stream.Length)
        {
            var text = Encoding.Latin1.GetString(reader.ReadBytes(reader.ReadInt32() & 0xFFFFFF)).TrimEnd('\0');
            records.Add(text.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
                .ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : string.Empty));
        }
        return records.Skip(1).ToList();
    }

    [Fact]
    public async Task SheetHasTheTemplatesGraphicsApartFromItsOwnObjects()
    {
        var path = await Save(Template());

        var sheet = await Resave(await AltiumLibrary.CreateSchDocFromTemplateAsync(path));

        var template = Assert.Single(sheet.Templates);
        Assert.Equal(path, template.FileName);
        Assert.Equal(4, template.OwnedPrimitives.Count);
        Assert.Empty(sheet.Labels);
        Assert.Empty(sheet.Lines);
        Assert.Empty(sheet.Images);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, Assert.Single(template.OwnedPrimitives.OfType<SchImage>()).ImageData);
        Assert.Equal(path, sheet.SheetInfo.TemplateFileName);
        Assert.Equal("J. SMITH", Assert.Single(sheet.Parameters, p => p.Name == "Engineer").Value);
        Assert.Equal("--/--/--", Assert.Single(sheet.Parameters, p => p.Name == "CHK_DATE").Value);
    }

    [Fact]
    public async Task FontsStayThoseTheTemplatesTextRefersTo()
    {
        var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync(await Save(Template()));
        var added = sheet.AddFont("Courier New", 9);

        sheet = await Resave(sheet);

        var title = sheet.Templates[0].OwnedPrimitives.OfType<SchLabel>().Single(l => l.Text == "=Title");
        var font = sheet.Fonts.Single(f => f.FontId == title.FontId);
        Assert.Equal(("Arial", 24d, true), (font.Name, font.Size, font.Bold));
        Assert.Equal("Courier New", sheet.Fonts.Single(f => f.FontId == added).Name);
    }

    [Fact]
    public async Task RecordsAreLaidOutAsAltiumLaysThemOut()
    {
        var path = await Save(Template());
        var records = await Records(await AltiumLibrary.CreateSchDocFromTemplateAsync(path));

        var settings = records[0].Keys.ToList();
        Assert.Equal("31", records[0]["RECORD"]);
        Assert.Equal("1653", records[0]["CustomX"]);
        Assert.Equal("T", records[0]["ShowTemplateGraphics"]);
        Assert.Equal(path, records[0]["TemplateFileName"]);
        Assert.Equal(["ShowTemplateGraphics", "TemplateFileName", "Display_Unit"],
            settings.Skip(settings.IndexOf("ShowTemplateGraphics")).Take(3));

        Assert.Equal(["RECORD=39", "IsNotAccesible=T", "OwnerPartId=-1", $"FileName={path}"],
            records[1].Select(p => $"{p.Key}={p.Value}"));

        var graphics = records.Skip(2).Take(4).ToList();
        Assert.All(graphics, r => Assert.Equal("1", r["OwnerIndex"]));
        Assert.Equal(["0", "1", "2", "3"], graphics.Select(r => r.GetValueOrDefault("IndexInSheet", "0")));

        var parameters = records.Skip(6).ToList();
        Assert.All(parameters, r => Assert.Equal("41", r["RECORD"]));
        Assert.DoesNotContain(parameters, r => r.ContainsKey("OwnerIndex"));
        Assert.Equal(Enumerable.Range(1, parameters.Count).Select(i => $"{i}"), parameters.Select(r => r["IndexInSheet"]));
        Assert.Single(parameters, r => r["Name"] == "Title");
    }

    [Fact]
    public async Task GraphicsKeepTheTemplatesDrawingOrder()
    {
        // A label added to a template read from a file is its last object, after the line and the logo.
        var template = await Resave(Template());
        template.AddPrimitive(new SchLabel { Text = "LAST", Location = Mils(500, 500) });
        var path = await Save(template);

        var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync(path);

        Assert.Equal(["=Title", "TITLE", nameof(SchLine), nameof(SchImage), "LAST"],
            sheet.Templates[0].OwnedPrimitives.Select(o => o is SchLabel l ? l.Text : o.GetType().Name));
    }

    [Fact]
    public async Task TwoSheetsFromOneTemplateShareNoIds()
    {
        var path = await Save(Template());
        var first = (await Records(await AltiumLibrary.CreateSchDocFromTemplateAsync(path))).Select(Id);
        var second = (await Records(await AltiumLibrary.CreateSchDocFromTemplateAsync(path))).Select(Id);

        Assert.Empty(first.Intersect(second).OfType<string>());

        static string? Id(Dictionary<string, string> record) => record.GetValueOrDefault("UniqueID");
    }

    [Fact]
    public async Task TemplateDrawnOnASheetWithATemplateGivesOneTemplate()
    {
        var inner = await AltiumLibrary.CreateSchDocFromTemplateAsync(await Save(Template(), "Inner.SchDot"));
        inner.SheetSettings!["TemplateVaultGUID"] = "11111111-2222-3333-4444-555555555555";
        inner.AddPrimitive(new SchLabel { Text = "EXTRA", Location = Mils(500, 500) });
        var outer = await Save(inner, "Outer.SchDot");

        var sheet = await Resave(await AltiumLibrary.CreateSchDocFromTemplateAsync(outer));

        var template = Assert.Single(sheet.Templates);
        Assert.Equal(outer, template.FileName);
        Assert.Equal(outer, sheet.SheetInfo.TemplateFileName);
        Assert.False(sheet.SheetSettings!.ContainsKey("TemplateVaultGUID"));
        Assert.Equal(5, template.OwnedPrimitives.Count);
        Assert.Empty(sheet.Labels);
    }

    [Fact]
    public async Task ObjectsAndParametersCanBeAddedAndTheSheetEditedAgain()
    {
        var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync(await Save(Template()));
        sheet.Parameters.OfType<SchParameter>().Single(p => p.Name == "Title").Value = "Power Supply";
        var wire = new SchWire();
        wire.AddVertex(Mils(1000, 1000));
        wire.AddVertex(Mils(2000, 1000));
        sheet.AddPrimitive(wire);

        var loaded = await Resave(sheet);
        loaded.AddPrimitive(new SchLabel { Text = "NOTE", Location = Mils(3000, 3000) });
        loaded = await Resave(loaded);

        Assert.Equal("Power Supply", loaded.Parameters.Single(p => p.Name == "Title").Value);
        Assert.Single(loaded.Wires);
        Assert.Equal("NOTE", Assert.Single(loaded.Labels).Text);
        Assert.Equal(4, Assert.Single(loaded.Templates).OwnedPrimitives.Count);
    }

    [Fact]
    public async Task TitleBlockIsDrawnOnceWithTheSheetsParameters()
    {
        var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync(await Save(Template()));
        sheet.Parameters.OfType<SchParameter>().Single(p => p.Name == "Title").Value = "Power Supply";

        using var ms = new MemoryStream();
        await new Altium.Rendering.Svg.SvgRenderer().RenderAsync(sheet, ms, new RenderOptions { Width = 1600, Height = 1200 });
        var svg = Encoding.UTF8.GetString(ms.ToArray());

        Assert.Equal(2, svg.Split("Power Supply").Length);
        Assert.Equal(2, svg.Split(">TITLE<").Length);
    }

    [Fact]
    public async Task StreamTemplateRecordsTheNameGiven()
    {
        // A name Windows-1252 cannot hold is stored in UTF-8 too.
        const string name = @"C:\Šablony\図面 A3.SchDot";
        using var stream = File.OpenRead(await Save(Template()));

        var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync(stream, name);
        Assert.True(stream.CanRead);
        var loaded = await Resave(sheet);

        Assert.Equal(name, loaded.Templates[0].FileName);
        Assert.Equal(name, SheetTemplateName(await Records(sheet)));

        static string SheetTemplateName(List<Dictionary<string, string>> records) =>
            Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(records[0]["%UTF8%TemplateFileName"]));
    }

    [Fact]
    public async Task FileThatIsNotASheetIsRefused()
    {
        var library = new SchLibrary();
        library.Add(new SchComponent { Name = "PART" });
        var path = Path.Combine(_folder.FullName, "Library.SchLib");
        await library.SaveAsync(path);

        await Assert.ThrowsAsync<AltiumCorruptFileException>(async () =>
            await AltiumLibrary.CreateSchDocFromTemplateAsync(path));
    }
}
