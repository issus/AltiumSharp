using System.Globalization;
using System.Text;

namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// The "Layer Type" Altium Designer gives a mechanical layer. The values are the ordinals Altium stores in
/// the <c>LayerKindMapping</c> table; the header spells them as text (<c>MECHKIND=AssemblyTop</c>).
/// The paired kinds (<c>…Top</c>/<c>…Bottom</c>) belong to a component layer pair: see
/// <see cref="PcbComponentLayerType"/> and <see cref="PcbMechanicalLayers.AddComponentLayerPair(PcbComponentLayerType)"/>.
/// </summary>
public enum PcbMechanicalLayerKind
{
    /// <summary>No layer type (an ordinary mechanical layer).</summary>
    NotSet = 0,
    /// <summary>Top Assembly.</summary>
    AssemblyTop = 1,
    /// <summary>Bottom Assembly.</summary>
    AssemblyBottom = 2,
    /// <summary>Assembly Notes (single layer).</summary>
    AssemblyNotes = 3,
    /// <summary>Board (single layer).</summary>
    Board = 4,
    /// <summary>Top Coating.</summary>
    CoatingTop = 5,
    /// <summary>Bottom Coating.</summary>
    CoatingBottom = 6,
    /// <summary>Top Component Center.</summary>
    ComponentCenterTop = 7,
    /// <summary>Bottom Component Center.</summary>
    ComponentCenterBottom = 8,
    /// <summary>Top Component Outline.</summary>
    ComponentOutlineTop = 9,
    /// <summary>Bottom Component Outline.</summary>
    ComponentOutlineBottom = 10,
    /// <summary>Top Courtyard.</summary>
    CourtyardTop = 11,
    /// <summary>Bottom Courtyard.</summary>
    CourtyardBottom = 12,
    /// <summary>Top Designator.</summary>
    DesignatorTop = 13,
    /// <summary>Bottom Designator.</summary>
    DesignatorBottom = 14,
    /// <summary>Dimensions (single layer).</summary>
    Dimensions = 15,
    /// <summary>Top Dimensions.</summary>
    DimensionsTop = 16,
    /// <summary>Bottom Dimensions.</summary>
    DimensionsBottom = 17,
    /// <summary>Fab Notes (single layer).</summary>
    FabNotes = 18,
    /// <summary>Top Glue Points.</summary>
    GluePointsTop = 19,
    /// <summary>Bottom Glue Points.</summary>
    GluePointsBottom = 20,
    /// <summary>Top Gold Plating.</summary>
    GoldPlatingTop = 21,
    /// <summary>Bottom Gold Plating.</summary>
    GoldPlatingBottom = 22,
    /// <summary>Top Value.</summary>
    ValueTop = 23,
    /// <summary>Bottom Value.</summary>
    ValueBottom = 24,
    /// <summary>V-Cut (single layer).</summary>
    VCut = 25,
    /// <summary>Top 3D Body (header text <c>3DBodyTop</c>).</summary>
    Body3DTop = 26,
    /// <summary>Bottom 3D Body (header text <c>3DBodyBottom</c>).</summary>
    Body3DBottom = 27,
    /// <summary>Route Tool Path (single layer).</summary>
    RouteToolPath = 28,
    /// <summary>Sheet (single layer).</summary>
    Sheet = 29,
    /// <summary>Board Shape (single layer).</summary>
    BoardShape = 30,
    /// <summary>Top Die Pads.</summary>
    DiePadsTop = 45,
    /// <summary>Bottom Die Pads.</summary>
    DiePadsBottom = 46,
    /// <summary>Top Wire Bonding.</summary>
    WirebondingTop = 47,
    /// <summary>Bottom Wire Bonding.</summary>
    WirebondingBottom = 48,
}

