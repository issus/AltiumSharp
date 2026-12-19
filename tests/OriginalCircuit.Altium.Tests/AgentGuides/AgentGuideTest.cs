namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>
/// Base of the agent-guide recipe tests (guides/agents). Each recipe test holds a guide's C# blocks verbatim, so the
/// guides' code is compiled and run; <see cref="AgentGuideSnippetTests"/> checks that every block is here.
/// <see cref="Sample"/> and <see cref="Output"/> stand where a guide names a file ("Board.PcbDoc", "board.png"): the
/// check treats a file-name literal and these calls alike.
/// </summary>
public abstract class AgentGuideTest : IDisposable
{
    private readonly DirectoryInfo _output = Directory.CreateTempSubdirectory("agentguide");

    /// <summary>The repository's root: <c>ALTIUMSHARP_ROOT</c> when set, else found from the test's folder.</summary>
    public static string RepoRoot => Environment.GetEnvironmentVariable("ALTIUMSHARP_ROOT") is { Length: > 0 } root
        ? root
        : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));

    /// <summary>A sample file from the repository's TestData folder.</summary>
    protected static string Sample(string name) => Path.Combine(RepoRoot, "TestData", name);

    /// <summary>A file in the test's own temporary folder, deleted after the test.</summary>
    protected string Output(string name) => Path.Combine(_output.FullName, name);

    public void Dispose()
    {
        _output.Delete(recursive: true);
        GC.SuppressFinalize(this);
    }
}
