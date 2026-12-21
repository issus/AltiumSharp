using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Serialization.Compound;
using OriginalCircuit.Altium.Serialization.Writers;

namespace OriginalCircuit.Altium.Tests;

/// <summary>
/// Each symbol or footprint in a library is kept in a storage named after it. A storage name holds at most 31
/// characters and none of <c>/ \ : !</c>, so a library must give such a component a storage name it can hold, and one
/// no other component has; and a save that fails must not damage the file already at the path.
/// </summary>
public sealed class LibraryStorageNameTests
{
    private static readonly string[] AwkwardNames =
    {
        "TI TPS61090/1/2", @"Back\slash", "Colon:name", "Bang!name", @"All/\:! four",
        "A name longer than thirty-one characters, with a / slash",
    };

    [Theory]
    [InlineData("TI TPS61090/1/2", "TI TPS61090_1_2")]
    [InlineData(@"Back\slash", "Back_slash")]
    [InlineData("Colon:name", "Colon_name")]
    [InlineData("Bang!name", "Bang_name")]
    [InlineData("A name longer than thirty-one characters", "A name longer than thirty-one c")]
    [InlineData("", "_")]
    public void Storage_name_replaces_the_characters_a_storage_name_cannot_hold(string name, string expected) =>
        Assert.Equal(expected, WriterUtilities.GetSectionKeyFromName(name));

    [Fact]
    public async Task Symbols_whose_names_a_storage_name_cannot_hold_save_and_reopen()
    {
        var library = new SchLibrary();
        foreach (var name in AwkwardNames)
            library.Add(new SchComponent { Name = name });

        using var saved = new MemoryStream();
        await library.SaveAsync(saved);

        saved.Position = 0;
        var read = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(saved);
        Assert.Equal(AwkwardNames, read.Components.Select(c => c.Name));
        Assert.Empty(read.Diagnostics);
        AssertStorageNamesAreValid(saved);
    }

    [Fact]
    public async Task Footprints_whose_names_a_storage_name_cannot_hold_save_and_reopen()
    {
        var library = new PcbLibrary();
        foreach (var name in AwkwardNames)
            library.Add(new PcbComponent { Name = name });

        using var saved = new MemoryStream();
        await library.SaveAsync(saved);

        saved.Position = 0;
        var read = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(saved);
        Assert.Equal(AwkwardNames, read.Components.Select(c => c.Name));
        AssertStorageNamesAreValid(saved);
    }

    [Theory]
    [InlineData("A/B", "A_B")]
    [InlineData("A_B", "A/B")]
    [InlineData("Same first thirty-one characters, then A", "Same first thirty-one characters, then B")]
    [InlineData("Library", "FileHeader")]
    public async Task Footprints_that_would_share_a_storage_name_each_get_their_own(string first, string second)
    {
        var library = new PcbLibrary();
        library.Add(new PcbComponent { Name = first });
        library.Add(new PcbComponent { Name = second });

        using var saved = new MemoryStream();
        await library.SaveAsync(saved);

        saved.Position = 0;
        var read = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(saved);
        Assert.Equal(new[] { first, second }, read.Components.Select(c => c.Name));
    }

    [Fact]
    public async Task A_save_that_fails_leaves_the_file_already_there_untouched()
    {
        var folder = Directory.CreateTempSubdirectory("StorageNames_");
        try
        {
            var path = Path.Combine(folder.FullName, "Kept.SchLib");
            var original = new SchLibrary();
            original.Add(new SchComponent { Name = "Kept" });
            await original.SaveAsync(path);
            var before = await File.ReadAllBytesAsync(path);

            var replacement = new SchLibrary();
            replacement.Add(new SchComponent { Name = "Replacement" });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => replacement.SaveAsync(path, cancellationToken: new CancellationToken(canceled: true)).AsTask());

            Assert.Equal(before, await File.ReadAllBytesAsync(path));
            Assert.Equal(new[] { path }, Directory.GetFiles(folder.FullName));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Writing_without_overwrite_to_an_existing_file_leaves_it_untouched()
    {
        var folder = Directory.CreateTempSubdirectory("StorageNames_");
        try
        {
            var path = Path.Combine(folder.FullName, "Kept.PcbLib");
            var original = new PcbLibrary();
            original.Add(new PcbComponent { Name = "Kept" });
            await original.SaveAsync(path);
            var before = await File.ReadAllBytesAsync(path);

            await Assert.ThrowsAsync<IOException>(() => new PcbLibWriter().WriteAsync(new PcbLibrary(), path, overwrite: false).AsTask());

            Assert.Equal(before, await File.ReadAllBytesAsync(path));
            Assert.Equal(new[] { path }, Directory.GetFiles(folder.FullName));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void AssertStorageNamesAreValid(MemoryStream saved)
    {
        saved.Position = 0;
        using var accessor = CompoundFileAccessor.Open(saved, leaveOpen: true);
        foreach (var storage in accessor.RootStorage.EnumerateStorages())
        {
            Assert.True(storage.Name.Length <= 31, storage.Name);
            Assert.DoesNotContain(storage.Name, c => c is '/' or '\\' or ':' or '!');
        }
    }
}