/// <summary>
/// The layer types Altium Designer offers for a component layer pair (a top and a bottom mechanical layer
/// that swap when a component is flipped to the other side of the board).
/// </summary>
public enum PcbComponentLayerType
{
    /// <summary>Top/Bottom Assembly.</summary>
    Assembly,
    /// <summary>Top/Bottom Coating.</summary>
    Coating,
    /// <summary>Top/Bottom Component Center.</summary>
    ComponentCenter,
    /// <summary>Top/Bottom Component Outline.</summary>
    ComponentOutline,
    /// <summary>Top/Bottom Courtyard.</summary>
    Courtyard,
    /// <summary>Top/Bottom Designator.</summary>
    Designator,
    /// <summary>Top/Bottom Dimensions.</summary>
    Dimensions,
    /// <summary>Top/Bottom Glue Points.</summary>
    GluePoints,
    /// <summary>Top/Bottom Gold Plating.</summary>
    GoldPlating,
    /// <summary>Top/Bottom Value.</summary>
    Value,
    /// <summary>Top/Bottom 3D Body.</summary>
    Body3D,
    /// <summary>Top/Bottom Die Pads.</summary>
    DiePads,
    /// <summary>Top/Bottom Wire Bonding.</summary>
    WireBonding,
}

/// <summary>Helpers for <see cref="PcbMechanicalLayerKind"/> and <see cref="PcbComponentLayerType"/>.</summary>
public static class PcbMechanicalLayerKinds
{
    private static readonly Dictionary<PcbMechanicalLayerKind, string> Texts = new()
    {
        [PcbMechanicalLayerKind.AssemblyTop] = "AssemblyTop",
        [PcbMechanicalLayerKind.AssemblyBottom] = "AssemblyBottom",
        [PcbMechanicalLayerKind.AssemblyNotes] = "AssemblyNotes",
        [PcbMechanicalLayerKind.Board] = "Board",
        [PcbMechanicalLayerKind.CoatingTop] = "CoatingTop",
        [PcbMechanicalLayerKind.CoatingBottom] = "CoatingBottom",
        [PcbMechanicalLayerKind.ComponentCenterTop] = "ComponentCenterTop",
        [PcbMechanicalLayerKind.ComponentCenterBottom] = "ComponentCenterBottom",
        [PcbMechanicalLayerKind.ComponentOutlineTop] = "ComponentOutlineTop",
        [PcbMechanicalLayerKind.ComponentOutlineBottom] = "ComponentOutlineBottom",
        [PcbMechanicalLayerKind.CourtyardTop] = "CourtyardTop",
        [PcbMechanicalLayerKind.CourtyardBottom] = "CourtyardBottom",
        [PcbMechanicalLayerKind.DesignatorTop] = "DesignatorTop",
        [PcbMechanicalLayerKind.DesignatorBottom] = "DesignatorBottom",
        [PcbMechanicalLayerKind.Dimensions] = "Dimensions",
        [PcbMechanicalLayerKind.DimensionsTop] = "DimensionsTop",
        [PcbMechanicalLayerKind.DimensionsBottom] = "DimensionsBottom",
        [PcbMechanicalLayerKind.FabNotes] = "FabNotes",
        [PcbMechanicalLayerKind.GluePointsTop] = "GluePointsTop",
        [PcbMechanicalLayerKind.GluePointsBottom] = "GluePointsBottom",
        [PcbMechanicalLayerKind.GoldPlatingTop] = "GoldPlatingTop",
        [PcbMechanicalLayerKind.GoldPlatingBottom] = "GoldPlatingBottom",
        [PcbMechanicalLayerKind.ValueTop] = "ValueTop",
        [PcbMechanicalLayerKind.ValueBottom] = "ValueBottom",
        [PcbMechanicalLayerKind.VCut] = "VCut",
        [PcbMechanicalLayerKind.Body3DTop] = "3DBodyTop",
        [PcbMechanicalLayerKind.Body3DBottom] = "3DBodyBottom",
        [PcbMechanicalLayerKind.RouteToolPath] = "RouteToolPath",
        [PcbMechanicalLayerKind.Sheet] = "Sheet",
        [PcbMechanicalLayerKind.BoardShape] = "BoardShape",
        [PcbMechanicalLayerKind.DiePadsTop] = "DiePadsTop",
        [PcbMechanicalLayerKind.DiePadsBottom] = "DiePadsBottom",
        [PcbMechanicalLayerKind.WirebondingTop] = "WirebondingTop",
        [PcbMechanicalLayerKind.WirebondingBottom] = "WirebondingBottom",
    };

