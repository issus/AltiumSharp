using OriginalCircuit.Altium.Connectivity;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/schematics.md: a two-resistor divider drawn from a library and checked.</summary>
public sealed class SchematicRecipes : AgentGuideTest
{
    private static CoordPoint Mils(double x, double y) => new(Coord.FromMils(x), Coord.FromMils(y));

    // A library as an agent would meet one: a resistor (pin tips 100 mil outside a 400 x 100 mil body) and a
    // two-part NAND gate package.
    private async Task<string> PassivesLibrary()
    {
        var resistor = new SchComponent { Name = "RESISTOR", Description = "Resistor", DesignatorPrefix = "R", PartCount = 1 };
        resistor.AddRectangle(new SchRectangle { Corner1 = Mils(0, -50), Corner2 = Mils(400, 50), OwnerPartId = 1 });
        resistor.AddPin(new SchPin { Name = "1", Designator = "1", Location = Mils(0, 0), Length = Coord.FromMils(100), Orientation = PinOrientation.Left, OwnerPartId = 1 });
        resistor.AddPin(new SchPin { Name = "2", Designator = "2", Location = Mils(400, 0), Length = Coord.FromMils(100), Orientation = PinOrientation.Right, OwnerPartId = 1 });
        resistor.AddParameter(new SchParameter { Name = "Designator", Value = "R?", IsVisible = true, Location = Mils(0, 100) });
        resistor.AddParameter(new SchParameter { Name = "Comment", Value = "10k", IsVisible = true, Location = Mils(0, -150) });

        var gate = new SchComponent { Name = "74HC00", Description = "Quad NAND", DesignatorPrefix = "U", PartCount = 2 };
        for (var part = 1; part <= 2; part++)
        {
            gate.AddRectangle(new SchRectangle { Corner1 = Mils(0, -100), Corner2 = Mils(300, 100), OwnerPartId = part });
            var first = (part - 1) * 3;
            gate.AddPin(new SchPin { Name = "A", Designator = $"{first + 1}", Location = Mils(0, 50), Length = Coord.FromMils(200), Orientation = PinOrientation.Left, OwnerPartId = part });
            gate.AddPin(new SchPin { Name = "B", Designator = $"{first + 2}", Location = Mils(0, -50), Length = Coord.FromMils(200), Orientation = PinOrientation.Left, OwnerPartId = part });
            gate.AddPin(new SchPin { Name = "Y", Designator = $"{first + 3}", Location = Mils(300, 0), Length = Coord.FromMils(200), Orientation = PinOrientation.Right, OwnerPartId = part, ElectricalType = PinElectricalType.Output });
        }
        gate.AddParameter(new SchParameter { Name = "Designator", Value = "U?", IsVisible = true, Location = Mils(0, 150) });

        var library = new SchLibrary();
        library.Add(resistor);
        library.Add(gate);
        await library.SaveAsync(Output("Passives.SchLib"));
        return Output("Passives.SchLib");
    }

