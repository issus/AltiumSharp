using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>What a layer of a <see cref="PcbLayerStackDefinition"/> is, as Altium's Layer Stack Manager names it.</summary>
public enum PcbStackLayerKind
{
    /// <summary>A signal (routing) copper layer.</summary>
    Signal,

    /// <summary>An internal plane: a negative copper layer given over to one net.</summary>
    Plane,

    /// <summary>A prepreg dielectric.</summary>
    Prepreg,

    /// <summary>A core dielectric.</summary>
    Core,

    /// <summary>A dielectric of no particular type.</summary>
    Dielectric,
}

/// <summary>One copper or dielectric layer of a <see cref="PcbLayerStackDefinition"/>.</summary>
public sealed class PcbStackLayer
{
    /// <summary>What the layer is.</summary>
    public PcbStackLayerKind Kind { get; init; }

    /// <summary>
    /// The layer's name, as the Layer Stack Manager shows it. Null gives Altium's names: <c>Top Layer</c> and
    /// <c>Bottom Layer</c> for the outer copper, <c>Layer n</c> for inner signal layers, <c>Plane n</c> for planes,
    /// <c>Core n</c> for cores and <c>Dielectric n</c> for the other dielectrics.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>The copper's thickness, or the dielectric's height.</summary>
    public Coord Thickness { get; set; }

    /// <summary>A dielectric's material, such as <c>FR-4</c> or <c>PP-006</c>.</summary>
    public string? Material { get; set; }

    /// <summary>A dielectric's relative permittivity (Dk).</summary>
    public double DielectricConstant { get; set; }

    /// <summary>A dielectric's loss tangent (Df); null when not given.</summary>
    public double? LossTangent { get; set; }

    /// <summary>A plane's net; null for a plane on no net.</summary>
    public string? Net { get; set; }

    /// <summary>How far a plane's copper is pulled back from the board edge (Altium's default is 20 mil).</summary>
    public Coord Pullback { get; set; } = Coord.FromMils(20);

    /// <summary>
    /// The layer id primitives use for a copper layer: 1 for the top, 32 for the bottom, 2–31 for the inner signal
    /// layers and 39–54 for planes (Internal Plane 1–16). Null gives the next free id in stack order; a stack read
    /// from a board (<see cref="PcbDocument.GetLayerStack"/>) keeps the ids its layers have.
    /// </summary>
    public int? Layer { get; set; }

    /// <summary>Whether the layer is copper (a signal layer or a plane).</summary>
    public bool IsCopper => Kind is PcbStackLayerKind.Signal or PcbStackLayerKind.Plane;

    /// <summary>Whether the layer is a dielectric (prepreg, core or plain dielectric).</summary>
    public bool IsDielectric => !IsCopper;

    // The dielectric's number in the board's layer ids (0x0104nnnn), kept from a stack read from a board.
    internal int? DielectricNumber { get; set; }

    // A copper layer's foil orientation as read from a board (true: COPPERORIENTATION=1, false: none); null for a layer
    // made in code, which takes the orientation Altium's Layer Stack Manager gives it.
    internal bool? Orientation { get; set; }

    /// <inheritdoc />
    public override string ToString() => IsCopper
        ? $"{Kind} {Name} {Thickness.ToMm():0.####} mm{(Net is null ? "" : $" ({Net})")}"
        : $"{Kind} {Name} {Thickness.ToMm():0.####} mm {Material} Dk {DielectricConstant:0.###}";
}

/// <summary>The solder mask coat on one side of a board.</summary>
public sealed class PcbSolderMaskCoat
{
    /// <summary>The coat's thickness (Altium's default is 0.4 mil).</summary>
    public Coord Thickness { get; set; } = Coord.FromMils(0.4);

    /// <summary>The coat's relative permittivity (Altium's default is 3.5).</summary>
    public double DielectricConstant { get; set; } = 3.5;

    /// <summary>The coat's material (Altium's default is <c>Solder Resist</c>).</summary>
    public string Material { get; set; } = "Solder Resist";
}

/// <summary>
/// A board's layer stack as Altium's Layer Stack Manager describes it: its copper (signal layers and planes) and the
/// dielectrics between, from the top copper to the bottom, with a solder mask on each side. Give it to
/// <see cref="PcbDocument.SetLayerStack"/>; <see cref="PcbDocument.GetLayerStack"/> reads a board's.
/// </summary>
/// <example><code>
/// var stack = new PcbLayerStackDefinition()
///     .Signal("Top Layer", PcbLayerStackDefinition.Ounces(1))
///     .Prepreg(Coord.FromMm(0.2), "7628", 4.4)
///     .Plane("GND", net: "GND")
///     .Core(Coord.FromMm(1.0), "FR-4", 4.6)
///     .Plane("PWR", net: "3V3")
///     .Prepreg(Coord.FromMm(0.2), "7628", 4.4)
///     .Signal("Bottom Layer", PcbLayerStackDefinition.Ounces(1));
/// board.SetLayerStack(stack);
/// </code></example>
public sealed class PcbLayerStackDefinition
{
    /// <summary>The most signal layers Altium supports (the top, the bottom and 30 inner layers).</summary>
    public const int MaxSignalLayers = 32;