    private static readonly Dictionary<string, PcbMechanicalLayerKind> ByText =
        Texts.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.OrdinalIgnoreCase);

    // Type → (top kind, bottom kind, top name, bottom name). Names are the ones Altium Designer gives the
    // layers when the pair is created.
    private static readonly Dictionary<PcbComponentLayerType, (PcbMechanicalLayerKind Top, PcbMechanicalLayerKind Bottom, string TopName, string BottomName)> Pairs = new()
    {
        [PcbComponentLayerType.Assembly] = (PcbMechanicalLayerKind.AssemblyTop, PcbMechanicalLayerKind.AssemblyBottom, "Top Assembly", "Bottom Assembly"),
        [PcbComponentLayerType.Coating] = (PcbMechanicalLayerKind.CoatingTop, PcbMechanicalLayerKind.CoatingBottom, "Top Coating", "Bottom Coating"),
        [PcbComponentLayerType.ComponentCenter] = (PcbMechanicalLayerKind.ComponentCenterTop, PcbMechanicalLayerKind.ComponentCenterBottom, "Top Component Center", "Bottom Component Center"),
        [PcbComponentLayerType.ComponentOutline] = (PcbMechanicalLayerKind.ComponentOutlineTop, PcbMechanicalLayerKind.ComponentOutlineBottom, "Top Component Outline", "Bottom Component Outline"),
        [PcbComponentLayerType.Courtyard] = (PcbMechanicalLayerKind.CourtyardTop, PcbMechanicalLayerKind.CourtyardBottom, "Top Courtyard", "Bottom Courtyard"),
        [PcbComponentLayerType.Designator] = (PcbMechanicalLayerKind.DesignatorTop, PcbMechanicalLayerKind.DesignatorBottom, "Top Designator", "Bottom Designator"),
        [PcbComponentLayerType.Dimensions] = (PcbMechanicalLayerKind.DimensionsTop, PcbMechanicalLayerKind.DimensionsBottom, "Top Dimensions", "Bottom Dimensions"),
        [PcbComponentLayerType.GluePoints] = (PcbMechanicalLayerKind.GluePointsTop, PcbMechanicalLayerKind.GluePointsBottom, "Top Glue Points", "Bottom Glue Points"),
        [PcbComponentLayerType.GoldPlating] = (PcbMechanicalLayerKind.GoldPlatingTop, PcbMechanicalLayerKind.GoldPlatingBottom, "Top Gold Plating", "Bottom Gold Plating"),
        [PcbComponentLayerType.Value] = (PcbMechanicalLayerKind.ValueTop, PcbMechanicalLayerKind.ValueBottom, "Top Value", "Bottom Value"),
        [PcbComponentLayerType.Body3D] = (PcbMechanicalLayerKind.Body3DTop, PcbMechanicalLayerKind.Body3DBottom, "Top 3D Body", "Bottom 3D Body"),
        [PcbComponentLayerType.DiePads] = (PcbMechanicalLayerKind.DiePadsTop, PcbMechanicalLayerKind.DiePadsBottom, "Top Die", "Bottom Die"),
        [PcbComponentLayerType.WireBonding] = (PcbMechanicalLayerKind.WirebondingTop, PcbMechanicalLayerKind.WirebondingBottom, "Top Wire Bonding", "Bottom Wire Bonding"),
    };

    /// <summary>The header text of a kind (<c>AssemblyTop</c>, <c>3DBodyTop</c>, …); null for <see cref="PcbMechanicalLayerKind.NotSet"/>.</summary>
    public static string? ToHeaderText(PcbMechanicalLayerKind kind) => Texts.GetValueOrDefault(kind);

    /// <summary>The kind for a header text, or <see cref="PcbMechanicalLayerKind.NotSet"/> when the text is not one Altium writes.</summary>
    public static PcbMechanicalLayerKind FromHeaderText(string? text) =>
        text is not null && ByText.TryGetValue(text, out var kind) ? kind : PcbMechanicalLayerKind.NotSet;

    /// <summary>The top-side kind of a component layer pair type.</summary>
    public static PcbMechanicalLayerKind TopKind(PcbComponentLayerType type) => Get(type).Top;

    /// <summary>The bottom-side kind of a component layer pair type.</summary>
    public static PcbMechanicalLayerKind BottomKind(PcbComponentLayerType type) => Get(type).Bottom;

    /// <summary>The name Altium Designer gives the top layer of a new pair of this type (e.g. <c>Top Assembly</c>).</summary>
    public static string TopName(PcbComponentLayerType type) => Get(type).TopName;

    /// <summary>The name Altium Designer gives the bottom layer of a new pair of this type (e.g. <c>Bottom Assembly</c>).</summary>
    public static string BottomName(PcbComponentLayerType type) => Get(type).BottomName;

    /// <summary>The component layer pair type a paired kind belongs to, or null for a single-layer kind.</summary>
    public static PcbComponentLayerType? PairTypeOf(PcbMechanicalLayerKind kind)
    {
        foreach (var (type, pair) in Pairs)
            if (pair.Top == kind || pair.Bottom == kind) return type;
        return null;
    }

    /// <summary>True when the kind is the top side of a component layer pair.</summary>
    public static bool IsTopKind(PcbMechanicalLayerKind kind) => Pairs.Values.Any(p => p.Top == kind);

    private static (PcbMechanicalLayerKind Top, PcbMechanicalLayerKind Bottom, string TopName, string BottomName) Get(PcbComponentLayerType type) =>
        Pairs.TryGetValue(type, out var pair) ? pair : throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown component layer type.");
}

