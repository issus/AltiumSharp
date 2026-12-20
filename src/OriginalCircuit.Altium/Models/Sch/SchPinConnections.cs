using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// How <see cref="SchDocument.ConnectPower"/> and <see cref="SchDocument.ConnectNetLabel"/> draw a pin's connection.
/// </summary>
public sealed class SchConnectOptions
{
    /// <summary>
    /// The length of the wire drawn out from the pin's end: 200 mil by default. A net label's wire is made long enough
    /// for its text, in whole 100 mil steps.
    /// </summary>
    public Coord? StubLength { get; init; }

    /// <summary>
    /// The power port's symbol. Null picks <see cref="PowerPortStyle.PowerGround"/> for a net whose name contains
    /// <c>GND</c> and <see cref="PowerPortStyle.Bar"/> for any other.
    /// </summary>
    public PowerPortStyle? PowerStyle { get; init; }
}

/// <summary>Finds pins and draws their connections for <see cref="SchDocument"/>.</summary>
internal static class SchPinConnections
{
    private static readonly Coord DefaultStub = Coord.FromMils(200);
    private static readonly Coord Grid = Coord.FromMils(100);
    private static readonly Coord LabelInset = Coord.FromMils(50);

    // A pin of the part the component shows, by designator first and then by name.
    public static SchPin FindPin(SchComponent component, string pin)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentException.ThrowIfNullOrEmpty(pin);
        var shown = component.Pins.OfType<SchPin>()
            .Where(p => p.OwnerPartId <= 0 || p.OwnerPartId == component.CurrentPartId)
            .Where(p => p.OwnerPartDisplayMode == component.DisplayMode)
            .ToList();
        var byDesignator = shown.Where(p => string.Equals(p.Designator, pin, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byDesignator.Count == 1)
            return byDesignator[0];
        var byName = shown.Where(p => string.Equals(p.Name, pin, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byDesignator.Count == 0 && byName.Count == 1)
            return byName[0];
        var designator = component.Designator ?? component.Name;
        if (byDesignator.Count + byName.Count == 0)
            throw new ArgumentException($"{designator} has no pin {pin} (pins: {string.Join(", ", shown.Select(p => $"{p.Designator} {p.Name}"))}).", nameof(pin));
        throw new ArgumentException($"{designator} has more than one pin {pin}; name it by its designator.", nameof(pin));
    }

    public static SchPowerObject ConnectPower(SchDocument sheet, SchComponent component, string pin, string net, SchConnectOptions? options)
    {
        ArgumentException.ThrowIfNullOrEmpty(net);
        options ??= new SchConnectOptions();
        var (tip, end, direction) = Stub(sheet, FindPin(component, pin), options.StubLength ?? DefaultStub);
        var style = options.PowerStyle
            ?? (net.Contains("GND", StringComparison.OrdinalIgnoreCase) ? PowerPortStyle.PowerGround : PowerPortStyle.Bar);
        var port = SchPowerObject.Create(net).At(end.X, end.Y).Style(style).Rotation(Degrees(direction)).Build();
        sheet.AddPrimitive(port);
        return port;
    }

    public static SchNetLabel ConnectNetLabel(SchDocument sheet, SchComponent component, string pin, string net, SchConnectOptions? options)
    {
        ArgumentException.ThrowIfNullOrEmpty(net);
        options ??= new SchConnectOptions();
        var schPin = FindPin(component, pin);
        var label = SchNetLabel.Create(net).Build();
        var length = Coord.FromRaw(Math.Max((options.StubLength ?? DefaultStub).ToRaw(), (TextWidth(sheet, label.FontId, net) + LabelInset + LabelInset).ToRaw()));
        length = Coord.FromRaw((int)Math.Ceiling(length.ToRaw() / (double)Grid.ToRaw()) * Grid.ToRaw());
        var (tip, end, direction) = Stub(sheet, schPin, length);

        // On the wire, reading left to right (or bottom to top): from the wire's free end when that is its left or
        // bottom end, otherwise just off the pin.
        var vertical = direction is PinOrientation.Up or PinOrientation.Down;
        var start = direction is PinOrientation.Left or PinOrientation.Down ? end : tip;
        var inset = direction is PinOrientation.Left or PinOrientation.Down ? Coord.Zero : LabelInset;
        label.Location = vertical ? new CoordPoint(start.X, start.Y + inset) : new CoordPoint(start.X + inset, start.Y);
        label.Orientation = vertical ? 1 : 0;
        sheet.AddPrimitive(label);
        return label;
    }

    // The wire out from the pin's end, along the pin; its two ends and its direction.
    private static (CoordPoint Tip, CoordPoint End, PinOrientation Direction) Stub(SchDocument sheet, SchPin pin, Coord length)
    {
        var tip = Connectivity.Internal.SchDesignators.PinTip(pin);
        var end = pin.Orientation switch
        {
            PinOrientation.Right => new CoordPoint(tip.X + length, tip.Y),
            PinOrientation.Left => new CoordPoint(tip.X - length, tip.Y),
            PinOrientation.Up => new CoordPoint(tip.X, tip.Y + length),
            _ => new CoordPoint(tip.X, tip.Y - length),
        };
        sheet.AddPrimitive(SchWire.Create().From(tip.X, tip.Y).To(end.X, end.Y).Build());
        return (tip, end, pin.Orientation);
    }

    private static double Degrees(PinOrientation direction) => direction switch
    {
        PinOrientation.Right => 0,
        PinOrientation.Up => 90,
        PinOrientation.Left => 180,
        _ => 270,
    };

    // About how wide a label's text is: six tenths of the font's size a character, a point being ten mil on a sheet.
    private static Coord TextWidth(SchDocument sheet, int fontId, string text)
    {
        var size = sheet.Fonts.FirstOrDefault(f => f.FontId == fontId)?.Size ?? 10;
        return Coord.FromMils(text.Length * size * 6);
    }
}
