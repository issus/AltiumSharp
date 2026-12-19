using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Rendering.Raster;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Eda.Rendering;
using SkiaSharp;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/symbols.md.</summary>
public sealed class SymbolRecipes : AgentGuideTest
{
    // Saves the library, reads it back and returns the named symbol as read.
    private async Task<(SchLibrary Library, SchComponent Symbol)> SaveAndRead(SchLibrary library, string name)
    {
        var path = Output(Guid.NewGuid().ToString("N") + ".SchLib");
        await library.SaveAsync(path);
        var read = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(path);
        Assert.DoesNotContain(read.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return (read, (SchComponent)read[name]!);
    }

    private static SchPin PinNamed(SchComponent symbol, string designator) =>
        symbol.Pins.Cast<SchPin>().Single(p => p.Designator == designator);

    // Where a pin's wire connects: its Location moved Length along its Orientation.
    private static CoordPoint Tip(SchPin pin) => pin.Orientation switch
    {
        PinOrientation.Right => new CoordPoint(pin.Location.X + pin.Length, pin.Location.Y),
        PinOrientation.Left => new CoordPoint(pin.Location.X - pin.Length, pin.Location.Y),
        PinOrientation.Up => new CoordPoint(pin.Location.X, pin.Location.Y + pin.Length),
        _ => new CoordPoint(pin.Location.X, pin.Location.Y - pin.Length),
    };

    private static SchComponent NewSymbol(SchLibrary library)
    {
        var symbol = new SchComponent { Name = "LM358", DesignatorPrefix = "U", Comment = "LM358" };
        library.Add(symbol);
        return symbol;
    }

    [Fact]
    public async Task Make_a_library_and_a_symbol()
    {
        var library = new SchLibrary();
        var symbol = new SchComponent
        {
            Name = "LM358",
            Description = "Dual operational amplifier",
            DesignatorPrefix = "U",
            Comment = "LM358",
        };
        library.Add(symbol);

        var (_, read) = await SaveAndRead(library, "LM358");
        Assert.Equal("Dual operational amplifier", read.Description);
        Assert.Equal("U?", read.Designator);
        Assert.Equal("LM358", read.Comment);
        Assert.Equal(1, read.PartCount);
    }

    [Fact]
    public async Task Body_rectangle()
    {
        var library = new SchLibrary();
        var symbol = NewSymbol(library);

        symbol.AddRectangle(new SchRectangle
        {
            Corner1 = new CoordPoint(Coord.FromMils(-300), Coord.FromMils(-300)),
            Corner2 = new CoordPoint(Coord.FromMils(300), Coord.FromMils(300)),
        });

        var (_, read) = await SaveAndRead(library, "LM358");
        var rectangle = (SchRectangle)Assert.Single(read.Rectangles);
        Assert.Equal(-300, rectangle.Corner1.X.ToMils(), 3);
        Assert.Equal(300, rectangle.Corner2.Y.ToMils(), 3);
        Assert.True(rectangle.IsFilled);
        Assert.Equal(1, rectangle.OwnerPartId);
    }

    [Fact]
    public async Task Pins()
    {
        var library = new SchLibrary();
        var symbol = NewSymbol(library);

        symbol.AddPin(SchPin.Create("3").WithName("IN+")
            .At(Coord.FromMils(-300), Coord.FromMils(100))   // the inner end, on the body's left edge
            .Length(Coord.FromMils(200))
            .Orient(PinOrientation.Left)                     // points left: wires connect at (-500, 100)
            .Electrical(PinElectricalType.Input)
            .Build());
        symbol.AddPin(SchPin.Create("1").WithName("OUT")
            .At(Coord.FromMils(300), Coord.FromMils(0))
            .Length(Coord.FromMils(200))
            .Orient(PinOrientation.Right)                    // points right: wires connect at (500, 0)
            .Electrical(PinElectricalType.Output)
            .Build());

        var (_, read) = await SaveAndRead(library, "LM358");
        var input = PinNamed(read, "3");
        Assert.Equal("IN+", input.Name);
        Assert.Equal(PinElectricalType.Input, input.ElectricalType);
        Assert.Equal(PinOrientation.Left, input.Orientation);
        Assert.Equal(-300, input.Location.X.ToMils(), 3);
        Assert.Equal(-500, Tip(input).X.ToMils(), 3);
        Assert.Equal(500, Tip(PinNamed(read, "1")).X.ToMils(), 3);
        Assert.Equal(1, input.OwnerPartId);
    }

    [Fact]
    public async Task Where_a_pin_connects()
    {
        var library = new SchLibrary();
        var symbol = NewSymbol(library);
        symbol.AddPin(SchPin.Create("3").WithName("IN+").At(Coord.FromMils(-300), Coord.FromMils(100))
            .Length(Coord.FromMils(200)).Orient(PinOrientation.Left).Build());
        var (_, read) = await SaveAndRead(library, "LM358");
        symbol = read;

        foreach (var pin in symbol.Pins.Cast<SchPin>())
        {
            var end = pin.Orientation switch
            {
                PinOrientation.Right => new CoordPoint(pin.Location.X + pin.Length, pin.Location.Y),
                PinOrientation.Left => new CoordPoint(pin.Location.X - pin.Length, pin.Location.Y),
                PinOrientation.Up => new CoordPoint(pin.Location.X, pin.Location.Y + pin.Length),
                _ => new CoordPoint(pin.Location.X, pin.Location.Y - pin.Length),
            };
            Console.WriteLine($"{pin.Designator} {pin.Name}: wires connect at ({end.X.ToMils()}, {end.Y.ToMils()}) mil");
        }

        var only = Assert.Single(symbol.Pins.Cast<SchPin>());
        Assert.Equal(new CoordPoint(Coord.FromMils(-500), Coord.FromMils(100)), Tip(only));
    }

    [Fact]
    public async Task Pins_from_a_table_on_the_100_mil_grid()
    {
        var library = new SchLibrary();

        var regulator = new SchComponent { Name = "LDO-5", DesignatorPrefix = "U", Comment = "LDO-5" };
        var leftPins = new[] { ("1", "VIN", PinElectricalType.Power), ("3", "EN", PinElectricalType.Input) };
        var rightPins = new[] { ("5", "VOUT", PinElectricalType.Power), ("4", "NC", PinElectricalType.Passive) };
        var rows = Math.Max(leftPins.Length, rightPins.Length);
        regulator.AddRectangle(new SchRectangle
        {
            Corner1 = new CoordPoint(Coord.FromMils(-300), Coord.FromMils(100)),
            Corner2 = new CoordPoint(Coord.FromMils(300), Coord.FromMils(-100 * rows)),
        });
        for (var side = 0; side < 2; side++)
        {
            var pins = side == 0 ? leftPins : rightPins;
            for (var row = 0; row < pins.Length; row++)
            {
                var (designator, name, type) = pins[row];
                regulator.AddPin(SchPin.Create(designator).WithName(name)
                    .At(Coord.FromMils(side == 0 ? -300 : 300), Coord.FromMils(-100 * row))
                    .Length(Coord.FromMils(200))
                    .Orient(side == 0 ? PinOrientation.Left : PinOrientation.Right)
                    .Electrical(type)
                    .Build());
            }
        }
        library.Add(regulator);

        var (_, read) = await SaveAndRead(library, "LDO-5");
        Assert.Equal(4, read.Pins.Count);
        Assert.All(read.Pins.Cast<SchPin>(), p =>
        {
            Assert.Equal(0, Tip(p).X.ToMils() % 100, 6);
            Assert.Equal(0, Tip(p).Y.ToMils() % 100, 6);
        });
        Assert.Equal(-100, PinNamed(read, "3").Location.Y.ToMils(), 3);
        Assert.Equal(PinOrientation.Right, PinNamed(read, "5").Orientation);
        Assert.Equal(-200, ((SchRectangle)read.Rectangles[0]).Corner2.Y.ToMils(), 3);
    }

    [Fact]
    public async Task Hidden_power_pins()
    {
        var library = new SchLibrary();
        var regulator = new SchComponent { Name = "LDO-5", DesignatorPrefix = "U", Comment = "LDO-5" };
        library.Add(regulator);

        var gnd = SchPin.Create("2").WithName("GND")
            .At(Coord.FromMils(0), Coord.FromMils(-200)).Length(Coord.FromMils(200))
            .Orient(PinOrientation.Down).Electrical(PinElectricalType.Power).Build();
        gnd.IsHidden = true;                                 // not drawn on the symbol or the sheet
        gnd.HiddenNetName = "GND";                           // the net it joins on every sheet ("Connect To")
        regulator.AddPin(gnd);

        var (_, read) = await SaveAndRead(library, "LDO-5");
        var pin = PinNamed(read, "2");
        Assert.True(pin.IsHidden);
        Assert.Equal(PinElectricalType.Power, pin.ElectricalType);
        Assert.Equal("GND", pin.Name);
        Assert.Equal("GND", pin.HiddenNetName);
    }

    [Fact]
    public async Task Parameters()
    {
        var library = new SchLibrary();
        var symbol = NewSymbol(library);

        symbol.Comment = "=Value";                           // show the Value parameter as the comment
        symbol.AddParameter(SchParameter.Create("Value").WithValue("LM358").Build());
        symbol.AddParameter(SchParameter.Create("Manufacturer Part Number").WithValue("LM358DR").Build());
        symbol.AddParameter(SchParameter.Create("Supply").WithValue("3-32 V")
            .At(Coord.FromMils(-300), Coord.FromMils(-400)).Visible().Build());

        var (_, read) = await SaveAndRead(library, "LM358");
        Assert.Equal("U?", read.Designator);
        Assert.Equal("=Value", read.Comment);
        Assert.Equal("LM358", read.GetParameterValue("Value"));
        Assert.Equal("LM358DR", read.GetParameterValue("Manufacturer Part Number"));
        var supply = read.FindParameter("Supply")!;
        Assert.True(supply.IsVisible);
        Assert.Equal(-400, supply.Location.Y.ToMils(), 3);
        Assert.False(read.FindParameter("Value")!.IsVisible);
        Assert.Equal("LM358", read.GetResolvedComment());
    }

    [Fact]
    public async Task Footprint_links()
    {
        var library = new SchLibrary();
        var symbol = NewSymbol(library);

        symbol.AddFootprint("SOIC127P600X175-8N", "Footprints.PcbLib", "SOIC-8");
        symbol.AddFootprint("DIP794W53P254L959H508Q8N", description: "DIP-8");   // an alternative, not current

        var (_, read) = await SaveAndRead(library, "LM358");
        Assert.Equal(2, read.Implementations.Count);
        var current = (SchImplementation)read.Implementations.Single(i => i.IsCurrent);
        Assert.Equal("SOIC127P600X175-8N", current.ModelName);
        Assert.Equal("PCBLIB", current.ModelType);
        Assert.Equal("Footprints.PcbLib", current.DataFileLocations.Single());
        Assert.Equal("SOIC-8", current.Description);
    }

    [Fact]
    public async Task Multi_part_symbols()
    {
        var library = new SchLibrary();

        var dual = new SchComponent { Name = "LM358", DesignatorPrefix = "U", Comment = "LM358", PartCount = 2 };
        void AddPin(int part, string designator, string name, int x, int y, PinOrientation direction, PinElectricalType type)
        {
            var pin = SchPin.Create(designator).WithName(name).At(Coord.FromMils(x), Coord.FromMils(y))
                .Length(Coord.FromMils(200)).Orient(direction).Electrical(type).Build();
            pin.OwnerPartId = part;                          // the builder leaves it unset, which means part 1
            dual.AddPin(pin);
        }
        var parts = new[] { (Plus: "3", Minus: "2", Out: "1"), (Plus: "5", Minus: "6", Out: "7") };
        for (var part = 1; part <= parts.Length; part++)
        {
            dual.AddRectangle(new SchRectangle
            {
                Corner1 = new CoordPoint(Coord.FromMils(-400), Coord.FromMils(-300)),
                Corner2 = new CoordPoint(Coord.FromMils(400), Coord.FromMils(300)),
                OwnerPartId = part,
            });
            AddPin(part, parts[part - 1].Plus, "+", -400, 100, PinOrientation.Left, PinElectricalType.Input);
            AddPin(part, parts[part - 1].Minus, "-", -400, -100, PinOrientation.Left, PinElectricalType.Input);
            AddPin(part, parts[part - 1].Out, "OUT", 400, 0, PinOrientation.Right, PinElectricalType.Output);
        }
        AddPin(0, "8", "V+", 0, 300, PinOrientation.Up, PinElectricalType.Power);       // part 0: drawn in every part
        AddPin(0, "4", "V-", 0, -300, PinOrientation.Down, PinElectricalType.Power);
        library.Add(dual);

        var (_, read) = await SaveAndRead(library, "LM358");
        Assert.Equal(2, read.PartCount);
        Assert.Equal(8, read.Pins.Count);
        Assert.Equal(2, PinNamed(read, "5").OwnerPartId);
        Assert.Equal(1, PinNamed(read, "3").OwnerPartId);
        Assert.Equal(0, PinNamed(read, "8").OwnerPartId);
        Assert.Equal(new[] { 1, 2 }, read.Rectangles.Cast<SchRectangle>().Select(r => r.OwnerPartId).Order());
    }

    [Fact]
    public async Task Text_labels()
    {
        var library = new SchLibrary();
        var symbol = NewSymbol(library);

        var bold = library.AddFont("Arial", 10, bold: true);  // a font id for the label
        symbol.AddLabel(new SchLabel
        {
            Text = "OP AMP",
            Location = new CoordPoint(Coord.FromMils(-250), Coord.FromMils(200)),
            FontId = bold,
        });

        var (readLibrary, read) = await SaveAndRead(library, "LM358");
        var label = (SchLabel)Assert.Single(read.Labels);
        Assert.Equal("OP AMP", label.Text);
        Assert.Equal(-250, label.Location.X.ToMils(), 3);
        var font = readLibrary.Fonts.Single(f => f.FontId == label.FontId);
        Assert.Equal("Arial", font.Name);
        Assert.True(font.Bold);
    }

    [Fact]
    public async Task Save_read_back_and_render_a_preview()
    {
        var library = new SchLibrary();
        var dual = new SchComponent { Name = "LM358", DesignatorPrefix = "U", Comment = "LM358", PartCount = 2 };
        for (var part = 1; part <= 2; part++)
        {
            dual.AddRectangle(new SchRectangle
            {
                Corner1 = new CoordPoint(Coord.FromMils(-300), Coord.FromMils(-200)),
                Corner2 = new CoordPoint(Coord.FromMils(300), Coord.FromMils(200)),
                OwnerPartId = part,
            });
            var pin = SchPin.Create(part == 1 ? "1" : "7").WithName("OUT").At(Coord.FromMils(300), Coord.FromMils(0))
                .Length(Coord.FromMils(200)).Orient(PinOrientation.Right).Electrical(PinElectricalType.Output).Build();
            pin.OwnerPartId = part;
            dual.AddPin(pin);
        }
        library.Add(dual);

        await library.SaveAsync(Output("Symbols.SchLib"));

        var reread = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Symbols.SchLib"));
        var check = (SchComponent)reread["LM358"]!;
        Console.WriteLine($"{check.Name}: {check.PartCount} part(s), designator {check.Designator}, comment {check.Comment}");
        foreach (var pin in check.Pins.Cast<SchPin>())
            Console.WriteLine($"  part {pin.OwnerPartId}, pin {pin.Designator} {pin.Name} ({pin.ElectricalType}) at ({pin.Location.X.ToMils()}, {pin.Location.Y.ToMils()}) mil pointing {pin.Orientation}");

        check.CurrentPartId = 2;                             // the part to draw
        await new RasterRenderer().RenderAsync(check, Output("LM358-B.png"), new RenderOptions { Width = 600, Height = 600 });

        Assert.Equal(2, check.Pins.Count);
        Assert.Equal("U?", check.Designator);
        using var image = SKBitmap.Decode(Output("LM358-B.png"));
        Assert.Equal(600, image.Width);
        Assert.True(image.Pixels.Distinct().Count() > 2);
    }
}
