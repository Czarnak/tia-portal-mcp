using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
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
}
