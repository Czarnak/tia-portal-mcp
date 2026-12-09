using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.VersionControl;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Vci;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Vci;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Vci;

public sealed class VciSafetyFobExportGuardTests
{
    [Fact]
    public void Export_RefusesOnlyConfirmedFobBeforeCreatingItsDirectory()
    {
        using var f = new Fixture();
        var exception = Assert.Throws<WorkerOperationException>(() => f.Export());

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Null(exception.EngineeringError);
        var outcome = Assert.IsType<VciWriteOutcomeInfo>(exception.VciWriteOutcome);
        Assert.Equal(2, outcome.Leaves);
        Assert.Equal(1, outcome.Failed);
        Assert.Equal(1, outcome.Succeeded);
        var refusal = Assert.Single(outcome.Failures);
        Assert.Equal(VciNotes.SimaticSdSafetyFobExportRefusal, refusal.Message);
        Assert.Equal("SimaticSD", refusal.Format);
        Assert.Null(refusal.EngineeringErrorType);
        Assert.Equal(f.Fob.Name, refusal.Path.Last().Name);
        Assert.Same(f.Ordinary, Assert.Single(f.Workspace.ExportCalls).Object);
        Assert.False(
            Directory.Exists(Path.Combine(f.Root, f.Plc.Name, "Program blocks", f.FobFolder.Name))
        );
        Assert.Same(f.Cpu, Assert.Single(f.ServiceReads));
    }

    [Theory]
    [InlineData("different format")]
    [InlineData("format fallback")]
    [InlineData("ordinary subtype")]
    [InlineData("other language")]
    [InlineData("foreign owner")]
    [InlineData("ambiguous")]
    [InlineData("number mismatch")]
    [InlineData("unsupported number")]
    [InlineData("wrong number type")]
    [InlineData("case only")]
    [InlineData("service absent")]
    public void Export_DefersToNativeUnlessAllGuardEvidenceAgrees(string scenario)
    {
        using var f = new Fixture();
        switch (scenario)
        {
            case "different format":
                f.Request.Format = "SimaticML";
                break;
            case "format fallback":
                f.Workspace.SupportedFormats[f.Fob] = ["SimaticML"];
                break;
            case "ordinary subtype":
                f.Fob.SecondaryType = "CyclicInterrupt";
                break;
            case "other language":
                f.Fob.ProgrammingLanguage = "LAD";
                break;
            case "foreign owner":
                f.Safety.Parent = new DeviceItem { Name = f.Cpu.Name };
                break;
            case "ambiguous":
                f.Safety.RuntimeGroups.Add(f.Group);
                break;
            case "number mismatch":
                f.Group.Number = f.Fob.Number + 1;
                break;
            case "unsupported number":
                f.Group.NumberFailure = new EngineeringNotSupportedException("Unsupported.");
                break;
            case "wrong number type":
                f.Group.Number = f.Fob.Number.ToString();
                break;
            case "case only":
                f.Group.FobName = f.Fob.Name.ToLowerInvariant();
                break;
            case "service absent":
                f.SafetyAvailable = false;
                break;
        }

        var outcome = f.Export();

        Assert.Equal(0, outcome.Failed);
        Assert.Equal(2, outcome.Succeeded);
        Assert.Contains(f.Workspace.ExportCalls, call => ReferenceEquals(call.Object, f.Fob));
    }

