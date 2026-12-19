using OriginalCircuit.Eda.Enums;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Sch;

/// <summary>
/// How a library component is placed on a schematic sheet by <see cref="SchDocument.PlaceComponent(ISchComponent, CoordPoint, SchPlacementOptions?)"/>: its rotation,
/// mirroring, the part shown and the library it is recorded as coming from.
/// </summary>
public sealed class SchPlacementOptions
{
    /// <summary>
    /// The rotation in quarter turns anticlockwise (0 to 3: 0°, 90°, 180°, 270°), as Altium's <c>Orientation</c>.
    /// </summary>
    public int Orientation { get; init; }

    /// <summary>
    /// Whether the component is mirrored left to right (Altium's X mirror). Altium mirrors after rotating, about the
    /// component's location.
    /// </summary>
    public bool IsMirrored { get; init; }

    /// <summary>The part of a multi-part component to show (1-based).</summary>
    public int PartId { get; init; } = 1;

    /// <summary>
    /// The designator to give the component (<c>R12</c>); null keeps the library's unannotated one (<c>R?</c>).
    /// </summary>
    public string? Designator { get; init; }

    /// <summary>
    /// The library the component is recorded as placed from: its file name, for example <c>Resistors.SchLib</c> or
    /// <c>Parts.DbLib</c> (Altium's <c>SourceLibraryName</c>). Null records none (<c>*</c>).
    /// </summary>
    public string? SourceLibraryName { get; init; }

    /// <summary>
    /// Whether the visible parameters Altium positions itself (the designator, comment and any other visible parameter
    /// not set to <c>NotAutoPosition</c>) are placed beside the component's body as Altium places them, rather than
    /// where the library has them. True by default.
    /// </summary>
    public bool AutoPositionParameters { get; init; } = true;
}

/// <summary>
/// Copies a library component onto a schematic sheet the way Altium Designer places one: every part's pins and
/// graphics are copied (the part shown is chosen by <see cref="SchComponent.CurrentPartId"/>), moved from the
/// library's coordinates to the sheet's by rotating, then mirroring, then offsetting to the location, each given a
/// fresh UniqueID, with fonts taken into the sheet's font table and the footprint and model links copied.
/// </summary>
internal static class SchComponentPlacement
{
    private static readonly Coord TextPitch = Coord.FromMils(100);
    private static readonly Coord LineMargin = Coord.FromMils(10);
    private static readonly Coord PinClearance = Coord.FromMils(30);

