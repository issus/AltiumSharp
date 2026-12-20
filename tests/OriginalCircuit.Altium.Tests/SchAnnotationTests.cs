using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary><see cref="SchDocument.Annotate"/>: Altium's default annotation, across then down, per prefix.</summary>
public sealed class SchAnnotationTests
{
    private static SchComponent Part(SchDocument sheet, string designator, int x, int y)
    {
        var part = new SchComponent { Name = "P", Location = new CoordPoint(Coord.FromMils(x), Coord.FromMils(y)) };
        part.AddParameter(new SchParameter { Name = "Designator", Value = designator });
        sheet.AddComponent(part);
        return part;
    }

    [Fact]
    public void Parts_are_numbered_in_rows_from_the_top_each_left_to_right_keeping_their_prefix()
    {
        var sheet = new SchDocument();
        var lowerLeft = Part(sheet, "C?", 1000, 1000);
        var upperRight = Part(sheet, "C?", 3000, 4000);
        var upperLeft = Part(sheet, "C?", 1000, 4000);
        var ic = Part(sheet, "IC?", 2000, 2000);

        var numbered = sheet.Annotate();

        Assert.Equal(new[] { upperLeft, upperRight, ic, lowerLeft }, numbered);
        Assert.Equal(("C1", "C2", "C3", "IC1"), (upperLeft.Designator, upperRight.Designator, lowerLeft.Designator, ic.Designator));
    }

    [Fact]
    public void Numbers_in_use_are_skipped_and_annotated_parts_kept()
    {
        var sheet = new SchDocument();
        var kept = Part(sheet, "R2", 0, 9000);
        var first = Part(sheet, "R?", 0, 8000);
        var second = Part(sheet, "R?", 0, 7000);
        var third = Part(sheet, "R?", 0, 6000);

        sheet.Annotate(new SchAnnotateOptions { Taken = new[] { "R3" } });

        Assert.Equal(("R2", "R1", "R4", "R5"), (kept.Designator, first.Designator, second.Designator, third.Designator));
        Assert.Empty(sheet.Annotate());   // nothing left to number
    }
}
