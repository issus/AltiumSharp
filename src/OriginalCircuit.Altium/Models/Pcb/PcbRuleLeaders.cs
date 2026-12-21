namespace OriginalCircuit.Altium.Models.Pcb;

/// <summary>
/// The 2-byte leader Altium writes before each record of a PcbDoc's <c>Rules6</c> stream. It names the rule's kind, and
/// Altium Designer crashes on opening a document whose leader names a different kind from the record's <c>RULEKIND</c>
/// (a rule written with leader 0, which is Clearance's, while its text says Width). A rule read from a file keeps the
/// leader it was read with; a rule made through the API is written with its kind's leader from this table.
/// </summary>
/// <remarks>
/// Each value is the leader Altium wrote for that kind, read from the six Altium-written documents in <c>TestData</c>
/// (MAX5719 Breakout, Power Adapter Panel, SPI Isolator Panel, SPI Isolator, USB Power Adapter and VCOCXO Breakout),
/// and for Length, MinimumAnnularRing, RoomDefinition, SignalStimulus and ReturnPath from other boards Altium wrote.
/// Every kind had the same leader in every document it appears in. A kind not listed here (none of those documents
/// holds it) has no known leader and is written with 0, as before.
/// </remarks>
internal static class PcbRuleLeaders
{
    private static readonly Dictionary<string, ushort> ByKind = new(StringComparer.Ordinal)
    {
        ["Clearance"] = 0,
        ["Width"] = 2,
        ["Length"] = 3,
        ["MatchedLengths"] = 4,
        ["PlaneConnect"] = 6,
        ["RoutingTopology"] = 7,
        ["RoutingPriority"] = 8,
        ["RoutingLayers"] = 9,
        ["RoutingCorners"] = 10,
        ["RoutingVias"] = 11,
        ["PlaneClearance"] = 12,
        ["SolderMaskExpansion"] = 13,
        ["PasteMaskExpansion"] = 14,
        ["ShortCircuit"] = 15,
        ["UnRoutedNet"] = 16,
        ["MinimumAnnularRing"] = 19,
        ["PolygonConnect"] = 20,
        ["RoomDefinition"] = 22,
        ["ComponentClearance"] = 24,
        ["SignalStimulus"] = 28,
        ["SupplyNets"] = 41,
        ["HoleSize"] = 42,
        ["FabricationTestpoint"] = 43,
        ["FabricationTestPointUsage"] = 44,
        ["LayerPairs"] = 48,
        ["FanoutControl"] = 49,
        ["Height"] = 50,
        ["DiffPairsRouting"] = 51,
        ["HoleToHoleClearance"] = 52,
        ["MinimumSolderMaskSliver"] = 53,
        ["SilkToSolderMaskClearance"] = 54,
        ["SilkToSilkClearance"] = 55,
        ["NetAntennae"] = 56,
        ["AssemblyTestpoint"] = 57,
        ["AssemblyTestPointUsage"] = 58,
        ["SilkToBoardRegionClearance"] = 59,
        ["UnpouredPolygon"] = 62,
        ["BoardOutlineClearance"] = 63,
        ["ReturnPath"] = 66,
    };

    /// <summary>The leader Altium writes for <paramref name="ruleKind"/>, if known.</summary>
    internal static bool TryGet(string ruleKind, out ushort leader) => ByKind.TryGetValue(ruleKind, out leader);

    /// <summary>The kinds whose leader is known.</summary>
    internal static IReadOnlyCollection<string> Kinds => ByKind.Keys;
}
