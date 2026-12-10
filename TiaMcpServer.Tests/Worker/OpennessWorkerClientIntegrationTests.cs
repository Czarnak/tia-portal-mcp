using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Safety;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

/// <summary>
/// Drives the real persistent IPC pipeline against TiaMcpServer.FakeWorker. Each test owns
/// its client (and therefore its worker process); clients are disposed so no fake worker
/// outlives its test. The process collection also prevents other test collections from
/// competing with cold FakeWorker startup while these tests deliberately use short timeouts.
/// </summary>
[Collection(RealWorkerProcessCollection.Name)]
public class OpennessWorkerClientIntegrationTests
{
    [Fact]
    public async Task QualifiedConfiguration_FreezesSelectorBeforeAsynchronousIpc()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "echo");
        var selector = new NetworkObjectSelectorInfo
        {
            Kind = "node",
            DeviceName = "Station",
            NodeId = "E1",
            InterfaceName = "X1",
            NodeIndex = 0,
            InterfacePath = new()
            {
                new()
                {
                    Name = "X1",
                    PositionNumber = 32768,
                    TypeIdentifier = "type",
                },
            },
        };
        var pending = client.ConfigureNetworkDeviceAsync(
            selector,
            "10.0.0.1",
            null,
            null,
            null,
            null,
            null,
            null
        );
        selector.InterfacePath[0].PositionNumber = 33024;
        selector.NodeId = "Changed";
        var result = await pending;
        Assert.True(result.Success, result.Error);
        var request = System.Text.Json.JsonSerializer.Deserialize<WorkerRequest>(
            result.Payload,
            WorkerJson.Envelope
        )!;
        Assert.Equal(32768, request.NetworkObjectTarget!.InterfacePath![0].PositionNumber);
        Assert.Equal("E1", request.NetworkObjectTarget.NodeId);
        Assert.Equal("X1", request.NetworkObjectTarget.InterfaceName);
        Assert.Equal(0, request.NetworkObjectTarget.NodeIndex);
    }

    private const string SafeReadTimeout =
        "The TIA Openness worker did not complete the read before the timeout. No project mutation was requested. The worker session was discarded; retrying the read is safe.";

    private const string SafeReadCrash =
        "The TIA Openness worker stopped before returning the read result. No project mutation was requested. The worker will restart on the next worker call; retrying the read is safe.";

    private const string StateAffectingTimeout =
        "The TIA Openness worker timed out before completion was confirmed. The project state may have changed. Inspect current state before retrying.";

    private const string StateAffectingCrash =
        "The TIA Openness worker stopped before completion was confirmed. The project state may have changed. Inspect current state before retrying.";

    private static async Task<WorkerSessionIdentity> BindVerifiedAsync(
        OpennessWorkerClient client,
        ProjectSessionBinding binding
    )
    {
        var observed = await client.GetProjectStatusAsync(null);
        Assert.True(observed.Success, observed.Error);
        Assert.NotNull(observed.SessionIdentity);

        Assert.True(
            binding.BindVerified(observed.SessionIdentity, forceRebind: false, out var error),
            error
        );
        return observed.SessionIdentity;
    }

    private static Task<WorkerCallResult> InvokeRawAsync(
        OpennessWorkerClient client,
        WorkerRequest request
    )
    {
        var invokeWorker = typeof(OpennessWorkerClient).GetMethod(
            "InvokeWorkerAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
        );
        Assert.NotNull(invokeWorker);
        return Assert.IsAssignableFrom<Task<WorkerCallResult>>(
            invokeWorker.Invoke(client, new object[] { request })
        );
    }

    private static async Task AssertWorkerRestartedForNextCallerAsync(OpennessWorkerClient client)
    {
        var recovered = await InvokeRawAsync(
            client,
            new WorkerRequest { Method = "get_project_status", ProjectPath = "ok" }
        );

        Assert.True(recovered.Success, recovered.Error);
        Assert.Equal("{\"seq\":1}", recovered.Payload);
    }

    [Fact]
    public async Task InvokeAfterDispose_IsNotSent_KeepsBinding_AndStartsNoWorker()
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await BindVerifiedAsync(client, binding);
        client.Dispose();
        var sentBefore = requests.Methods().Length;

        var result = await InvokeRawAsync(
            client,
            new WorkerRequest { Method = "get_project_status", ProjectPath = "ok" }
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, result.FailureCategory);
        Assert.Contains("shutting down", result.Error);
        Assert.Equal(ProjectBindingSnapshot.VerifiedState, binding.CaptureSnapshot().State);
        Assert.Equal(sentBefore, requests.Methods().Length);
    }

    [Fact]
    public async Task ReadHardwarePageCandidatesAsync_ForwardsTheDedicatedInternalRequest()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "echo");

        var call = await client.ReadHardwarePageCandidatesAsync(
            deviceName: "PLC_1",
            plcName: "CPU_1",
            includeIoDetails: true,
            includeTagMatches: true,
            pageSize: 17,
            continuation: null,
            requiredHostBinding: null,
            expectedSessionIdentity: null
        );

        Assert.True(call.WorkerResult.Success, call.WorkerResult.Error);
        using var request = System.Text.Json.JsonDocument.Parse(call.WorkerResult.Payload);
        Assert.Equal(
            "read_hardware_page_candidates",
            request.RootElement.GetProperty("method").GetString()
        );
        Assert.Equal("PLC_1", request.RootElement.GetProperty("deviceName").GetString());
        Assert.Equal("CPU_1", request.RootElement.GetProperty("plcName").GetString());
        Assert.True(request.RootElement.GetProperty("includeIoDetails").GetBoolean());
        Assert.True(request.RootElement.GetProperty("includeTagMatches").GetBoolean());
        Assert.Equal(17, request.RootElement.GetProperty("hardwarePageSize").GetInt32());
        Assert.True(call.HostBinding.SameBinding(binding.CaptureSnapshot()));
        Assert.Equal(ProjectBindingSnapshot.VerifiedState, call.HostBinding.State);
    }

    [Fact]
    public async Task ExecuteWithPinnedBindingAsync_RejectsAStaleSnapshotWithoutInvokingTheOperation()
    {
        var binding = new ProjectSessionBinding(null);
        Assert.True(
            binding.BindVerified(
                new WorkerSessionIdentity
                {
                    WorkerSessionId = "worker-a",
                    SessionGeneration = 1,
                    PortalProcessId = 4242,
                    ProjectPath = "C:\\Projects\\A.ap21",
                },
                forceRebind: false,
                out _
            )
        );
        var projectA = binding.CaptureSnapshot();

        Assert.True(
            binding.BindVerified(
                new WorkerSessionIdentity
                {
                    WorkerSessionId = "worker-b",
                    SessionGeneration = 1,
                    PortalProcessId = 4343,
                    ProjectPath = "C:\\Projects\\B.ap21",
                },
                forceRebind: true,
                out _
            )
        );

        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        var invoked = false;

        var execution = await client.ExecuteWithPinnedBindingAsync(
            projectA,
            () =>
            {
                invoked = true;
                return Task.FromResult(WorkerCallResult.Ok("{}"));
            }
        );

        Assert.False(execution.Success);
        Assert.False(invoked);
        Assert.Null(execution.Value);
        Assert.NotNull(execution.Failure);
        Assert.Equal(WorkerFailureCategories.BindingConflict, execution.Failure!.FailureCategory);
        Assert.Contains("changed after preview", execution.Failure.Error);
    }

    [Fact]
    public async Task PinnedBindingLease_BlocksConcurrentRebindAndKeepsNestedReadsOnThePinnedProject()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var openedA = await client.OpenProjectAsync("C:\\stable\\Project.ap21", forceRebind: false);
        Assert.True(openedA.Success, openedA.Error);
        var projectA = binding.CaptureSnapshot();
        Assert.True(projectA.IsVerified);

        var enteredLease = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var runNestedRead = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var releaseLease = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var nestedReadObserved = new TaskCompletionSource<WorkerCallResult>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        var pinnedTask = client.ExecuteWithPinnedBindingAsync(
            projectA,
            async () =>
            {
                enteredLease.TrySetResult(true);
                await runNestedRead.Task;
                var nestedRead = await client.GetProjectStatusAsync(projectPath: null);
                nestedReadObserved.TrySetResult(nestedRead);
                await releaseLease.Task;
                return nestedRead;
            }
        );

        await enteredLease.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var rebindTask = client.OpenProjectAsync("C:\\open\\Line.ap21", forceRebind: true);

        try
        {
            var earlyCompletion = await Task.WhenAny(
                rebindTask,
                Task.Delay(TimeSpan.FromMilliseconds(200))
            );
            Assert.NotSame(rebindTask, earlyCompletion);

            runNestedRead.TrySetResult(true);
            var nestedRead = await nestedReadObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(nestedRead.Success, nestedRead.Error);
            Assert.False(rebindTask.IsCompleted);
            Assert.True(projectA.SameBinding(binding.CaptureSnapshot()));
        }
        finally
        {
            runNestedRead.TrySetResult(true);
            releaseLease.TrySetResult(true);
        }

        var pinned = await pinnedTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(pinned.Success);
        Assert.True(pinned.Value!.Success, pinned.Value.Error);

        var rebound = await rebindTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(rebound.Success, rebound.Error);
        Assert.Equal("C:\\open\\Line.ap21", binding.CaptureSnapshot().ProjectPath);
        Assert.False(projectA.SameBinding(binding.CaptureSnapshot()));
    }

    [Fact]
    public async Task ReadWriteStartupProject_FirstTypedBrowseAutoVerifiesWithStatusThenReads()
    {
        using var uiOpen = new FakeWorkerUiOpenProject("ok");
        // The "ok" FakeWorker scenario reports a monotonically increasing sequence number.
        // browse_project_tree_v3_snapshot must therefore return seq=2: seq=1 was the automatic read-only
        // get_project_status call that promoted the configured startup path to Verified.
        var binding = new ProjectSessionBinding("ok");
        var policy = new OperationAccessPolicy(McpAccessMode.ReadWrite);
        using var client = FakeWorkerClients.Create(policy.Mode, binding: binding);

        var call = await client.BrowseProjectTreeV3SnapshotAsync();
        var result = call.WorkerResult;

        Assert.True(result.Success, result.Error);
        Assert.Equal("{\"seq\":2}", result.Payload);
        Assert.True(binding.IsVerified);
        Assert.Equal(ProjectBindingSnapshot.VerifiedState, binding.CaptureSnapshot().State);
        Assert.Equal(ProjectBindingSnapshot.VerifiedState, call.HostBinding.State);
        Assert.NotNull(call.HostBinding.ToWorkerIdentity());
        Assert.True(call.HostBinding.SameBinding(binding.CaptureSnapshot()));
    }

    [Fact]
    public async Task GuardedOpenProject_DryRunThenSingleApply_RoundTrips()
    {
        using var audit = new TempAuditDirectory();
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        var execution = LifecycleTestCalls.Execution(client, audit);
        using var fixture = new LifecycleProtocolFixture();
        var path = fixture.DestinationPath;

        var preview = await ProjectWriteTools.OpenProject(client, execution, path, dryRun: true);
        LifecycleTestCalls.Phase(CanonicalToolDocument.Read(preview), "preview");
        Assert.False(binding.IsVerified);

        var applied = await ProjectWriteTools.OpenProject(client, execution, path);
        var document = CanonicalToolDocument.Read(applied);
        Assert.Equal("open_project", document.GetProperty("tool").GetString());
        LifecycleTestCalls.Succeeded(document);
        Assert.Equal(path, binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task GuardedOpenProject_WorkerFailureHasTypedFailureAndNoTopLevelRejection()
    {
        using var audit = new TempAuditDirectory();
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);

        Directory.CreateDirectory(audit.Path);
        var path = Path.Combine(audit.Path, "worker-error-with-category.ap21");
        File.WriteAllText(path, "scripted fixture");
        var applied = await ProjectWriteTools.OpenProject(
            client,
            LifecycleTestCalls.Execution(client, audit),
            path
        );
        var document = CanonicalToolDocument.Read(applied);

        Assert.False(applied.IsError);
        Assert.False(document.GetProperty("success").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, document.GetProperty("error").ValueKind);
        Assert.Equal(
            WorkerFailureCategories.ValidationError,
            document
                .GetProperty("result")
                .GetProperty("failure")
                .GetProperty("category")
                .GetString()
        );
        Assert.Equal(
            "invalid value",
            document.GetProperty("result").GetProperty("failure").GetProperty("message").GetString()
        );
        Assert.False(document.TryGetProperty("operationResult", out _));
    }

    [Fact]
    public async Task InvalidatedOpenRecovery_RegroundsRetainedSourceWithCompleteIdentity()
    {
        const string source = @"C:\FakeWorker\lifecycle-rebind-probe.ap21";
        const string destination = @"C:\Lifecycle\B.ap21";
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, source);
        binding.Invalidate("Simulated stale binding");
        var invalidated = binding.CaptureSnapshot();
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, invalidated.State);
        Assert.Equal(source, invalidated.ProjectPath);

        // The recovery API accepts no destination path: only retained A can be reasserted.
        var recovered = await client.RegroundInvalidatedSourceForOpenAsync(forceRebind: true);

        Assert.True(recovered.Success, recovered.Failure?.Error);
        var promoted = Assert.IsType<ProjectBindingSnapshot>(recovered.Value);
        Assert.True(promoted.IsVerified);
        Assert.True(promoted.SameBinding(binding.CaptureSnapshot()));
        Assert.Equal(source, promoted.ProjectPath);
        Assert.True(promoted.Revision >= invalidated.Revision + 2);
        Assert.NotEqual(invalidated.BindingId, promoted.BindingId);
        var identity = Assert.IsType<WorkerSessionIdentity>(promoted.ToWorkerIdentity());
        Assert.False(string.IsNullOrWhiteSpace(identity.WorkerSessionId));
        Assert.True(identity.PortalProcessId > 0);
        Assert.Equal(source, identity.ProjectPath);

        // The subsequent probe can succeed only with the promoted exact A identity; FakeWorker
        // rejects a missing or mismatched ExpectedSessionIdentity before scenario dispatch.
        var probe = await client.ProbeOpenProjectRebindAsync(source, destination);
        Assert.True(probe.Success, probe.Error);
        Assert.True(promoted.SameBinding(binding.CaptureSnapshot()));
    }

    [Theory]
    [InlineData("worker-error-with-category", WorkerFailureCategories.ValidationError)]
    [InlineData("missing-session-identity", WorkerFailureCategories.PostconditionFailed)]
    public async Task InvalidatedOpenRecovery_FailedGroundingPreservesCategoryAndInvalidatedState(
        string source,
        string expectedCategory
    )
    {
        using var uiOpen = new FakeWorkerUiOpenProject(source);
        var binding = new ProjectSessionBinding(source);
        binding.Invalidate("Simulated stale binding");
        var invalidated = binding.CaptureSnapshot();
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var recovered = await client.RegroundInvalidatedSourceForOpenAsync(forceRebind: true);

        Assert.False(recovered.Success);
        Assert.Null(recovered.Value);
        Assert.Equal(expectedCategory, recovered.Failure?.FailureCategory);
        var after = binding.CaptureSnapshot();
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, after.State);
        Assert.Equal(invalidated.ProjectPath, after.ProjectPath);
        Assert.True(after.Revision > invalidated.Revision);
    }

    [Theory]
    [InlineData("pause-status", false)]
    [InlineData("pause-status", true)]
    [InlineData("pause-proof", false)]
    [InlineData("pause-proof", true)]
    public async Task InvalidatedOpenRecovery_ConcurrentSamePathRevisionIsPreserved(
        string pause,
        bool invalidate
    )
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        var source = Path.Combine(audit.Path, "discovery-portal-restarted.ap21");
        using var portals = new FakeWorkerPortals(new FakeWorkerPortals.Entry(42, source));
        using var ui = new FakeWorkerUiOpenProject(source);
        using var log = new FakeWorkerRequestLog(audit.Path);
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, source);
        await client.InspectPortalAsync(new WorkerRequest { Method = "list_tia_portal_processes" });
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        File.WriteAllText(source + ".recovery", pause);
        var recovery = client.RegroundInvalidatedSourceForOpenAsync(true);
        ProjectBindingSnapshot concurrent;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (!File.Exists(source + ".observed"))
                await Task.Delay(10, timeout.Token);
            if (invalidate)
                binding.Invalidate("Concurrent context loss");
            else
                Assert.True(binding.Bind(source, true, out _));
            concurrent = binding.CaptureSnapshot();
        }
        finally
        {
            File.WriteAllText(source + ".release", "continue");
        }

        var result = await recovery;

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, result.Failure!.FailureCategory);
        Assert.True(concurrent.SameBinding(binding.CaptureSnapshot()));
        Assert.DoesNotContain("open_project", log.Methods());
    }

    [Fact]
    public async Task InvalidatedOpenRecovery_NoForceDoesNotGroundOrAdvanceRevision()
    {
        const string source = @"C:\FakeWorker\lifecycle-rebind-probe.ap21";
        var binding = new ProjectSessionBinding(source);
        binding.Invalidate("Simulated stale binding");
        var invalidated = binding.CaptureSnapshot();
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var recovered = await client.RegroundInvalidatedSourceForOpenAsync(forceRebind: false);

        Assert.False(recovered.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, recovered.Failure?.FailureCategory);
        Assert.True(invalidated.SameBinding(binding.CaptureSnapshot()));
    }

    [Fact]
    public async Task InvalidatedOpenRecovery_MissingRetainedSourceDoesNotGroundOrStartWorker()
    {
        var binding = new ProjectSessionBinding(null);
        binding.Invalidate("Simulated stale binding without a source");
        var invalidated = binding.CaptureSnapshot();
        var absentExecutable = Path.Combine(
            Path.GetTempPath(),
            $"tia-absent-{Guid.NewGuid():N}.exe"
        );
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            workerPath: absentExecutable,
            binding: binding
        );

        var recovered = await client.RegroundInvalidatedSourceForOpenAsync(forceRebind: true);

        Assert.False(recovered.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, recovered.Failure?.FailureCategory);
        Assert.True(invalidated.SameBinding(binding.CaptureSnapshot()));
    }

    [Fact]
    public async Task OpenProject_BlankProjectPath_IsValidationErrorNotBindingConflict()
    {
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);

        // CanBind's single out-string covers two distinct reasons ("Project path is required."
        // and an already-bound conflict); a blank path must be categorized as caller input error,
        // not binding_conflict, and OpenProjectAsync must check this before ever calling CanBind.
        var result = await client.OpenProjectAsync("   ", forceRebind: false);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.FailureCategory);
        Assert.Equal("Project path is required.", result.Error);
    }

    [Fact]
    public async Task Success_ReturnsStructuredPayload()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);
        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Equal("{\"seq\":1}", result.Payload);
        Assert.Null(result.Error);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task PersistentWorker_ReusesOneProcessAcrossRequests()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);

        var first = await client.GetProjectStatusAsync(null);
        var second = await client.GetProjectStatusAsync(null);

        Assert.Equal("{\"seq\":1}", first.Payload);
        // seq=2 can only happen if the SAME fake worker process handled both requests.
        Assert.Equal("{\"seq\":2}", second.Payload);
    }

    [Fact]
    public async Task HangingSafeRead_ReturnsWorkerTimeout_AndIsIssuedOnce()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            requestTimeout: TimeSpan.FromSeconds(2)
        );

        var timedOut = await InvokeRawAsync(
            client,
            new WorkerRequest { Method = "get_project_status", ProjectDirectory = "hang" }
        );
        // SendAsync issues exactly one write+read per call (no internal retry loop); the fresh
        // process below restarting at seq=1 is the observable evidence that the timed-out
        // request was never reissued against a still-alive worker.
        var recovered = await client.GetProjectStatusAsync(null);

        Assert.False(timedOut.Success);
        Assert.Equal(WorkerFailureCategories.WorkerTimeout, timedOut.FailureCategory);
        Assert.Equal(SafeReadTimeout, timedOut.Error);
        Assert.True(recovered.Success);
        // A fresh process restarts its request counter — proves the worker was restarted for
        // the NEXT call only, never replayed for the one that timed out.
        Assert.Equal("{\"seq\":1}", recovered.Payload);
    }

    [Theory]
    [InlineData("hang")]
    [InlineData("crash")]
    [InlineData("malformed")]
    [InlineData("null-response")]
    public async Task UncertainSafeRead_IssuesFailedRequestOnce_ThenRestartedWorkerServesTheNextRequests(
        string scenario
    )
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            requestTimeout: TimeSpan.FromSeconds(2)
        );

        var failed = await InvokeRawAsync(
            client,
            new WorkerRequest { Method = "get_project_status", ProjectDirectory = scenario }
        );
        Assert.False(failed.Success);
        Assert.Contains(
            failed.FailureCategory,
            new[] { WorkerFailureCategories.WorkerTimeout, WorkerFailureCategories.WorkerCrashed }
        );
        Assert.Equal(scenario == "hang" ? SafeReadTimeout : SafeReadCrash, failed.Error);

        // The failed write was issued exactly once (no internal retry loop). A fresh worker
        // process serves the next request - seq resets to 1, proving the timed-out/lost request
        // was never replayed on a surviving worker - and the request AFTER that is served by the
        // SAME restarted process (seq=2), proving the restart is for the next caller only, not a
        // new process per request.
        var next = await client.GetProjectStatusAsync(null);
        var afterNext = await client.GetProjectStatusAsync(null);

        Assert.True(next.Success, $"{next.FailureCategory}: {next.Error}");
        Assert.True(afterNext.Success, $"{afterNext.FailureCategory}: {afterNext.Error}");
        Assert.Equal("{\"seq\":1}", next.Payload);
        Assert.Equal("{\"seq\":2}", afterNext.Payload);
    }

    [Theory]
    [InlineData("crash")]
    [InlineData("malformed")]
    [InlineData("null-response")]
    public async Task LostSafeRead_ReturnsWorkerCrashed_AndIsIssuedOnce(string scenario)
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);

        var lost = await InvokeRawAsync(
            client,
            new WorkerRequest { Method = "get_project_status", ProjectDirectory = scenario }
        );
        var recovered = await client.GetProjectStatusAsync(null);

        Assert.False(lost.Success);
        Assert.Equal(WorkerFailureCategories.WorkerCrashed, lost.FailureCategory);
        Assert.Equal(SafeReadCrash, lost.Error);
        Assert.True(recovered.Success);
        // A fresh process restarts its request counter — proves the crashed/lost worker was
        // restarted for the NEXT call only, never replayed for the one that was lost.
        Assert.Equal("{\"seq\":1}", recovered.Payload);
    }

    [Theory]
    [InlineData("list_tag_tables")]
    [InlineData("get_block_content")]
    [InlineData("list_network_objects")]
    [InlineData("hmi_list_hmi_devices")]
    [InlineData("compile_check")]
    [InlineData("save_project")]
    [InlineData("list_tag_tables", true)]
    [InlineData("get_block_content", true)]
    [InlineData("list_network_objects", true)]
    [InlineData("hmi_list_hmi_devices", true)]
    [InlineData("compile_check", true)]
    [InlineData("save_project", true)]
    public async Task PortalLost_InvalidatesBindingImmediately(string method, bool disposed = false)
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var log = new FakeWorkerRequestLog(directory.Path);
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(
            client,
            binding,
            Path.Combine(directory.Path, disposed ? "portal-disposed.ap21" : "portal-lost.ap21")
        );
        var before = binding.CaptureSnapshot();
        Assert.Equal(ProjectBindingSnapshot.VerifiedState, before.State);

        var result = await InvokeRawAsync(
            client,
            new WorkerRequest
            {
                Method = method,
                ProjectPath = before.ProjectPath,
                ExpectedSessionIdentity = before.ToWorkerIdentity(),
            }
        );

        Assert.False(result.Success);
        Assert.Equal("portal_lost", result.FailureCategory);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        Assert.True(binding.CaptureSnapshot().Revision > before.Revision);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.Equal(1, log.Methods().Count(value => value == method));

        var requests = log.Methods();
        var refused = await client.ListTagTablesAsync(plcName: null);
        Assert.False(refused.Success);
        Assert.Equal(WorkerDispatchState.NotSent, refused.DispatchState);
        Assert.Equal(requests, log.Methods());

        var recovery = await client.BindOpenProjectAsync(before.ProjectPath, false);
        Assert.Null(recovery.Failure);
        Assert.Equal(ProjectBindingSnapshot.VerifiedState, binding.CaptureSnapshot().State);
        Assert.True((await client.GetProjectStatusAsync(null)).Success);
    }

    [Fact]
    public async Task ExistingSafeReadTimeout_UsesSafeGuidance_InvalidatesBinding_AndDoesNotRetry()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            requestTimeout: TimeSpan.FromSeconds(2),
            binding: binding
        );
        await BindVerifiedAsync(client, binding);

        var result = await InvokeRawAsync(
            client,
            new WorkerRequest
            {
                Method = "browse_project_tree_v3_snapshot",
                ProjectDirectory = "hang",
                ExpectedSessionIdentity = binding.CaptureSnapshot().ToWorkerIdentity(),
            }
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.WorkerTimeout, result.FailureCategory);
        Assert.Equal(SafeReadTimeout, result.Error);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        await AssertWorkerRestartedForNextCallerAsync(client);
    }

    [Fact]
    public async Task V3SnapshotCrash_UsesSafeGuidance_InvalidatesBinding_AndDoesNotRetry()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await BindVerifiedAsync(client, binding);

        var result = await InvokeRawAsync(
            client,
            new WorkerRequest
            {
                Method = "browse_project_tree_v3_snapshot",
                ProjectDirectory = "crash",
                ExpectedSessionIdentity = binding.CaptureSnapshot().ToWorkerIdentity(),
            }
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.WorkerCrashed, result.FailureCategory);
        Assert.Equal(SafeReadCrash, result.Error);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        await AssertWorkerRestartedForNextCallerAsync(client);
    }

    [Fact]
    public async Task StateAffectingTimeout_UsesUncertainStateGuidance_InvalidatesBinding_AndDoesNotRetry()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            requestTimeout: TimeSpan.FromSeconds(2),
            binding: binding
        );
        await BindVerifiedAsync(client, binding);

        var result = await InvokeRawAsync(
            client,
            new WorkerRequest { Method = "open_project", ProjectPath = "hang" }
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.WorkerTimeout, result.FailureCategory);
        Assert.Equal(StateAffectingTimeout, result.Error);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        await AssertWorkerRestartedForNextCallerAsync(client);
    }

    [Fact]
    public async Task StateAffectingCrash_UsesUncertainStateGuidance_InvalidatesBinding_AndDoesNotRetry()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await BindVerifiedAsync(client, binding);

        var result = await InvokeRawAsync(
            client,
            new WorkerRequest { Method = "open_project", ProjectPath = "crash" }
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.WorkerCrashed, result.FailureCategory);
        Assert.Equal(StateAffectingCrash, result.Error);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        await AssertWorkerRestartedForNextCallerAsync(client);
    }

    [Fact]
    public async Task UnknownMethodAtTimeout_UsesUncertainStateGuidance_InvalidatesBinding_AndDoesNotRetry()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            requestTimeout: TimeSpan.FromSeconds(2),
            binding: binding
        );
        await BindVerifiedAsync(client, binding);

        var request = new WorkerRequest
        {
            Method = "browse_project_tree_v3_snapshot",
            ProjectDirectory = "hang",
            ExpectedSessionIdentity = binding.CaptureSnapshot().ToWorkerIdentity(),
        };
        var pendingResult = InvokeRawAsync(client, request);
        // The persistent transport is already started by BindVerifiedAsync. ExchangeAsync
        // serializes the request synchronously before InvokeRawAsync returns its pending timeout,
        // so the FakeWorker receives the safe read while the catch observes the unknown method.
        request.Method = "unknown_method";
        var result = await pendingResult;

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.WorkerTimeout, result.FailureCategory);
        Assert.Equal(StateAffectingTimeout, result.Error);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        await AssertWorkerRestartedForNextCallerAsync(client);
    }

    [Fact]
    public async Task ResponseWarnings_SurfaceOnTheResult()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok-with-warnings");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);
        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Equal(2, result.Warnings.Count);
        Assert.Contains(result.Warnings, w => w.Contains("Skipping device 'X'"));
    }

    [Fact]
    public async Task UpdateBlockLogic_PostconditionFailure_SurfacesUncertainStateWarningWithoutRetry()
    {
        const string projectPath = "update-block-postcondition-failed";
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, projectPath);

        var result = await client.UpdateBlockLogicAsync(
            blockPath: "PLC/Blocks/Main",
            yamlContent: "<Main />"
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.PostconditionFailed, result.FailureCategory);
        Assert.Contains(
            result.Warnings,
            warning =>
                warning.Contains(
                    "project state may have changed",
                    StringComparison.OrdinalIgnoreCase
                )
        );
        Assert.Contains("attempt 1", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.NotNull(result.BlockImportOutcome);
        Assert.Equal("completed", result.BlockImportOutcome.ImportStage);
        Assert.True(result.BlockImportOutcome.TargetMutationCommitted);
    }

    [Fact]
    public async Task UpdateBlockLogic_DeferredRoundtrip_ForwardsFlagAndAcceptsDeferredOutcome()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "plc-write-roundtrip");
        var current = await client.GetBlockContentAsync("PLC_2/Main", SourceFormatNames.Source);
        Assert.True(current.Success, current.Error);

        var result = await client.UpdateBlockLogicAsync(
            "PLC_2/Main",
            "new source",
            SourceFormatNames.Source,
            ContentHashRules.Compute(SourceFormatNames.Source, current.Payload),
            deferCompilation: true
        );

        Assert.True(result.Success, result.Error);
        Assert.Equal("deferred", result.BlockImportOutcome?.CompileStage);
        Assert.Null(result.BlockImportOutcome?.CompileReport);
        Assert.False(result.BlockImportOutcome?.CompileDetailsOmitted);
        Assert.True(
            BlockImportOutcomeValidator.Validate(
                result.BlockImportOutcome,
                SourceFormatNames.Source,
                compilationDeferred: true
            )
        );
    }

    [Fact]
    public async Task UpdateBlockLogic_DeferralIgnoredByWorker_IsProtocolError()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "block-outcome-success");

        var result = await client.UpdateBlockLogicAsync(
            "PLC/Blocks/Main",
            "source",
            SourceFormatNames.Source,
            deferCompilation: true
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Equal("unknown", result.BlockImportOutcome?.ImportStage);
        Assert.Null(result.BlockImportOutcome?.CompileReport);
        Assert.DoesNotContain("attempt", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("// fixture: shared-compile-errors", 1)]
    public async Task SharedCompilationRoundtrip_ReturnsReportForSelectedPlc(
        string source,
        int errors
    )
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "plc-write-roundtrip");
        var current = await client.GetBlockContentAsync("PLC_2/Main", SourceFormatNames.Source);
        var imported = await client.UpdateBlockLogicAsync(
            "PLC_2/Main",
            source,
            SourceFormatNames.Source,
            ContentHashRules.Compute(SourceFormatNames.Source, current.Payload),
            deferCompilation: true
        );
        Assert.True(imported.Success, imported.Error);

        var result = await client.CompileCheckAsync(null, "PLC_2");

        Assert.True(result.Success, result.Error);
        using var document = System.Text.Json.JsonDocument.Parse(result.Payload);
        Assert.Equal(errors, document.RootElement.GetProperty("totalErrorCount").GetInt32());
        Assert.Equal("plc", document.RootElement.GetProperty("scope").GetString());
        Assert.Equal(
            System.Text.Json.JsonValueKind.Null,
            document.RootElement.GetProperty("blockPath").ValueKind
        );
        var plc = Assert.Single(document.RootElement.GetProperty("plcs").EnumerateArray());
        Assert.Equal("PLC_2", plc.GetProperty("plcName").GetString());
        Assert.Null(StandalonePayloadContract.DecodeCompile(result).Failure);
    }

    [Theory]
    [InlineData(
        "// fixture: shared-compile-worker-failure",
        WorkerFailureCategories.WorkerOperationFailed
    )]
    [InlineData("// fixture: shared-compile-malformed", WorkerFailureCategories.ProtocolError)]
    public async Task SharedCompilationRoundtrip_FailureFixturesKeepTheirCategory(
        string source,
        string category
    )
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "plc-write-roundtrip");
        var current = await client.GetBlockContentAsync("PLC_2/Main", SourceFormatNames.Source);
        var imported = await client.UpdateBlockLogicAsync(
            "PLC_2/Main",
            source,
            SourceFormatNames.Source,
            ContentHashRules.Compute(SourceFormatNames.Source, current.Payload),
            deferCompilation: true
        );
        Assert.True(imported.Success, imported.Error);

        var result = await client.CompileCheckAsync(null, "PLC_2");

        var decoded = StandalonePayloadContract.DecodeCompile(result);
        Assert.Equal(category, decoded.Failure?.Category);
    }

    [Fact]
    public async Task SharedCompilationRoundtrip_RequiresNullBlockPath()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "plc-write-roundtrip");

        var result = await client.CompileCheckAsync("PLC_2/Main", "PLC_2");

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.FailureCategory);
    }

    [Theory]
    [InlineData("block-outcome-success", true, null)]
    [InlineData("block-outcome-postcondition", false, WorkerFailureCategories.PostconditionFailed)]
    [InlineData("block-outcome-partial", true, null)]
    public async Task UpdateBlockLogic_ValidReceivedOutcome_PreservesCategoryWarningsAndEvidence(
        string scenario,
        bool expectedSuccess,
        string? expectedCategory
    )
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, scenario);

        var result = await client.UpdateBlockLogicAsync(
            "PLC/Blocks/Main",
            "submitted private content",
            format: SourceFormatNames.Source
        );

        Assert.Equal(expectedSuccess, result.Success);
        Assert.Equal(expectedCategory, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.NotNull(result.BlockImportOutcome);
        Assert.True(
            BlockImportOutcomeValidator.Validate(
                result.BlockImportOutcome,
                SourceFormatNames.Source
            )
        );
        Assert.True(result.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("completed", result.BlockImportOutcome.ImportStage);
        Assert.Contains(
            "attempt 1",
            result.Success ? result.Payload : result.Error,
            StringComparison.OrdinalIgnoreCase
        );
        if (scenario == "block-outcome-partial")
        {
            Assert.Equal("unavailable", result.BlockImportOutcome.CompileStage);
            Assert.NotNull(result.BlockImportOutcome.CompileReport);
            Assert.True(result.BlockImportOutcome.CompileDetailsOmitted);
        }
    }

    [Fact]
    public async Task UpdateBlockLogic_AttributedOutcome_ReachesTheHostUnchanged()
    {
        // Catches (#268): the host validator or decoder dropping owner, object or owner counts.
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "block-outcome-attributed");

        var result = await client.UpdateBlockLogicAsync(
            "PLC/Blocks/Main",
            "source",
            format: SourceFormatNames.Source
        );

        Assert.True(result.Success, result.Error);
        var outcome = Assert.IsType<BlockImportOutcomeInfo>(result.BlockImportOutcome);
        Assert.Equal("failed", outcome.CompileStage);
        Assert.False(outcome.CompileDetailsOmitted);
        var plc = Assert.Single(outcome.CompileReport!.Plcs);
        Assert.Equal(1, plc.TargetErrorCount);
        Assert.Equal(1, plc.OtherErrorCount);
        Assert.Collection(
            plc.Messages,
            target =>
            {
                Assert.Equal("Expression expected.", target.Description);
                Assert.Equal("Network 1", target.Path);
                Assert.Equal("target", target.Owner);
                Assert.Equal("Group/Main (FC1)", target.Object);
            },
            other =>
            {
                Assert.Equal("Tag #X not defined.", other.Description);
                Assert.Equal("other", other.Owner);
                Assert.Equal("Helper (FC2)", other.Object);
            }
        );
    }

    [Theory]
    [InlineData("block-outcome-preimport-validation", WorkerFailureCategories.ValidationError)]
    [InlineData("block-outcome-preimport-access", WorkerFailureCategories.AccessDenied)]
    [InlineData(
        "block-outcome-preimport-no-project",
        WorkerFailureCategories.WorkerOperationFailed
    )]
    [InlineData(
        "block-outcome-preimport-project-open",
        WorkerFailureCategories.WorkerOperationFailed
    )]
    [InlineData("block-outcome-preimport-identity", WorkerFailureCategories.BindingConflict)]
    public async Task UpdateBlockLogic_ReceivedPreImportRefusal_PreservesCategoryAndNotStartedEvidence(
        string scenario,
        string expectedCategory
    )
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, scenario);

        var result = await client.UpdateBlockLogicAsync(
            "PLC/Blocks/Main",
            "submitted private content",
            format: SourceFormatNames.Source
        );

        Assert.False(result.Success);
        Assert.Equal(expectedCategory, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.NotNull(result.BlockImportOutcome);
        Assert.Equal("not_started", result.BlockImportOutcome.ImportStage);
        Assert.False(result.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("not_created", result.BlockImportOutcome.TemporarySourceState);
    }

    [Theory]
    [InlineData("block-outcome-missing-success")]
    [InlineData("block-outcome-missing-failure")]
    [InlineData("block-outcome-invalid")]
    [InlineData("block-outcome-oversized")]
    public async Task UpdateBlockLogic_MissingOrInvalidReceivedOutcome_FailsClosedWithoutEcho(
        string scenario
    )
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, scenario);

        var result = await client.UpdateBlockLogicAsync(
            "PLC/Blocks/SecretTarget",
            "submitted private content",
            format: SourceFormatNames.Source
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        AssertInvalidOutcomeFailsClosed(result);
    }

    [Theory]
    [InlineData("block-outcome-missing-success")]
    [InlineData("block-outcome-missing-failure")]
    [InlineData("block-outcome-invalid")]
    [InlineData("block-outcome-oversized")]
    public async Task UpdateTypeContent_MissingOrInvalidReceivedOutcome_FailsClosedWithoutEcho(
        string scenario
    )
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, scenario);

        var result = await client.UpdateTypeContentAsync(
            "PLC/Types/SecretTarget",
            "submitted private content",
            format: SourceFormatNames.Source
        );

        AssertInvalidOutcomeFailsClosed(result);
    }

    private static void AssertInvalidOutcomeFailsClosed(WorkerCallResult result)
    {
        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.Equal(
            "The TIA Openness worker returned invalid import outcome evidence.",
            result.Error
        );
        Assert.DoesNotContain("SecretTarget", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("submitted private content", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("untrusted marker", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(result.BlockImportOutcome);
        Assert.Equal("unknown", result.BlockImportOutcome.ImportStage);
        Assert.Null(result.BlockImportOutcome.TargetMutationCommitted);
        Assert.Equal("unknown", result.BlockImportOutcome.TemporarySourceState);
    }

    [Fact]
    public async Task CreateBlock_PostconditionFailure_SurfacesUncertainStateWarningWithoutRetry()
    {
        const string projectPath = "create-block-postcondition-failed";
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, projectPath);

        var result = await client.CreateBlockAsync(
            blockPath: "PLC/Blocks/Created",
            blockType: "FC",
            language: "SCL",
            obEventClass: null
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.PostconditionFailed, result.FailureCategory);
        Assert.Contains(
            result.Warnings,
            warning =>
                warning.Contains(
                    "project state may have changed",
                    StringComparison.OrdinalIgnoreCase
                )
        );
        Assert.Contains("attempt 1", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OrphanStderr_DoesNotBecomeWarnings()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok-with-stderr");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);
        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task PayloadStartingWithErrorPrefix_IsNotMisclassified()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("error-prefix-payload");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);
        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.StartsWith("Error:", result.Payload);
    }

    [Fact]
    public async Task WorkerReportedError_IsStructuredFailure()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("worker-error");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);
        var result = await client.GetProjectStatusAsync(null);

        Assert.False(result.Success);
        Assert.Equal("boom", result.Error);
        // The worker reported no category, so the client defaults to worker_operation_failed.
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, result.FailureCategory);
    }

    [Fact]
    public async Task WorkerReportedTargetNotFoundCategory_PreservesIt()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath(
            "worker-error-with-target-not-found-category"
        );
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);
        var result = await client.GetProjectStatusAsync(null);

        Assert.False(result.Success);
        Assert.Equal("target not found", result.Error);
        Assert.Equal("target_not_found", result.FailureCategory);
    }

    [Fact]
    public async Task FailedFirstWorkerResponse_DoesNotBindTheSession()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);

        var failed = await InvokeRawAsync(
            client,
            new WorkerRequest { Method = "get_project_status", ProjectDirectory = "worker-error" }
        );
        var recovered = await client.GetProjectStatusAsync(null);

        Assert.False(failed.Success);
        Assert.True(recovered.Success);
        Assert.Equal("{\"seq\":2}", recovered.Payload);
    }

    [Theory]
    [InlineData("get_project_status")]
    [InlineData("probe_project_status_for_lifecycle")]
    [InlineData("get_basic_project_status")]
    public async Task UnboundSession_ExplicitStatusPath_IsRejectedBeforeWorkerDispatch(
        string method
    )
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        var before = binding.CaptureSnapshot();
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var result = await (
            method switch
            {
                "get_project_status" => client.GetProjectStatusAsync("ok"),
                "probe_project_status_for_lifecycle" => client.ProbeProjectStatusForLifecycleAsync(
                    "ok"
                ),
                _ => client.GetBasicProjectStatusAsync("ok"),
            }
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
        Assert.Equal(ProjectSessionBinding.BindFirstMessage, result.Error);
        Assert.Empty(requests.Methods());
        Assert.True(before.SameBinding(binding.CaptureSnapshot()));
    }

    [Fact]
    public async Task UnboundSession_ContentRead_FailsClosedWithoutWorkerRequest()
    {
        await AssertUnboundContentCallFailsClosedAsync(
            client => client.ListTagTablesAsync(plcName: null),
            "list_tag_tables"
        );
    }

    [Fact]
    public async Task UnboundSession_EquipmentSearch_FailsClosed()
    {
        await AssertUnboundContentCallFailsClosedAsync(
            client => client.SearchEquipmentCatalogAsync("CPU"),
            "search_equipment_catalog"
        );
    }

    private static async Task AssertUnboundContentCallFailsClosedAsync(
        Func<OpennessWorkerClient, Task<WorkerCallResult>> call,
        string method
    )
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var result = await call(client);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
        Assert.Equal(ProjectSessionBinding.BindFirstMessage, result.Error);
        Assert.DoesNotContain(method, requests.Methods());
        var snapshot = binding.CaptureSnapshot();
        Assert.Equal(ProjectBindingSnapshot.UnboundState, snapshot.State);
        Assert.Null(snapshot.ProjectPath);
    }

    [Fact]
    public async Task ContentMethodUnderUnboundPin_FailsClosed()
    {
        // open/create pin the unbound snapshot; a content call under that lease must not reach the worker.
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var execution = await client.ExecuteWithPinnedBindingAsync(
            binding.CaptureSnapshot(),
            () => client.ListTagTablesAsync(plcName: null)
        );

        Assert.True(execution.Success);
        var result = execution.Value!;
        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
        Assert.DoesNotContain("list_tag_tables", requests.Methods());
    }

    [Fact]
    public async Task ConfiguredStartupProject_FirstReadGroundsAndSucceeds()
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = new FakeWorkerUiOpenProject("ok");
        var binding = new ProjectSessionBinding("ok");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var result = await client.ListTagTablesAsync(plcName: null);

        Assert.True(result.Success, result.Error);
        Assert.Equal(
            new[] { "get_project_status", "list_tag_tables" },
            requests.Methods().Where(method => method != "hello")
        );
        Assert.True(binding.IsVerified);
    }

    [Fact]
    public async Task ConfiguredStartupProject_GroundingFailure_IsReturned()
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = new FakeWorkerUiOpenProject("worker-error");
        var binding = new ProjectSessionBinding("worker-error");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var result = await client.ListTagTablesAsync(plcName: null);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, result.FailureCategory);
        Assert.Equal("boom", result.Error);
        Assert.Equal(
            new[] { "get_project_status" },
            requests.Methods().Where(method => method != "hello")
        );
        Assert.False(binding.IsVerified);
    }

    [Theory]
    [InlineData("worker-error", "delete_tag")]
    [InlineData("worker-error", "delete_block")]
    [InlineData("missing-session-identity", "delete_tag")]
    [InlineData("missing-session-identity", "delete_block")]
    public async Task ConfiguredGroundingRefusal_OriginalCallIsNotSentAndCannotSupersede(
        string scenario,
        string operation
    )
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = new FakeWorkerUiOpenProject(scenario);
        var binding = new ProjectSessionBinding(scenario);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var result = await (
            operation switch
            {
                "delete_tag" => client.DeleteTagAsync("PLC", "Table", "/", "Tag"),
                _ => client.DeleteBlockAsync("PLC/Blocks/Main"),
            }
        );

        Assert.False(result.Success);
        Assert.Equal(
            new[] { "get_project_status" },
            requests.Methods().Where(method => method != "hello")
        );
        Assert.Equal(WorkerDispatchState.NotSent, result.DispatchState);
        Assert.False(result.IsPostOperationFailure);
        Assert.False(TiaMcpServer.Plc.PlcWriteExecutionContract.MayHaveMutated(result));
    }

    [Theory]
    [InlineData("worker-error")]
    [InlineData("missing-session-identity")]
    public async Task ConfiguredGroundingRefusal_NonPlcWriteKeepsTheStatusReadResult(
        string scenario
    )
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = new FakeWorkerUiOpenProject(scenario);
        using var statusClient = FakeWorkerClients.Create(
            McpAccessMode.Full,
            binding: new ProjectSessionBinding(scenario)
        );
        var status = await statusClient.GetProjectStatusAsync(scenario);
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            binding: new ProjectSessionBinding(scenario)
        );

        // Only PLC write methods are rewritten to NotSent; other domains keep their existing contract.
        var result = await client.ListTagTablesAsync(plcName: null);

        Assert.False(result.Success);
        Assert.Equal(status.DispatchState, result.DispatchState);
        Assert.NotEqual(WorkerDispatchState.NotSent, result.DispatchState);
        Assert.Equal(status.IsPostOperationFailure, result.IsPostOperationFailure);
        Assert.Equal(status.FailureCategory, result.FailureCategory);
    }

    [Fact]
    public async Task UnboundSession_DirectStatusSuccess_DoesNotBindSession()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok-with-resolved-path");
        // The direct status read must never bind an unbound session, even when the worker
        // reports a resolved project path.
        var binding = new ProjectSessionBinding(null);
        using var boundClient = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var result = await boundClient.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Null(binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task FailedCall_LeavesTheSessionUnbound()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("worker-error");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var result = await client.GetProjectStatusAsync(null);

        Assert.False(result.Success);
        Assert.Null(binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task SuccessfulCallWithoutAResolvedPath_LeavesTheSessionUnbound()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Null(binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task ConfiguredSession_WorkerRefusesDifferentOpenProject_LeavesBindingUnverified()
    {
        using var uiOpen = new FakeWorkerUiOpenProject(@"C:\actual\Other.ap21");
        var binding = new ProjectSessionBinding(null);
        Assert.True(binding.Bind("C:\\bound\\Session.ap21", forceRebind: false, out _));
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // The worker rejects the configured path against its actual UI-open source before
        // returning any successful identity, so the host has no identity to invalidate.
        var result = await client.GetProjectStatusAsync(null);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, result.FailureCategory);
        Assert.Equal(
            ProjectBindingSnapshot.ConfiguredUnverifiedState,
            binding.CaptureSnapshot().State
        );
        Assert.Equal("C:\\bound\\Session.ap21", binding.CaptureSnapshot().ProjectPath);
        Assert.Contains("C:\\bound\\Session.ap21", result.Error);
        Assert.Contains("C:\\actual\\Other.ap21", result.Error);
    }

    [Fact]
    public async Task ConfiguredSession_SuccessfulMismatchedIdentity_InvalidatesAndRequiresExplicitRecovery()
    {
        const string source = @"C:\bound\Session.ap21";
        const string divergent = @"C:\actual\Other.ap21";
        var binding = new ProjectSessionBinding(source);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        using var transport = new ScriptedStatusTransport(
            client,
            ScriptedStatusTransport.Success(divergent),
            ScriptedStatusTransport.Success(source)
        );

        // Deliberately malformed success bypasses the worker's normal early source guard.
        var result = await client.GetProjectStatusAsync(null);

        Assert.False(result.Success);
        Assert.True(result.IsPostOperationFailure, result.Error + transport.Diagnostics);
        Assert.Equal(WorkerFailureCategories.BindingConflict, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.Equal(divergent, result.SessionIdentity!.ProjectPath);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        Assert.Equal(source, binding.CaptureSnapshot().ProjectPath);

        var blocked = await client.GetProjectStatusAsync(null);
        Assert.False(blocked.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, blocked.FailureCategory);
        Assert.Equal(WorkerDispatchState.NotSent, blocked.DispatchState);
        Assert.Equal(new[] { "hello", "get_project_status" }, transport.Requests);

        Assert.True(binding.Bind(source, forceRebind: true, out var error), error);
        var recovered = await client.GetProjectStatusAsync(null);
        Assert.True(recovered.Success, recovered.Error);
        Assert.True(binding.IsVerified);
        Assert.Equal(source, binding.CaptureSnapshot().ProjectPath);
        Assert.Equal(
            new[] { "hello", "get_project_status", "get_project_status" },
            transport.Requests
        );
    }

    [Fact]
    public async Task AlreadyBoundSession_NoSpuriousWarningWhenTheWorkerReportsTheSameProject()
    {
        using var uiOpen = new FakeWorkerUiOpenProject(@"C:\stable\Project.ap21");
        var binding = new ProjectSessionBinding(null);
        Assert.True(binding.Bind("C:\\stable\\Project.ap21", forceRebind: false, out _));
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // Bound path equals the FakeWorker "C:\\stable\\Project.ap21" scenario key, and that
        // scenario reports the identical resolvedProjectPath back - no divergence.
        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Equal("C:\\stable\\Project.ap21", binding.CaptureSnapshot().ProjectPath);
        Assert.Empty(result.Warnings);
        Assert.True(binding.IsVerified);
    }

    [Fact]
    public async Task AlreadyBoundSession_NoSpuriousWarningWhenTheWorkerReportsAnEquivalentlySpelledPath()
    {
        using var uiOpen = new FakeWorkerUiOpenProject(@"C:\equivalent\Project.ap21");
        var binding = new ProjectSessionBinding(null);
        Assert.True(binding.Bind("C:\\equivalent\\Project.ap21", forceRebind: false, out _));
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // Finding 2 regression: the divergence check used a raw string.Equals, which would treat
        // a forward-vs-back-slash spelling of the identical path as a different project and warn
        // on every call. the binding canonicalizes both sides (matching
        // TryResolveWithSnapshot/Bind's own "same project?" logic) so an equivalent spelling must NOT warn.
        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Equal("C:\\equivalent\\Project.ap21", binding.CaptureSnapshot().ProjectPath);
        Assert.Empty(result.Warnings);
        Assert.True(binding.IsVerified);
    }

    [Fact]
    public async Task RestartedWorkerInvalidatesVerifiedBindingEvenWhenProjectPathIsUnchanged()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        var opened = await client.OpenProjectAsync("C:\\stable\\Project.ap21", forceRebind: false);
        Assert.True(opened.Success, opened.Error);
        var original = binding.CaptureSnapshot();
        Assert.True(original.IsVerified);

        // Killing the worker makes the next request start a fresh worker process. The path is
        // identical, but workerSessionId is process-local and therefore must differ.
        FakeWorkerRestart.KillWorkerProcess(client);
        var afterRestart = await client.GetProjectStatusAsync(null);

        Assert.False(afterRestart.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, afterRestart.FailureCategory);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        Assert.False(binding.TryGetVerified(original.ProjectPath, out _, out _));
    }

    [Fact]
    public async Task SaveProjectAsWithRebind_NoDivergenceWarningWhenTheWorkerReportsTheCopiedProjectPath()
    {
        using var uiOpen = new FakeWorkerUiOpenProject("lifecycle-probe-only");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // Retain the fake process's exact worker identity, matching the verified binding an
        // explicit open would have established. This scenario reports a genuinely
        // different copied path for save_project_as, so the transition must replace the old
        // binding without treating the deliberate attachment change as divergence.
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "lifecycle-probe-only");

        var result = await client.SaveProjectAsAsync(
            targetDirectory: "C:\\Target",
            targetName: "Copy",
            rebind: true
        );

        Assert.True(result.Success, result.Error);
        Assert.Empty(result.Warnings);
        Assert.Equal("C:\\Target\\Copy\\Copy.ap21", binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task NonExecutableWorkerPath_ProducesActionableWin32Message()
    {
        var bogus = Path.Combine(Path.GetTempPath(), $"tia-fake-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(bogus, "not an executable");
        try
        {
            using var client = FakeWorkerClients.Create(McpAccessMode.Full, workerPath: bogus);
            var result = await client.GetProjectStatusAsync(null);

            Assert.False(result.Success);
            Assert.Contains(".NET Framework 4.8", result.Error);
            Assert.Contains("openness-worker", result.Error);
            Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, result.FailureCategory);
        }
        finally
        {
            File.Delete(bogus);
        }
    }

    // --- Task 2: direct status vs. internal lifecycle probe routing -----------------------

    private static string? ExtractEchoedMethod(string payload)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(payload);
        return doc.RootElement.TryGetProperty("method", out var method) ? method.GetString() : null;
    }

    [Fact]
    public async Task GetProjectStatusAsync_SendsGetProjectStatusOperationOnly()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("echo");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);

        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Equal("get_project_status", ExtractEchoedMethod(result.Payload));
    }

    [Fact]
    public async Task ProbeProjectStatusForLifecycleAsync_SendsProbeOperationOnly()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "echo");

        var result = await client.ProbeProjectStatusForLifecycleAsync("echo");

        Assert.True(result.Success);
        Assert.Equal("probe_project_status_for_lifecycle", ExtractEchoedMethod(result.Payload));
    }

    [Fact]
    public async Task DirectGetProjectStatus_UsesGetProjectStatusOperationOnly()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "direct-status-only");

        // "direct-status-only" fails the call unless the worker request's method is exactly
        // get_project_status - proving the user-facing tool never routes through the internal
        // lifecycle probe.
        var result = await ProjectReadTools.GetProjectStatus(client);
        using var doc = System.Text.Json.JsonDocument.Parse(
            ((System.Text.Json.JsonElement)result.StructuredContent!).GetRawText()
        );

        LifecycleTestCalls.Succeeded(doc.RootElement);
    }

    [Fact]
    public async Task NoProjectOpen_DirectStatusReturnsIsOpenFalse()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("status-no-project");
        using var client = FakeWorkerClients.Create(McpAccessMode.Full);

        var result = await ProjectReadTools.GetProjectStatus(client);
        using var doc = System.Text.Json.JsonDocument.Parse(
            ((System.Text.Json.JsonElement)result.StructuredContent!).GetRawText()
        );

        LifecycleTestCalls.Succeeded(doc.RootElement);
        Assert.False(
            doc.RootElement.GetProperty("result")
                .GetProperty("value")
                .GetProperty("isOpen")
                .GetBoolean()
        );
    }

    [Fact]
    public async Task SaveProject_PreviewProbesButFullApplyOnlyMutatesAndVerifies()
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var uiOpen = new FakeWorkerUiOpenProject("lifecycle-probe-only");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        const string projectPath = "lifecycle-probe-only";
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, projectPath);
        var execution = LifecycleTestCalls.Execution(client, audit);
        var afterBind = log.Methods().Length;

        var preview = await ProjectWriteTools.SaveProject(client, execution, dryRun: true);
        LifecycleTestCalls.Phase(CanonicalToolDocument.Read(preview), "preview");
        Assert.Equal(new[] { "probe_project_status_for_lifecycle" }, log.Methods().Skip(afterBind));

        var applied = await ProjectWriteTools.SaveProject(client, execution);
        LifecycleTestCalls.Succeeded(CanonicalToolDocument.Read(applied));
        Assert.Equal(
            new[] { "save_project", "get_basic_project_status" },
            log.Methods().Skip(afterBind + 1)
        );
        Assert.Equal(2, LifecycleTestCalls.AuditCount(audit));
    }

    [Fact]
    public async Task PostWriteVerification_UsesTypedBasicStatusWithoutExtendedMetadata()
    {
        using var audit = new TempAuditDirectory();
        using var uiOpen = new FakeWorkerUiOpenProject("lifecycle-probe-only");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        const string projectPath = "lifecycle-probe-only";
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, projectPath);
        var execution = LifecycleTestCalls.Execution(client, audit);

        var applied = await ProjectWriteTools.SaveProject(client, execution);
        var document = CanonicalToolDocument.Read(applied);
        LifecycleTestCalls.Succeeded(document);

        // This fixture rejects the extended metadata read, so successful basic verification
        // also proves that no write finalizer enumerated metadata or reopened the source.
        var verification = document.GetProperty("verification");
        Assert.Equal("succeeded", verification.GetProperty("status").GetString());
        var status = verification.GetProperty("value");
        Assert.Equal(System.Text.Json.JsonValueKind.Object, status.ValueKind);
        Assert.True(status.GetProperty("isOpen").GetBoolean());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, status.GetProperty("metadata").ValueKind);
    }

    [Fact]
    public async Task SaveProjectAs_PreviewProbesButFullApplyOnlyMutatesAndVerifies()
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var uiOpen = new FakeWorkerUiOpenProject("lifecycle-probe-only");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        const string projectPath = "lifecycle-probe-only";
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, projectPath);
        var execution = LifecycleTestCalls.Execution(client, audit);
        var afterBind = log.Methods().Length;

        var preview = await ProjectWriteTools.SaveProjectAs(
            client,
            execution,
            targetDirectory: audit.Path,
            targetName: "Copy",
            dryRun: true
        );
        LifecycleTestCalls.Phase(CanonicalToolDocument.Read(preview), "preview");
        Assert.Equal(new[] { "probe_project_status_for_lifecycle" }, log.Methods().Skip(afterBind));

        var applied = await ProjectWriteTools.SaveProjectAs(
            client,
            execution,
            targetDirectory: audit.Path,
            targetName: "Copy"
        );
        LifecycleTestCalls.Succeeded(CanonicalToolDocument.Read(applied));
        Assert.Equal(
            new[] { "save_project_as", "get_basic_project_status" },
            log.Methods().Skip(afterBind + 1)
        );
        Assert.Equal(2, LifecycleTestCalls.AuditCount(audit));
    }

    // --- Task 4: save_project_as rebind guarantees ------------------------------------------

    [Fact]
    public async Task SaveProjectAsAsync_RebindFalse_IsValidationErrorAndNeverInvokesWorker()
    {
        var binding = new ProjectSessionBinding(null);
        Assert.True(binding.Bind("C:\\bound\\Session.ap21", forceRebind: false, out _));

        // A worker path that cannot launch: had the guard let the call reach the transport, the
        // result would be a worker launch failure (worker_operation_failed), not validation_error.
        // So validation_error is positive proof the worker was never invoked.
        var unlaunchableWorker = Path.Combine(
            Path.GetTempPath(),
            $"tia-nonexistent-{Guid.NewGuid():N}.exe"
        );
        using var client = new OpennessWorkerClient(
            binding,
            logger: null,
            workerExecutablePath: unlaunchableWorker
        );

        var result = await client.SaveProjectAsAsync(
            targetDirectory: "C:\\Target",
            targetName: "Copy",
            rebind: false
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.FailureCategory);
        // The existing binding is untouched.
        Assert.Equal("C:\\bound\\Session.ap21", binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task SaveProjectAs_RebindTrue_RejectsReportedPathOutsideRequestedCopy()
    {
        using var uiOpen = new FakeWorkerUiOpenProject("ok-with-resolved-path");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "ok-with-resolved-path");

        // The fake reports C:\resolved\Ground.ap21 outside the requested C:\Target\Copy.
        var result = await client.SaveProjectAsAsync(
            targetDirectory: "C:\\Target",
            targetName: "Copy",
            rebind: true
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
    }

    [Fact]
    public async Task SaveProjectAs_Failure_PreservesOriginalBinding()
    {
        var binding = new ProjectSessionBinding(null);
        Assert.True(binding.Bind("C:\\bound\\FailingSave.ap21", forceRebind: false, out _));
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "C:\\bound\\FailingSave.ap21");

        // The bound path's FakeWorker scenario fails the save_project_as call. A failed rebinding
        // save-as must leave the pre-existing binding exactly as it was - no partial rebind.
        var result = await client.SaveProjectAsAsync(
            targetDirectory: "C:\\Target",
            targetName: "Copy",
            rebind: true
        );

        Assert.False(result.Success);
        Assert.Equal("C:\\bound\\FailingSave.ap21", binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task SaveProjectAs_MissingCopiedPath_IsPostconditionFailedWithUncertainStateWarning()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "save-as-uncertain-state");
        var before = binding.CaptureSnapshot();

        // The worker reports it could not confirm the copied project path: a postcondition_failed
        // failure carrying the uncertain-state warning. The client must surface it unchanged and
        // retain the verified source binding rather than adopting an unconfirmed copied path.
        var result = await client.SaveProjectAsAsync(
            targetDirectory: "C:\\Target",
            targetName: "Copy",
            rebind: true
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.PostconditionFailed, result.FailureCategory);
        Assert.Contains(
            result.Warnings,
            w => w.Contains("Project state may have changed", StringComparison.Ordinal)
        );
        Assert.True(before.SameBinding(binding.CaptureSnapshot()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ArchiveProject_FullApplyProbesOnlyForNoSaveAdmission(bool saveBeforeArchive)
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var uiOpen = new FakeWorkerUiOpenProject("lifecycle-probe-only");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        const string projectPath = "lifecycle-probe-only";
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, projectPath);
        var execution = LifecycleTestCalls.Execution(client, audit);
        var afterBind = log.Methods().Length;

        var archiveDirectory = Directory.CreateTempSubdirectory("tia-archive-test-").FullName;
        try
        {
            var preview = await ProjectWriteTools.ArchiveProject(
                client,
                execution,
                archiveDirectory,
                "Backup",
                saveBeforeArchive: saveBeforeArchive,
                dryRun: true
            );
            LifecycleTestCalls.Phase(CanonicalToolDocument.Read(preview), "preview");
            Assert.Equal(
                new[] { "probe_project_status_for_lifecycle" },
                log.Methods().Skip(afterBind)
            );

            var applied = await ProjectWriteTools.ArchiveProject(
                client,
                execution,
                archiveDirectory,
                "Backup",
                saveBeforeArchive: saveBeforeArchive
            );
            LifecycleTestCalls.Succeeded(CanonicalToolDocument.Read(applied));
            Assert.Equal(
                saveBeforeArchive
                    ? new[] { "archive_project", "get_basic_project_status" }
                    : new[]
                    {
                        "probe_project_status_for_lifecycle",
                        "archive_project",
                        "get_basic_project_status",
                    },
                log.Methods().Skip(afterBind + 1)
            );
        }
        finally
        {
            if (Directory.Exists(archiveDirectory))
                Directory.Delete(archiveDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ArchiveProject_MissingDirectoryInsideProjectFolder_RejectsBeforeDispatch()
    {
        using var audit = new TempAuditDirectory();
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        const string projectPath = @"C:\Projects\SimpleProject\SimpleProject.ap21";
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, projectPath);
        var archiveDirectory = $@"C:\Projects\SimpleProject\Missing-{Guid.NewGuid():N}";
        Assert.False(Directory.Exists(archiveDirectory));

        var result = await ProjectWriteTools.ArchiveProject(
            client,
            LifecycleTestCalls.Execution(client, audit),
            archiveDirectory,
            "Backup",
            mode: "Compressed",
            dryRun: true
        );

        LifecycleTestCalls.Rejected(result, WorkerFailureCategories.ValidationError);
        var document = CanonicalToolDocument.Read(result);
        Assert.Contains(
            "archive directory must already exist",
            document.GetProperty("error").GetProperty("message").GetString()
        );
        Assert.Equal(1, LifecycleTestCalls.AuditCount(audit));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CloseProject_FullApplyProbesOnlyForNoSaveAdmission(bool saveBeforeClose)
    {
        using var audit = new TempAuditDirectory();
        Directory.CreateDirectory(audit.Path);
        using var log = new FakeWorkerRequestLog(audit.Path);
        using var uiOpen = new FakeWorkerUiOpenProject("lifecycle-probe-only");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        const string projectPath = "lifecycle-probe-only";
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, projectPath);
        var execution = LifecycleTestCalls.Execution(client, audit);
        var afterBind = log.Methods().Length;

        var preview = await ProjectWriteTools.CloseProject(
            client,
            execution,
            saveBeforeClose: saveBeforeClose,
            dryRun: true
        );
        LifecycleTestCalls.Phase(CanonicalToolDocument.Read(preview), "preview");
        Assert.Equal(new[] { "probe_project_status_for_lifecycle" }, log.Methods().Skip(afterBind));

        var applied = await ProjectWriteTools.CloseProject(
            client,
            execution,
            saveBeforeClose: saveBeforeClose
        );
        var document = CanonicalToolDocument.Read(applied);
        LifecycleTestCalls.Succeeded(document);
        Assert.False(
            document
                .GetProperty("verification")
                .GetProperty("value")
                .GetProperty("isOpen")
                .GetBoolean()
        );
        Assert.Equal(
            saveBeforeClose
                ? new[] { "close_project", "get_basic_project_status" }
                : new[]
                {
                    "probe_project_status_for_lifecycle",
                    "close_project",
                    "get_basic_project_status",
                },
            log.Methods().Skip(afterBind + 1)
        );
        Assert.Null(binding.CaptureSnapshot().ProjectPath);
    }

    // --- Task 3: explicit, worker-grounded binding transitions -----------------------------

    [Fact]
    public async Task FailedLifecycleCall_DoesNotChangeExistingBinding()
    {
        var binding = new ProjectSessionBinding(null);
        Assert.True(binding.Bind("C:\\bound\\Session.ap21", forceRebind: false, out _));
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // A lifecycle call (open, forceRebind so it clears the CanBind gate) that fails at the
        // worker must leave the existing binding exactly as it was - no partial rebind.
        var result = await client.OpenProjectAsync("worker-error", forceRebind: true);

        Assert.False(result.Success);
        Assert.Equal("C:\\bound\\Session.ap21", binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task DirectStatusSuccess_DoesNotBindUnboundSession()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok-with-resolved-path");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // Direct status is BindingTransition.None: even a success carrying a resolvedProjectPath
        // must not bind an unbound session.
        var result = await client.GetProjectStatusAsync(null);

        Assert.True(result.Success);
        Assert.Null(binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task OpenSuccessEnvelope_RejectsReportedPathOtherThanRequestedProject()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // The fake reports C:\worker\Ground.ap21 for a different request.
        var result = await client.OpenProjectAsync("open-resolved-differs", forceRebind: false);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.False(binding.IsVerified);
    }

    [Fact]
    public async Task CreateSuccessEnvelope_RejectsReportedPathOutsideRequestedProjectDirectory()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // The fake reports C:\worker\Created.ap21 outside the requested directory.
        var result = await client.CreateProjectAsync(
            projectDirectory: "create-resolved-differs",
            projectName: "Line",
            author: null,
            comment: null
        );

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, result.FailureCategory);
        Assert.False(binding.IsVerified);
    }

    [Fact]
    public async Task RequiredResolvedPathMissing_ReturnsPostconditionFailed()
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // The fake succeeds but omits sessionIdentity. Open requires a complete worker/Portal/
        // project identity to bind, so this is a broken postcondition - never a silent fallback to
        // the caller's path or resolvedProjectPath - and the session stays unbound.
        var result = await client.OpenProjectAsync("missing-session-identity", forceRebind: false);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.PostconditionFailed, result.FailureCategory);
        Assert.Null(binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task CloseSuccess_ClearsBinding()
    {
        using var uiOpen = new FakeWorkerUiOpenProject(@"C:\stable\Project.ap21");
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);

        // Close is BindingTransition.Clear: a successful close leaves the session with nothing
        // bound. First retain the exact identity reported by this persistent fake worker so the
        // close request exercises a real Verified precondition rather than an unverified path.
        var observed = await client.GetProjectStatusAsync(null);
        Assert.True(observed.Success, observed.Error);
        Assert.True(binding.BindVerified(observed.SessionIdentity, forceRebind: false, out _));

        var result = await client.CloseProjectAsync(saveBeforeClose: false);

        Assert.True(result.Success, result.Error);
        var closed = binding.CaptureSnapshot();
        Assert.Null(closed.ProjectPath);
        Assert.Equal(ProjectBindingSnapshot.UnboundState, closed.State);

        var verification = await client.GetBasicProjectStatusAsync(null);

        Assert.True(verification.Success, verification.Error);
        using var document = System.Text.Json.JsonDocument.Parse(verification.Payload);
        Assert.False(
            document.RootElement.GetProperty("project").GetProperty("isOpen").GetBoolean()
        );
        Assert.True(closed.SameBinding(binding.CaptureSnapshot()));
    }
}