/// <summary>
/// One of the 32 mechanical layers of a PCB library: its name, whether it is enabled, and its layer type.
/// </summary>
public sealed class PcbMechanicalLayer
{
    /// <summary>The base of the 32-bit (V7) layer ids of mechanical layers: Mechanical N is <c>0x01020000 + N</c>.</summary>
    public const int V7MechanicalBase = 0x01020000;

    private PcbMechanicalLayerKind _kind;
    private string? _kindText;

    internal PcbMechanicalLayer(int number, string name, bool enabled, string? kindText)
    {
        Number = number;
        Name = name;
        Enabled = enabled;
        KindText = kindText;
    }

    /// <summary>The mechanical layer number, 1 to 32.</summary>
    public int Number { get; }

    /// <summary>
    /// The layer id to give a primitive (<c>track.Layer</c>, <c>arc.Layer</c>, …) to place it on this layer:
    /// 57–72 for Mechanical 1–16, and the 32-bit layer id <c>0x01020000 + N</c> for Mechanical 17–32.
    /// </summary>
    public int LayerId => LayerIdOf(Number);

    /// <summary>The layer's display name (e.g. <c>Mechanical 13</c> or <c>Top Assembly</c>).</summary>
    public string Name { get; set; }

    /// <summary>Whether the layer is enabled (shown in Altium's layer list and the View Configuration).</summary>
    public bool Enabled { get; set; }

    /// <summary>The layer type; <see cref="PcbMechanicalLayerKind.NotSet"/> for an ordinary layer.</summary>
    public PcbMechanicalLayerKind Kind
    {
        get => _kind;
        set
        {
            _kind = value;
            _kindText = PcbMechanicalLayerKinds.ToHeaderText(value);
        }
    }

