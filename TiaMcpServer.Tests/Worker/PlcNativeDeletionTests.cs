using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcNativeDeletionTests
{
    public static IEnumerable<object[]> BlockCases =>
        from kind in new[] { "FB", "FC" }
        from state in new[] { LibraryTypeVersionState.InWork, LibraryTypeVersionState.Committed }
        from nativeRefuses in new[] { false, true }
        select new object[] { kind, state, nativeRefuses };

    public static IEnumerable<object[]> GroupCases =>
        from route in new[]
        {
            (Path: "PLC_1/Outer", Unit: false),
            (Path: "Device/Blocks/outer", Unit: false),
            (Path: "Device/Units/UnitA/Blocks/outer", Unit: true),
        }
        from nativeRefuses in new[] { false, true }
        select new object[] { route.Path, route.Unit, nativeRefuses };

    [Theory]
    [MemberData(nameof(BlockCases))]
    public void LinkedBlockDeleteDefersAcceptanceToNativeCall(
        string kind,
        LibraryTypeVersionState state,
        bool nativeRefuses
    )
    {
        var (project, plc) = ProjectWithPlc();
        PlcBlock block = kind == "FB" ? new FB() : new FC();
        block.Name = "Probe";
        block.LibraryTypeInstanceInfo = Link(state);
        block.LibraryTypeInstanceInfoFailure = new EngineeringException(
            "Library descriptors must not be inspected."
        );
        plc.BlockGroup.Blocks.Items.Add(block);
        var nativeFailure = new EngineeringException("Native deletion refused.");
        var nativeCalls = 0;
        block.DeleteAction = () =>
        {
            nativeCalls++;
            if (nativeRefuses)
                throw nativeFailure;
            plc.BlockGroup.Blocks.Items.Remove(block);
        };

        var error = Record.Exception(() =>
            BlockMutationService.DeleteBlock(project, "Device/Blocks/Probe")
        );

        Assert.Equal(1, nativeCalls);
        Assert.Equal(0, block.LibraryTypeInstanceInfoRequests);
        if (nativeRefuses)
            Assert.Same(nativeFailure, error);
        else
        {
            Assert.Null(error);
            Assert.Empty(plc.BlockGroup.Blocks.Items);
        }
    }

    [Theory]
    [MemberData(nameof(GroupCases))]
    public void NestedGroupDeleteUsesExistingAliasAndSoftwareUnitResolutionAndNativeOutcome(
        string path,
        bool softwareUnit,
        bool nativeRefuses
    )
    {
        var (project, plc) = ProjectWithPlc();
        PlcBlockGroup root = plc.BlockGroup;
        if (softwareUnit)
        {
            plc.UnitProvider = new PlcUnitProvider();
            var unit = new PlcUnit { Name = "UnitA" };
            plc.UnitProvider.UnitGroup.Units.Items.Add(unit);
            root = unit.BlockGroup;
        }
        var outer = root.Groups.Create("Outer");
        var nested = outer.Groups.Create("Nested");
        var linked = new FB
        {
            Name = "Probe",
            LibraryTypeInstanceInfo = Link(LibraryTypeVersionState.InWork),
            LibraryTypeInstanceInfoFailure = new EngineeringException(
                "Library descriptors must not be inspected."
            ),
        };
        nested.Blocks.Items.Add(linked);
        outer.Blocks.Items.Add(new FC { Name = "Plain" });
        var nativeFailure = new EngineeringException("Native group deletion refused.");
        outer.DeleteAction = () =>
        {
            if (nativeRefuses)
                throw nativeFailure;
        };

        var error = Record.Exception(() => BlockMutationService.DeleteBlockGroup(project, path));

        Assert.Equal(1, outer.DeleteCalls);
        Assert.Equal(0, nested.DeleteCalls);
        Assert.Equal(0, linked.LibraryTypeInstanceInfoRequests);
        Assert.Equal(!nativeRefuses, outer.Deleted);
        if (nativeRefuses)
            Assert.Same(nativeFailure, error);
        else
            Assert.Null(error);
    }

    [Fact]
    public void MissingGroupRemainsTargetNotFoundWithoutDeletingAnotherGroup()
    {
        var (project, plc) = ProjectWithPlc();
        var existing = plc.BlockGroup.Groups.Create("Existing");

        var failure = Assert.Throws<WorkerOperationException>(() =>
            BlockMutationService.DeleteBlockGroup(project, "Device/Blocks/Missing")
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, failure.FailureCategory);
        Assert.Equal(0, existing.DeleteCalls);
    }

    private static LibraryTypeInstanceInfo Link(LibraryTypeVersionState state) =>
        new() { LibraryTypeVersion = new LibraryTypeVersion { State = state } };

    private static (SiemensProject Project, PlcSoftware Plc) ProjectWithPlc()
    {
        var project = new SiemensProject { Path = new FileInfo(@"C:\fixture\p.ap21") };
        var plc = new PlcSoftware { Name = "PLC_1" };
        var device = new Device { Name = "Device" };
        device.DeviceItems.Items.Add(
            new DeviceItem { Container = new SoftwareContainer { Software = plc } }
        );
        project.Devices.Items.Add(device);
        return (project, plc);
    }
}
