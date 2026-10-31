using OriginalCircuit.Altium.Models.Sch;
using OriginalCircuit.Altium.Models.Pcb;
using OriginalCircuit.Eda.Primitives;
using OriginalCircuit.Altium.Serialization.Readers;
using OriginalCircuit.Altium.Serialization.Writers;
using Xunit;

namespace OriginalCircuit.Altium.Tests.RoundTrip;

/// <summary>
/// Tests that objects authored from scratch (no source file to replay) serialize to valid,
/// re-readable files with sensible default identity/metadata — the half of fidelity that
/// raw-byte replay cannot cover.
/// </summary>
public sealed class FromScratchAuthoringTests
{
    [Fact]
    public void SchLib_FromScratch_EmitsDefaultFontTable()
    {
        var library = new SchLibrary();
        var component = new SchComponent { Name = "U1", PartCount = 1 };
        component.AddPin(SchPin.Create("1").WithName("A")
            .At(Coord.FromMils(0), Coord.FromMils(0))
            .Length(Coord.FromMils(100)).Orient(PinOrientation.Right).Build());
        library.Add(component);

        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        ms.Position = 0;
        var reloaded = (SchLibrary)new SchLibReader().Read(ms);

        // A from-scratch library must still carry a font table so text referencing FontID 1 resolves.
        Assert.NotEmpty(reloaded.Fonts);
        Assert.Contains(reloaded.Fonts, f => f.Name == "Times New Roman");
        Assert.Single(reloaded.Components);
    }

    [Fact]
    public void PcbLib_FromScratch_PadsGetDistinctIdentityGuids()
    {
        var library = new PcbLibrary();
        var component = PcbComponent.Create("R0402")
            .AddPad(p => p.At(Coord.FromMils(-25), Coord.FromMils(0)).Size(Coord.FromMils(30), Coord.FromMils(40)).WithDesignator("1").Layer(1))
            .AddPad(p => p.At(Coord.FromMils(25), Coord.FromMils(0)).Size(Coord.FromMils(30), Coord.FromMils(40)).WithDesignator("2").Layer(1))
            .Build();
        library.Add(component);

        using var ms = new MemoryStream();
        new PcbLibWriter().Write(library, ms);
        ms.Position = 0;
        var comp = (PcbComponent)new PcbLibReader().Read(ms).Components.First();

        Assert.Equal(2, comp.Pads.Count);
        var ids = comp.Pads.Cast<PcbPad>().Select(p => p.IdentityGuid).ToList();
        Assert.All(ids, g => Assert.NotEqual(Guid.Empty, g));
        Assert.NotEqual(ids[0], ids[1]); // each authored pad gets its own identity, not one shared template GUID
    }

    [Fact]
    public void PcbModel_Checksum_MatchesKnownVector()
    {
        // Reverse-engineered position-weighted byte sum: weight(0)=1, weight(i)=i.
        Assert.Equal(410u, PcbModel.ComputeChecksum(new byte[] { 10, 20, 30, 40, 50 }));

        var model = new PcbModel { StepData = "ISO-10303-21;\nENDSEC;" };
        model.RecomputeChecksum();
        Assert.Equal(unchecked((int)PcbModel.ComputeChecksum(System.Text.Encoding.UTF8.GetBytes(model.StepData))), model.Checksum);
    }
    [SkippableFact]
    public void PcbPad_SetRoundedRectangle_MatchesAltiumAuthoredEncoding()
    {
        var reference = GetDataPath("TestData", "Generated", "Individual", "PCB", "PAD_SMD_OBLONG.PcbLib");
        Skip.IfNot(File.Exists(reference), "Test data not available");
        PcbPad expected;
        using (var fs = File.OpenRead(reference))
            expected = new PcbLibReader().Read(fs).Components.SelectMany(c => c.Pads).Cast<PcbPad>().First(p => p.HasRoundedRectByte != 0);

        var library = new PcbLibrary();
        var component = PcbComponent.Create("RR")
            .AddPad(p => p.At(Coord.FromMils(0), Coord.FromMils(0)).Size(expected.SizeTop.X, expected.SizeTop.Y).WithDesignator("1").Layer(1))
            .Build();
        ((PcbPad)component.Pads[0]).SetRoundedRectangle(expected.PerLayerCornerRadii[0]);
        library.Add(component);

        using var ms = new MemoryStream();
        new PcbLibWriter().Write(library, ms);
        ms.Position = 0;
        var actual = (PcbPad)new PcbLibReader().Read(ms).Components.First().Pads[0];

        Assert.Equal(expected.MainBlockBaseShapes, actual.MainBlockBaseShapes);
        Assert.Equal(expected.ShapeTop, actual.ShapeTop);
        Assert.Equal(expected.HasRoundedRectByte, actual.HasRoundedRectByte);
        Assert.Equal(expected.HasSizeShapeBlock, actual.HasSizeShapeBlock);
        Assert.Equal(expected.PerLayerShapes, actual.PerLayerShapes);
        Assert.Equal(expected.PerLayerCornerRadii, actual.PerLayerCornerRadii);
        Assert.Equal(expected.LayerXSizes, actual.LayerXSizes);
        Assert.Equal(expected.LayerYSizes, actual.LayerYSizes);
        Assert.Equal(expected.InternalLayerShapes, actual.InternalLayerShapes);
        var e = Assert.Single(expected.FullStackEntries);
        var a = Assert.Single(actual.FullStackEntries);
        Assert.Equal((e.LayerCode, e.Flag1, e.Flag2, e.Flag3, e.Flag4, e.SizeX, e.SizeY, e.CornerPercent, e.Trailing),
                     (a.LayerCode, a.Flag1, a.Flag2, a.Flag3, a.Flag4, a.SizeX, a.SizeY, a.CornerPercent, a.Trailing));
    }

    [Fact]
    public void SchLib_FromScratch_FootprintImplementationRoundTrips()
    {
        var library = new SchLibrary();
        var component = new SchComponent { Name = "U1", PartCount = 1 };
        component.AddPin(SchPin.Create("1").WithName("A")
            .At(Coord.FromMils(0), Coord.FromMils(0))
            .Length(Coord.FromMils(100)).Orient(PinOrientation.Right).Build());
        var impl = new SchImplementation { ModelName = "SOIC-8", ModelType = "PCBLIB", IsCurrent = true, DataFileKinds = { "PCBLib" } };
        var map = new SchMapDefiner { DesignatorInterface = "1", IsTrivial = true };
        map.DesignatorImplementations.Add("1");
        impl.AddMapDefiner(map);
        component.AddImplementation(impl);
        library.Add(component);

        using var ms = new MemoryStream();
        new SchLibWriter().Write(library, ms);
        ms.Position = 0;
        var reloaded = (SchComponent)new SchLibReader().Read(ms).Components.First();

        var r = Assert.Single(reloaded.Implementations);
        Assert.Equal("SOIC-8", r.ModelName);
        Assert.Equal("PCBLIB", r.ModelType);
        Assert.True(r.IsCurrent);
        var m = Assert.Single(r.MapDefiners);
        Assert.Equal("1", m.DesignatorInterface);
    }

    private static string GetDataPath(params string[] parts)
    {
        var current = Directory.GetCurrentDirectory();
        var root = Path.GetFullPath(Path.Combine(current, "..", "..", "..", "..", ".."));
        return Path.Combine(new[] { root }.Concat(parts).ToArray());
    }
}