    /// <summary>The most planes Altium supports.</summary>
    public const int MaxPlanes = 16;

    /// <summary>The copper and dielectric layers, from the top copper to the bottom copper.</summary>
    public List<PcbStackLayer> Layers { get; } = new();

    /// <summary>The top side's solder mask.</summary>
    public PcbSolderMaskCoat TopSolderMask { get; set; } = new();

    /// <summary>The bottom side's solder mask.</summary>
    public PcbSolderMaskCoat BottomSolderMask { get; set; } = new();

    /// <summary>
    /// The thickness of copper of <paramref name="ounces"/> per square foot, as Altium's new boards count it (1 oz =
    /// 1.4 mil, about 35.6 µm). For a fabricator's figure use <see cref="Coord.FromMm"/> or <see cref="Coord.FromMils"/>.
    /// </summary>
    public static Coord Ounces(double ounces) => Coord.FromMils(1.4 * ounces);

    /// <summary>The copper layers (signal layers and planes), top to bottom.</summary>
    public IEnumerable<PcbStackLayer> CopperLayers => Layers.Where(l => l.IsCopper);

    /// <summary>The board's finished thickness: every layer and both solder masks.</summary>
    public Coord Thickness => Coord.FromRaw(checked((int)(Layers.Sum(l => (long)l.Thickness.ToRaw())
        + TopSolderMask.Thickness.ToRaw() + BottomSolderMask.Thickness.ToRaw())));

    /// <summary>Adds a signal layer of <paramref name="copper"/> thickness (1 oz when not given).</summary>
    public PcbLayerStackDefinition Signal(string? name = null, Coord? copper = null)
    {
        Layers.Add(new PcbStackLayer { Kind = PcbStackLayerKind.Signal, Name = name, Thickness = copper ?? Ounces(1) });
        return this;
    }

    /// <summary>Adds a plane on <paramref name="net"/>, of <paramref name="copper"/> thickness (1 oz when not given).</summary>
    public PcbLayerStackDefinition Plane(string? name = null, string? net = null, Coord? copper = null, Coord? pullback = null)
    {
        Layers.Add(new PcbStackLayer
        {
            Kind = PcbStackLayerKind.Plane, Name = name, Net = net, Thickness = copper ?? Ounces(1),
            Pullback = pullback ?? Coord.FromMils(20),
        });
        return this;
    }

    /// <summary>Adds a prepreg of <paramref name="thickness"/>.</summary>
    public PcbLayerStackDefinition Prepreg(Coord thickness, string material = "PP-006", double dielectricConstant = 4.1, double? lossTangent = null, string? name = null) =>
        AddDielectric(PcbStackLayerKind.Prepreg, thickness, material, dielectricConstant, lossTangent, name);

    /// <summary>Adds a core of <paramref name="thickness"/>.</summary>
    public PcbLayerStackDefinition Core(Coord thickness, string material = "FR-4", double dielectricConstant = 4.8, double? lossTangent = null, string? name = null) =>
        AddDielectric(PcbStackLayerKind.Core, thickness, material, dielectricConstant, lossTangent, name);

    /// <summary>Adds a dielectric of no particular type, of <paramref name="thickness"/>.</summary>
    public PcbLayerStackDefinition Dielectric(Coord thickness, string material = "FR-4", double dielectricConstant = 4.8, double? lossTangent = null, string? name = null) =>
        AddDielectric(PcbStackLayerKind.Dielectric, thickness, material, dielectricConstant, lossTangent, name);

    private PcbLayerStackDefinition AddDielectric(PcbStackLayerKind kind, Coord thickness, string material, double dk, double? df, string? name)
    {
        Layers.Add(new PcbStackLayer { Kind = kind, Name = name, Thickness = thickness, Material = material, DielectricConstant = dk, LossTangent = df });
        return this;
    }