    /// <summary>
    /// The layer type as the header spells it (<c>MECHKIND</c>); null when none. A text this library does not
    /// know is kept here (with <see cref="Kind"/> <see cref="PcbMechanicalLayerKind.NotSet"/>) so it round-trips.
    /// </summary>
    public string? KindText
    {
        get => _kindText;
        set
        {
            _kindText = string.IsNullOrEmpty(value) ? null : value;
            _kind = PcbMechanicalLayerKinds.FromHeaderText(_kindText);
        }
    }

    /// <summary>The primitive layer id of Mechanical <paramref name="number"/> (1–32).</summary>
    public static int LayerIdOf(int number) => number switch
    {
        >= 1 and <= 16 => 56 + number,
        >= 17 and <= 32 => V7MechanicalBase + number,
        _ => throw new ArgumentOutOfRangeException(nameof(number), number, "Mechanical layers are numbered 1 to 32."),
    };

    /// <summary>The mechanical layer number of a primitive layer id, or null when it is not a mechanical layer.</summary>
    public static int? NumberOf(int layerId) => layerId switch
    {
        >= 57 and <= 72 => layerId - 56,
        > V7MechanicalBase and <= V7MechanicalBase + 0xFFFF => layerId - V7MechanicalBase,
        _ => null,
    };

    /// <summary>The id Altium's <c>LayerKindMapping</c> table uses for Mechanical <paramref name="number"/>.</summary>
    internal static uint KindMappingId(int number) => number <= 16 ? (uint)(56 + number) : 0x04000000u + (uint)number;

    /// <inheritdoc />
    public override string ToString() => $"Mechanical {Number}: {Name}{(Enabled ? "" : " (disabled)")}{(KindText is null ? "" : $" [{KindText}]")}";
}

/// <summary>
/// A pair of mechanical layers Altium treats as the top and bottom sides of one layer: objects on one move to
/// the other when a component is flipped. A component layer pair also carries a <see cref="Type"/>.
/// </summary>
/// <param name="TopNumber">The mechanical layer number of the top (first) layer.</param>
/// <param name="BottomNumber">The mechanical layer number of the bottom (second) layer.</param>
public readonly record struct PcbMechanicalLayerPair(int TopNumber, int BottomNumber)
{
    /// <summary>The primitive layer id of the top layer (see <see cref="PcbMechanicalLayer.LayerId"/>).</summary>
    public int TopLayer => PcbMechanicalLayer.LayerIdOf(TopNumber);

    /// <summary>The primitive layer id of the bottom layer (see <see cref="PcbMechanicalLayer.LayerId"/>).</summary>
    public int BottomLayer => PcbMechanicalLayer.LayerIdOf(BottomNumber);

    /// <summary>The layer id on the other side of the pair from <paramref name="layerId"/>, or null when it is in neither.</summary>
    public int? Opposite(int layerId) => layerId == TopLayer ? BottomLayer : layerId == BottomLayer ? TopLayer : null;
}

/// <summary>
/// The mechanical layers of a PCB library — names, enabled state, layer types — and the layer pairs, including
/// the component layer pairs (Top/Bottom Assembly, Courtyard, 3D Body, …) Altium Designer's Layer Stack Manager
/// creates. Saved in the library header (and its <c>LayerKindMapping</c>) as Altium Designer saves them.
/// </summary>
public sealed class PcbMechanicalLayers
{
    /// <summary>The number of mechanical layers.</summary>
    public const int Count = 32;

    private readonly PcbMechanicalLayer[] _layers;
    private readonly List<PcbMechanicalLayerPair> _pairs = new();

    // The state as read, so a write changes the header only when something here was changed.
    private readonly string _baselineKey;
    internal bool[] BaselineEnabled { get; }

