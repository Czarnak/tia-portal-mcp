using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Types;
using Siemens.Engineering.SW.Units;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcTypeDeleteTests
{
    [Fact]
    public void DeleteRefusal_PropagatesAfterMarkingMutationPossible()
    {
        var (project, plc) = CreateProject();
        var type = AddType(plc.TypeGroup, "TypeA");
        var refusal = new EngineeringTargetInvocationException("Delete refused.");
        using var scope = new PlcWriteExecutionScope("delete_type");
        type.DeleteAction = () =>
        {
            var execution = Assert.IsType<PlcWriteExecutionInfo>(scope.Snapshot());
            Assert.Equal(PlcWriteMutationStates.Possible, execution.MutationState);
            var target = Assert.IsType<PlcWriteExecutionTargetInfo>(execution.Target);
            Assert.Equal("Type", target.Kind);
            Assert.Equal("Station", target.DeviceName);
            Assert.Equal("PLC", target.PlcName);
            Assert.Equal("PLC/Types/TypeA", target.TypePath);
            throw refusal;
        };

        Assert.Same(
            refusal,
            Assert.Throws<EngineeringTargetInvocationException>(() =>
                PlcTypeMutationService.DeleteType(project, "TypeA")
            )
        );
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()?.MutationState);
    }

    [Fact]
    public void MissingType_DoesNotCallDelete()
    {
        var (project, plc) = CreateProject();
        var other = AddType(plc.TypeGroup, "Other");
        other.DeleteAction = () => throw new InvalidOperationException("Unexpected delete.");
        using var scope = new PlcWriteExecutionScope("delete_type");

        var failure = Assert.Throws<WorkerOperationException>(() =>
            PlcTypeMutationService.DeleteType(project, "PLC/Types/Missing")
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, failure.FailureCategory);
        var execution = Assert.IsType<PlcWriteExecutionInfo>(scope.Snapshot());
        Assert.Null(execution.Target);
        Assert.Equal(PlcWriteMutationStates.None, execution.MutationState);
    }

    [Fact]
    public void BareName_DeletesType()
    {
        var (project, plc) = CreateProject();
        var type = AddType(plc.TypeGroup, "TypeA");

        var result = PlcTypeMutationService.DeleteType(project, "TypeA");

        Assert.True(result.Success);
        Assert.Equal("delete_type", result.Operation);
        Assert.Equal("PLC", result.PlcName);
        Assert.Equal("TypeA", result.TypePath);
        Assert.Equal("TypeA", result.TypeName);
        Assert.True(type.Deleted);
        Assert.Empty(plc.TypeGroup.Types);
    }

    [Fact]
    public void GroupWrites_EscapeEvidenceButUseRawNames()
    {
        var (project, plc) = CreateProject();
        plc.Name = "PLC/A";
        const string path = "PLC%2FA/Types/Area%2FB%2525";
        using (var create = new PlcWriteExecutionScope("create_type_group"))
        {
            PlcTypeMutationService.CreateTypeGroup(project, "Station/Area%2fB%2525");
            Assert.Equal("Area/B%25", Assert.Single(plc.TypeGroup.Groups.Items).Name);
            Assert.Equal(path, create.Snapshot()?.Target?.TypePath);
        }
        using var delete = new PlcWriteExecutionScope("delete_type_group");
        var result = PlcTypeMutationService.DeleteTypeGroup(project, path);

        Assert.Equal("Area/B%25", result.TypeName);
        Assert.Empty(plc.TypeGroup.Groups.Items);
        Assert.Equal(path, delete.Snapshot()?.Target?.TypePath);
    }

    [Theory]
    [InlineData("A%2fB")]
    [InlineData("Station/Units/U%2f1/Types/G%252F/A%2FB")]
    public void Delete_EscapesResolvedPathAndKeepsRawNames(string path)
    {
        var (project, plc) = CreateProject();
        plc.Name = "PLC/A";
        var unit = new PlcUnit { Name = "U/1" };
        plc.UnitProvider = new PlcUnitProvider();
        plc.UnitProvider.UnitGroup.Units.Items.Add(unit);
        var folder = new PlcTypeUserGroup { Name = "G%2F" };
        unit.TypeGroup.Groups.Items.Add(folder);
        var selected = AddType(folder, "A/B");
        var literal = AddType(folder, "A%2FB");
        using var scope = new PlcWriteExecutionScope("delete_type");

        var result = PlcTypeMutationService.DeleteType(project, path);

        Assert.True(selected.Deleted);
        Assert.False(literal.Deleted);
        Assert.Equal("PLC/A", result.PlcName);
        Assert.Equal("A/B", result.TypeName);
        Assert.Equal("A/B", scope.Snapshot()?.Target?.Name);
        Assert.Equal("PLC%2FA/Units/U%2F1/Types/G%252F/A%2FB", scope.Snapshot()?.Target?.TypePath);
    }

    [Fact]
    public void UnitPath_DeletesOnlyUnitType()
    {
        var (project, plc) = CreateProject();
        var rootType = AddType(plc.TypeGroup, "TypeA");
        var unit = new PlcUnit { Name = "UnitA" };
        plc.UnitProvider = new PlcUnitProvider();
        plc.UnitProvider.UnitGroup.Units.Items.Add(unit);
        var unitType = AddType(unit.TypeGroup, "TypeA");
        using var scope = new PlcWriteExecutionScope("delete_type");

        var result = PlcTypeMutationService.DeleteType(project, "Station/Units/UnitA/Types/TypeA");

        Assert.True(result.Success);
        Assert.Equal("PLC", result.PlcName);
        Assert.Equal("Station/Units/UnitA/Types/TypeA", result.TypePath);
        Assert.True(unitType.Deleted);
        Assert.False(rootType.Deleted);
        Assert.Equal("PLC/Units/UnitA/Types/TypeA", scope.Snapshot()?.Target?.TypePath);
    }

    private static (SiemensProject Project, PlcSoftware Plc) CreateProject()
    {
        var project = new SiemensProject();
        var plc = new PlcSoftware { Name = "PLC" };
        var device = new Device { Name = "Station" };
        device.DeviceItems.Items.Add(
            new DeviceItem { Container = new SoftwareContainer { Software = plc } }
        );
        project.Devices.Items.Add(device);
        return (project, plc);
    }

    private static PlcType AddType(PlcTypeGroup group, string name)
    {
        var type = new PlcType { Name = name };
        group.Types.Items.Add(type);
        return type;
    }
}
