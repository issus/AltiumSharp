using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// <see cref="SchDocument.ConnectPower"/> and <see cref="SchDocument.ConnectNetLabel"/>: a stub wire out along the pin
/// and a power port or net label at its end, on the pin's net.
/// </summary>
public sealed class SchPinConnectionTests
{
    private static CoordPoint At(int x, int y) => new(Coord.FromMils(x), Coord.FromMils(y));

    // U1: a 100 mil body with 200 mil pins IN (1, left), OUT (2, right), EN (3, up) and GND (4, down).
    private static (SchDocument Sheet, SchComponent Part) Sheet()
    {
        var sheet = new SchDocument();
        var part = new SchComponent { Name = "LDO", CurrentPartId = 1, PartCount = 1 };
        part.AddParameter(new SchParameter { Name = "Designator", Value = "U1" });
        foreach (var (designator, name, x, y, orientation) in new[]
        {
            ("1", "IN", 1000, 1000, PinOrientation.Left), ("2", "OUT", 1100, 1000, PinOrientation.Right),
            ("3", "EN", 1050, 1050, PinOrientation.Up), ("4", "GND", 1050, 950, PinOrientation.Down),
        })
            part.AddPin(SchPin.Create(designator).WithName(name).At(Coord.FromMils(x), Coord.FromMils(y))
                .Length(Coord.FromMils(200)).Orient(orientation).Build());
        sheet.AddComponent(part);
        return (sheet, part);
    }

    private static string NetOf(SchDocument sheet, string pin) =>
        SchematicNetlistBuilder.Build(sheet).NetForPin("U1", pin)!.Name;

    [Fact]
    public void A_power_port_goes_at_the_end_of_a_wire_out_along_the_pin_pointing_away()
    {
        var (sheet, part) = Sheet();

        var vin = sheet.ConnectPower(part, "IN", "VIN");
        var gnd = sheet.ConnectPower(part, "4", "GND");
        var en = sheet.ConnectPower(part, "EN", "VIN", new SchConnectOptions { StubLength = Coord.FromMils(100), PowerStyle = PowerPortStyle.Arrow });

        // IN's end is at x 800; the wire runs 200 mil on, to 600.
        Assert.Equal((At(600, 1000), 180.0, PowerPortStyle.Bar), (vin.Location, vin.Rotation, vin.Style));
        Assert.Equal((At(1050, 550), 270.0, PowerPortStyle.PowerGround), (gnd.Location, gnd.Rotation, gnd.Style));
        Assert.Equal((At(1050, 1350), 90.0, PowerPortStyle.Arrow), (en.Location, en.Rotation, en.Style));
        Assert.Contains(sheet.Wires.OfType<SchWire>(), w => w.Vertices.SequenceEqual(new[] { At(800, 1000), At(600, 1000) }));

        Assert.Equal("VIN", NetOf(sheet, "1"));
        Assert.Equal("VIN", NetOf(sheet, "3"));
        Assert.Equal("GND", NetOf(sheet, "4"));
    }

    [Fact]
    public void A_net_label_sits_on_a_wire_long_enough_for_it_reading_left_to_right_or_upwards()
    {
        var (sheet, part) = Sheet();

        var right = sheet.ConnectNetLabel(part, "OUT", "VOUT_SENSE");
        var left = sheet.ConnectNetLabel(part, "IN", "A");
        var down = sheet.ConnectNetLabel(part, "GND", "RETURN");

        // OUT's end is at x 1300: the label starts just off it and its wire is long enough for ten characters.
        Assert.Equal((At(1350, 1000), 0), (right.Location, right.Orientation));
        var wire = sheet.Wires.OfType<SchWire>().Single(w => w.Vertices[0] == At(1300, 1000));
        Assert.True(wire.Vertices[1].X - wire.Vertices[0].X >= Coord.FromMils(600));
        Assert.Equal(0, (wire.Vertices[1].X - wire.Vertices[0].X).ToRaw() % Coord.FromMils(100).ToRaw());
        // A short name keeps the 200 mil stub; on a left pin the label starts at the wire's free end.
        Assert.Equal((At(600, 1000), 0), (left.Location, left.Orientation));
        // Down: turned to read upwards from the free end.
        Assert.Equal(1, down.Orientation);
        Assert.Equal(Coord.FromMils(1050), down.Location.X);

        Assert.Equal("VOUT_SENSE", NetOf(sheet, "2"));
        Assert.Equal("A", NetOf(sheet, "1"));
        Assert.Equal("RETURN", NetOf(sheet, "4"));
    }

    [Fact]
    public void Pins_are_found_by_designator_then_by_name()
    {
        var (sheet, part) = Sheet();

        Assert.Equal("1", sheet.FindPin(part, "IN").Designator);
        Assert.Equal("GND", sheet.FindPin(part, "4").Name);
        Assert.Contains("no pin VCC", Assert.Throws<ArgumentException>(() => sheet.FindPin(part, "VCC")).Message, StringComparison.Ordinal);

        part.AddPin(SchPin.Create("5").WithName("GND").At(Coord.FromMils(0), Coord.FromMils(0)).Build());
        Assert.Contains("more than one pin GND", Assert.Throws<ArgumentException>(() => sheet.FindPin(part, "GND")).Message, StringComparison.Ordinal);
        Assert.Equal("4", sheet.FindPin(part, "4").Designator);
    }
}