    internal PcbMechanicalLayers(IEnumerable<PcbMechanicalLayer> layers, IEnumerable<PcbMechanicalLayerPair> pairs)
    {
        _layers = new PcbMechanicalLayer[Count];
        foreach (var layer in layers) _layers[layer.Number - 1] = layer;
        for (var i = 0; i < Count; i++)
            _layers[i] ??= new PcbMechanicalLayer(i + 1, $"Mechanical {i + 1}", false, null);
        _pairs.AddRange(pairs);
        _baselineKey = StateKey();
        BaselineEnabled = _layers.Select(l => l.Enabled).ToArray();
    }

    /// <summary>All 32 mechanical layers, Mechanical 1 first.</summary>
    public IReadOnlyList<PcbMechanicalLayer> Layers => _layers;

    /// <summary>Mechanical layer <paramref name="number"/> (1–32).</summary>
    public PcbMechanicalLayer this[int number] =>
        number is >= 1 and <= Count ? _layers[number - 1]
            : throw new ArgumentOutOfRangeException(nameof(number), number, "Mechanical layers are numbered 1 to 32.");

    /// <summary>The layer pairs, in the order they were created.</summary>
    public IReadOnlyList<PcbMechanicalLayerPair> Pairs => _pairs;

    /// <summary>The mechanical layer with the given layer type, or null.</summary>
    public PcbMechanicalLayer? Find(PcbMechanicalLayerKind kind) =>
        kind == PcbMechanicalLayerKind.NotSet ? null : _layers.FirstOrDefault(l => l.Kind == kind);

    /// <summary>The component layer pair of the given type, or null when the library has none.</summary>
    public PcbMechanicalLayerPair? GetComponentLayerPair(PcbComponentLayerType type)
    {
        var top = Find(PcbMechanicalLayerKinds.TopKind(type));
        var bottom = Find(PcbMechanicalLayerKinds.BottomKind(type));
        if (top is null || bottom is null) return null;
        foreach (var pair in _pairs)
            if ((pair.TopNumber == top.Number && pair.BottomNumber == bottom.Number)
                || (pair.TopNumber == bottom.Number && pair.BottomNumber == top.Number))
                return pair;
        return null;
    }

    /// <summary>The pair a mechanical layer belongs to, or null.</summary>
    public PcbMechanicalLayerPair? PairOf(int number)
    {
        foreach (var pair in _pairs)
            if (pair.TopNumber == number || pair.BottomNumber == number) return pair;
        return null;
    }

    /// <summary>
    /// Adds a component layer pair of <paramref name="type"/> on the first two mechanical layers that have no
    /// layer type and are in no pair (Mechanical 1 and 2 in a new library), as Altium Designer's
    /// "Add Component Layer Pair" does. The layers are enabled and given Altium's names for the type
    /// (<c>Top Assembly</c> / <c>Bottom Assembly</c>, …).
    /// </summary>
    /// <returns>The new pair; give primitives its <see cref="PcbMechanicalLayerPair.TopLayer"/> or
    /// <see cref="PcbMechanicalLayerPair.BottomLayer"/>.</returns>
    /// <exception cref="InvalidOperationException">The library already has a layer of this type, or fewer than two free layers.</exception>
    public PcbMechanicalLayerPair AddComponentLayerPair(PcbComponentLayerType type)
    {
        var free = _layers.Where(l => l.KindText is null && PairOf(l.Number) is null).Take(2).ToList();
        if (free.Count < 2)
            throw new InvalidOperationException("There are not two free mechanical layers for a new component layer pair.");
        return AddComponentLayerPair(type, free[0].Number, free[1].Number);
    }

