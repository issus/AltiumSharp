namespace OriginalCircuit.Altium.Models;

/// <summary>
/// Generates the 8-letter identifiers Altium gives a library, document or primitive (its <c>UniqueID</c>):
/// eight uniformly random uppercase ASCII letters.
/// </summary>
internal static class AltiumUniqueId
{
    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>Returns a fresh identifier.</summary>
    public static string New() => string.Create(8, Random.Shared, static (span, rng) =>
    {
        for (var i = 0; i < span.Length; i++)
            span[i] = Letters[rng.Next(Letters.Length)];
    });
}

/// <summary>
/// Selects the model constructors the readers use. An object built with <see cref="FromFile"/> starts from the CLR
/// defaults instead of the values Altium gives a new object (colours, line widths, a fresh UniqueID and so on):
/// a reader assigns every value the file stores, and a value the file leaves out must read back as absent rather
/// than as one of those defaults.
/// </summary>
internal enum Loaded
{
    /// <summary>The object is being read from a file.</summary>
    FromFile,
}
