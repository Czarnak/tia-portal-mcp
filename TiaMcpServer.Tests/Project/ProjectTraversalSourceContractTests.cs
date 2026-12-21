using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Project;

public class ProjectTraversalSourceContractTests
{
    [Fact]
    public void ProjectDeviceEnumerator_KeepsStructuralLocatorsInternalToTheWorkerTraversal()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectDeviceEnumerator.cs"
        );

        SourcePins.Contains("internal sealed class LocatedProjectDevice", source);
        SourcePins.Contains("StructuralLocator", source);
        SourcePins.DoesNotContain("HardwareConfigInfo", source);
        SourcePins.DoesNotContain("SubnetInfo", source);
    }

    [Fact]
    public void HardwareAndTreeReaders_UseTheSameProjectDeviceEnumerator()
    {
        var hardware = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareConfigReader.cs"
        );
        var tree = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectTreeSnapshotWalker.cs"
        );

        SourcePins.Contains(
            "capture.Traverse(() => ProjectDeviceEnumerator.Enumerate(project), device =>",
            hardware
        );
        SourcePins.Contains("candidates.Add((device, nameEvidence));", hardware);
        SourcePins.Contains("}, \"deviceEnumeration\", \"deviceMaterialization\");", hardware);
        SourcePins.Contains("result.DiscoveryEvidence = capture.Evidence;", hardware);
        SourcePins.Contains(
            "ProjectDeviceEnumerator.Enumerate(project).Cast<Device>().ToList()",
            tree
        );
        SourcePins.DoesNotContain("foreach (Device device in project.Devices)", hardware);
        SourcePins.DoesNotContain("foreach (Device device in project.Devices)", tree);
        SourcePins.Contains(
            "devices.Select(device => WalkDevice(device, skipped, includeChangeState)).ToList()",
            tree
        );
    }

    [Fact]
    public void ProjectTreeSnapshotWalker_TraversesEverySystemBlockGroupWithItsOwnTypedWalker()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectTreeSnapshotWalker.cs"
        );

        SourcePins.Contains("group is PlcBlockSystemGroup systemGroup", source);
        SourcePins.Contains(
            "foreach (PlcSystemBlockGroup childGroup in systemGroup.SystemBlockGroups)",
            source
        );
        SourcePins.Contains("WalkSystemBlockGroup(childGroup", source);
        SourcePins.Contains("foreach (PlcBlock block in group.Blocks)", source);
        SourcePins.Contains("foreach (PlcSystemBlockGroup childGroup in group.Groups)", source);
    }

    [Fact]
    public void ProjectTreeSnapshotWalker_MarksSystemMembershipWithoutChangingFunctionalBlockTypes()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectTreeSnapshotWalker.cs"
        );

        SourcePins.Contains("NodeType = ProjectTreeNodeTypes.SystemBlockFolder", source);
        SourcePins.Contains("details[\"IsSystemBlock\"] = \"true\";", source);
        SourcePins.Contains(
            "BuildBlockNode(block, softwareUnitName, isSystemBlock: false, includeChangeState)",
            source
        );
        SourcePins.Contains(
            "BuildBlockNode(block, softwareUnitName, isSystemBlock: true, includeChangeState)",
            source
        );
        Assert.Equal(1, SourcePins.Count(source, "NodeType = block switch"));
        SourcePins.Contains("block.HeaderAuthor", source);
        SourcePins.Contains("block.HeaderVersion", source);
        SourcePins.Contains("block.HeaderFamily", source);
        SourcePins.Contains("block.HeaderName", source);
        SourcePins.Contains("block.ModifiedDate", source);
        SourcePins.Contains("block.IsConsistent", source);
        SourcePins.Contains("block.IsKnowHowProtected", source);
        SourcePins.Contains("type.ModifiedDate", source);
        SourcePins.Contains("type.InterfaceModifiedDate", source);
        SourcePins.Contains("type.IsConsistent", source);
        SourcePins.Contains("type.IsKnowHowProtected", source);
        SourcePins.DoesNotContain("GetAttribute(", source);
    }

    [Fact]
    public void ChangeStateOption_ReachesTheWalkerAndDefaultsOffInTheClient()
    {
        // The protocol tests run against the fake worker, so the real worker hand-off is pinned here.
        var worker = SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.cs");
        var client = SourcePins.Read("TiaMcpServer", "Worker", "OpennessWorkerClient.Domains.cs");

        SourcePins.Contains(
            "WalkSnapshot(project, request.StartSelector, request.Depth, request.IncludeChangeState)",
            worker
        );
        SourcePins.Contains("bool includeChangeState = false", client);
        SourcePins.Contains("request.IncludeChangeState = includeChangeState;", client);
    }

    [Fact]
    public void PlcWritePlanner_DoesNotRequestTreeChangeState()
    {
        // Write planning reads the same snapshot; change state would only add Openness reads.
        var source = RepositoryFiles.ReadSource("TiaMcpServer", "Plc", "PlcWritePlanner.cs");

        SourcePins.Contains("BrowseProjectTreeV3SnapshotAsync(startSelector: selector)", source);
        SourcePins.DoesNotContain("includeChangeState", source);
    }

    [Fact]
    public void SelectedDevice_IsResolvedBeforeAnyPlcSoftwareDiscovery()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectTreeSnapshotWalker.cs"
        );
        var enumerate = SourcePins.IndexOf(source, "ProjectDeviceEnumerator.Enumerate(project)");
        var select = SourcePins.IndexOf(source, "ProjectTreeDeviceSelector.Select");
        var walk = SourcePins.IndexOf(
            source,
            "WalkDevice(selectedDevice, skipped, includeChangeState)"
        );

        Assert.True(enumerate >= 0 && select > enumerate && walk > select);
        SourcePins.DoesNotContain("[\"Path\"]", source);
        SourcePins.DoesNotContain("CombinePath", source);
    }
}
