using System.Reflection;
using System.Text.Json;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Vci;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Vci;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Vci;

public sealed class VciWritePlannerTests
{
    private static VciOperationRequest Item(
        string operation = "export",
        string id = "a",
        string workspace = "Fixture"
    ) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            WorkspaceName = workspace,
            Scope = operation is "create_workspace" or "delete_workspace"
                ? null
                : [new() { NodeType = "Device", Name = "Fixture" }],
        };

    [Fact]
    public async Task IndependentItemsUseOnePlanEachAndMapEffects()
    {
        using var f = await Fixture.Create();
        f.Put(
            new()
            {
                Leaves = 5,
                MappedLeaves = 2,
                FormatFallbacks = 1,
                WorkspaceRootPath = f.Root,
            }
        );
        var first = Item();
        first.Format = "sCl";
        first.RelativeDirectory = "out";
        var result = await new VciWritePlanner(f.Client).PlanAsync([
            first,
            Item(id: "b", workspace: "Other"),
        ]);
        Assert.True(result.Plan.Success, result.Plan.Error?.Message);
        Assert.Equal(2, f.Plans.Length);
        Assert.All(f.Plans, r => Assert.Null(r.VciQuery));
        Assert.Equal("sCl", f.Plans[0].VciWrite!.Format);
        Assert.Equal("out", f.Plans[0].VciWrite!.RelativeDirectory);
        var effect = result.Plan.Items[0].Effect!;
        Assert.Equal("export", effect.Operation);
        Assert.Equal("Fixture", effect.WorkspaceName);
        Assert.Equal(first.Scope, effect.Scope);
        Assert.Equal(f.Root, effect.RootPath);
        Assert.Equal(5, effect.Leaves);
        Assert.Equal(2, effect.MappedLeaves);
        Assert.Equal(1, effect.FormatFallbacks);
    }

    [Fact]
    public async Task PreviewReferenceRequiresTheSameWorkspaceDependencySummary()
    {
        using var f = await Fixture.Create();
        var domain = new VciWriteDomain(f.Client, new(Path.Combine(f.Root, "breadcrumb.json")));
        VciOperationRequest[] items = [Item(), Item(id: "b")];
        Assert.Null(domain.ValidateBound(items, f.Client.BindingSnapshot));
        var plan = await domain.PlanAsync(items);
        Assert.True(plan.Success, plan.Error?.Message);
        Assert.Null(plan.Items[1].Effect);
        var report = new WriteReport<VciWriteEffect, WriteVerification>(
            WritePhases.Preview,
            true,
            null,
            [],
            [],
            [new(items[0].OperationId, plan.Items[0].Effect!)],
            null,
            null
        )
        {
            PreviewId = "wp1_" + new string('A', 43),
        };

        var complete = domain.Compose(report);
        Assert.Equal(report.PreviewId, complete.PreviewId);
        Assert.Contains(
            complete.Warnings,
            warning => warning.Contains("b after a", StringComparison.Ordinal)
        );

        var compacted = domain.Compose(
            report with
            {
                Warnings =
                [
                    new string('x', StructuredOperationBatchPayloadBudget.MaxDocumentChars + 1),
                ],
            }
        );
        Assert.DoesNotContain(
            compacted.Warnings,
            warning => warning.Contains("b after a", StringComparison.Ordinal)
        );
        Assert.NotNull(Assert.Single(compacted.Effects).Effect);
        Assert.Null(compacted.PreviewId);
    }

    [Fact]
    public async Task PlanMembersMapToBoundedGuards()
    {
        using var f = await Fixture.Create();
        f.Put(
            new()
            {
                Unrepresentable = Enumerable
                    .Range(0, 12)
                    .Select(i => "CON" + i + ": reserved")
                    .ToList(),
                WorkspaceConflict = "An existing workspace uses this root: Other",
                Unverifiable = "unreadable",
            }
        );
        var result = await new VciWritePlanner(f.Client).PlanAsync([Item()]);
        Assert.True(result.Plan.Success);
        var guards = result.Guards["a"];
        Assert.Equal(3, guards.Count);
        Assert.All(guards, g => Assert.Equal("a", g.OperationId));
        Assert.Contains(
            guards,
            g => g.Id == "vci_workspace_exists" && g.Message.Contains("uses this root: Other")
        );
        Assert.Contains(
            guards,
            g => g.Id == "vci_name_not_representable" && g.Message.Contains("CON")
        );
        Assert.Contains(
            guards,
            g => g.Id == "vci_state_unverifiable" && g.Message.Contains("unreadable")
        );
        var name = Assert.Single(guards, g => g.Id == "vci_name_not_representable");
        Assert.Contains("CON9", name.Message);
        Assert.DoesNotContain("CON10", name.Message);
    }

    [Theory]
    [InlineData("delete_workspace", "vci_files_remain")]
    [InlineData("delete_mapping", "vci_files_remain")]
    [InlineData("sync_to_project", "vci_import_unvalidated")]
    [InlineData("export", null)]
    [InlineData("sync_to_workspace", null)]
    public async Task InfoGuardsFirePerOperation(string operation, string? guard)
    {
        using var f = await Fixture.Create();
        var result = await new VciWritePlanner(f.Client).PlanAsync([Item(operation)]);
        Assert.True(result.Plan.Success);
        if (guard is null)
            Assert.Empty(result.Guards["a"]);
        else
            Assert.Equal(guard, Assert.Single(result.Guards["a"]).Id);
    }

    [Fact]
    public async Task SafetyFobEvidenceMapsToPreviewAdvisory()
    {
        using var f = await Fixture.Create();
        f.Put(
            new()
            {
                Leaves = 3,
                MappedLeaves = 1,
                SafetyFobExportRefusals = 2,
            }
        );
        var result = await new VciWritePlanner(f.Client).PlanAsync([Item()]);
        Assert.True(result.Plan.Success);
        var guard = Assert.Single(result.Guards["a"]);
        Assert.Equal(VciGuardDefinitions.SimaticSdSafetyFobExport, guard.Id);
        Assert.Contains("Affected leaves: 2", guard.Message);
    }

    [Theory]
    [InlineData("target_not_found")]
    [InlineData("worker_operation_failed")]
    [InlineData("target_kind_unsupported")]
    public async Task WorkerFailurePassesThroughPlan(string category)
    {
        using var f = await Fixture.Create();
        f.Fail(category, "fixture failure");
        var result = await new VciWritePlanner(f.Client).PlanAsync([Item()]);
        Assert.False(result.Plan.Success);
        Assert.Empty(result.Guards);
        Assert.Equal(category, result.Plan.Error!.Category);
        Assert.Equal("fixture failure", result.Plan.Error.Message);
    }

    [Fact]
    public async Task ExportAfterCreateInSameCall_HasNoPlanAndOneWorkerPlan()
    {
        using var f = await Fixture.Create();
        var create = Item("create_workspace");
        create.RootPath = f.Root;
        var result = await new VciWritePlanner(f.Client).PlanAsync([
            create,
            Item(id: "b", workspace: "FIXTURE"),
            Item("delete_mapping", "c"),
        ]);
        Assert.True(result.Plan.Success);
        Assert.Single(f.Plans);
        Assert.NotNull(result.Plan.Items[0].Effect);
        foreach (var dependent in result.Plan.Items.Skip(1))
        {
            Assert.Null(dependent.DependsOn);
            Assert.Null(dependent.Effect);
            Assert.Empty(dependent.Preconditions);
        }
        Assert.Empty(result.Guards["b"]);
        Assert.Equal(
            new Dictionary<string, string> { ["b"] = "a", ["c"] = "a" },
            result.Dependents
        );
    }

    [Theory]
    [InlineData("delete_workspace", "vci_files_remain")]
    [InlineData("delete_mapping", "vci_files_remain")]
    [InlineData("sync_to_project", "vci_import_unvalidated")]
    [InlineData("export", null)]
    [InlineData("sync_to_workspace", null)]
    public async Task DependentItems_KeepOperationInfoGuards(string operation, string? guard)
    {
        using var f = await Fixture.Create();
        f.Put(new() { WorkspaceConflict = "must not reach dependents", Unverifiable = "nor this" });
        var result = await new VciWritePlanner(f.Client).PlanAsync([
            Item("export"),
            Item(operation, "b"),
        ]);
        Assert.True(result.Plan.Success);
        Assert.Single(f.Plans);
        if (guard is null)
            Assert.Empty(result.Guards["b"]);
        else
            Assert.Equal(guard, Assert.Single(result.Guards["b"]).Id);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("null")]
    public async Task InvalidTypedPlanFailsClosed(string payload)
    {
        using var f = await Fixture.Create();
        f.Raw(payload);
        Assert.Equal(
            "protocol_error",
            (await new VciWritePlanner(f.Client).PlanAsync([Item()])).Plan.Error!.Category
        );
    }

    [Theory]
    [InlineData("negative")]
    [InlineData("mapped")]
    [InlineData("fallbacks")]
    [InlineData("negative-fob-count")]
    [InlineData("mapped-fob-count")]
    [InlineData("blank-offender")]
    public async Task InconsistentPlanEvidenceFailsClosed(string fault)
    {
        using var f = await Fixture.Create();
        var info = new VciPlanInfo();
        if (fault == "negative")
            info.Leaves = -1;
        if (fault == "mapped")
            info.MappedLeaves = 1;
        if (fault == "fallbacks")
            info.FormatFallbacks = 1;
        if (fault == "negative-fob-count")
            info.SafetyFobExportRefusals = -1;
        if (fault == "mapped-fob-count")
        {
            info.Leaves = info.MappedLeaves = 1;
            info.SafetyFobExportRefusals = 1;
        }
        if (fault == "blank-offender")
            info.Unrepresentable = [" "];
        f.Put(info);
        Assert.Equal(
            "protocol_error",
            (await new VciWritePlanner(f.Client).PlanAsync([Item()])).Plan.Error!.Category
        );
    }

    // A scripted peer exercises real bound dispatch without launching Siemens code.
    private sealed class Fixture : IDisposable
    {
        private readonly string directory = Path.Combine(
            Path.GetTempPath(),
            "vci-planner-" + Guid.NewGuid().ToString("N")
        );
        public string Root { get; } =
            Path.Combine(Path.GetTempPath(), "vci-workspace-" + Guid.NewGuid().ToString("N"));
        public OpennessWorkerClient Client { get; }
        public WorkerRequest[] Plans =>
            File.ReadAllLines(Path.Combine(directory, "requests"))
                .Select(l => JsonSerializer.Deserialize<WorkerRequest>(l, WorkerJson.Request)!)
                .Where(r => r.Method == "vci_plan")
                .ToArray();
        private readonly WorkerResponse response;

        private Fixture()
        {
            Directory.CreateDirectory(directory);
            var identity = new WorkerSessionIdentity
            {
                WorkerSessionId = "planner",
                SessionGeneration = 1,
                PortalProcessId = 4242,
                ProjectPath = Path.Combine(directory, "fixture.ap21"),
            };
            var binding = new ProjectSessionBinding(null);
            Assert.True(binding.BindVerified(identity, forceRebind: false, out _));
            Client = new(binding);
            response = new WorkerResponse
            {
                Success = true,
                Payload = "{}",
                SessionIdentity = identity,
                ResolvedProjectPath = identity.ProjectPath,
            };
            File.WriteAllText(
                Path.Combine(directory, "status"),
                JsonSerializer.Serialize(response, WorkerJson.Envelope)
            );
            File.WriteAllText(
                Path.Combine(directory, "hello"),
                JsonSerializer.Serialize(
                    new WorkerResponse
                    {
                        Success = true,
                        ProtocolVersion = WorkerProtocol.Version,
                        Capabilities = WorkerProtocol.RequiredCapabilities.ToList(),
                    },
                    WorkerJson.Envelope
                )
            );
            var transport = ScriptedWorker.CreateTransport(
                "vci-planner",
                directory,
                TimeSpan.FromSeconds(15)
            );
            typeof(OpennessWorkerClient)
                .GetField("_transport", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(Client, transport);
            Put(new());
        }

        public static async Task<Fixture> Create()
        {
            var f = new Fixture();
            Assert.True((await f.Client.GetProjectStatusAsync(null)).Success);
            return f;
        }

        public void Put(VciPlanInfo info) => Raw(WorkerJson.SerializePayload(info));

        public void Raw(string payload)
        {
            response.Payload = payload;
            Save(response);
        }

        public void Fail(string category, string error)
        {
            Save(
                new()
                {
                    Success = false,
                    FailureCategory = category,
                    Error = error,
                    SessionIdentity = response.SessionIdentity,
                    ResolvedProjectPath = response.ResolvedProjectPath,
                }
            );
        }

        private void Save(WorkerResponse value) =>
            File.WriteAllText(
                Path.Combine(directory, "plan"),
                JsonSerializer.Serialize(value, WorkerJson.Envelope)
            );

        public void Dispose()
        {
            Client.Dispose();
            Directory.Delete(directory, true);
        }
    }
}
