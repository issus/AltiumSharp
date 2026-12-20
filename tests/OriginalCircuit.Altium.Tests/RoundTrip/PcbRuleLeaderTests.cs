using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// The 2-byte leader before each <c>Rules6</c> record names the rule's kind; Altium Designer crashes on a document whose
/// leader names another kind. A rule made through the API takes its kind's leader; a rule read keeps its own.
/// </summary>
public sealed class PcbRuleLeaderTests
{
    private static string TestDataPath()
    {
        var root = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        return Path.Combine(root, "TestData");
    }

    // The leaders as the Rules6 stream holds them, record by record, read straight from the file's bytes.
    private static List<(ushort Leader, string Kind)> RawLeaders(byte[] file)
    {
        using var root = OpenMcdf.RootStorage.Open(new MemoryStream(file));
        using var stream = root.OpenStorage("Rules6").OpenStream("Data");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var data = ms.ToArray();
        var records = new List<(ushort, string)>();
        for (var pos = 0; pos + 6 <= data.Length;)
        {
            var leader = (ushort)(data[pos] | (data[pos + 1] << 8));
            var length = BitConverter.ToInt32(data, pos + 2);
            var text = System.Text.Encoding.Latin1.GetString(data, pos + 6, length);
            var kind = text.Split('|').FirstOrDefault(p => p.StartsWith("RULEKIND=", StringComparison.Ordinal))?["RULEKIND=".Length..] ?? "";
            records.Add((leader, kind.TrimEnd('\0')));
            pos += 6 + length;
        }
        return records;
    }

    [Theory]
    [InlineData("Clearance", 0)]
    [InlineData("Width", 2)]
    [InlineData("RoutingVias", 11)]
    [InlineData("SolderMaskExpansion", 13)]
    [InlineData("HoleSize", 42)]
    [InlineData("HoleToHoleClearance", 52)]
    [InlineData("BoardOutlineClearance", 63)]
    public void PcbDoc_RuleMadeThroughTheApi_IsWrittenWithItsKindsLeader(string kind, int expected)
    {
        var document = new PcbDocument();
        document.AddRule(new PcbRule { RuleKind = kind, Name = kind, UniqueId = "LEADER01" });

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(document, ms);
        var file = ms.ToArray();

        var (leader, written) = Assert.Single(RawLeaders(file));
        Assert.Equal(kind, written);
        Assert.Equal(expected, leader);
        // read back, the rule keeps the leader it was written with
        var readBack = new PcbDocReader().Read(new MemoryStream(file));
        Assert.Equal((ushort)expected, Assert.Single(readBack.Rules).RawLeader);
    }

    [Fact]
    public void PcbDoc_TypedRuleMadeThroughTheApi_IsWrittenWithItsKindsLeader()
    {
        var document = new PcbDocument();
        document.AddRule(new PcbHoleSizeRule { RuleKind = "HoleSize", Name = "HoleSize", UniqueId = "LEADER02" });

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(document, ms);

        Assert.Equal((ushort)42, Assert.Single(RawLeaders(ms.ToArray())).Leader);
    }

    // A kind with no known leader is written with 0, as before the table.
    [Fact]
    public void PcbDoc_RuleOfAKindWithNoKnownLeader_IsWrittenWithZero()
    {
        var document = new PcbDocument();
        document.AddRule(new PcbRule { RuleKind = "NoSuchKind", Name = "Unknown", UniqueId = "LEADER03" });

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(document, ms);

        Assert.Equal((ushort)0, Assert.Single(RawLeaders(ms.ToArray())).Leader);
    }

    // The table holds what Altium writes: every rule of every Altium-written document in TestData has its kind's
    // leader, and each such document's rules keep their leaders through a read and a save.
    [SkippableTheory]
    [InlineData("MAX5719 Breakout.PcbDoc")]
    [InlineData("Power Adapter Panel.PcbDoc")]
    [InlineData("SPI Isolator Panel.PcbDoc")]
    [InlineData("SPI Isolator.PcbDoc")]
    [InlineData("USB Power Adapter.PcbDoc")]
    [InlineData("VCOCXO Breakout.PcbDoc")]
    public async Task PcbDoc_LeaderTable_AgreesWithAltiumWrittenDocuments(string fileName)
    {
        var path = Path.Combine(TestDataPath(), fileName);
        Skip.IfNot(File.Exists(path), $"{fileName} not available.");
        var original = await File.ReadAllBytesAsync(path);

        var records = RawLeaders(original);
        Assert.NotEmpty(records);
        foreach (var (leader, kind) in records)
        {
            Assert.True(PcbRuleLeaders.TryGet(kind, out var known), $"{fileName}: no leader known for rule kind '{kind}'");
            Assert.Equal(known, leader);
        }

        var document = new PcbDocReader().Read(new MemoryStream(original));
        using var ms = new MemoryStream();
        new PcbDocWriter().Write(document, ms);
        Assert.Equal(records.Select(r => r.Leader), RawLeaders(ms.ToArray()).Select(r => r.Leader));
    }

    [Theory]
    [InlineData(true, "|CHECKBADCONNECTIONS=TRUE")]
    [InlineData(false, "|CHECKBADCONNECTIONS=FALSE")]
    [InlineData(null, null)]
    public void An_unrouted_net_rule_keeps_whether_it_checks_bad_connections(bool? check, string? written)
    {
        var document = new PcbDocument();
        document.AddRule(new PcbUnRoutedNetRule { RuleKind = "UnRoutedNet", Name = "UnRoutedNet", UniqueId = "UNROUTED", CheckBadConnections = check });

        using var ms = new MemoryStream();
        new PcbDocWriter().Write(document, ms);
        var text = System.Text.Encoding.Latin1.GetString(ms.ToArray());

        if (written is null) Assert.DoesNotContain("CHECKBADCONNECTIONS", text, StringComparison.Ordinal);
        else Assert.Contains(written, text, StringComparison.Ordinal);
        var read = new PcbDocReader().Read(new MemoryStream(ms.ToArray()));
        Assert.Equal(check, Assert.IsType<PcbUnRoutedNetRule>(Assert.Single(read.Rules)).CheckBadConnections);
    }
}
