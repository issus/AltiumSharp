using System.Text.RegularExpressions;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>
/// Keeps the agent guides (guides/agents/*.md) honest: every C# block in a guide must appear, line for line, in a
/// recipe test under AgentGuides, where it is compiled and run. Blank lines, indentation, namespace imports and the
/// names of files (a literal ending in a file extension, or a <c>Sample("...")</c>/<c>Output("...")</c> call) are
/// not compared.
/// </summary>
public sealed partial class AgentGuideSnippetTests
{
    private static string GuidesFolder => Path.Combine(AgentGuideTest.RepoRoot, "guides", "agents");
    private static string RecipesFolder => Path.Combine(AgentGuideTest.RepoRoot, "tests", "OriginalCircuit.Altium.Tests", "AgentGuides");

    public static TheoryData<string> Guides()
    {
        var data = new TheoryData<string>();
        foreach (var guide in Directory.GetFiles(GuidesFolder, "*.md").Select(Path.GetFileName).Order(StringComparer.Ordinal))
            data.Add(guide!);
        return data;
    }

    [Theory]
    [MemberData(nameof(Guides))]
    public void Every_csharp_block_is_compiled_and_run_by_a_recipe_test(string guide)
    {
        var recipes = Normalize(string.Concat(Directory.GetFiles(RecipesFolder, "*.cs").Order(StringComparer.Ordinal)
            .Select(f => File.ReadAllText(f) + "\n")));
        var markdown = File.ReadAllText(Path.Combine(GuidesFolder, guide));

        var missing = CsharpBlock().Matches(markdown)
            .Select(m => (Line: markdown[..m.Index].Count(c => c == '\n') + 1, Code: Normalize(m.Groups[1].Value)))
            .Where(b => b.Code.Length > 0 && !recipes.Contains(b.Code, StringComparison.Ordinal))
            .Select(b => $"{guide}:{b.Line}\n{b.Code}")
            .ToList();

        Assert.True(missing.Count == 0, "C# blocks with no recipe test:\n\n" + string.Join("\n\n", missing));
    }

    [Fact]
    public void The_index_links_every_guide()
    {
        var index = File.ReadAllText(Path.Combine(GuidesFolder, "README.md"));
        var unlinked = Directory.GetFiles(GuidesFolder, "*.md").Select(Path.GetFileName)
            .Where(g => g != "README.md" && !index.Contains($"({g}", StringComparison.Ordinal))
            .ToList();
        Assert.True(unlinked.Count == 0, "Guides missing from guides/agents/README.md: " + string.Join(", ", unlinked));
    }

    [Theory]
    [MemberData(nameof(Guides))]
    public void Every_link_leads_to_a_file_and_heading_that_exist(string guide)
    {
        var path = Path.Combine(GuidesFolder, guide);
        var broken = MarkdownLink().Matches(WithoutCode(File.ReadAllText(path)))
            .Select(m => m.Groups[1].Value)
            .Where(link => !link.StartsWith("http", StringComparison.Ordinal) && !LinkResolves(path, link))
            .ToList();
        Assert.True(broken.Count == 0, $"Broken links in {guide}: " + string.Join(", ", broken));
    }

    private static bool LinkResolves(string from, string link)
    {
        var hash = link.IndexOf('#');
        var file = hash < 0 ? link : link[..hash];
        var target = file.Length == 0 ? from : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(from)!, file));
        if (!File.Exists(target) && !Directory.Exists(target))
            return false;
        if (hash < 0 || !target.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            return true;
        return Anchors(File.ReadAllText(target)).Contains(link[(hash + 1)..]);
    }

    // GitHub's heading anchors: lower case, punctuation other than '-' and '_' dropped, spaces to '-', repeats numbered.
    private static HashSet<string> Anchors(string markdown)
    {
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match heading in Heading().Matches(WithoutCode(markdown)))
        {
            var slug = AnchorPunctuation().Replace(heading.Groups[1].Value.Trim().ToLowerInvariant(), "").Replace(' ', '-');
            var count = seen.GetValueOrDefault(slug);
            seen[slug] = count + 1;
            anchors.Add(count == 0 ? slug : $"{slug}-{count}");
        }
        return anchors;
    }

    private static string WithoutCode(string markdown) => FencedCode().Replace(markdown, "");

    [GeneratedRegex(@"\]\(([^)\s]+)\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"^#{1,6} (.+)$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"[^\w\- ]")]
    private static partial Regex AnchorPunctuation();

    [GeneratedRegex(@"```.*?```", RegexOptions.Singleline)]
    private static partial Regex FencedCode();

    // Lines trimmed, blank lines and namespace imports dropped, file names replaced by one marker.
    internal static string Normalize(string code)
    {
        code = FileCall().Replace(code, "\"<file>\"");
        code = FileLiteral().Replace(code, "\"<file>\"");
        return string.Join("\n", code.Replace("\r", "").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !NamespaceImport().IsMatch(TrailingComment().Replace(l, ""))));
    }

    [GeneratedRegex(@"```csharp[^\n]*\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex CsharpBlock();

    [GeneratedRegex(@"\b(?:Sample|Output)\(""[^""\n]*""\)")]
    private static partial Regex FileCall();

    [GeneratedRegex(@"[@$]*""[^""\n]*\.(?:PcbDoc|SchDoc|SchDot|PcbLib|SchLib|PrjPcb|PrjPcbStructure|DbLib|IntLib|png|jpg|jpeg|svg|glb|gltf|csv|html|json|txt|step|xml|db|sqlite|accdb|mdb)""", RegexOptions.IgnoreCase)]
    private static partial Regex FileLiteral();

    [GeneratedRegex(@"\s*//.*$")]
    private static partial Regex TrailingComment();

    [GeneratedRegex(@"^using (?:static )?[A-Za-z0-9_.]+(?: = [A-Za-z0-9_.<>]+)?;$")]
    private static partial Regex NamespaceImport();
}