    /// <summary>
    /// Adds a component layer pair of <paramref name="type"/> on Mechanical <paramref name="topNumber"/> (top) and
    /// Mechanical <paramref name="bottomNumber"/> (bottom). The layers are enabled, given the type's top and
    /// bottom layer types, and named as Altium Designer names them unless names are given.
    /// </summary>
    /// <exception cref="InvalidOperationException">The library already has a layer of this type, or either layer is already in a pair.</exception>
    public PcbMechanicalLayerPair AddComponentLayerPair(PcbComponentLayerType type, int topNumber, int bottomNumber,
        string? topName = null, string? bottomName = null)
    {
        var topKind = PcbMechanicalLayerKinds.TopKind(type);
        var bottomKind = PcbMechanicalLayerKinds.BottomKind(type);
        if (Find(topKind) is { } t)
            throw new InvalidOperationException($"Mechanical {t.Number} already has the layer type {PcbMechanicalLayerKinds.ToHeaderText(topKind)}.");
        if (Find(bottomKind) is { } b)
            throw new InvalidOperationException($"Mechanical {b.Number} already has the layer type {PcbMechanicalLayerKinds.ToHeaderText(bottomKind)}.");

        var pair = AddPair(topNumber, bottomNumber);
        var top = this[topNumber];
        var bottom = this[bottomNumber];
        top.Kind = topKind;
        bottom.Kind = bottomKind;
        top.Name = topName ?? PcbMechanicalLayerKinds.TopName(type);
        bottom.Name = bottomName ?? PcbMechanicalLayerKinds.BottomName(type);
        return pair;
    }

    /// <summary>
    /// Pairs Mechanical <paramref name="topNumber"/> with Mechanical <paramref name="bottomNumber"/> (a pair without
    /// a layer type) and enables both.
    /// </summary>
    /// <exception cref="InvalidOperationException">Either layer is already in a pair.</exception>
    public PcbMechanicalLayerPair AddPair(int topNumber, int bottomNumber)
    {
        var top = this[topNumber];
        var bottom = this[bottomNumber];
        if (topNumber == bottomNumber)
            throw new ArgumentException("A layer pair needs two different layers.", nameof(bottomNumber));
        if (PairOf(topNumber) is not null)
            throw new InvalidOperationException($"Mechanical {topNumber} is already in a layer pair.");
        if (PairOf(bottomNumber) is not null)
            throw new InvalidOperationException($"Mechanical {bottomNumber} is already in a layer pair.");

        top.Enabled = true;
        bottom.Enabled = true;
        var pair = new PcbMechanicalLayerPair(topNumber, bottomNumber);
        _pairs.Add(pair);
        return pair;
    }

    /// <summary>
    /// Removes a pair. The layers stay enabled with their names; a paired layer type (Top/Bottom Assembly, …) is
    /// cleared from both, since Altium only gives those to the layers of a pair.
    /// </summary>
    /// <returns>True when the pair was there.</returns>
    public bool RemovePair(PcbMechanicalLayerPair pair)
    {
        var index = _pairs.FindIndex(p => p == pair || (p.TopNumber == pair.BottomNumber && p.BottomNumber == pair.TopNumber));
        if (index < 0) return false;
        var removed = _pairs[index];
        _pairs.RemoveAt(index);
        foreach (var number in new[] { removed.TopNumber, removed.BottomNumber })
        {
            var layer = this[number];
            if (PcbMechanicalLayerKinds.PairTypeOf(layer.Kind) is not null) layer.Kind = PcbMechanicalLayerKind.NotSet;
        }
        return true;
    }

    /// <summary>Removes the component layer pair of <paramref name="type"/>; see <see cref="RemovePair"/>.</summary>
    public bool RemoveComponentLayerPair(PcbComponentLayerType type) =>
        GetComponentLayerPair(type) is { } pair && RemovePair(pair);

    /// <summary>True when something was changed since the layers were read.</summary>
    internal bool IsModified => StateKey() != _baselineKey;

    private string StateKey()
    {
        var sb = new StringBuilder();
        foreach (var l in _layers)
            sb.Append(l.Number).Append('\u0001').Append(l.Name).Append('\u0001').Append(l.Enabled)
              .Append('\u0001').Append(l.KindText).Append('\u0002');
        foreach (var p in _pairs)
            sb.Append(p.TopNumber.ToString(CultureInfo.InvariantCulture)).Append('/').Append(p.BottomNumber).Append(';');
        return sb.ToString();
    }
}
