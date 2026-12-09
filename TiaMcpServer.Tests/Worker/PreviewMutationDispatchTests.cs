using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class PreviewMutationDispatchTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedMutation_ExpiredOrCancelledWhileWaitingDoesNotSend(bool cancel)
    {
        using var wire = new Fixture("""[{"success":true},{"success":true}]""");
        wire.Write("block", "1");
        using var cancellation = new CancellationTokenSource();
        var sends = 0;
        var stillValid = 1;
        var read = wire.Transport.SendAsync(new() { Method = "list_network_objects" });
        try
        {
            await wire.WaitForAsync("entered");
            var dispatch = new PreviewMutationDispatch(
                () => Volatile.Read(ref stillValid) == 1,
                () => sends++,
                cancellation.Token
            );
            var pending = wire.Transport.SendAsync(new() { Method = "create_project" }, dispatch);
            Assert.False(pending.IsCompleted);
            Volatile.Write(ref stillValid, 0);
            if (cancel)
                await cancellation.CancelAsync();
            wire.Write("release", "1");

            if (cancel)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            else
                await Assert.ThrowsAsync<PreviewDispatchRefusedException>(() => pending);
        }
        finally
        {
            wire.Write("release", "1");
            Assert.True((await read).Success);
        }

        Assert.Equal(0, sends);
        Assert.Equal("list_network_objects", Assert.Single(wire.RequestMethods()));
    }

    [Fact]
    public async Task LifecycleReadsDoNotStartTheMutationAndExpiryStillRefusesTheFirstSave()
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requestLog = new FakeWorkerRequestLog(directory.Path);
        var source = Path.Combine(directory.Path, "guarded-lifecycle-pr7-probes.ap21");
        var destination = Path.Combine(directory.Path, "Destination.ap21");
        using var client = await FakeWorkerClients.CreateBoundAsync(
            source,
            McpAccessMode.ReadWrite
        );
        var initialRequests = requestLog.Methods().Length;
        var stillValid = true;
        var sendChecks = 0;
        var mutationSends = 0;

        var save = await client.RunWithPreviewDispatchCheckAsync(
            () =>
            {
                sendChecks++;
                return stillValid;
            },
            () => mutationSends++,
            default,
            async () =>
            {
                var sourceStatus = await client.ProbeProjectStatusForLifecycleAsync(source);
                var rebindState = await client.ProbeOpenProjectRebindAsync(source, destination);
                var basicStatus = await client.GetBasicProjectStatusAsync(source);

                Assert.True(sourceStatus.Success, sourceStatus.Error);
                Assert.True(rebindState.Success, rebindState.Error);
                Assert.True(basicStatus.Success, basicStatus.Error);
                Assert.Equal(0, sendChecks);
                Assert.Equal(0, mutationSends);

                stillValid = false;
                return await client.SaveProjectAsync();
            }
        );

        Assert.False(save.Success);
        Assert.Equal(WorkerDispatchState.NotSent, save.DispatchState);
        Assert.True(sendChecks > 0);
        Assert.Equal(0, mutationSends);
        Assert.Equal(
            new[]
            {
                "probe_project_status_for_lifecycle",
                "probe_open_project_rebind",
                "get_basic_project_status",
            },
            requestLog.Methods().Skip(initialRequests)
        );
    }

    [Fact]
    public async Task UnboundFirstStartCanSendButIdleWorkerExitRefusesAnOlderReference()
    {
        using var wire = new Fixture(
            """[{"success":false,"failureCategory":"engineering_rejected","error":"Synthetic refusal"}]"""
        );
        using var client = wire.CreateUnboundClient();
        var epoch = client.PreviewRuntimeEpoch;
        var sends = 0;

        var first = await client.RunWithPreviewDispatchCheckAsync(
            () => client.PreviewRuntimeEpoch == epoch,
            () => sends++,
            default,
            () => client.CreateProjectAsync(wire.Path, "Scratch", null, null)
        );
        Assert.Equal(WorkerDispatchState.Sent, first.DispatchState);
        Assert.Equal(epoch, client.PreviewRuntimeEpoch);

        var processField = typeof(PersistentWorkerTransport).GetField(
            "_process",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;
        var process = Assert.IsType<Process>(processField.GetValue(wire.Transport));
        process.Kill();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotEqual(epoch, client.PreviewRuntimeEpoch);
        var stale = await client.RunWithPreviewDispatchCheckAsync(
            () => client.PreviewRuntimeEpoch == epoch,
            () => sends++,
            default,
            () => client.CreateProjectAsync(wire.Path, "Scratch", null, null)
        );

        Assert.Equal(WorkerFailureCategories.BindingConflict, stale.FailureCategory);
        Assert.Equal(WorkerDispatchState.NotSent, stale.DispatchState);
        Assert.Equal(1, sends);
        Assert.Equal("create_project", Assert.Single(wire.RequestMethods()));
    }

    [Fact]
    public async Task PortalLossChangesRuntimeEpochWithoutProjectBinding()
    {
        using var wire = new Fixture(
            """[{"success":false,"failureCategory":"portal_lost","error":"Synthetic Portal loss"}]"""
        );
        using var client = wire.CreateUnboundClient();
        var before = client.BindingSnapshot;
        var epoch = client.PreviewRuntimeEpoch;

        var failed = await client.CreateProjectAsync(wire.Path, "Scratch", null, null);

        Assert.Equal(WorkerFailureCategories.PortalLost, failed.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, failed.DispatchState);
        Assert.True(before.SameBinding(client.BindingSnapshot));
        Assert.NotEqual(epoch, client.PreviewRuntimeEpoch);
    }

    [Fact]
    public async Task PendingReferenceDoesNotApplyItsSendCheckToAConcurrentDirectCall()
    {
        using var wire = new Fixture(
            """[{"success":false,"failureCategory":"engineering_rejected","error":"Synthetic refusal"}]"""
        );
        using var client = wire.CreateUnboundClient();
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reference = client.RunWithPreviewDispatchCheckAsync(
            () => false,
            () => throw new InvalidOperationException("The reference sent unexpectedly."),
            default,
            async () =>
            {
                await resume.Task;
                return await client.CreateProjectAsync(wire.Path, "Reference", null, null);
            }
        );
        try
        {
            var direct = await client.CreateProjectAsync(wire.Path, "Direct", null, null);
            Assert.Equal(WorkerDispatchState.Sent, direct.DispatchState);
        }
        finally
        {
            resume.SetResult();
        }

        var refused = await reference;
        Assert.Equal(WorkerDispatchState.NotSent, refused.DispatchState);
        Assert.Equal("create_project", Assert.Single(wire.RequestMethods()));
    }

    [Fact]
    public async Task BoundPortalIdentitySeenByUnboundHostIsSentWithReferenceLifecycleMutation()
    {
        using var wire = new Fixture(
            """
            [{"success":true,"sessionIdentity":{"workerSessionId":"observed","sessionGeneration":8,"portalProcessId":4242}},
             {"success":false,"failureCategory":"binding_conflict","error":"Synthetic Portal identity change"}]
            """
        );
        using var client = wire.CreateUnboundClient();
        Assert.True(
            (await wire.Transport.SendAsync(new() { Method = "get_project_status" })).Success
        );
        var epoch = client.PreviewRuntimeEpoch;

        var failed = await client.RunWithPreviewDispatchCheckAsync(
            () => client.PreviewRuntimeEpoch == epoch,
            () => { },
            default,
            () => client.CreateProjectAsync(wire.Path, "Scratch", null, null)
        );

        Assert.Equal(WorkerFailureCategories.BindingConflict, failed.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, failed.DispatchState);
        Assert.NotEqual(epoch, client.PreviewRuntimeEpoch);
        using var sent = JsonDocument.Parse(wire.Requests()[1]);
        var expected = sent.RootElement.GetProperty("expectedSessionIdentity");
        Assert.Equal(4242, sent.RootElement.GetProperty("portalProcessId").GetInt32());
        Assert.Equal("observed", expected.GetProperty("workerSessionId").GetString());
        Assert.Equal(8L, expected.GetProperty("sessionGeneration").GetInt64());
        Assert.Equal(4242, expected.GetProperty("portalProcessId").GetInt32());
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempAuditDirectory _directory = new();

        public Fixture(string responses)
        {
            Directory.CreateDirectory(Path);
            Write("responses.json", responses);
            Transport = ScriptedWorker.CreateTransport(
                "network-pagination",
                Path,
                TimeSpan.FromSeconds(15)
            );
        }

        public PersistentWorkerTransport Transport { get; }
        public string Path => _directory.Path;

        public OpennessWorkerClient CreateUnboundClient()
        {
            var client = FakeWorkerClients.Create(McpAccessMode.Full);
            var transportField = typeof(OpennessWorkerClient).GetField(
                "_transport",
                BindingFlags.Instance | BindingFlags.NonPublic
            )!;
            transportField.SetValue(client, Transport);
            return client;
        }

        public void Write(string file, string value) =>
            File.WriteAllText(System.IO.Path.Combine(Path, file), value);

        public async Task WaitForAsync(string file)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!File.Exists(System.IO.Path.Combine(Path, file)))
                await Task.Delay(10, timeout.Token);
        }

        public string[] Requests() =>
            File.ReadAllLines(System.IO.Path.Combine(Path, "requests.jsonl"));

        public string[] RequestMethods() =>
            Requests()
                .Select(line =>
                {
                    using var request = JsonDocument.Parse(line);
                    return request.RootElement.GetProperty("method").GetString()!;
                })
                .ToArray();

        public void Dispose()
        {
            Transport.Dispose();
            _directory.Dispose();
        }
    }
}
