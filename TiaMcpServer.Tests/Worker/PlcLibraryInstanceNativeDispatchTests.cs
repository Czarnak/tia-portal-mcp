using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcLibraryInstanceNativeDispatchTests
{
    [Theory]
    [InlineData("FB")]
    [InlineData("FC")]
    public void DeleteBlock_InWorkLibraryInstanceReachesNativeDeleteWithoutInspection(string kind)
    {
        var (project, plc) = ProjectWithPlc();
        var block = LinkedBlock(kind, LibraryTypeVersionState.InWork);
        plc.BlockGroup.Blocks.Items.Add(block);
        var deletes = 0;
        block.DeleteAction = () => deletes++;

        var failure = Record.Exception(() => BlockMutationService.DeleteBlock(project, "PLC_1/Blocks/Probe"));

        Assert.Equal(1, deletes);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
        Assert.Null(failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteBlock_PlainOrCommittedInstanceStillReachesNativeDelete(bool linked)
    {
        var (project, plc) = ProjectWithPlc();
        var block = linked ? LinkedBlock("FB", LibraryTypeVersionState.Committed) : new FB { Name = "Probe" };
        plc.BlockGroup.Blocks.Items.Add(block);
        var deletes = 0;
        block.DeleteAction = () => deletes++;

        BlockMutationService.DeleteBlock(project, "PLC_1/Blocks/Probe");

        Assert.Equal(1, deletes);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
    }

    [Fact]
    public void DeleteBlock_UnreadableLibraryLinkIsNotInspectedBeforeNativeDelete()
    {
        var (project, plc) = ProjectWithPlc();
        var block = new FB { Name = "Probe", LibraryTypeInstanceInfoFailure = new EngineeringException("link unreadable") };
        plc.BlockGroup.Blocks.Items.Add(block);
        var deletes = 0;
        block.DeleteAction = () => deletes++;

        var failure = Record.Exception(() => BlockMutationService.DeleteBlock(project, "PLC_1/Blocks/Probe"));

        Assert.Equal(1, deletes);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
        Assert.Null(failure);
    }

    [Fact]
    public void DeleteBlock_FatalLibraryDescriptorIsNotReadBeforeNativeDelete()
    {
        var (project, plc) = ProjectWithPlc();
        var fatal = new NonRecoverableException("portal lost during link inspection");
        var block = new FB { Name = "Probe", LibraryTypeInstanceInfoFailure = fatal };
        plc.BlockGroup.Blocks.Items.Add(block);
        var deletes = 0;
        block.DeleteAction = () => deletes++;

        var failure = Record.Exception(() => BlockMutationService.DeleteBlock(project, "PLC_1/Blocks/Probe"));

        Assert.Equal(1, deletes);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
        Assert.Null(failure);
    }

    [Theory]
    [InlineData("FB")]
    [InlineData("FC")]
    public void DeleteGroup_NestedInWorkInstanceReachesWholeGroupNativeDeleteWithoutInspection(string kind)
    {
        var (project, plc) = ProjectWithPlc();
        var outer = plc.BlockGroup.Groups.Create("Outer");
        var inner = outer.Groups.Create("Inner");
        var block = LinkedBlock(kind, LibraryTypeVersionState.InWork);
        inner.Blocks.Items.Add(block);

        var failure = Record.Exception(() => BlockMutationService.DeleteBlockGroup(project, "PLC_1/Blocks/Outer"));

        Assert.True(outer.Deleted);
        Assert.Equal(1, outer.DeleteCalls);
        Assert.Equal(0, inner.DeleteCalls);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
        Assert.False(inner.Deleted);
        Assert.Null(failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteGroup_PlainOrCommittedDescendantsStillPermitDelete(bool linked)
    {
        var (project, plc) = ProjectWithPlc();
        var outer = plc.BlockGroup.Groups.Create("Outer");
        var inner = outer.Groups.Create("Inner");
        var block = linked ? LinkedBlock("FB", LibraryTypeVersionState.Committed) : new FB { Name = "Probe" };
        inner.Blocks.Items.Add(block);

        BlockMutationService.DeleteBlockGroup(project, "PLC_1/Blocks/Outer");

        Assert.True(outer.Deleted);
        Assert.Equal(1, outer.DeleteCalls);
        Assert.Equal(0, inner.DeleteCalls);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
    }

    [Fact]
    public void DeleteGroup_UnreadableDescendantLibraryLinkIsNotInspectedBeforeNativeDelete()
    {
        var (project, plc) = ProjectWithPlc();
        var group = plc.BlockGroup.Groups.Create("Outer");
        var block = new FB { Name = "Probe", LibraryTypeInstanceInfoFailure = new EngineeringException("link unreadable") };
        group.Blocks.Items.Add(block);

        var failure = Record.Exception(() => BlockMutationService.DeleteBlockGroup(project, "PLC_1/Blocks/Outer"));

        Assert.True(group.Deleted);
        Assert.Equal(1, group.DeleteCalls);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
        Assert.Null(failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteGroup_UnreadableRequiredDescendantInventoryStillPreventsNativeDelete(bool childGroups)
    {
        var (project, plc) = ProjectWithPlc();
        var group = plc.BlockGroup.Groups.Create("Outer");
        var block = new FB { Name = "Probe" };
        group.Blocks.Items.Add(block);
        var readFailure = new EngineeringException("Required descendant inventory is unreadable.");
        if (childGroups) group.Groups.EnumerationFailure = readFailure;
        else group.Blocks.EnumerationFailure = readFailure;

        var failure = Assert.Throws<WorkerOperationException>(() =>
            BlockMutationService.DeleteBlockGroup(project, "PLC_1/Blocks/Outer"));

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, failure.FailureCategory);
        Assert.Equal(0, group.DeleteCalls);
        Assert.False(group.Deleted);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
    }

    [Fact]
    public void DeleteBlock_FatalRequiredTargetNameReadPreservesOriginalFailure()
    {
        var (project, plc) = ProjectWithPlc();
        var fatal = new NonRecoverableException("Portal lost while reading the target name.");
        var block = new FB { Name = "Probe", NameFailure = fatal };
        plc.BlockGroup.Blocks.Items.Add(block);
        var deletes = 0;
        block.DeleteAction = () => deletes++;

        var failure = Record.Exception(() => BlockMutationService.DeleteBlock(project, "PLC_1/Blocks/Probe"));

        Assert.Equal(0, deletes);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
        Assert.Same(fatal, failure);
    }

    private static PlcBlock LinkedBlock(string kind, LibraryTypeVersionState state)
    {
        PlcBlock block = kind == "FB" ? new FB() : new FC();
        block.Name = "Probe";
        block.LibraryTypeInstanceInfo = new LibraryTypeInstanceInfo
        {
            LibraryTypeVersion = new LibraryTypeVersion { State = state }
        };
        return block;
    }

    private static (SiemensProject Project, PlcSoftware Plc) ProjectWithPlc()
    {
        var project = new SiemensProject { Path = new FileInfo(@"C:\fixture\p.ap21") };
        var plc = new PlcSoftware { Name = "PLC_1" };
        var device = new Device { Name = "Device" };
        device.DeviceItems.Items.Add(new DeviceItem { Container = new SoftwareContainer { Software = plc } });
        project.Devices.Items.Add(device);
        return (project, plc);
    }
}