    [Fact]
    public void Preview_CountsConfirmedHazardButIgnoresAlreadyMappedFob()
    {
        using var f = new Fixture();
        Assert.Equal(
            1,
            VciPlanner.Plan(f.Project, f.Request, f.ShouldRefuse).SafetyFobExportRefusals
        );
        f.Workspace.MappedObjects.Items.Add(new MappedObject { EngineeringObject = f.Fob });
        f.ServiceReads.Clear();

        var plan = VciPlanner.Plan(f.Project, f.Request, f.ShouldRefuse);

        Assert.Equal(1, plan.MappedLeaves);
        Assert.Equal(0, plan.SafetyFobExportRefusals);
        Assert.Empty(f.ServiceReads);
        Assert.Empty(f.Workspace.ExportCalls);
        Assert.False(Directory.Exists(f.Root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeviceExport_CorrelatesSameNamedObsToTheirOwnCpus(bool otherCpuHasMatchingGroup)
    {
        using var f = new Fixture();
        var otherPlc = new PlcSoftware { Name = "OtherPlc" };
        var otherCpu = new DeviceItem
        {
            Name = f.Cpu.Name,
            Container = new SoftwareContainer { Software = otherPlc },
        };
        f.Project.Devices.Items[0].DeviceItems.Items.Add(otherCpu);
        otherPlc.BlockGroup.Name = "Blocks";
        var otherOb = new OB
        {
            Name = f.Fob.Name,
            Number = f.Fob.Number,
            SecondaryType = f.Fob.SecondaryType,
        };
        otherPlc.BlockGroup.Blocks.Items.Add(otherOb);
        f.Workspace.SupportedFormats[otherOb] = ["SimaticSD"];
        f.Request.Scope = [f.Request.Scope![0]];

        var otherSafety = new SafetyService
        {
            Parent = otherCpu,
            RuntimeGroups =
            {
                new RuntimeGroup { FobName = otherOb.Name, Number = otherOb.Number },
            },
        };
        var exception = Assert.Throws<WorkerOperationException>(() =>
            VciWriter.Write(
                new TiaPortal(),
                f.Project,
                VciMethods.ForOperation(f.Request.Operation),
                f.Request,
                (leaf, format) =>
                    VciSafetyFobExportGuard.ShouldRefuse(
                        leaf,
                        format,
                        owner =>
                        {
                            f.ServiceReads.Add(owner);
                            return otherCpuHasMatchingGroup && object.Equals(owner, otherCpu)
                                ? otherSafety
                                : f.Safety;
                        }
                    )
            )
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, exception.FailureCategory);
        Assert.Equal(otherCpuHasMatchingGroup ? 2 : 1, exception.VciWriteOutcome!.Failed);
        Assert.Equal(new[] { f.Cpu, otherCpu }, f.ServiceReads);
        IEngineeringObject[] expectedExports = otherCpuHasMatchingGroup
            ? [f.Ordinary]
            : [f.Ordinary, otherOb];
        Assert.Equal(expectedExports, f.Workspace.ExportCalls.Select(call => call.Object));
    }

    [Fact]
    public void Export_ReflectionDoesNotFlattenPortalLossIntoMissingEvidence()
    {
        using var f = new Fixture();
        f.Group.FobNameFailure = new NonRecoverableException(
            "Synthetic Portal loss during FOB discovery."
        );

        var exception = Assert.Throws<WorkerOperationException>(() => f.Export());

        Assert.Equal(WorkerFailureCategories.PortalLost, exception.FailureCategory);
        var outcome = Assert.IsType<VciWriteOutcomeInfo>(exception.VciWriteOutcome);
        Assert.Equal(f.Fob.Name, outcome.LastAttempted!.Path.Last().Name);
        Assert.Same(f.Ordinary, Assert.Single(f.Workspace.ExportCalls).Object);
    }

    private sealed class Fixture : IDisposable
    {
        public Siemens.Engineering.Project Project { get; } = new();
        public PlcSoftware Plc { get; } = new() { Name = "FixturePlc" };
        public DeviceItem Cpu { get; } = new() { Name = "FixtureCpu" };
        public OB Fob { get; } =
            new()
            {
                Name = "FixtureFob",
                Number = 113,
                SecondaryType = "CyclicInterrupt.Safety",
            };
        public FC Ordinary { get; } = new() { Name = "FixtureFc" };
        public PlcBlockUserGroup FobFolder { get; } = new() { Name = "FobFolder" };
        public Workspace Workspace { get; }
        public VciWriteRequestInfo Request { get; }
        public SafetyService Safety { get; }
        public RuntimeGroup Group { get; }
        public bool SafetyAvailable { get; set; } = true;
        public List<DeviceItem> ServiceReads { get; } = [];
        public string Root { get; } =
            Path.Combine(Path.GetTempPath(), "VciFob-" + Guid.NewGuid().ToString("N"));

        public Fixture()
        {
            var service = new VersionControlInterface();
            Project.VersionControlInterface = service;
            Workspace = service.WorkspaceGroup.Workspaces.Create(
                "Fixture",
                new DirectoryInfo(Root)
            );
            var device = new Device { Name = "FixtureDevice" };
            Project.Devices.Items.Add(device);
            device.DeviceItems.Items.Add(Cpu);
            Cpu.Container = new SoftwareContainer { Software = Plc };
            Plc.BlockGroup.Name = "Blocks";
            Plc.BlockGroup.Blocks.Items.Add(Ordinary);
            Plc.BlockGroup.Groups.Items.Add(FobFolder);
            FobFolder.Blocks.Items.Add(Fob);
            Workspace.SupportedFormats[Fob] = ["SimaticML", "SimaticSD"];
            Workspace.SupportedFormats[Ordinary] = ["SimaticML", "SimaticSD"];
            Group = new RuntimeGroup { FobName = Fob.Name, Number = Fob.Number };
            Safety = new SafetyService { Parent = Cpu, RuntimeGroups = { Group } };
            Request = new VciWriteRequestInfo
            {
                Operation = "export",
                OperationId = "fixture",
                WorkspaceName = Workspace.Name,
                Format = "simaticsd",
                Scope =
                [
                    new ProjectTreeSelectorSegment { NodeType = "Device", Name = device.Name },
                    new ProjectTreeSelectorSegment { NodeType = "PlcSoftware", Name = Plc.Name },
                ],
            };
        }

        public bool ShouldRefuse(VciLeaf leaf, string format) =>
            VciSafetyFobExportGuard.ShouldRefuse(
                leaf,
                format,
                owner =>
                {
                    ServiceReads.Add(owner);
                    return SafetyAvailable ? Safety : null;
                }
            );

        public VciWriteOutcomeInfo Export() =>
            VciWriter.Write(
                new TiaPortal(),
                Project,
                VciMethods.ForOperation(Request.Operation),
                Request,
                ShouldRefuse
            );

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, true);
        }
    }

    private sealed class SafetyService : NamedObject, IEngineeringService
    {
        public List<RuntimeGroup> RuntimeGroups { get; } = [];
    }

    private sealed class RuntimeGroup : NamedObject
    {
        public string FobName { get; set; } = "";
        public Exception? FobNameFailure { get; set; }
        public string FOBName => FobNameFailure is null ? FobName : throw FobNameFailure;
        public object Number { get; set; } = 0;
        public Exception? NumberFailure { get; set; }

        public override object GetAttribute(string attributeName) =>
            attributeName == "FOBNumber"
                ? (NumberFailure is null ? Number : throw NumberFailure)
                : base.GetAttribute(attributeName);
    }
}