    [Fact]
    public async Task Draw_wire_label_and_check_a_divider()
    {
        await PassivesLibrary();

        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Passives.SchLib"));
        var resistor = symbols["RESISTOR"]!;

        var sheet = new SchDocument();
        var r1 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(3000)),
            new SchPlacementOptions { Designator = "R1", Orientation = 3, SourceLibraryName = "Passives.SchLib" });
        var r2 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(2300)),
            new SchPlacementOptions { Designator = "R2", Orientation = 3, SourceLibraryName = "Passives.SchLib" });

        Assert.Equal(2, sheet.Components.Count);
        Assert.Equal("R1", r1.Designator);
        Assert.Equal("RESISTOR", r1.LibReference);

        static CoordPoint PinTip(SchPin pin) => pin.Orientation switch
        {
            PinOrientation.Right => new CoordPoint(pin.Location.X + pin.Length, pin.Location.Y),
            PinOrientation.Left => new CoordPoint(pin.Location.X - pin.Length, pin.Location.Y),
            PinOrientation.Up => new CoordPoint(pin.Location.X, pin.Location.Y + pin.Length),
            _ => new CoordPoint(pin.Location.X, pin.Location.Y - pin.Length),
        };

        static SchPin Pin(SchComponent part, string designator) => part.Pins.Cast<SchPin>()
            .First(p => p.Designator == designator && (p.OwnerPartId <= 0 || p.OwnerPartId == part.CurrentPartId));

        // Turned a quarter turn clockwise, pin 1 points up from the location and pin 2 down from 400 mil below it.
        Assert.Equal(Mils(1000, 3100), PinTip(Pin(r1, "1")));
        Assert.Equal(Mils(1000, 2500), PinTip(Pin(r1, "2")));

        var mid = PinTip(Pin(r1, "2"));
        var lower = PinTip(Pin(r2, "1"));
        sheet.AddPrimitive(SchWire.Create()
            .From(mid.X, mid.Y)
            .To(lower.X, lower.Y)
            .Build());

        var top = PinTip(Pin(r1, "1"));
        var bottom = PinTip(Pin(r2, "2"));
        sheet.AddPrimitive(SchPowerObject.Create("VCC").At(top.X, top.Y).Style(PowerPortStyle.Bar).Build());
        sheet.AddPrimitive(SchPowerObject.Create("GND").At(bottom.X, bottom.Y).Style(PowerPortStyle.PowerGround).Rotation(270).Build());
        sheet.AddPrimitive(SchNetLabel.Create("VOUT").At(mid.X, mid.Y).Build());

        var tap = new CoordPoint(mid.X, Coord.FromMils(2450));
        sheet.AddPrimitive(SchWire.Create().From(tap.X, tap.Y).To(tap.X + Coord.FromMils(500), tap.Y).Build());
        sheet.AddPrimitive(SchJunction.Create().At(tap.X, tap.Y).Build());

        var netlist = SchematicNetlistBuilder.Build(sheet);
        Console.WriteLine(netlist.NetForPin("R1", "2")?.Name);   // VOUT
        foreach (var net in netlist.Nets)
            Console.WriteLine($"{net.Name}: {string.Join(", ", net.Pins.Select(p => p.Key))}");
        foreach (var pin in netlist.UnconnectedPins)
            Console.WriteLine($"Unconnected: {pin.Key}");

        await sheet.SaveAsync(Output("Divider.SchDoc"));

        Assert.Equal("VOUT", netlist.NetForPin("R1", "2")?.Name);
        Assert.Equal("VOUT", netlist.NetForPin("R2", "1")?.Name);
        Assert.Equal("VCC", netlist.NetForPin("R1", "1")?.Name);
        Assert.Equal("GND", netlist.NetForPin("R2", "2")?.Name);
        Assert.Empty(netlist.UnconnectedPins);

        var saved = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("Divider.SchDoc"));
        Assert.Equal(2, saved.Components.Count);
        Assert.Equal(2, saved.Wires.Count);
        Assert.Equal("VOUT", SchematicNetlistBuilder.Build(saved).NetForPin("R2", "1")?.Name);
    }

    [Fact]
    public async Task Number_the_parts()
    {
        await PassivesLibrary();
        var resistor = ((SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Passives.SchLib")))["RESISTOR"]!;
        var sheet = new SchDocument();
        foreach (var n in new[] { 1, 2, 3 })
            sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(1000 * n), Coord.FromMils(4000)), new SchPlacementOptions { Designator = $"R{n}" });

        var r4 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(3000), Coord.FromMils(3000)));   // R?
        foreach (var part in sheet.Annotate())
            Console.WriteLine(part.Designator);   // R4: R1 to R3 are taken

        Assert.Equal("R4", r4.Designator);
    }

    [Fact]
    public async Task Connect_a_pin_to_a_net_in_one_call()
    {
        await PassivesLibrary();
        var resistor = ((SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Passives.SchLib")))["RESISTOR"]!;
        var sheet = new SchDocument();

        var r3 = sheet.PlaceComponent(resistor, new CoordPoint(Coord.FromMils(2000), Coord.FromMils(3000)),
            new SchPlacementOptions { Designator = "R3", Orientation = 3, SourceLibraryName = "Passives.SchLib" });
        sheet.ConnectPower(r3, "1", "VCC");              // a bar, 200 mil above pin 1
        sheet.ConnectNetLabel(r3, "2", "VSENSE");        // a wire down from pin 2, labelled
        var pin = sheet.FindPin(r3, "2");                // the pin itself

        Assert.Equal("2", pin.Designator);
        var port = Assert.Single(sheet.PowerObjects.OfType<SchPowerObject>());
        Assert.Equal((Mils(2000, 3300), 90.0), (port.Location, port.Rotation));   // pin 1's end is at 3100
        var netlist = SchematicNetlistBuilder.Build(sheet);
        Assert.Equal("VCC", netlist.NetForPin("R3", "1")?.Name);
        Assert.Equal("VSENSE", netlist.NetForPin("R3", "2")?.Name);
    }

    [Fact]
    public async Task Start_from_a_template()
    {
        var template = new SchDocument();
        template.AddPrimitive(new SchLabel { Text = "=Title", Location = Mils(12000, 500) });
        template.AddPrimitive(new SchParameter { Name = "Engineer", Value = "J. SMITH", IsVisible = false });
        await template.SaveAsync(Output("Company A3.SchDot"));

        var sheet = await AltiumLibrary.CreateSchDocFromTemplateAsync(Output("Company A3.SchDot"));
        foreach (var parameter in sheet.Parameters.Cast<SchParameter>())
        {
            parameter.Value = parameter.Name switch
            {
                "Title" => "Power Supply",
                "Revision" => "A",
                "SheetNumber" => "1",
                _ => parameter.Value,
            };
        }
        await sheet.SaveAsync(Output("Power Supply.SchDoc"));

        var saved = (SchDocument)await AltiumLibrary.OpenSchDocAsync(Output("Power Supply.SchDoc"));
        string? Value(string name) => saved.Parameters.Single(p => p.Name == name).Value;
        Assert.Equal(("Power Supply", "A", "1", "J. SMITH"),
            (Value("Title"), Value("Revision"), Value("SheetNumber"), Value("Engineer")));
        Assert.Single(saved.Templates[0].OwnedPrimitives);
        Assert.Empty(saved.Labels);
    }

    [Fact]
    public async Task Place_the_parts_of_a_multi_part_component()
    {
        await PassivesLibrary();
        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Passives.SchLib"));
        var sheet = new SchDocument();

        var gate = symbols["74HC00"]!;
        sheet.PlaceComponent(gate, new CoordPoint(Coord.FromMils(1000), Coord.FromMils(1000)),
            new SchPlacementOptions { PartId = 1, Designator = "U1" });
        sheet.PlaceComponent(gate, new CoordPoint(Coord.FromMils(2000), Coord.FromMils(1000)),
            new SchPlacementOptions { PartId = 2, Designator = "U1" });

        var parts = sheet.Components.Cast<SchComponent>().ToList();
        Assert.Equal([1, 2], parts.Select(p => p.CurrentPartId));
        Assert.All(parts, p => Assert.Equal("U1", p.Designator));

        // Each part's own pins are the ones drawn and connected: U1.1-3 on part A, U1.4-6 on part B.
        var netlist = SchematicNetlistBuilder.Build(sheet);
        Assert.Equal(6, netlist.UnconnectedPins.Count);
        Assert.Contains(netlist.UnconnectedPins, p => p.Key == "U1.6" && p.OwnerPartId == 2);
    }
}
