using System.Text;
using OpenMcdf;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Rendering;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Models.Sch;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Schematic line widths: Altium stores LINEWIDTH as 0=Smallest, 1=Small, 2=Medium, 3=Large (TSize eZeroSize,
/// eSmall, eMedium, eLarge), and draws Small, Medium and Large at 1, 3 and 5 mils.
/// </summary>
public sealed class SchLineWidthTests
{
    private static string GetTestDataPath()
    {
        var current = Directory.GetCurrentDirectory();
        var root = Path.GetFullPath(Path.Combine(current, "..", "..", "..", "..", ".."));
        return Path.Combine(root, "TestData");
    }

    [Fact]
    public void AltiumLibrary_ReadsEachLineWidthAsAltiumNamesIt()
    {
        // LINESTYLE_TEST was made by Altium Designer from a script that places Small, Medium and Large lines (eSmall,
        // eMedium, eLarge) in each of three styles, then three Small rectangles.
        var path = Path.Combine(GetTestDataPath(), "Generated", "Individual", "SchLib", "LINESTYLE_TEST.SchLib");
        using var file = File.OpenRead(path);
        var library = (SchLibrary)new SchLibReader().Read(file);
        var component = library.Components.Single();

        var lineWidths = component.Lines.Cast<SchLine>().Select(l => l.Width).ToList();
        Assert.Equal(
            new[]
            {
                SchLineWidth.Small, SchLineWidth.Medium, SchLineWidth.Large,
                SchLineWidth.Small, SchLineWidth.Medium, SchLineWidth.Large,
                SchLineWidth.Small, SchLineWidth.Medium, SchLineWidth.Large
            },
            lineWidths);
        Assert.All(component.Rectangles.Cast<SchRectangle>(), r => Assert.Equal(SchLineWidth.Small, r.LineWidth));
    }

    [Fact]
    public void AltiumLibrary_ReadsEllipticalArcWidthAsAltiumNamesIt()
    {
        // ELLIPSE_ARC_TEST's script places its three elliptical arcs with eMedium.
        var path = Path.Combine(GetTestDataPath(), "Generated", "Individual", "SchLib", "ELLIPSE_ARC_TEST.SchLib");
        using var file = File.OpenRead(path);
        var component = (SchComponent)((SchLibrary)new SchLibReader().Read(file)).Components.Single();

        Assert.Equal(3, component.EllipticalArcs.Count);
        Assert.All(component.EllipticalArcs, a => Assert.Equal(SchLineWidth.Medium, a.LineWidth));
    }

    [Theory]
    [InlineData(SchLineWidth.Smallest, null)]
    [InlineData(SchLineWidth.Small, "1")]
    [InlineData(SchLineWidth.Medium, "2")]
    [InlineData(SchLineWidth.Large, "3")]
    public void Writer_StoresLineWidthAsAltiumIndex(SchLineWidth width, string? expected)
    {
        var library = new SchLibrary();
        var component = new SchComponent { Name = "TEST", PartCount = 1 };
        component.AddLine(SchLine.Create().From(Coord.Zero, Coord.Zero).To(Coord.FromMils(100), Coord.Zero).Width(width));
        component.AddRectangle(SchRectangle.Create()
            .From(Coord.Zero, Coord.Zero).To(Coord.FromMils(100), Coord.FromMils(100)).LineWidth(width));
        component.AddEllipticalArc(SchEllipticalArc.Create()
            .At(Coord.Zero, Coord.Zero).Radii(Coord.FromMils(100), Coord.FromMils(50)).LineWidth(width));
        library.Add(component);

        var records = WrittenRecords(library);

        Assert.Equal(expected, records.Single(r => r.GetValueOrDefault("RECORD") == "13").GetValueOrDefault("LINEWIDTH"));
        Assert.Equal(expected, records.Single(r => r.GetValueOrDefault("RECORD") == "14").GetValueOrDefault("LINEWIDTH"));
        var ellipticalArc = records.Single(r => r.GetValueOrDefault("RECORD") == "11");
        Assert.Equal(expected, ellipticalArc.GetValueOrDefault("LINEWIDTH"));
        Assert.False(ellipticalArc.ContainsKey("LINEWIDTH_FRAC"));

        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        ms.Position = 0;
        var readBack = (SchComponent)((SchLibrary)new SchLibReader().Read(ms)).Components.Single();
        Assert.Equal(width, ((SchLine)readBack.Lines.Single()).Width);
        Assert.Equal(width, ((SchRectangle)readBack.Rectangles.Single()).LineWidth);
        Assert.Equal(width, readBack.EllipticalArcs.Single().LineWidth);
    }

    [Fact]
    public void NewObjects_HaveAltiumDefaultWidths()
    {
        Assert.Equal(SchLineWidth.Small, new SchLine().Width);
        Assert.Equal(SchLineWidth.Smallest, new SchRectangle().LineWidth);
        Assert.Equal(SchLineWidth.Small, new SchEllipticalArc().LineWidth);
    }

    [Theory]
    [InlineData(SchLineWidth.Smallest, 0.0)]
    [InlineData(SchLineWidth.Small, 1.0)]
    [InlineData(SchLineWidth.Medium, 3.0)]
    [InlineData(SchLineWidth.Large, 5.0)]
    public void Interface_ReportsTheWidthTheLineIsDrawnAt(SchLineWidth width, double mils)
    {
        ISchLine line = new SchLine { Width = width };
        ISchRectangle rect = new SchRectangle { LineWidth = width };

        Assert.Equal(mils, line.Width.ToMils(), 6);
        Assert.Equal(mils, rect.LineWidth.ToMils(), 6);
    }

    [Fact]
    public void Interface_IndexBasedPrimitivesUseTheSameWidths()
    {
        Assert.Equal(0.0, ((ISchArc)new SchArc { LineWidth = 0 }).LineWidth.ToMils(), 6);
        Assert.Equal(1.0, ((ISchArc)new SchArc { LineWidth = 1 }).LineWidth.ToMils(), 6);
        Assert.Equal(3.0, ((ISchPolyline)new SchPolyline { LineWidth = 2 }).LineWidth.ToMils(), 6);
        Assert.Equal(5.0, ((ISchWire)new SchWire { LineWidth = 3 }).LineWidth.ToMils(), 6);
    }

    [Fact]
    public void Renderer_DrawsEachWidthAtItsRealWidthWithAOnePixelFloor()
    {
        // 1 px per mil.
        var transform = new CoordTransform { Scale = 1.0 / Coord.FromMils(1).ToRaw() };

        Assert.Equal(1.0, transform.MapLineWidth(SchLineWidth.Smallest), 6);
        Assert.Equal(1.0, transform.MapLineWidth(SchLineWidth.Small), 6);
        Assert.Equal(3.0, transform.MapLineWidth(SchLineWidth.Medium), 6);
        Assert.Equal(5.0, transform.MapLineWidth(SchLineWidth.Large), 6);

        // Zoomed in to 10 px per mil, a hairline stays one pixel while the others grow.
        transform.Scale *= 10;
        Assert.Equal(1.0, transform.MapLineWidth(SchLineWidth.Smallest), 6);
        Assert.Equal(10.0, transform.MapLineWidth(SchLineWidth.Small), 6);
        Assert.Equal(50.0, transform.MapLineWidth(SchLineWidth.Large), 6);
    }

    // Every parameter record in the written library's component Data stream, keyed by upper-cased name.
    private static List<Dictionary<string, string>> WrittenRecords(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        ms.Position = 0;

        byte[] data;
        using (var root = RootStorage.Open(ms, StorageModeFlags.LeaveOpen))
        using (var stream = root.OpenStorage("TEST").OpenStream("Data"))
        {
            data = new byte[stream.Length];
            stream.ReadExactly(data);
        }

        var text = Encoding.Latin1.GetString(data);
        return text.Split('\0')
            .Where(s => s.Contains("|RECORD=", StringComparison.Ordinal))
            .Select(s => s[s.IndexOf('|')..]
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(kv => kv.Split('=', 2))
                .Where(kv => kv.Length == 2)
                .GroupBy(kv => kv[0].ToUpperInvariant())
                .ToDictionary(g => g.Key, g => g.First()[1]))
            .ToList();
    }
}
