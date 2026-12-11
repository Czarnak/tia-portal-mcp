using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public sealed class CompileOwnerTests
{
    [Fact]
    public void ForBlockUsesTheResolvedLiveNames()
    {
        // Catches: the owner built from the caller's selector text instead of resolved names.
        var target = new ResolvedBlockTarget(
            new PlcExternalSourceSystemGroup(),
            new PlcBlockGroup(),
            block: null,
            documentName: "main",
            plcName: "PLC_1",
            canonicalGroupPath: "PLC_1/Blocks/Group/Sub",
            groupNames: new[] { "Group", "Sub" }
        );

        var owner = CompileOwner.ForBlock(target, "Main");

        Assert.NotNull(owner);
        Assert.Equal("PLC_1", owner!.PlcName);
        Assert.Equal(new[] { "Group", "Sub" }, owner.GroupChain);
        Assert.Equal("Main", owner.ObjectName);
        Assert.Equal(CompileOwnerKind.Block, owner.Kind);
    }

    [Fact]
    public void ForTypeUsesTheResolvedLiveNames()
    {
        var target = new ResolvedTypeTarget(
            new PlcExternalSourceSystemGroup(),
            new PlcTypeGroup(),
            type: null,
            documentName: "udt",
            plcName: "PLC_1",
            canonicalGroupPath: "PLC_1/Types",
            groupNames: Array.Empty<string>()
        );

        var owner = CompileOwner.ForType(target, "Udt");

        Assert.NotNull(owner);
        Assert.Empty(owner!.GroupChain);
        Assert.Equal("Udt", owner.ObjectName);
        Assert.Equal(CompileOwnerKind.Type, owner.Kind);
    }

    [Fact]
    public void SoftwareUnitTargetsHaveNoOwner()
    {
        // Catches: unit-scoped targets (unprobed tree shape, D12) claiming target/other.
        var block = new ResolvedBlockTarget(
            new PlcExternalSourceSystemGroup(),
            new PlcBlockGroup(),
            block: null,
            documentName: "main",
            plcName: "PLC_1",
            canonicalGroupPath: "PLC_1/Units/U/Blocks",
            groupNames: Array.Empty<string>(),
            isSoftwareUnit: true
        );
        var type = new ResolvedTypeTarget(
            new PlcExternalSourceSystemGroup(),
            new PlcTypeGroup(),
            type: null,
            documentName: "udt",
            plcName: "PLC_1",
            canonicalGroupPath: "PLC_1/Units/U/Types",
            groupNames: Array.Empty<string>(),
            isSoftwareUnit: true
        );

        Assert.Null(CompileOwner.ForBlock(block, "Main"));
        Assert.Null(CompileOwner.ForType(type, "Udt"));
    }

    [Fact]
    public void TargetsWithoutResolvedNamesHaveNoOwner()
    {
        // Outside a PLC write execution the resolver records no PLC name or group names.
        var target = new ResolvedBlockTarget(
            new PlcExternalSourceSystemGroup(),
            new PlcBlockGroup(),
            block: null,
            documentName: "main"
        );

        Assert.Null(CompileOwner.ForBlock(target, "Main"));
    }

    [Fact]
    public void ImportRoutesPassThePreflightOwnerToTheCompileObservation()
    {
        // Catches: an import route observing the compile without its target, or building the
        // owner from a read after the import.
        var blocks = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Block",
            "BlockImporter.cs"
        );
        Assert.Equal(
            2,
            CountOccurrences(
                blocks,
                "CompileOwner.ForBlock(preflight.Target, preflight.TargetName)"
            )
        );
        SourcePins.DoesNotContain("owner: null", blocks);

        var types = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Plc",
            "PlcTypeImporter.cs"
        );
        SourcePins.Contains("CompileOwner.ForType(target, targetName)", types);
        var verifier = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Plc",
            "PlcTypePostconditionVerifier.cs"
        );
        SourcePins.DoesNotContain("owner: null", verifier);
    }

    private static int CountOccurrences(string source, string value)
    {
        var compact = string.Concat(source.Where(c => !char.IsWhiteSpace(c)));
        var needle = string.Concat(value.Where(c => !char.IsWhiteSpace(c)));
        var count = 0;
        for (
            var index = compact.IndexOf(needle, StringComparison.Ordinal);
            index >= 0;
            index = compact.IndexOf(needle, index + needle.Length, StringComparison.Ordinal)
        )
            count++;
        return count;
    }
}
