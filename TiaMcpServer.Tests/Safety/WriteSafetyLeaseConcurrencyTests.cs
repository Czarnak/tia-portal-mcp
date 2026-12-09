using System.Reflection;
using System.Text;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Safety;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Safety;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class WriteSafetyLeaseConcurrencyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcurrentLifecycleCalls_SecondObservesTheFirstVerifiedStateInsideTheLease(
        bool preview
    )
    {
        var tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tia-safety-lease-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(tempDirectory);
        var mutationLogPath = Path.Combine(tempDirectory, "mutations.log");
        var projectPath = Path.Combine(tempDirectory, "Line.ap21");
        OpennessWorkerClient? client = null;

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(tempDirectory, "project-path"),
                projectPath,
                new UTF8Encoding(false)
            );

            var identity = new WorkerSessionIdentity
            {
                WorkerSessionId = "stateful-test-worker",
                SessionGeneration = 1,
                PortalProcessId = 4242,
                ProjectPath = projectPath,
            };
            var binding = new ProjectSessionBinding(null);
            Assert.True(
                binding.BindVerified(identity, forceRebind: false, out var bindError),
                bindError
            );

            using var audit = new TempAuditDirectory();

            client = new OpennessWorkerClient(
                binding,
                requestTimeout: TimeSpan.FromSeconds(5),
                accessPolicy: new OperationAccessPolicy(McpAccessMode.Full)
            );
            InjectTransport(
                client,
                ScriptedWorker.CreateTransport(
                    "write-safety-lease",
                    tempDirectory,
                    TimeSpan.FromSeconds(5)
                )
            );

            var execution = LifecycleTestCalls.Execution(client, audit);

            // Enqueue two calls behind the shared lease. The whole first call must mutate,
            // verify, and audit before the second call observes its resulting state.
            var blockerEntered = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var releaseBlocker = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var blocker = client.ExecuteWithPinnedBindingAsync(
                binding.CaptureSnapshot(),
                async () =>
                {
                    blockerEntered.TrySetResult(true);
                    await releaseBlocker.Task;
                    return WorkerCallResult.Ok("{}");
                }
            );
            await blockerEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var firstApply = ProjectWriteTools.SaveProject(client, execution);
            var secondCall = ProjectWriteTools.SaveProject(client, execution, dryRun: preview);

            releaseBlocker.TrySetResult(true);
            var blockerResult = await blocker.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(blockerResult.Success);

            var firstResult = await firstApply.WaitAsync(TimeSpan.FromSeconds(10));
            var secondResult = await secondCall.WaitAsync(TimeSpan.FromSeconds(10));
            var first = CanonicalToolDocument.Read(firstResult);
            var second = CanonicalToolDocument.Read(secondResult);
            LifecycleTestCalls.Succeeded(first);
            LifecycleTestCalls.Succeeded(second);
            LifecycleTestCalls.Phase(second, preview ? "preview" : "applied");

            var events = await File.ReadAllLinesAsync(mutationLogPath);
            Assert.Equal(
                preview
                    ? new[] { "save:1", "verify:1", "probe:1" }
                    : new[] { "save:1", "verify:1", "save:2", "verify:2" },
                events
            );
            if (preview)
                Assert.False(
                    second
                        .GetProperty("effects")
                        .GetProperty("sourceStatus")
                        .GetProperty("isModified")
                        .GetBoolean()
                );
            Assert.Equal(2, LifecycleTestCalls.AuditCount(audit));
        }
        finally
        {
            client?.Dispose();
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    private static void InjectTransport(
        OpennessWorkerClient client,
        PersistentWorkerTransport transport
    )
    {
        var field = typeof(OpennessWorkerClient).GetField(
            "_transport",
            BindingFlags.Instance | BindingFlags.NonPublic
        );
        Assert.NotNull(field);
        field!.SetValue(client, transport);
    }
}
