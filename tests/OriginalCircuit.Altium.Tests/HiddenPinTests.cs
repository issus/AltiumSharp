using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Hidden pins and their hidden net names: a sheet keeps the hidden flag in the pin's conglomerate byte, and a
/// library keeps the net name as a <c>HiddenNetName</c> parameter the pin owns.
/// </summary>
public sealed class HiddenPinTests
{
    private static string PinPropsLibrary => Path.Combine(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "..")),
        "TestData", "Generated", "Individual", "SchLib", "PIN_PROPS_TEST.SchLib");

    private static SchLibrary RoundTrip(SchLibrary library)
    {
        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        ms.Position = 0;
        return new SchLibReader().Read(ms);
    }

    private static SchDocument RoundTrip(SchDocument document)
    {
        using var ms = new MemoryStream();
        new SchDocWriter().Write(document, ms);
        ms.Position = 0;
        return new SchDocReader().Read(ms);
    }

    private static SchPin Pin(SchComponent component, string designator) =>
        component.Pins.Cast<SchPin>().Single(p => p.Designator == designator);

    [SkippableFact]
    public void LibraryPins_ReadTheirHiddenNetName_FromTheParameterTheyOwn()
    {
        Skip.IfNot(File.Exists(PinPropsLibrary), "Test data not available");
        var component = (SchComponent)new SchLibReader().Read(File.OpenRead(PinPropsLibrary)).Components.First();

        Assert.True(Pin(component, "13").IsHidden);
        Assert.Equal("GND", Pin(component, "13").HiddenNetName);
        Assert.Equal("VCC", Pin(component, "8").HiddenNetName);
    }

    [SkippableFact]
    public void LibraryHiddenNetNames_ChangedAddedOrCleared_AreSaved()
    {
        Skip.IfNot(File.Exists(PinPropsLibrary), "Test data not available");
        var library = new SchLibReader().Read(File.OpenRead(PinPropsLibrary));
        var component = (SchComponent)library.Components.First();
        var unnamed = component.Pins.Cast<SchPin>().First(p => string.IsNullOrEmpty(p.HiddenNetName));
        Pin(component, "13").HiddenNetName = "AGND";   // changed
        Pin(component, "8").HiddenNetName = null;      // cleared
        unnamed.HiddenNetName = "VDD";                 // added
        unnamed.IsHidden = true;
        var others = component.Pins.Cast<SchPin>().Where(p => p != unnamed && p.Designator is not ("13" or "8"))
            .ToDictionary(p => p.Designator!, p => p.HiddenNetName);

        var reread = (SchComponent)RoundTrip(library).Components.First();

        Assert.Equal("AGND", Pin(reread, "13").HiddenNetName);
        Assert.True(string.IsNullOrEmpty(Pin(reread, "8").HiddenNetName));
        Assert.Equal("VDD", Pin(reread, unnamed.Designator!).HiddenNetName);
        Assert.True(Pin(reread, unnamed.Designator!).IsHidden);
        foreach (var (designator, name) in others)
            Assert.Equal(name, Pin(reread, designator).HiddenNetName);
        // The names are pin parameters, not the component's.
        Assert.DoesNotContain(reread.Parameters.Cast<SchParameter>(), p => p.Name == "HiddenNetName" && p.OwnerIndex <= 0);
    }

    [Fact]
    public void ComponentBuiltInCode_SavesItsHiddenPinsNetName()
    {
        var library = new SchLibrary();
        var component = ComponentPlacementTests.Symbol();
        var gnd = Pin(component, "2");
        gnd.IsHidden = true;
        gnd.HiddenNetName = "GND";
        library.Add(component);

        var reread = (SchComponent)RoundTrip(library).Components.Single();

        Assert.True(Pin(reread, "2").IsHidden);
        Assert.Equal("GND", Pin(reread, "2").HiddenNetName);
        Assert.False(Pin(reread, "1").IsHidden);
        Assert.Null(Pin(reread, "1").HiddenNetName);

        // Saving again writes the same record.
        var again = (SchComponent)RoundTrip(RoundTrip(library)).Components.Single();
        Assert.Equal("GND", Pin(again, "2").HiddenNetName);
        Assert.Single(again.Parameters.Cast<SchParameter>(), p => p.Name == "HiddenNetName");
    }

    [Fact]
    public void SheetPins_KeepTheirHiddenFlag()
    {
        var document = new SchDocument();
        var symbol = ComponentPlacementTests.Symbol();
        Pin(symbol, "2").IsHidden = true;
        Pin(symbol, "2").HiddenNetName = "GND";
        document.PlaceComponent(symbol, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)), new SchPlacementOptions { Designator = "R1" });

        var placed = (SchComponent)RoundTrip(document).Components.Single();

        Assert.True(Pin(placed, "2").IsHidden);
        Assert.Equal("GND", Pin(placed, "2").HiddenNetName);
        Assert.False(Pin(placed, "1").IsHidden);
    }

    [SkippableFact]
    public void PlacingALibrarySymbol_KeepsHiddenNetNamesOnThePins()
    {
        Skip.IfNot(File.Exists(PinPropsLibrary), "Test data not available");
        var symbol = (SchComponent)new SchLibReader().Read(File.OpenRead(PinPropsLibrary)).Components.First();
        var document = new SchDocument();
        var placed = document.PlaceComponent(symbol, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)), new SchPlacementOptions { Designator = "U1" });

        Assert.DoesNotContain(placed.Parameters.Cast<SchParameter>(), p => p.Name == "HiddenNetName");
        Assert.Equal("GND", Pin(placed, "13").HiddenNetName);

        var reread = (SchComponent)RoundTrip(document).Components.Single();
        Assert.True(Pin(reread, "13").IsHidden);
        Assert.Equal("GND", Pin(reread, "13").HiddenNetName);
        Assert.DoesNotContain(reread.Parameters.Cast<SchParameter>(), p => p.Name == "HiddenNetName");
    }
}
