using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Eda.Primitives;

namespace OriginalCircuit.Altium.Tests.AgentGuides;

/// <summary>Recipes of guides/agents/library-management.md.</summary>
public sealed class LibraryManagementRecipes : AgentGuideTest
{
    [Fact]
    public async Task List_what_a_library_holds()
    {
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("Generated/TestPcbLib.PcbLib"));
        foreach (var fp in footprints.Components.Cast<PcbComponent>())
            Console.WriteLine($"{fp.Name,-32} {fp.Pads.Count,4} pads {fp.Height.ToMm(),6:F2} mm high  {fp.Description}");

        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("Generated/TestSchLib.SchLib"));
        foreach (var symbol in symbols.Components.Cast<SchComponent>())
        {
            var parameters = string.Join(", ", symbol.Parameters.Cast<SchParameter>().Select(p => $"{p.Name}={p.Value}"));
            Console.WriteLine($"{symbol.Name,-32} {symbol.Pins.Count,4} pins {symbol.DesignatorPrefix,-4} {symbol.Description}  [{parameters}]");
        }

        Assert.Equal(25, footprints.Count);
        Assert.Equal(48, symbols.Count);
        Assert.True(footprints.Contains("PAD_TH_ROUND"));
        Assert.Equal(2, ((PcbComponent)footprints["COMPLEX_FOOTPRINT"]!).Pads.Count);
        var opamp = (SchComponent)symbols["OPAMP"]!;
        Assert.Equal(5, opamp.Pins.Count);
        Assert.Equal("U?", opamp.DesignatorPrefix);
        Assert.Contains(opamp.Parameters.Cast<SchParameter>(), p => p.Name == "Comment" && p.Value == "OpAmp");
    }

    [Fact]
    public async Task Search_a_folder_of_libraries()
    {
        async Task<List<(string File, string Name, string? Description)>> FindAsync(string folder, string text)
        {
            var hits = new List<(string File, string Name, string? Description)>();
            foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                         .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".pcblib" or ".schlib"))
            {
                await using var library = await AltiumLibrary.OpenAsync(path);
                foreach (var component in library.AllComponents)
                    if (component.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                        (component.Description ?? "").Contains(text, StringComparison.OrdinalIgnoreCase))
                        hits.Add((path, component.Name, component.Description));
            }
            return hits;
        }

        var hits = await FindAsync(Path.Combine(RepoRoot, "TestData"), "lfcsp");
        foreach (var hit in hits)
            Console.WriteLine($"{Path.GetFileName(hit.File)}: {hit.Name}");

        Assert.Contains(hits, h => h.Name == "AD LFCSP-24 4X4MM CP-24-8");
        Assert.Contains(hits, h => h.Name == "AD LFCSP-32 CP-32-7");
        Assert.All(hits, h => Assert.EndsWith(".PcbLib", h.File, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Validate_a_footprint_library()
    {
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("Generated/TestPcbLib.PcbLib"));
        var findings = footprints.Diagnostics.Select(d => $"{d.Severity}: {d.Message}").ToList();
        foreach (var fp in footprints.Components.Cast<PcbComponent>())
        {
            var pads = fp.Pads.Cast<PcbPad>().ToList();
            if (pads.Count == 0)
                findings.Add($"{fp.Name}: no pads");
            if (pads.Any(p => string.IsNullOrWhiteSpace(p.Designator)))
                findings.Add($"{fp.Name}: a pad has no designator");
            foreach (var repeated in pads.GroupBy(p => p.Designator).Where(g => !string.IsNullOrWhiteSpace(g.Key) && g.Count() > 1))
                findings.Add($"{fp.Name}: pad {repeated.Key} appears {repeated.Count()} times");
            if (string.IsNullOrWhiteSpace(fp.Description))
                findings.Add($"{fp.Name}: no description");
            if (fp.Height <= Coord.Zero)
                findings.Add($"{fp.Name}: no height");
        }
        findings.ForEach(Console.WriteLine);

        Assert.Contains("TEXT_TEST: no pads", findings);
        Assert.DoesNotContain(findings, f => f.StartsWith("PAD_TH_ROUND: no pads"));
        Assert.DoesNotContain(findings, f => f.Contains("no description"));
        Assert.Equal(footprints.Components.Count(c => c.Pads.Count == 0), findings.Count(f => f.EndsWith(": no pads")));
    }

    [Fact]
    public async Task Validate_a_symbol_library()
    {
        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("Generated/TestSchLib.SchLib"));
        var findings = symbols.Diagnostics.Select(d => $"{d.Severity}: {d.Message}").ToList();
        foreach (var symbol in symbols.Components.Cast<SchComponent>())
        {
            var pins = symbol.Pins.Cast<SchPin>().ToList();
            if (pins.Count == 0)
                findings.Add($"{symbol.Name}: no pins");
            foreach (var repeated in pins.GroupBy(p => (p.OwnerPartId, p.OwnerPartDisplayMode, p.Designator))
                         .Where(g => g.Count() > 1))
                findings.Add($"{symbol.Name}: pin {repeated.Key.Designator} appears {repeated.Count()} times in part {repeated.Key.OwnerPartId}");
            if (pins.Any(p => string.IsNullOrWhiteSpace(p.Name)))
                findings.Add($"{symbol.Name}: a pin has no name");
            if (string.IsNullOrWhiteSpace(symbol.DesignatorPrefix) || symbol.DesignatorPrefix == "?")
                findings.Add($"{symbol.Name}: no designator prefix");
        }
        findings.ForEach(Console.WriteLine);

        Assert.Contains("CIRCLE_FILLED: no pins", findings);
        Assert.DoesNotContain(findings, f => f.StartsWith("OPAMP:"));
        Assert.DoesNotContain(findings, f => f.StartsWith("Error"));
    }

    [Fact]
    public async Task Check_a_symbol_against_its_footprint()
    {
        File.Copy(Sample("SCH - RF - MIXER - AD ADL5801.SchLib"), Output("Symbols.SchLib"));
        var setup = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Symbols.SchLib"));
        ((SchComponent)setup.Components[0]).AddFootprint("AD LFCSP-24 4X4MM CP-24-8");   // link it, as Altium would
        await setup.SaveAsync(Output("Symbols.SchLib"));

        var symbols = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Symbols.SchLib"));
        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - LFCSP - AD LFCSP-24 4X4MM CP-24-8.PcbLib"));
        var report = new List<string>();
        foreach (var symbol in symbols.Components.Cast<SchComponent>())
        {
            var link = symbol.Implementations.Cast<SchImplementation>()
                .FirstOrDefault(i => string.Equals(i.ModelType, "PCBLIB", StringComparison.OrdinalIgnoreCase) && i.IsCurrent);
            if (link?.ModelName is null || footprints[link.ModelName] is not PcbComponent footprint)
            {
                report.Add($"{symbol.Name}: footprint '{link?.ModelName}' is not in the library");
                continue;
            }
            var pins = symbol.Pins.Cast<SchPin>().Select(p => p.Designator).ToHashSet();
            var pads = footprint.Pads.Cast<PcbPad>().Select(p => p.Designator).ToHashSet();
            report.Add($"{symbol.Name} -> {footprint.Name}: pins with no pad [{string.Join(", ", pins.Except(pads))}], " +
                $"pads with no pin [{string.Join(", ", pads.Except(pins))}]");
        }
        report.ForEach(Console.WriteLine);

        var line = Assert.Single(report);
        Assert.StartsWith("AD ADL5801 -> AD LFCSP-24 4X4MM CP-24-8: pins with no pad [", line);
        var symbol0 = (SchComponent)symbols.Components[0];
        var pinSet = symbol0.Pins.Cast<SchPin>().Select(p => p.Designator).ToHashSet();
        var padSet = ((PcbComponent)footprints.Components[0]).Pads.Cast<PcbPad>().Select(p => p.Designator).ToHashSet();
        Assert.Contains($"pads with no pin [{string.Join(", ", padSet.Except(pinSet))}]", line);
        Assert.True(pinSet.Intersect(padSet).Count() >= 24);
    }

    [Fact]
    public async Task Diff_two_versions_of_a_library()
    {
        var v2 = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("Generated/TestPcbLib.PcbLib"));
        v2.Remove("ARCS_TEST");
        var moved = (PcbPad)((PcbComponent)v2["PAD_SMD_RECTANGULAR"]!).Pads[0];
        moved.Location = new CoordPoint(moved.Location.X + Coord.FromMm(0.1), moved.Location.Y);
        v2.Add(PcbComponent.Create("NEW_ONE").AddPad(p => p.At(Coord.Zero, Coord.Zero).Size(Coord.FromMm(1), Coord.FromMm(1)).WithDesignator("1")).Build());
        await v2.SaveAsync(Output("Footprints-v2.PcbLib"));

        static string Signature(IComponent component) => component switch
        {
            PcbComponent fp => string.Join(";", fp.Pads.Cast<PcbPad>().OrderBy(p => p.Designator)
                .Select(p => $"{p.Designator}@{p.Location}:{p.SizeTop}:{p.HoleSize}")) + $"|{fp.Children.Count()} primitives",
            SchComponent symbol => string.Join(";", symbol.Pins.Cast<SchPin>().OrderBy(p => p.Designator)
                .Select(p => $"{p.Designator}={p.Name}@{p.Location}")) + $"|{symbol.PartCount} parts",
            _ => component.Bounds.ToString(),
        };

        var before = (await AltiumLibrary.OpenAsync(Sample("Generated/TestPcbLib.PcbLib"))).AllComponents.ToDictionary(c => c.Name, Signature);
        var after = (await AltiumLibrary.OpenAsync(Output("Footprints-v2.PcbLib"))).AllComponents.ToDictionary(c => c.Name, Signature);
        var changes = after.Keys.Except(before.Keys).Select(name => $"+ {name}")
            .Concat(before.Keys.Except(after.Keys).Select(name => $"- {name}"))
            .Concat(before.Keys.Intersect(after.Keys).Where(name => before[name] != after[name]).Select(name => $"~ {name}"))
            .ToList();
        changes.ForEach(Console.WriteLine);

        Assert.Equal(new[] { "+ NEW_ONE", "- ARCS_TEST", "~ PAD_SMD_RECTANGULAR" }, changes);
    }

    [Fact]
    public async Task Copy_a_footprint_and_its_3d_model()
    {
        var source = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));
        var target = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - LFCSP - AD LFCSP-24 4X4MM CP-24-8.PcbLib"));
        var footprint = (PcbComponent)source["PSEMI QFN-24 4x4"]!;
        target.Add(footprint);                                    // throws if the name is taken
        var modelIds = footprint.ComponentBodies.Cast<PcbComponentBody>().Select(b => b.ModelId).ToHashSet();
        target.Models.AddRange(source.Models.Where(m => modelIds.Contains(m.Id) && !target.Models.Any(t => t.Id == m.Id)));
        await target.SaveAsync(Output("Footprints.PcbLib"));

        var saved = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        Assert.Equal(2, saved.Count);
        Assert.Equal(2, saved.Models.Count);
        Assert.Empty(saved.Diagnostics);
        var copy = (PcbComponent)saved["PSEMI QFN-24 4x4"]!;
        Assert.Equal(25, copy.Pads.Count);
        Assert.Equal(footprint.Children.Count(), copy.Children.Count());
        var body = copy.ComponentBodies.Cast<PcbComponentBody>().Single();
        Assert.Equal(source.Models[0].StepData, saved.Models.Single(m => m.Id == body.ModelId).StepData);
    }

    [Fact]
    public async Task Copy_a_symbol_and_its_fonts()
    {
        var source = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("Current Format SchLib/SCH - ENCODER - BOURNS PEC11R-4315F-S0012.SchLib"));
        var target = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("SCH - VGA - AD AD8367.SchLib"));
        Assert.Equal(2, source.Fonts.Count);
        Assert.Single(target.Fonts);

        void CopySymbol(SchLibrary from, SchComponent symbol, SchLibrary to)
        {
            // Font ids index the library's font table: give the target the source's fonts and renumber.
            var fontMap = from.Fonts.ToDictionary(f => f.FontId, f => to.AddFont(f.Name, f.Size, f.Bold, f.Italic, f.Underline));
            int Map(int id) => fontMap.GetValueOrDefault(id, id);
            foreach (var parameter in symbol.Parameters.Cast<SchParameter>())
                parameter.FontId = Map(parameter.FontId);
            foreach (var label in symbol.Labels.Cast<SchLabel>())
                label.FontId = Map(label.FontId);
            foreach (var frame in symbol.TextFrames.Cast<SchTextFrame>())
                frame.FontId = Map(frame.FontId);
            foreach (var pin in symbol.Pins.Cast<SchPin>())
            {
                if (pin.NameCustomFontId > 0) pin.NameCustomFontId = Map(pin.NameCustomFontId);
                if (pin.DesignatorCustomFontId > 0) pin.DesignatorCustomFontId = Map(pin.DesignatorCustomFontId);
            }
            symbol.Fonts = to.Fonts;
            to.Add(symbol);                                       // throws if the name is taken
        }

        CopySymbol(source, (SchComponent)source["BOURNS PEC11R-4315F-S0012"]!, target);
        await target.SaveAsync(Output("Symbols.SchLib"));

        var saved = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("Symbols.SchLib"));
        Assert.Equal(2, saved.Count);
        Assert.Equal(2, saved.Fonts.Count);
        var copy = (SchComponent)saved["BOURNS PEC11R-4315F-S0012"]!;
        Assert.Equal(6, copy.Pins.Count);
        // The underlined font the source used is still underlined in the copy.
        var underlinedIds = saved.Fonts.Where(f => f.Underline).Select(f => f.FontId).ToHashSet();
        Assert.Equal(2, copy.Parameters.Cast<SchParameter>().Count(p => underlinedIds.Contains(p.FontId)));
        Assert.All(copy.Parameters.Cast<SchParameter>(), p => Assert.Contains(p.FontId, saved.Fonts.Select(f => f.FontId)));
    }

    [Fact]
    public async Task Split_a_library_into_one_file_per_component()
    {
        File.Copy(Sample("Generated/TestPcbLib.PcbLib"), Output("Footprints.PcbLib"));

        var path = Path.GetFullPath(Output("Footprints.PcbLib"));
        var folder = Path.GetDirectoryName(path)!;
        var names = ((PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(path)).Components.Select(c => c.Name).ToList();
        foreach (var name in names)
        {
            var single = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(path);   // a fresh copy for each component
            foreach (var other in names.Where(n => n != name))
                single.Remove(other);
            var used = single.Components.Cast<PcbComponent>().SelectMany(c => c.ComponentBodies.Cast<PcbComponentBody>())
                .Select(b => b.ModelId).ToHashSet();
            single.Models.RemoveAll(m => !used.Contains(m.Id));
            var file = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".PcbLib";
            await single.SaveAsync(Path.Combine(folder, file));
        }

        Assert.Equal(25, names.Count);
        foreach (var name in names)
        {
            var single = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Path.Combine(folder, name + ".PcbLib"));
            Assert.Equal(name, Assert.Single(single.Components).Name);
            Assert.Empty(single.Diagnostics);
            Assert.Equal(name == "BODY_3D_STEP" ? 1 : 0, single.Models.Count);
        }

        // A SchLib splits the same way, and keeps its fonts.
        var symbolPath = Output("Symbols.SchLib");
        File.Copy(Sample("Generated/TestSchLib.SchLib"), symbolPath);
        var symbolNames = ((SchLibrary)await AltiumLibrary.OpenSchLibAsync(symbolPath)).Components.Select(c => c.Name).ToList();
        var one = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(symbolPath);
        foreach (var other in symbolNames.Where(n => n != "OPAMP"))
            one.Remove(other);
        await one.SaveAsync(Output("OPAMP.SchLib"));
        var opamp = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Output("OPAMP.SchLib"));
        Assert.Equal(5, ((SchComponent)Assert.Single(opamp.Components)).Pins.Count);
    }

    [Fact]
    public async Task Merge_libraries()
    {
        var merged = new PcbLibrary();
        var skipped = new List<string>();
        foreach (var path in new[] { Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"), Sample("PCB - LEADLESS - LFCSP - AD LFCSP-24 4X4MM CP-24-8.PcbLib"), Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib") })
        {
            var source = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(path);
            foreach (var footprint in source.Components.Cast<PcbComponent>())
            {
                if (merged.Contains(footprint.Name))
                {
                    skipped.Add($"{footprint.Name} from {path}: the name is taken");
                    continue;
                }
                merged.Add(footprint);
                var modelIds = footprint.ComponentBodies.Cast<PcbComponentBody>().Select(b => b.ModelId).ToHashSet();
                merged.Models.AddRange(source.Models.Where(m => modelIds.Contains(m.Id) && !merged.Models.Any(x => x.Id == m.Id)));
            }
        }
        await merged.SaveAsync(Output("Merged.PcbLib"));
        skipped.ForEach(Console.WriteLine);

        Assert.StartsWith("PSEMI QFN-24 4x4 from ", Assert.Single(skipped));
        var saved = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Merged.PcbLib"));
        Assert.Equal(new[] { "PSEMI QFN-24 4x4", "AD LFCSP-24 4X4MM CP-24-8" }, saved.Components.Select(c => c.Name));
        Assert.Equal(2, saved.Models.Count);
        Assert.Empty(saved.Diagnostics);
    }

    [Fact]
    public async Task Deterministic_output_for_version_control()
    {
        File.Copy(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"), Output("Footprints.PcbLib"));

        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        footprints.DeterministicSeed = "Footprints";              // any fixed text: same seed, same bytes
        await footprints.SaveAsync(Output("Footprints.PcbLib"));

        // Read, seeded and saved again, the file comes out byte for byte the same.
        var first = await File.ReadAllBytesAsync(Output("Footprints.PcbLib"));
        var again = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        again.DeterministicSeed = "Footprints";
        await again.SaveAsync(Output("Footprints.PcbLib"));
        Assert.Equal(first, await File.ReadAllBytesAsync(Output("Footprints.PcbLib")));

        // Without a seed, two saves of the same library differ.
        var a = new MemoryStream();
        var b = new MemoryStream();
        await ((PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"))).SaveAsync(a);
        await ((PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"))).SaveAsync(b);
        Assert.NotEqual(a.ToArray(), b.ToArray());

        // A symbol library the same way.
        var s1 = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("Generated/TestSchLib.SchLib"));
        var s2 = (SchLibrary)await AltiumLibrary.OpenSchLibAsync(Sample("Generated/TestSchLib.SchLib"));
        s1.DeterministicSeed = s2.DeterministicSeed = "Symbols";
        var c = new MemoryStream();
        var d = new MemoryStream();
        await s1.SaveAsync(c);
        await s2.SaveAsync(d);
        Assert.Equal(c.ToArray(), d.ToArray());
    }

    [Fact]
    public async Task Embedded_3d_models_list_check_export_and_replace()
    {
        var replacement = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"));
        await File.WriteAllTextAsync(Output("new.step"), replacement.Models[0].StepData);

        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("Generated/TestPcbLib.PcbLib"));
        var models = footprints.Models.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var report = new List<string>();
        foreach (var fp in footprints.Components.Cast<PcbComponent>())
            foreach (var body in fp.ComponentBodies.Cast<PcbComponentBody>().Where(b => b.ModelEmbed && b.ModelId is not null))
            {
                used.Add(body.ModelId!);
                report.Add(models.TryGetValue(body.ModelId!, out var model)
                    ? $"{fp.Name}: {model.Name}, {model.StepData.Length / 1024} KB of STEP"
                    : $"{fp.Name}: model {body.ModelId} is not embedded");
            }
        foreach (var unused in footprints.Models.Where(m => !used.Contains(m.Id)))
            report.Add($"Model {unused.Name} is not used by any footprint");
        report.ForEach(Console.WriteLine);

        Assert.Contains(report, l => l.StartsWith("BODY_3D_STEP: ") && l.EndsWith("KB of STEP"));
        Assert.DoesNotContain(report, l => l.Contains("not embedded") || l.Contains("not used"));

        var step = footprints.Models[0];
        await File.WriteAllTextAsync(Output("model.step"), step.StepData);   // export it

        step.StepData = await File.ReadAllTextAsync(Output("new.step"));      // replace it
        step.RecomputeChecksum();
        await footprints.SaveAsync(Output("Footprints.PcbLib"));

        Assert.StartsWith("ISO-10303-21;", File.ReadAllText(Output("model.step")));
        var saved = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        Assert.Equal(replacement.Models[0].StepData, saved.Models[0].StepData);
        Assert.Equal(unchecked((int)PcbModel.ComputeChecksum(System.Text.Encoding.UTF8.GetBytes(saved.Models[0].StepData))), saved.Models[0].Checksum);
    }

    [Fact]
    public async Task Footprints_without_3d_bodies_or_courtyards()
    {
        var setup = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("Generated/TestPcbLib.PcbLib"));
        setup.Add(((PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("PCB - LEADLESS - QFN - PSEMI QFN-24 4x4.PcbLib"))).Components[0]);
        await setup.SaveAsync(Output("Footprints.PcbLib"));

        var footprints = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Output("Footprints.PcbLib"));
        var courtyard = footprints.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Courtyard)?.TopLayer
            ?? PcbMechanicalLayer.LayerIdOf(15);                  // no typed pair: the layer your library uses
        var findings = new List<string>();
        foreach (var fp in footprints.Components.Cast<PcbComponent>().Where(c => c.Pads.Count > 0))
        {
            var bodies = fp.ComponentBodies.Cast<PcbComponentBody>().ToList();
            if (bodies.Count == 0)
                findings.Add($"{fp.Name}: no 3D body");
            else if (!bodies.Any(b => b.ModelEmbed))
                findings.Add($"{fp.Name}: extruded 3D body only, no STEP model");
            var outline = fp.Tracks.Cast<PcbTrack>().Where(t => t.Layer == courtyard).Select(t => t.Bounds)
                .Concat(fp.Arcs.Cast<PcbArc>().Where(a => a.Layer == courtyard).Select(a => a.Bounds))
                .Concat(fp.Regions.Cast<PcbRegion>().Where(r => r.Layer == courtyard).Select(r => r.Bounds))
                .ToList();
            if (outline.Count == 0)
                findings.Add($"{fp.Name}: nothing on the courtyard layer");
            else if (fp.Pads.Any(p => !CoordRect.Union(outline).Contains(p.Bounds.Min) || !CoordRect.Union(outline).Contains(p.Bounds.Max)))
                findings.Add($"{fp.Name}: a pad lies outside the courtyard");
        }
        findings.ForEach(Console.WriteLine);

        Assert.Equal(71, courtyard);
        Assert.Contains("PAD_TH_ROUND: no 3D body", findings);
        Assert.Contains("COMPLEX_EXTENDED: extruded 3D body only, no STEP model", findings);
        Assert.Contains("PAD_TH_ROUND: nothing on the courtyard layer", findings);
        Assert.DoesNotContain(findings, f => f.StartsWith("PSEMI QFN-24 4x4"));

        // A library with typed component layer pairs names its courtyard layers.
        var typed = (PcbLibrary)await AltiumLibrary.OpenPcbLibAsync(Sample("Component Layer Pairs.PcbLib"));
        var pair = typed.MechanicalLayers.GetComponentLayerPair(PcbComponentLayerType.Courtyard);
        Assert.NotNull(pair);
        Assert.Equal("Top Courtyard", typed.MechanicalLayers[pair.Value.TopNumber].Name);
    }
}