    /// <summary>
    /// A symmetric stack of <paramref name="copperLayers"/> signal layers making a board <paramref name="boardThickness"/>
    /// thick (1.6 mm when not given): a single core for two layers; otherwise prepreg under each outer layer and cores
    /// and prepregs alternating between, as a fabricator laminates them. The dielectric is shared out so the board comes
    /// to its thickness: each prepreg <paramref name="prepreg"/> thick (0.2 mm when not given) and the cores the rest, or
    /// all alike when that would leave the cores thinner than the prepreg.
    /// </summary>
    /// <param name="copperLayers">The number of signal layers, 2 to 32.</param>
    /// <param name="boardThickness">The finished board thickness, masks included.</param>
    /// <param name="outerCopper">The top and bottom copper thickness (1 oz when not given).</param>
    /// <param name="innerCopper">The inner copper thickness (1 oz when not given).</param>
    /// <param name="prepreg">Each prepreg's thickness.</param>
    /// <exception cref="ArgumentOutOfRangeException">A layer count out of range, or a board too thin for its copper.</exception>
    public static PcbLayerStackDefinition Standard(int copperLayers, Coord? boardThickness = null, Coord? outerCopper = null,
        Coord? innerCopper = null, Coord? prepreg = null)
    {
        if (copperLayers is < 2 or > MaxSignalLayers)
            throw new ArgumentOutOfRangeException(nameof(copperLayers), copperLayers, $"A board has 2 to {MaxSignalLayers} signal layers.");
        var stack = new PcbLayerStackDefinition();
        var outer = outerCopper ?? Ounces(1);
        var inner = innerCopper ?? Ounces(1);
        var total = (boardThickness ?? Coord.FromMm(1.6)).ToRaw();
        long copper = 2L * outer.ToRaw() + (copperLayers - 2L) * inner.ToRaw();
        long dielectric = total - copper - stack.TopSolderMask.Thickness.ToRaw() - stack.BottomSolderMask.Thickness.ToRaw();
        if (dielectric <= 0)
            throw new ArgumentOutOfRangeException(nameof(boardThickness), boardThickness, "The board is too thin for its copper.");

        var dielectrics = copperLayers - 1;
        var prepregs = copperLayers == 2 ? 0 : copperLayers / 2;
        var cores = dielectrics - prepregs;
        long pp = (prepreg ?? Coord.FromMm(0.2)).ToRaw(), core = cores == 0 ? 0 : (dielectric - prepregs * pp) / cores;
        if (copperLayers > 2 && core < pp) pp = core = dielectric / dielectrics;

        for (var i = 0; i < copperLayers; i++)
        {
            stack.Signal(null, i == 0 || i == copperLayers - 1 ? outer : inner);
            if (i == copperLayers - 1) break;
            // Prepreg under each outer layer, then cores and prepregs alternating: Top PP L2 Core L3 PP L4 ... Bottom.
            var isPrepreg = copperLayers > 2 && i % 2 == 0;
            if (copperLayers == 2) stack.Core(Coord.FromRaw(checked((int)dielectric)));
            else if (isPrepreg) stack.Prepreg(Coord.FromRaw(checked((int)pp)));
            else stack.Core(Coord.FromRaw(checked((int)core)));
        }
        return stack;
    }

    /// <summary>
    /// Checks the stack is one Altium can hold: copper at the top and bottom, a dielectric between copper layers, 2 to
    /// 32 signal layers and up to 16 planes, positive thicknesses, and layer ids in range and distinct.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stack breaks one of these.</exception>
    public void Validate()
    {
        void Fail(string message) => throw new InvalidOperationException(message);
        if (Layers.Count < 3) Fail("A stack needs copper at the top and bottom with a dielectric between.");
        if (Layers[0].Kind != PcbStackLayerKind.Signal || Layers[^1].Kind != PcbStackLayerKind.Signal)
            Fail("The top and bottom layers of a stack must be signal layers.");
        for (var i = 1; i < Layers.Count; i++)
            if (Layers[i].IsCopper && Layers[i - 1].IsCopper)
                Fail($"Layers {i} and {i + 1} of the stack ({Layers[i - 1].Name ?? Layers[i - 1].Kind.ToString()}, {Layers[i].Name ?? Layers[i].Kind.ToString()}) are both copper: a dielectric must lie between.");
        var signals = Layers.Count(l => l.Kind == PcbStackLayerKind.Signal);
        var planes = Layers.Count(l => l.Kind == PcbStackLayerKind.Plane);
        if (signals > MaxSignalLayers) Fail($"A stack has at most {MaxSignalLayers} signal layers, not {signals}.");
        if (planes > MaxPlanes) Fail($"A stack has at most {MaxPlanes} planes, not {planes}.");
        foreach (var layer in Layers)
            if (layer.Thickness <= Coord.Zero) Fail($"The {layer.Kind.ToString().ToLowerInvariant()} {layer.Name} has no thickness.");
        var signal = Layers.Where(l => l.Kind == PcbStackLayerKind.Signal).ToList();
        for (var i = 0; i < signal.Count; i++)
        {
            var id = signal[i].Layer;
            if (id is null) continue;
            var ok = i == 0 ? id == 1 : i == signal.Count - 1 ? id == 32 : id is >= 2 and <= 31;
            if (!ok) Fail($"The signal layer {signal[i].Name} cannot be layer {id}: the top is 1, the bottom 32 and inner layers 2 to 31.");
        }
        foreach (var plane in Layers.Where(l => l.Kind == PcbStackLayerKind.Plane && l.Layer is not null))
            if (plane.Layer is not (>= 39 and <= 54)) Fail($"The plane {plane.Name} cannot be layer {plane.Layer}: planes are 39 to 54.");
        var ids = CopperLayers.Select(l => l.Layer).OfType<int>().ToList();
        if (ids.Distinct().Count() != ids.Count) Fail("Two copper layers of the stack have the same layer id.");
    }
}
