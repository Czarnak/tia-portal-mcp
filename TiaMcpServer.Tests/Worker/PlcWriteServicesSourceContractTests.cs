using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcWriteServicesSourceContractTests
{
    private static string ReadOpenness(string file) =>
        File.ReadAllText(RepositoryFiles.Path("TiaMcpServer.OpennessWorker", "Openness", file));

    [Theory]
    [InlineData("Plc/TagMutationService.cs")]
    [InlineData("Plc/TagTargetResolver.cs")]
    [InlineData("Block/BlockMutationService.cs")]
    [InlineData("Block/BlockTargetResolver.cs")]
    [InlineData("Plc/PlcTypeTargetResolver.cs")]
    public void WriteServicesNeverCallFirstMatchFind(string file)
    {
        var source = ReadOpenness(file);
        Assert.DoesNotContain("PlcSoftwareLocator.Find(", source, StringComparison.Ordinal);
        Assert.Contains("PlcSoftwareLocator.FindUnique(", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("blockExport", true)]
    [InlineData("blockExport", false)]
    [InlineData("typeExport", true)]
    [InlineData("typeExport", false)]
    [InlineData("blockDelete", true)]
    [InlineData("blockDelete", false)]
    public void TargetResolutionMissesAreCategorizedForActualDeterministicAndLegacyPaths(
        string operation,
        bool deterministic
    )
    {
        var project = new Siemens.Engineering.Project();
        var plc = new PlcSoftware { Name = "PLC_1" };
        var device = new Device { Name = "Device" };
        device.DeviceItems.Items.Add(
            new DeviceItem { Container = new SoftwareContainer { Software = plc } }
        );
        project.Devices.Items.Add(device);
        var blockPath = deterministic ? "PLC_1/Blocks/Missing" : "PLC_1/Missing";
        var typePath = deterministic ? "PLC_1/Types/Missing" : "PLC_1/Missing";
        Action resolve = operation switch
        {
            "blockExport" => () =>
                BlockTargetResolver.ResolveForExport(project, BlockAddress.Parse(blockPath)),
            "typeExport" => () =>
                PlcTypeTargetResolver.ResolveForExport(project, PlcTypeAddress.Parse(typePath)),
            "blockDelete" => () => BlockMutationService.DeleteBlock(project, blockPath),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        var failure = Assert.Throws<WorkerOperationException>(resolve);

        Assert.Equal(WorkerFailureCategories.TargetNotFound, failure.FailureCategory);
    }

    [Fact]
    public void UpdateBlockLogic_ChecksHashBeforeImport()
    {
        var source = ReadOpenness("Block/BlockImporter.cs");
        var xmlCheck = source.IndexOf("RequireContentHash", StringComparison.Ordinal);
        var sourceCheck = source.IndexOf(
            "RequireContentHash",
            xmlCheck + 1,
            StringComparison.Ordinal
        );
        var firstImport = source.IndexOf("boundary.BeforeSiemensCall()", StringComparison.Ordinal);
        Assert.True(xmlCheck >= 0 && sourceCheck > xmlCheck, "both formats check the hash");
        Assert.True(xmlCheck < firstImport, "the XML hash check precedes the first Siemens call");
        Assert.True(
            sourceCheck < source.IndexOf("ExecuteSource(", StringComparison.Ordinal),
            "the source hash check precedes the generation call"
        );
    }

    [Fact]
    public void UpdateTypeContent_ChecksHashBeforeImport()
    {
        var source = ReadOpenness("Plc/PlcTypeImporter.cs");
        // The hash check lives in Preflight, which runs before the import entry point.
        Assert.Contains("RequireContentHash", source, StringComparison.Ordinal);
        var preflight = source.IndexOf("() => Preflight(", StringComparison.Ordinal);
        Assert.True(preflight >= 0);
        Assert.True(
            preflight
                < source.IndexOf("BlockImportCoordinator.ExecuteDirect", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void CreateBlock_NeverImportsWithOverride()
    {
        var source = ReadOpenness("Block/BlockMutationService.cs");
        Assert.DoesNotContain("ImportOptions.Override", source, StringComparison.Ordinal);
        Assert.Contains("ImportOptions.None", source, StringComparison.Ordinal);
    }
}
