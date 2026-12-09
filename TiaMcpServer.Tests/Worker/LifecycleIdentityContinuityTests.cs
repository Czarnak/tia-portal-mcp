using System.Reflection;
using System.Text;
using System.Text.Json;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Multiuser;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Safety;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class LifecycleIdentityContinuityTests
{
    private const string ProjectA = "C:\\Projects\\A.ap21";
    private const string ProjectB = "C:\\Projects\\B.ap21";

    [Theory]
    [InlineData("open", "worker")]
    [InlineData("open", "portal")]
    [InlineData("create", "worker")]
    [InlineData("create", "portal")]
    [InlineData("save-as", "worker")]
    [InlineData("save-as", "portal")]
    public async Task RebindingLifecycle_DifferentWorkerOrPortalFailsWithoutAdoptingResponse(
        string operation,
        string mismatch
    )
    {
        var responseIdentity = Identity(
            workerSessionId: mismatch == "worker" ? "worker-b" : "worker-a",
            generation: 6,
            portalProcessId: mismatch == "portal" ? 4343 : 4242,
            projectPath: ProjectB
        );

        var outcome = await InvokeLifecycleAsync(
            operation,
            SuccessfulLifecycleResponse(responseIdentity, ProjectB)
        );

        Assert.False(outcome.Result.Success);
        Assert.NotEqual(ProjectBindingSnapshot.UnboundState, outcome.After.State);
        Assert.False(
            string.Equals(ProjectB, outcome.After.ProjectPath, StringComparison.OrdinalIgnoreCase)
        );
        Assert.NotEqual(responseIdentity.WorkerSessionId, outcome.After.WorkerSessionId);
        Assert.NotEqual(responseIdentity.PortalProcessId, outcome.After.PortalProcessId);
    }

    [Fact]
    public async Task OpenSamePath_GenerationChangeIsRejectedWithoutAdoptingNewGeneration()
    {
        var responseIdentity = Identity("worker-a", generation: 6, portalProcessId: 4242, ProjectA);

        var outcome = await InvokeLifecycleAsync(
            "open-same-path",
            SuccessfulLifecycleResponse(responseIdentity, ProjectA)
        );

        Assert.False(outcome.Result.Success);
        Assert.NotEqual(ProjectBindingSnapshot.UnboundState, outcome.After.State);
        Assert.Equal(ProjectA, outcome.After.ProjectPath, ignoreCase: true);
        Assert.NotEqual(6, outcome.After.SessionGeneration);
    }

    [Fact]
    public async Task OpenDifferentPath_WithoutGenerationIncreaseIsRejectedWithoutAdoptingNewPath()
    {
        var responseIdentity = Identity("worker-a", generation: 5, portalProcessId: 4242, ProjectB);

        var outcome = await InvokeLifecycleAsync(
            "open",
            SuccessfulLifecycleResponse(responseIdentity, ProjectB)
        );

        Assert.False(outcome.Result.Success);
        Assert.NotEqual(ProjectBindingSnapshot.UnboundState, outcome.After.State);
        Assert.False(
            string.Equals(ProjectB, outcome.After.ProjectPath, StringComparison.OrdinalIgnoreCase)
        );
    }

    [Theory]
    [InlineData("open", "open_project", @"C:\Projects\Wrong.ap21")]
    [InlineData("create", "create_project", @"C:\Projects\B-other\B.ap21")]
    [InlineData("save-as", "save_project_as", @"C:\Projects\B-other\B.ap21")]
    public async Task RebindingLifecycle_CoherentWrongDestinationFailsBeforeBindingPublication(
        string operation,
        string method,
        string wrongPath
    )
    {
        var outcome = await InvokeLifecycleAsync(
            operation,
            SuccessfulLifecycleResponse(Identity("worker-a", 6, 4242, wrongPath), wrongPath, method)
        );

        Assert.False(outcome.Result.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, outcome.Result.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, outcome.Result.DispatchState);
        Assert.True(outcome.Result.IsPostOperationFailure);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, outcome.After.State);
        Assert.Equal(outcome.Before.ProjectPath, outcome.After.ProjectPath);
    }

    [Theory]
    [InlineData("open", "open_project", ProjectB)]
    [InlineData("create", "create_project", @"C:\Projects\B\B.ap21")]
    [InlineData("save-as", "save_project_as", @"C:\Projects\B\Source.ap21")]
    public async Task RebindingLifecycle_CoherentRequestedDestinationPublishesActualPath(
        string operation,
        string method,
        string actualPath
    )
    {
        var outcome = await InvokeLifecycleAsync(
            operation,
            SuccessfulLifecycleResponse(
                Identity("worker-a", 6, 4242, actualPath),
                actualPath,
                method
            )
        );

        Assert.True(outcome.Result.Success, outcome.Result.Error);
        Assert.True(outcome.After.IsVerified);
        Assert.Equal(actualPath, outcome.After.ProjectPath);
        Assert.Equal(6, outcome.After.SessionGeneration);
    }

    [Theory]
    [InlineData("open_project")]
    [InlineData("create_project")]
    [InlineData("save_project_as")]
    public async Task WrongDestination_IsTypedAppliedFailureWithoutVerificationRead(
        string operation
    )
    {
        using var fixture = new LifecycleProtocolFixture();
        using var audit = new TempAuditDirectory();
        var binding = new ProjectSessionBinding(null);
        if (operation == "save_project_as")
        {
            Assert.True(
                binding.BindVerified(
                    Identity("worker-a", 5, 4242, fixture.SourcePath),
                    forceRebind: false,
                    out var bindError
                ),
                bindError
            );
        }

        var wrongPath = Path.Combine(fixture.Root, "Other", "Wrong.ap21");
        var identity = Identity("worker-a", 6, 4242, wrongPath);
        using var client = new OpennessWorkerClient(
            binding,
            requestTimeout: TimeSpan.FromSeconds(5),
            accessPolicy: new OperationAccessPolicy(McpAccessMode.Full)
        );
        InjectTransport(
            client,
            CreateTransport(
                fixture.Root,
                SuccessfulLifecycleResponse(identity, wrongPath, operation)
            )
        );
        var execution = LifecycleTestCalls.Execution(client, audit);

        var call = operation switch
        {
            "open_project" => await ProjectWriteTools.OpenProject(
                client,
                execution,
                fixture.DestinationPath
            ),
            "create_project" => await ProjectWriteTools.CreateProject(
                client,
                execution,
                fixture.Root,
                "Created"
            ),
            "save_project_as" => await ProjectWriteTools.SaveProjectAs(
                client,
                execution,
                fixture.Root,
                "Copy"
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        var document = CanonicalToolDocument.Read(call);
        Assert.False(call.IsError);
        Assert.False(document.GetProperty("success").GetBoolean());
        LifecycleTestCalls.Phase(document, "applied");
        Assert.Equal(JsonValueKind.Null, document.GetProperty("error").ValueKind);
        Assert.Equal(
            WorkerFailureCategories.ProtocolError,
            document
                .GetProperty("result")
                .GetProperty("failure")
                .GetProperty("category")
                .GetString()
        );
        Assert.Equal(JsonValueKind.Null, document.GetProperty("verification").ValueKind);
        Assert.Equal(
            new[] { operation },
            File.ReadAllLines(Path.Combine(fixture.Root, "methods.log"))
        );
        Assert.False(binding.IsVerified);
        Assert.NotEqual(wrongPath, binding.CaptureSnapshot().ProjectPath);
    }

    [Fact]
    public async Task KnownAlsReuse_DifferentEngineeringOwnerCannotBePublished()
    {
        using var fixture = new LifecycleProtocolFixture();
        var container = Path.Combine(fixture.Root, "Owner.als21");
        var currentOwner = Path.Combine(fixture.Root, "Current.amc21");
        var changedOwner = Path.Combine(fixture.Root, "Changed.amc21");
        var source = LocalIdentity(5, currentOwner);
        var returned = LocalIdentity(6, changedOwner);
        var binding = new ProjectSessionBinding(null);
        Assert.True(binding.BindVerified(source, forceRebind: false, out var bindError), bindError);
        var response = SuccessfulLifecycleResponse(returned, changedOwner, "open_project");
        using var client = new OpennessWorkerClient(
            binding,
            requestTimeout: TimeSpan.FromSeconds(5),
            accessPolicy: new OperationAccessPolicy(McpAccessMode.Full)
        );
        InjectTransport(client, CreateTransport(fixture.Root, response));

        var result = await client.OpenProjectAsync(container, forceRebind: false);

        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.BindingConflict, result.FailureCategory);
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.True(result.IsPostOperationFailure);
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, binding.CaptureSnapshot().State);
        Assert.Equal(currentOwner, binding.CaptureSnapshot().ProjectPath);

        WorkerSessionIdentity LocalIdentity(long generation, string path)
        {
            var identity = Identity("worker-a", generation, 4242, path);
            identity.Context = new ProjectContextInfo
            {
                ContainerKind = ProjectContainerKinds.LocalSession,
                EngineeringProjectPath = path,
                SessionContainerPath = container,
                OpenedByWorker = true,
                SessionMode = MultiuserSessionModes.Unknown,
                Capabilities = ProjectCapabilityCatalog
                    .Describe(ProjectContainerKinds.LocalSession)
                    .ToList(),
            };
            return identity;
        }
    }

    [Theory]
    [InlineData("different-worker")]
    [InlineData("different-portal")]
    [InlineData("generation-not-increased")]
    [InlineData("project-still-present")]
    [InlineData("resolved-path-still-present")]
    public async Task Close_InvalidPostIdentityFailsWithoutClearingBinding(string invalidCase)
    {
        var identity = invalidCase switch
        {
            "different-worker" => Identity("worker-b", 6, 4242, projectPath: null),
            "different-portal" => Identity("worker-a", 6, 4343, projectPath: null),
            "generation-not-increased" => Identity("worker-a", 5, 4242, projectPath: null),
            "project-still-present" => Identity("worker-a", 6, 4242, ProjectA),
            "resolved-path-still-present" => Identity("worker-a", 6, 4242, projectPath: null),
            _ => throw new InvalidOperationException($"Unknown close case '{invalidCase}'."),
        };
        var resolvedPath = invalidCase switch
        {
            "project-still-present" or "resolved-path-still-present" => ProjectA,
            _ => null,
        };

        var outcome = await InvokeLifecycleAsync(
            "close",
            SuccessfulLifecycleResponse(identity, resolvedPath)
        );

        Assert.False(outcome.Result.Success);
        Assert.NotEqual(ProjectBindingSnapshot.UnboundState, outcome.After.State);
        Assert.Equal(ProjectA, outcome.After.ProjectPath, ignoreCase: true);
    }

    [Fact]
    public async Task Close_SameWorkerAndPortalWithIncreasedGenerationAndNoProjectClearsBinding()
    {
        var closedIdentity = Identity(
            "worker-a",
            generation: 6,
            portalProcessId: 4242,
            projectPath: null
        );

        var outcome = await InvokeLifecycleAsync(
            "close",
            SuccessfulLifecycleResponse(closedIdentity, resolvedProjectPath: null)
        );

        Assert.True(outcome.Result.Success, outcome.Result.Error);
        Assert.Equal(ProjectBindingSnapshot.UnboundState, outcome.After.State);
        Assert.Null(outcome.After.ProjectPath);
        Assert.Null(outcome.After.WorkerSessionId);
    }

    private static async Task<LifecycleOutcome> InvokeLifecycleAsync(
        string operation,
        WorkerResponse response
    )
    {
        var tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "tia-lifecycle-identity-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(tempDirectory);
        OpennessWorkerClient? client = null;

        try
        {
            var binding = new ProjectSessionBinding(null);
            Assert.True(
                binding.BindVerified(
                    Identity("worker-a", generation: 5, portalProcessId: 4242, ProjectA),
                    forceRebind: false,
                    out var bindError
                ),
                bindError
            );
            var before = binding.CaptureSnapshot();

            client = new OpennessWorkerClient(
                binding,
                requestTimeout: TimeSpan.FromSeconds(5),
                accessPolicy: new OperationAccessPolicy(McpAccessMode.Full)
            );
            InjectTransport(client, CreateTransport(tempDirectory, response));

            var result = operation switch
            {
                "open" => await client.OpenProjectAsync(ProjectB, forceRebind: true),
                "open-same-path" => await client.OpenProjectAsync(ProjectA, forceRebind: false),
                "create" => await client.CreateProjectAsync(
                    projectDirectory: "C:\\Projects",
                    projectName: "B",
                    author: null,
                    comment: null
                ),
                "save-as" => await client.SaveProjectAsAsync(
                    targetDirectory: "C:\\Projects",
                    targetName: "B",
                    rebind: true
                ),
                "close" => await client.CloseProjectAsync(saveBeforeClose: false),
                _ => throw new InvalidOperationException(
                    $"Unknown lifecycle operation '{operation}'."
                ),
            };

            return new LifecycleOutcome(result, before, binding.CaptureSnapshot());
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

    private static PersistentWorkerTransport CreateTransport(string root, WorkerResponse response)
    {
        var responseJson = JsonSerializer.Serialize(
            response,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }
        );
        File.WriteAllText(Path.Combine(root, "response"), responseJson, new UTF8Encoding(false));
        return ScriptedWorker.CreateTransport("lifecycle-identity", root, TimeSpan.FromSeconds(5));
    }

    private static WorkerResponse SuccessfulLifecycleResponse(
        WorkerSessionIdentity identity,
        string? resolvedProjectPath,
        string? method = null
    ) =>
        new()
        {
            Success = true,
            Payload = method is null
                ? "{}"
                : WorkerJson.SerializePayload(
                    new ProjectLifecycleResultInfo
                    {
                        Operation = method,
                        ProjectPath = resolvedProjectPath,
                        Project = new ProjectStatusInfo
                        {
                            IsOpen = true,
                            Path = resolvedProjectPath,
                            IsModified = false,
                            Context = identity.Context,
                        },
                    }
                ),
            ResolvedProjectPath = resolvedProjectPath,
            SessionIdentity = identity,
        };

    private static WorkerSessionIdentity Identity(
        string workerSessionId,
        long generation,
        int portalProcessId,
        string? projectPath
    ) =>
        new()
        {
            WorkerSessionId = workerSessionId,
            SessionGeneration = generation,
            PortalProcessId = portalProcessId,
            ProjectPath = projectPath,
        };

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

    private sealed record LifecycleOutcome(
        WorkerCallResult Result,
        ProjectBindingSnapshot Before,
        ProjectBindingSnapshot After
    );
}