    internal static SchComponent Place(SchDocument document, SchComponent symbol, CoordPoint location,
        SchPlacementOptions options)
    {
        if (options.Orientation is < 0 or > 3)
            throw new ArgumentOutOfRangeException(nameof(options), options.Orientation, "Orientation must be 0 to 3.");
        var partCount = Math.Max(1, symbol.PartCount);
        if (options.PartId < 1 || options.PartId > partCount)
            throw new ArgumentOutOfRangeException(nameof(options), options.PartId,
                $"PartId must be 1 to {partCount} for {symbol.Name}.");

        var t = new Transform(location, options.Orientation, options.IsMirrored);
        var fonts = MapFonts(document, symbol);

        var component = new SchComponent
        {
            Name = symbol.Name,
            Description = symbol.Description,
            Comment = symbol.Comment,
            DesignatorPrefix = symbol.DesignatorPrefix,
            PartCount = symbol.PartCount,
            DisplayModeCount = symbol.DisplayModeCount,
            DisplayMode = symbol.DisplayMode,
            CurrentPartId = options.PartId,
            Location = location,
            Orientation = options.Orientation,
            IsMirrored = options.IsMirrored,
            ShowHiddenPins = symbol.ShowHiddenPins,
            ShowHiddenFields = symbol.ShowHiddenFields,
            LibraryPath = "*",
            SourceLibraryName = string.IsNullOrEmpty(options.SourceLibraryName) ? "*" : options.SourceLibraryName,
            SheetPartFileName = null,
            TargetFileName = "*",
            LibReference = string.IsNullOrEmpty(symbol.LibReference) ? symbol.Name : symbol.LibReference,
            DesignItemId = !string.IsNullOrEmpty(symbol.DesignItemId) ? symbol.DesignItemId
                : string.IsNullOrEmpty(symbol.LibReference) ? symbol.Name : symbol.LibReference,
            ComponentKind = symbol.ComponentKind,
            ComponentKindVersion2 = symbol.ComponentKindVersion2,
            OverrideColors = symbol.OverrideColors,
            Color = symbol.Color,
            AreaColor = symbol.AreaColor,
            PinColor = symbol.PinColor,
            DesignatorLocked = symbol.DesignatorLocked,
            PartIdLocked = symbol.PartIdLocked,
            AliasList = symbol.AliasList,
            PinsMoveable = symbol.PinsMoveable,
            DisplayFieldNames = symbol.DisplayFieldNames,
            SymbolReference = symbol.SymbolReference,
            GenericComponentTemplateGuid = symbol.GenericComponentTemplateGuid,
            Fonts = document.Fonts,
        };

        var copiedPins = new Dictionary<SchPin, SchPin>(ReferenceEqualityComparer.Instance);
        foreach (var child in symbol.OrderedChildren)
        {
            // A parameter a library pin owns stays with the pin: a hidden net name is the pin's own
            // HiddenNetName on a sheet, and any other goes with the pin's copy.
            if (child is SchParameter { OwnerRecord: SchPin owner } owned)
            {
                if (!SchPin.IsHiddenNetNameParameter(owned) && copiedPins.TryGetValue(owner, out var ownerCopy)
                    && Copy(owned, t, fonts) is SchParameter ownedCopy)
                {
                    ownedCopy.OwnerRecord = null;
                    ownerCopy.OwnedParameters.Add(ownedCopy);
                }
                continue;
            }

            var copy = Copy(child, t, fonts);
            if (copy is SchPin pinCopy && child is SchPin libraryPin)
                copiedPins[libraryPin] = pinCopy;
            if (copy != null)
                component.AddCopied(copy);
        }

        component.AllPinCount = symbol.AllPinCount > 0 ? symbol.AllPinCount : component.Pins.Count;

        foreach (var implementation in symbol.Implementations.OfType<SchImplementation>())
        {
            var copy = implementation.Clone();
            copy.UniqueId = AltiumUniqueId.New();
            component.AddCopied(copy);
        }

        // A placed part always has Altium's Designator and Comment parameters; a symbol built in code may have
        // only DesignatorPrefix and Comment, which a writer would turn into them, too late for the designator.
        AddStandardParameter(component, "Designator");
        AddStandardParameter(component, "Comment");

        if (options.Designator != null && component.FindParameter("Designator") is { } designator)
            designator.Value = options.Designator;

        if (options.AutoPositionParameters)
            AutoPosition(component);

        document.AddComponent(component);
        return component;
    }

    // Adds the Designator ("C?" from the prefix) or Comment parameter a symbol built in code lacks, visible, as the
    // writers would; AutoPosition then puts it beside the body.
    private static void AddStandardParameter(SchComponent component, string name)
    {
        if (component.FindParameter(name) != null) return;
        var isDesignator = name == "Designator";
        var text = isDesignator ? component.DesignatorPrefix : component.Comment;
        if (isDesignator && !string.IsNullOrEmpty(text) && text.All(char.IsLetter))
            text += "?";
        component.AddCopied(new SchParameter
        {
            Name = name,
            Value = string.IsNullOrEmpty(text) ? "*" : text,
            Location = new CoordPoint(component.Location.X + Coord.FromMils(-50),
                component.Location.Y + Coord.FromMils(isDesignator ? 50 : -150)),
            IsVisible = true,
            IsReadOnly = isDesignator,
            UniqueId = AltiumUniqueId.New(),
        });
    }

    /// <summary>
    /// Places a database part: its symbol as <see cref="Place(SchDocument, SchComponent, CoordPoint, SchPlacementOptions)"/>
    /// places one, then the part's database link, description, parameters and footprints, as Altium Designer gives
    /// them to a part placed from a DbLib.
    /// </summary>
    internal static SchComponent Place(SchDocument document, Database.DbLibComponent part, SchComponent symbol,
        CoordPoint location, SchPlacementOptions options)
    {
        var component = Place(document, symbol, location, new SchPlacementOptions
        {
            Orientation = options.Orientation,
            IsMirrored = options.IsMirrored,
            PartId = options.PartId,
            Designator = options.Designator,
            SourceLibraryName = part.Library.FileName ?? options.SourceLibraryName,
            AutoPositionParameters = false,
        });

        component.DatabaseTableName = part.TableName;
        if (!string.IsNullOrEmpty(part.Key))
            component.DesignItemId = part.Key;
        if (!string.IsNullOrEmpty(part.Description))
            component.Description = part.Description;

        foreach (var parameter in part.Parameters)
        {
            if (component.FindParameter(parameter.Name) is { } own)
            {
                // A parameter the symbol has (its Comment, say) takes the database's value and visibility.
                own.Value = parameter.Value;
                own.IsVisible = parameter.Visible;
                continue;
            }
            component.AddParameter(new SchParameter
            {
                Name = parameter.Name,
                Value = parameter.Value,
                IsVisible = parameter.Visible,
                Location = location,
                FontId = document.SystemFont,
                IsMirrored = options.IsMirrored,
            });
        }

        if (part.Footprints.Count > 0)
        {
            foreach (var footprint in component.Implementations.OfType<SchImplementation>()
                         .Where(i => string.Equals(i.ModelType, "PCBLIB", StringComparison.OrdinalIgnoreCase)).ToList())
                component.RemoveImplementation(footprint);
            var first = true;
            foreach (var footprint in part.Footprints)
            {
                // As Altium links a database footprint: found through the part's library (the DbLib names its file),
                // and kept in step with the database.
                component.AddImplementation(new SchImplementation
                {
                    ModelName = footprint.Name,
                    ModelType = "PCBLIB",
                    DataFileKinds = { "PCBLib" },
                    DataFileEntities = { footprint.Name },
                    UseComponentLibrary = true,
                    IsCurrent = first,
                    DatalinksLocked = true,
                    DatabaseDatalinksLocked = true,
                });
                first = false;
            }
        }

        if (options.AutoPositionParameters)
            AutoPosition(component);
        return component;
    }

    /// <summary>
    /// Places the visible parameters Altium positions itself as Altium Designer does when it places or rotates a
    /// component, one under another 100 mil apart: beside the right edge of the body of the part shown, from 100 mil
    /// below its top, when most of the part's pins point up or down; otherwise the designator at the body's top left
    /// corner and the rest under its bottom left corner, kept 30 mil above and below the part's pins. The body is the part's graphics without pins or text: a line
    /// counted with 10 mil to spare all round, an arc by the part of the circle it draws, an elliptical arc by its
    /// whole ellipse.
    /// </summary>
    internal static void AutoPosition(SchComponent component)
    {
        var placed = component.Parameters.OfType<SchParameter>()
            .Where(p => p.IsVisible && p.AutoPosition && !string.Equals(p.Name, "PinUniqueId", StringComparison.Ordinal))
            .ToList();
        if (placed.Count == 0)
            return;

        // The designator first, then the comment, then the rest in the component's order.
        static int Rank(SchParameter p) =>
            string.Equals(p.Name, "Designator", StringComparison.OrdinalIgnoreCase) ? 0
            : string.Equals(p.Name, "Comment", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        placed = placed.Select((p, i) => (p, i)).OrderBy(x => Rank(x.p)).ThenBy(x => x.i).Select(x => x.p).ToList();

        var body = BodyBounds(component);
        if (body is not { } b)
            return;

        int vertical = 0, horizontal = 0;
        Coord? pinTop = null, pinBottom = null;
        foreach (var pin in component.Pins.OfType<SchPin>())
        {
            if (!IsShown(component, pin.OwnerPartId, pin.OwnerPartDisplayMode))
                continue;
            if (pin.Orientation is PinOrientation.Up or PinOrientation.Down) vertical++;
            else horizontal++;
            var end = pin.Orientation switch
            {
                PinOrientation.Up => pin.Location.Y + pin.Length,
                PinOrientation.Down => pin.Location.Y - pin.Length,
                _ => pin.Location.Y,
            };
            var (low, high) = (Coord.Min(pin.Location.Y, end), Coord.Max(pin.Location.Y, end));
            pinTop = pinTop is { } t ? Coord.Max(t, high) : high;
            pinBottom = pinBottom is { } u ? Coord.Min(u, low) : low;
        }

        if (vertical > horizontal)
        {
            var y = b.Max.Y - TextPitch;
            foreach (var p in placed)
            {
                p.Location = new CoordPoint(b.Max.X, y);
                y -= TextPitch;
            }
            return;
        }

        // Above and below the body, the text also keeps 30 mil clear of the pins.
        var top = pinTop is { } pt ? Coord.Max(b.Max.Y, pt + PinClearance) : b.Max.Y;
        var bottom = pinBottom is { } pb ? Coord.Min(b.Min.Y, pb - PinClearance) : b.Min.Y;
        var first = Rank(placed[0]) == 0 ? 1 : 0;
        if (first == 1)
            placed[0].Location = new CoordPoint(b.Min.X, top);
        var below = bottom - TextPitch;
        for (var i = first; i < placed.Count; i++)
        {
            placed[i].Location = new CoordPoint(b.Min.X, below);
            below -= TextPitch;
        }
    }

    private static bool IsShown(SchComponent component, int ownerPartId, int displayMode) =>
        (ownerPartId <= 0 || ownerPartId == component.CurrentPartId) && displayMode == component.DisplayMode;

    /// <summary>The bounds of the body of the part shown, as Altium measures it for placing text; null when it has none.</summary>
    private static CoordRect? BodyBounds(SchComponent component)
    {
        Coord minX = default, minY = default, maxX = default, maxY = default;
        var any = false;

        void Add(CoordPoint p, Coord margin)
        {
            var (x0, y0, x1, y1) = (p.X - margin, p.Y - margin, p.X + margin, p.Y + margin);
            if (!any)
            {
                (minX, minY, maxX, maxY, any) = (x0, y0, x1, y1, true);
                return;
            }
            minX = Coord.Min(minX, x0); minY = Coord.Min(minY, y0);
            maxX = Coord.Max(maxX, x1); maxY = Coord.Max(maxY, y1);
        }

        void AddRect(CoordRect r)
        {
            Add(r.Min, Coord.Zero);
            Add(r.Max, Coord.Zero);
        }

        void AddBox(CoordPoint center, Coord rx, Coord ry)
        {
            Add(new CoordPoint(center.X - rx, center.Y - ry), Coord.Zero);
            Add(new CoordPoint(center.X + rx, center.Y + ry), Coord.Zero);
        }

        foreach (var child in component.OrderedChildren)
        {
            if (child is not ISchComponentChild c || !IsShown(component, c.OwnerPartId, c.OwnerPartDisplayMode))
                continue;
            switch (child)
            {
                case SchRectangle r: Add(r.Corner1, Coord.Zero); Add(r.Corner2, Coord.Zero); break;
                case SchRoundedRectangle r: Add(r.Corner1, Coord.Zero); Add(r.Corner2, Coord.Zero); break;
                case SchImage r: Add(r.Corner1, Coord.Zero); Add(r.Corner2, Coord.Zero); break;
                case SchLine l: Add(l.Start, LineMargin); Add(l.End, LineMargin); break;
                case SchPolyline l: foreach (var v in l.Vertices) Add(v, LineMargin); break;
                case SchPolygon l: foreach (var v in l.Vertices) Add(v, LineMargin); break;
                case SchBezier l: foreach (var v in l.ControlPoints) Add(v, LineMargin); break;
                case SchArc a: AddRect(ArcBounds(a.Center, a.Radius, a.StartAngle, a.EndAngle)); break;
                case SchPie a: AddRect(ArcBounds(a.Center, a.Radius, a.StartAngle, a.EndAngle)); break;
                case SchEllipse e: AddBox(e.Center, e.RadiusX, e.RadiusY); break;
                case SchEllipticalArc e: AddBox(e.Center, e.PrimaryRadius, e.SecondaryRadius); break;
            }
        }
        return any ? new CoordRect(minX, minY, maxX, maxY) : null;
    }

    /// <summary>
    /// The box around the part of a circle an arc draws, anticlockwise from <paramref name="start"/> to
    /// <paramref name="end"/>, each extent taken toward the centre to a whole raw unit as Altium measures it.
    /// </summary>
    private static CoordRect ArcBounds(CoordPoint center, Coord radius, double start, double end)
    {
        static double Mod360(double d) => ((d % 360) + 360) % 360;
        var sweep = Mod360(end - start);
        if (sweep <= 0) sweep = 360;
        double r = radius.ToRaw(), minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        void Include(double degrees)
        {
            var radians = degrees * Math.PI / 180;
            var (x, y) = (Math.Truncate(r * Math.Cos(radians)), Math.Truncate(r * Math.Sin(radians)));
            (minX, maxX, minY, maxY) = (Math.Min(minX, x), Math.Max(maxX, x), Math.Min(minY, y), Math.Max(maxY, y));
        }
        Include(start);
        Include(end);
        for (var cardinal = 0; cardinal < 360; cardinal += 90)
        {
            if (Mod360(cardinal - start) <= sweep + 1e-9)
                Include(cardinal);
        }
        return new CoordRect(
            new CoordPoint(center.X + Coord.FromRaw((int)minX), center.Y + Coord.FromRaw((int)minY)),
            new CoordPoint(center.X + Coord.FromRaw((int)maxX), center.Y + Coord.FromRaw((int)maxY)));
    }

    /// <summary>The sheet font id for each font id of the library component, adding the fonts the sheet lacks.</summary>
    private static Dictionary<int, int> MapFonts(SchDocument document, SchComponent symbol)
    {
        var map = new Dictionary<int, int>();
        foreach (var font in symbol.Fonts)
            map[font.FontId] = document.AddFont(font.Name, font.Size, font.Bold, font.Italic, font.Underline);
        return map;
    }

    private static int Font(Dictionary<int, int> fonts, int id) => fonts.TryGetValue(id, out var mapped) ? mapped : id;

    /// <summary>A copy of a library child moved onto the sheet; null for a record kept without a model.</summary>
    private static object? Copy(object child, Transform t, Dictionary<int, int> fonts)
    {
        switch (child)
        {
            case SchPin p:
            {
                var c = p.Clone();
                c.Location = t.Point(p.Location);
                c.Orientation = t.Orientation(p.Orientation);
                c.IndexInSheet = 0;
                c.UniqueId = null; // given a fresh one, with its PinUniqueId parameter, when written
                if (c.NameCustomFontId > 0) c.NameCustomFontId = Font(fonts, c.NameCustomFontId);
                if (c.DesignatorCustomFontId > 0) c.DesignatorCustomFontId = Font(fonts, c.DesignatorCustomFontId);
                c.OwnedParameters.RemoveAll(o => string.Equals(o.Name, "PinUniqueId", StringComparison.Ordinal));
                foreach (var o in c.OwnedParameters)
                {
                    o.Location = t.Point(o.Location);
                    o.FontId = Font(fonts, o.FontId);
                    o.UniqueId = AltiumUniqueId.New();
                }
                return c;
            }
            case SchLine l:
            {
                var c = Fresh(l.Clone());
                c.Start = t.Point(l.Start);
                c.End = t.Point(l.End);
                return c;
            }
            case SchRectangle r:
            {
                var c = Fresh(r.Clone());
                (c.Corner1, c.Corner2) = t.Box(r.Corner1, r.Corner2);
                return c;
            }
            case SchRoundedRectangle r:
            {
                var c = Fresh(r.Clone());
                (c.Corner1, c.Corner2) = t.Box(r.Corner1, r.Corner2);
                if (t.SwapsAxes) (c.CornerRadiusX, c.CornerRadiusY) = (r.CornerRadiusY, r.CornerRadiusX);
                return c;
            }
            case SchTextFrame f:
            {
                var c = Fresh(f.Clone());
                (c.Corner1, c.Corner2) = t.Box(f.Corner1, f.Corner2);
                c.FontId = Font(fonts, f.FontId);
                return c;
            }
            case SchImage i:
            {
                var c = Fresh(i.Clone());
                (c.Corner1, c.Corner2) = t.Box(i.Corner1, i.Corner2);
                return c;
            }
            case SchPolyline l:
            {
                var c = Fresh(l.Clone());
                c.MapPoints(t.Point);
                return c;
            }
            case SchPolygon l:
            {
                var c = Fresh(l.Clone());
                c.MapPoints(t.Point);
                return c;
            }
            case SchBezier l:
            {
                var c = Fresh(l.Clone());
                c.MapPoints(t.Point);
                return c;
            }
            case SchWire l:
            {
                var c = Fresh(l.Clone());
                c.MapPoints(t.Point);
                return c;
            }
            case SchArc a:
            {
                var c = Fresh(a.Clone());
                c.Center = t.Point(a.Center);
                (c.StartAngle, c.EndAngle) = t.Sweep(a.StartAngle, a.EndAngle);
                return c;
            }
            case SchPie a:
            {
                var c = Fresh(a.Clone());
                c.Center = t.Point(a.Center);
                (c.StartAngle, c.EndAngle) = t.Sweep(a.StartAngle, a.EndAngle);
                return c;
            }
            case SchEllipticalArc a:
            {
                var c = Fresh(a.Clone());
                c.Center = t.Point(a.Center);
                (c.StartAngle, c.EndAngle) = t.Sweep(a.StartAngle, a.EndAngle);
                if (t.SwapsAxes) (c.PrimaryRadius, c.SecondaryRadius) = (a.SecondaryRadius, a.PrimaryRadius);
                return c;
            }
            case SchEllipse e:
            {
                var c = Fresh(e.Clone());
                c.Center = t.Point(e.Center);
                if (t.SwapsAxes) (c.RadiusX, c.RadiusY) = (e.RadiusY, e.RadiusX);
                return c;
            }
            case SchLabel l:
            {
                var c = Fresh(l.Clone());
                c.Location = t.Point(l.Location);
                c.Rotation = Normalize(l.Rotation + 90 * t.QuarterTurns);
                c.IsMirrored = l.IsMirrored ^ t.Mirrored;
                c.FontId = Font(fonts, l.FontId);
                return c;
            }
            case SchParameter p:
            {
                var c = Fresh(p.Clone());
                c.Location = t.Point(p.Location);
                // Altium keeps the text it positions itself level; text it does not turns with the component.
                if (!(p.AutoPosition && p.IsVisible))
                    c.Orientation = (p.Orientation + t.QuarterTurns) % 4;
                c.IsMirrored = p.IsMirrored ^ t.Mirrored;
                c.FontId = Font(fonts, p.FontId);
                return c;
            }
            case SchNetLabel n:
            {
                var c = Fresh(n.Clone());
                c.Location = t.Point(n.Location);
                c.Orientation = (n.Orientation + t.QuarterTurns) % 4;
                c.IsMirrored = n.IsMirrored ^ t.Mirrored;
                c.FontId = Font(fonts, n.FontId);
                return c;
            }
            case SchPowerObject o:
            {
                var c = Fresh(o.Clone());
                c.Location = t.Point(o.Location);
                c.Rotation = Normalize(o.Rotation + 90 * t.QuarterTurns);
                c.IsMirrored = o.IsMirrored ^ t.Mirrored;
                c.FontId = Font(fonts, o.FontId);
                return c;
            }
            case SchSymbol s:
            {
                var c = Fresh(s.Clone());
                c.Location = t.Point(s.Location);
                c.Orientation = (s.Orientation + t.QuarterTurns) % 4;
                c.IsMirrored = s.IsMirrored ^ t.Mirrored;
                return c;
            }
            case SchJunction j:
            {
                var c = Fresh(j.Clone());
                c.Location = t.Point(j.Location);
                return c;
            }
            default:
                return null;
        }
    }

    private static T Fresh<T>(T child) where T : ISchComponentChild
    {
        child.UniqueId = AltiumUniqueId.New();
        return child;
    }

    private static double Normalize(double degrees)
    {
        var d = degrees % 360;
        if (d < 0) d += 360;
        d = Math.Round(d, 3);
        return d >= 360 ? d - 360 : d;
    }

    /// <summary>
    /// Takes a point from a library component's coordinates to the sheet's: rotated about the component's origin by
    /// quarter turns anticlockwise, then mirrored left to right, then moved to the component's location.
    /// </summary>
    private readonly struct Transform(CoordPoint origin, int quarterTurns, bool mirrored)
    {
        public int QuarterTurns { get; } = quarterTurns;
        public bool Mirrored { get; } = mirrored;

        /// <summary>Whether the transform turns horizontal into vertical (an odd number of quarter turns).</summary>
        public bool SwapsAxes => (QuarterTurns & 1) == 1;

        public CoordPoint Point(CoordPoint p)
        {
            var (x, y) = QuarterTurns switch
            {
                1 => (-p.Y, p.X),
                2 => (-p.X, -p.Y),
                3 => (p.Y, -p.X),
                _ => (p.X, p.Y),
            };
            if (Mirrored) x = -x;
            return new CoordPoint(origin.X + x, origin.Y + y);
        }

        /// <summary>The corners of a box moved onto the sheet, lowest first, as Altium stores a placed rectangle.</summary>
        public (CoordPoint Min, CoordPoint Max) Box(CoordPoint a, CoordPoint b)
        {
            var (p, q) = (Point(a), Point(b));
            return (new CoordPoint(Coord.Min(p.X, q.X), Coord.Min(p.Y, q.Y)),
                new CoordPoint(Coord.Max(p.X, q.X), Coord.Max(p.Y, q.Y)));
        }

        public PinOrientation Orientation(PinOrientation o)
        {
            var turned = ((int)o + QuarterTurns) % 4;
            if (Mirrored) turned = (6 - turned) % 4; // right and left swap, up and down stay
            return (PinOrientation)turned;
        }

        /// <summary>
        /// An arc's start and end angles moved onto the sheet: turned with the component, and when mirrored, each
        /// reflected (180° − a) with start and end swapped so the arc still runs anticlockwise. A full circle stays one.
        /// </summary>
        public (double Start, double End) Sweep(double start, double end)
        {
            if (Math.Abs(end - start) >= 360)
                return (start, end);
            var (s, e) = (start + 90 * QuarterTurns, end + 90 * QuarterTurns);
            if (Mirrored) (s, e) = (180 - e, 180 - s);
            return (Normalize(s), Normalize(e));
        }
    }
}
