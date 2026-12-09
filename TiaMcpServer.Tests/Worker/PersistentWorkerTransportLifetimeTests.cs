using System.Reflection;
using System.Text.Json;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Cursors;
using TiaMcpServer.Network;
using TiaMcpServer.Plc;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class PersistentWorkerTransportLifetimeTests
{
    [Theory]
    [InlineData(""" "NetworkWriteExecution":null """)]
    [InlineData(""" "networkWriteExecution":null,"networkWriteExecution":null """)]
    [InlineData(""" "networkWriteExecution":null,"NetworkWriteExecution":null """)]
    [InlineData(""" "networkWriteExecution":[] """)]
    [InlineData(""" "networkWriteExecution":{"mutationState":"possible"} """)]
    [InlineData(""" "networkWriteExecution":{"target":null,"mutationState":"PRIVATE_MARKER"} """)]
    [InlineData(""" "networkWriteExecution":{"Target":null,"mutationState":"none"} """)]
    [InlineData(
        """ "networkWriteExecution":{"target":null,"mutationState":"none","mutationState":"possible"} """
    )]
    [InlineData(
        """ "networkWriteExecution":{"target":null,"mutationState":"possible","PRIVATE_MARKER":true} """
    )]
    [InlineData(
        """ "networkWriteExecution":{"target":{"kind":"subnet","subnetId":"S1"},"mutationState":"possible"} """
    )]
    [InlineData(
        """ "networkWriteExecution":{"target":{"kind":"subnet","subnetId":"S1","nodeId":"PRIVATE_MARKER","deviceName":null,"interfacePath":null},"mutationState":"possible"} """
    )]
    [InlineData(
        """ "networkWriteExecution":{"target":{"kind":"node","nodeId":"n1","deviceName":"device","subnetId":null,"interfacePath":[null]},"mutationState":"possible"} """
    )]
    [InlineData(
        """ "networkWriteExecution":{"target":{"kind":"node","nodeId":"n1","deviceName":"device","subnetId":null,"interfacePath":[{"name":"PN","PositionNumber":1}]},"mutationState":"possible"} """
    )]
    public async Task MalformedNetworkExecution_FailsClosedWithoutReplayOrWorkerRestart(
        string member
    )
    {
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"worker_operation_failed\",\"error\":\"PRIVATE_MARKER\",\"warnings\":[\"PRIVATE_MARKER\"],"
                + member
                + "}"
        );
        var response = await wire.Transport.SendAsync(
            new() { Method = "configure_network_device" }
        );
        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.ProtocolError, response.FailureCategory);
        Assert.Null(response.NetworkWriteExecution);
        Assert.Null(response.ConfigureNetworkDeviceOutcome);
        Assert.Null(response.Payload);
        Assert.Null(response.Warnings);
        Assert.DoesNotContain("PRIVATE_MARKER", response.Error);

        var next = await wire.Transport.SendAsync(new() { Method = "get_project_status" });
        Assert.True(next.Success, next.Error);
        Assert.Equal("2", next.Payload);
        Assert.Equal(
            new[] { "configure_network_device", "get_project_status" },
            File.ReadAllLines(wire.RequestLog)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"networkWriteExecution\":null")]
    public async Task NetworkFailure_AbsentOrNullExecution_RemainsUnknown(string member)
    {
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"worker_operation_failed\",\"error\":\"Synthetic failure\""
                + member
                + "}"
        );
        var response = await wire.Transport.SendAsync(
            new() { Method = "configure_network_device" }
        );
        Assert.False(response.Success);
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, response.FailureCategory);
        Assert.Null(response.NetworkWriteExecution);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NetworkFatalOrBindingFailure_PreservesPossibleEvidenceAndInvalidatesWithoutReplay(
        bool portalLost
    )
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "ok");
        var before = binding.CaptureSnapshot();
        var read = new NetworkOperationRequest { Operation = "read_hardware_config" };
        var cursor = new HardwarePageCursorState(
            1,
            before.ProjectPath!,
            before.ToWorkerIdentity()!,
            ProjectBindingCursorState.FromSnapshot(before),
            HardwarePageEvidence.CreateQueryHash(null, null, null, null),
            OrderingVersion: 1,
            SnapshotHash: new string('0', 64),
            Offset: 1
        );
        Assert.Null(HardwarePageCursorValidator.Validate(cursor, read, before));
        var raw = JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = !portalLost,
                FailureCategory = portalLost ? WorkerFailureCategories.PortalLost : null,
                Error = portalLost ? "Synthetic Portal loss after setting Address." : null,
                ConfigureNetworkDeviceOutcome = new()
                {
                    DeviceName = "Station",
                    AppliedSettings = { ["Address"] = "10.0.0.1" },
                },
                NetworkWriteExecution = new()
                {
                    MutationState = NetworkWriteExecutionInfo.Possible,
                    Target = new()
                    {
                        Kind = NetworkWriteExecutionTargetInfo.Node,
                        DeviceName = "Station",
                        NodeId = "raw-7",
                        InterfacePath = new()
                        {
                            new() { Name = "PN", PositionNumber = 1 },
                        },
                    },
                },
            },
            WorkerJson.Envelope
        );
        using var wire = new ConfigureWireFixture(raw);
        var field = typeof(OpennessWorkerClient).GetField(
            "_transport",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;
        ((PersistentWorkerTransport?)field.GetValue(client))?.Dispose();
        field.SetValue(client, wire.Transport);

        var result = await client.ConfigureNetworkDeviceAsync(
            new()
            {
                Kind = NetworkObjectKinds.Node,
                DeviceName = "Station",
                NodeId = "raw-7",
            },
            "10.0.0.1",
            null,
            null,
            null,
            null,
            null,
            null
        );
        result = NetworkWriteExecutionContract.Normalize(
            new()
            {
                Operation = "configure_network_device",
                Target = new() { DeviceName = "Station", NodeId = "raw-7" },
            },
            result
        );

        Assert.False(result.Success);
        Assert.Equal(
            portalLost
                ? WorkerFailureCategories.PortalLost
                : WorkerFailureCategories.PostconditionFailed,
            result.FailureCategory
        );
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.True(NetworkWriteExecutionContract.MayHaveMutated(result));
        Assert.Equal(
            NetworkWriteExecutionInfo.Possible,
            result.NetworkWriteExecution!.MutationState
        );
        Assert.Equal("raw-7", result.NetworkWriteExecution.Target!.NodeId);
        Assert.Equal("10.0.0.1", result.ConfigureNetworkDeviceOutcome!.AppliedSettings["Address"]);
        var after = binding.CaptureSnapshot();
        Assert.Equal(ProjectBindingSnapshot.InvalidatedState, after.State);
        Assert.True(after.Revision > before.Revision);
        Assert.Equal(
            WorkerFailureCategories.CursorBindingMismatch,
            HardwarePageCursorValidator.Validate(cursor, read, after)
        );
        Assert.Equal(new[] { "configure_network_device" }, File.ReadAllLines(wire.RequestLog));
    }

    [Theory]
    [InlineData("Block")]
    [InlineData("BlockGroup")]
    [InlineData("Type")]
    [InlineData("TagTable")]
    public async Task PlcTargetNameApplicability_IsValidatedOnRawEnvelope(string kind)
    {
        var raw = JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = false,
                FailureCategory = WorkerFailureCategories.WorkerOperationFailed,
                Error = "PRIVATE_MARKER",
                PlcWriteExecution = new()
                {
                    MutationState = PlcWriteMutationStates.None,
                    Target = new()
                    {
                        Kind = kind,
                        DeviceName = "Device",
                        PlcName = "PLC",
                        FolderPath = kind == "TagTable" ? "/" : null,
                        TableName = kind == "TagTable" ? "Table" : null,
                        Name = kind == "TagTable" ? "PRIVATE_MARKER" : null,
                        BlockPath = kind is "Block" or "BlockGroup" ? "PLC/Blocks/Main" : null,
                        TypePath = kind == "Type" ? "PLC/Types/Main" : null,
                    },
                },
            },
            WorkerJson.Envelope
        );
        using var wire = new ConfigureWireFixture(raw);
        var response = await wire.Transport.SendAsync(new() { Method = "delete_block" });
        Assert.Equal(WorkerFailureCategories.ProtocolError, response.FailureCategory);
        Assert.Null(response.PlcWriteExecution);
        Assert.DoesNotContain("PRIVATE_MARKER", response.Error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PlcPortalLoss_ValidEvidenceInvalidatesBinding_MalformedEvidenceUsesExistingProtocolPolicy(
        bool malformed
    )
    {
        var binding = new ProjectSessionBinding(null);
        using var client = FakeWorkerClients.Create(McpAccessMode.Full, binding: binding);
        await FakeWorkerBinding.BindVerifiedAsync(client, binding, "ok");
        var raw = JsonSerializer.Serialize(
            new WorkerResponse
            {
                Success = false,
                FailureCategory = WorkerFailureCategories.PortalLost,
                Error = "lost",
                PlcWriteExecution = new()
                {
                    MutationState = malformed ? "PRIVATE_MARKER" : PlcWriteMutationStates.Possible,
                    Target = new()
                    {
                        Kind = "Tag",
                        DeviceName = "Device",
                        PlcName = "PLC",
                        FolderPath = "/",
                        TableName = "Table",
                        Name = "Tag",
                    },
                },
            },
            WorkerJson.Envelope
        );
        using var wire = new ConfigureWireFixture(raw);
        // Substitute a real scripted transport after grounding, so both IPC projection and
        // existing post-response binding policy are exercised without a native Portal.
        var field = typeof(OpennessWorkerClient).GetField(
            "_transport",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;
        ((PersistentWorkerTransport?)field.GetValue(client))?.Dispose();
        field.SetValue(client, wire.Transport);

        var result = await client.DeleteTagAsync("PLC", "Table", "/", "Tag");

        Assert.False(result.Success);
        Assert.Equal(
            malformed ? WorkerFailureCategories.ProtocolError : WorkerFailureCategories.PortalLost,
            result.FailureCategory
        );
        Assert.Equal(WorkerDispatchState.Sent, result.DispatchState);
        Assert.True(PlcWriteExecutionContract.MayHaveMutated(result));
        Assert.Equal(malformed, binding.IsVerified);
        if (malformed)
        {
            Assert.Null(result.PlcWriteExecution);
            Assert.DoesNotContain("PRIVATE_MARKER", result.Error);
        }
        else
            Assert.Equal(PlcWriteMutationStates.Possible, result.PlcWriteExecution!.MutationState);
        Assert.Single(File.ReadAllLines(wire.RequestLog));
    }

    [Theory]
    [InlineData("\"PlcWriteExecution\":{\"target\":null,\"mutationState\":\"none\"}")]
    [InlineData("\"plcWriteExecution\":null,\"plcWriteExecution\":null")]
    [InlineData("\"plcWriteExecution\":null,\"PlcWriteExecution\":null")]
    [InlineData("\"plcWriteExecution\":[]")]
    [InlineData("\"plcWriteExecution\":{}")]
    [InlineData("\"plcWriteExecution\":{\"target\":null}")]
    [InlineData("\"plcWriteExecution\":{\"mutationState\":\"none\"}")]
    [InlineData("\"plcWriteExecution\":{\"target\":null,\"mutationState\":null}")]
    [InlineData("\"plcWriteExecution\":{\"target\":null,\"mutationState\":\"committed\"}")]
    [InlineData("\"plcWriteExecution\":{\"target\":null,\"mutationState\":\"NONE\"}")]
    [InlineData(
        "\"plcWriteExecution\":{\"target\":null,\"mutationState\":\"none\",\"PRIVATE_MARKER\":true}"
    )]
    [InlineData("\"plcWriteExecution\":{\"Target\":null,\"mutationState\":\"none\"}")]
    [InlineData(
        "\"plcWriteExecution\":{\"target\":null,\"mutationState\":\"none\",\"mutationState\":\"possible\"}"
    )]
    [InlineData("\"plcWriteExecution\":{\"target\":{},\"mutationState\":\"possible\"}")]
    [InlineData(
        "\"plcWriteExecution\":{\"target\":{\"kind\":\"Block\",\"deviceName\":\"Device\",\"plcName\":\"PLC\"},\"mutationState\":\"possible\"}"
    )]
    public async Task MalformedPlcExecution_FailsClosedWithoutReplayOrWorkerRestart(string member)
    {
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"worker_operation_failed\",\"error\":\"PRIVATE_MARKER\",\"warnings\":[\"PRIVATE_MARKER\"],"
                + member
                + "}"
        );

        var response = await wire.Transport.SendAsync(new() { Method = "update_tag" });

        Assert.False(response.Success);
        Assert.Equal("protocol_error", response.FailureCategory);
        Assert.Null(response.Payload);
        Assert.Null(response.EngineeringError);
        Assert.Null(response.Warnings);
        Assert.Null(response.SessionIdentity);
        Assert.Null(response.ResolvedProjectPath);
        Assert.DoesNotContain("PRIVATE_MARKER", response.Error);
        var next = await wire.Transport.SendAsync(new() { Method = "get_project_status" });
        Assert.True(next.Success, next.Error);
        Assert.Equal("2", next.Payload);
        Assert.Equal(
            new[] { "update_tag", "get_project_status" },
            File.ReadAllLines(wire.RequestLog)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"plcWriteExecution\":null")]
    public async Task PlcFailure_AbsentOrNullExecution_RemainsUnknown(string member)
    {
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"worker_operation_failed\",\"error\":\"Synthetic failure\""
                + member
                + "}"
        );
        var response = await wire.Transport.SendAsync(new() { Method = "update_tag" });
        Assert.False(response.Success);
        Assert.Equal("worker_operation_failed", response.FailureCategory);
    }

    [Theory]
    [InlineData("\"LibraryWriteOutcome\":{\"saved\":true,\"actualName\":null}")]
    [InlineData(
        "\"libraryWriteOutcome\":null,\"libraryWriteOutcome\":{\"saved\":true,\"actualName\":null}"
    )]
    [InlineData("\"libraryWriteOutcome\":null,\"LibraryWriteOutcome\":null")]
    [InlineData("\"libraryWriteOutcome\":{\"Saved\":true,\"actualName\":null}")]
    [InlineData("\"libraryWriteOutcome\":{\"saved\":true}")]
    [InlineData("\"libraryWriteOutcome\":{\"actualName\":null}")]
    [InlineData("\"libraryWriteOutcome\":{\"saved\":null,\"saved\":true,\"actualName\":null}")]
    [InlineData(
        "\"libraryWriteOutcome\":{\"saved\":true,\"actualName\":null,\"PRIVATE_MARKER\":1}"
    )]
    [InlineData("\"libraryWriteOutcome\":{\"saved\":\"true\",\"actualName\":null}")]
    [InlineData(
        "\"libraryWriteOutcome\":{\"saved\":null,\"actualName\":null,\"metadataChange\":{\"comments\":[null],\"activatedLanguages\":null,\"editingLanguage\":null,\"referenceLanguage\":null}}"
    )]
    [InlineData("\"libraryWriteOutcome\":[]")]
    public async Task Transport_MalformedLibraryOutcome_IsProtocolError(string member)
    {
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"worker_operation_failed\",\"error\":\"PRIVATE_MARKER\",\"warnings\":[\"PRIVATE_MARKER\"],"
                + member
                + "}"
        );
        var response = await wire.Transport.SendAsync(
            new() { Method = "library_global_close_global" }
        );
        Assert.False(response.Success);
        Assert.Equal("protocol_error", response.FailureCategory);
        Assert.Null(response.LibraryWriteOutcome);
        Assert.Null(response.Payload);
        Assert.Null(response.EngineeringError);
        Assert.Null(response.Warnings);
        Assert.Null(response.SessionIdentity);
        Assert.DoesNotContain("PRIVATE_MARKER", response.Error);
        var next = await wire.Transport.SendAsync(new() { Method = "get_project_status" });
        Assert.True(next.Success, next.Error);
        Assert.Equal("2", next.Payload);
        Assert.Equal(
            new[] { "library_global_close_global", "get_project_status" },
            File.ReadAllLines(wire.RequestLog)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"libraryWriteOutcome\":null")]
    public async Task LibraryFailure_AbsentOrNullOutcome_IsAllowed(string member)
    {
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"worker_operation_failed\",\"error\":\"Synthetic failure\""
                + member
                + "}"
        );
        var response = await wire.Transport.SendAsync(
            new() { Method = "library_global_close_global" }
        );
        Assert.Equal("worker_operation_failed", response.FailureCategory);
        Assert.Null(response.LibraryWriteOutcome);
    }

    [Theory]
    [InlineData(true, "Renamed")]
    [InlineData(null, null)]
    public async Task LibraryFailure_ValidOutcome_PreservesNullableMembers(
        bool? saved,
        string? actualName
    )
    {
        var outcome = JsonSerializer.Serialize(new { saved, actualName });
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"worker_operation_failed\",\"error\":\"Synthetic failure\",\"libraryWriteOutcome\":"
                + outcome
                + "}"
        );
        var response = await wire.Transport.SendAsync(
            new() { Method = "library_global_close_global" }
        );
        Assert.Equal("worker_operation_failed", response.FailureCategory);
        Assert.Equal(saved, response.LibraryWriteOutcome!.Saved);
        Assert.Equal(actualName, response.LibraryWriteOutcome.ActualName);
    }

    [Theory]
    [InlineData("\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\"}")]
    [InlineData("\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"messages\":[]}")]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"appliedSettings\":{}}"
    )]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"appliedSettings\":{},\"messages\":[],\"PRIVATE_MARKER\":true}"
    )]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":{\"DeviceName\":\"PLC_1\",\"appliedSettings\":{},\"messages\":[]}"
    )]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"appliedSettings\":{},\"messages\":[],\"messages\":[]}"
    )]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"DeviceName\":\"PLC_1\",\"appliedSettings\":{},\"messages\":[]}"
    )]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"appliedSettings\":null,\"messages\":[]}"
    )]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"appliedSettings\":{},\"messages\":null}"
    )]
    [InlineData(
        "\"ConfigureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"appliedSettings\":{},\"messages\":[]}"
    )]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":null,\"configureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"appliedSettings\":{},\"messages\":[]}"
    )]
    [InlineData(
        "\"configureNetworkDeviceOutcome\":null,\"ConfigureNetworkDeviceOutcome\":{\"deviceName\":\"PLC_1\",\"appliedSettings\":{},\"messages\":[]}"
    )]
    public async Task MalformedConfigureOutcome_FailsClosedWithoutReplayOrWorkerRestart(
        string member
    )
    {
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"engineering_rejected\",\"error\":\"PRIVATE_MARKER\",\"warnings\":[\"PRIVATE_MARKER\"],"
                + member
                + "}"
        );

        var response = await wire.Transport.SendAsync(
            new() { Method = "configure_network_device" }
        );

        Assert.False(response.Success);
        Assert.Equal("protocol_error", response.FailureCategory);
        Assert.Null(response.ConfigureNetworkDeviceOutcome);
        Assert.Null(response.Payload);
        Assert.Null(response.EngineeringError);
        Assert.Null(response.Warnings);
        Assert.Null(response.SessionIdentity);
        Assert.Null(response.ResolvedProjectPath);
        Assert.DoesNotContain("PRIVATE_MARKER", response.Error);
        var item = NetworkPayloadContract.Project(
            new() { OperationId = "configure", Operation = "configure_network_device" },
            WorkerCallResult.Fail(response.FailureCategory!, response.Error!)
        );
        Assert.Null(item.Result);
        Assert.Equal("protocol_error", item.Failure!.Category);

        var followup = await wire.Transport.SendAsync(new() { Method = "get_project_status" });
        Assert.True(followup.Success, followup.Error);
        Assert.Equal("2", followup.Payload);
        Assert.Equal(
            new[] { "configure_network_device", "get_project_status" },
            File.ReadAllLines(wire.RequestLog)
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfigureFailure_AbsentOrNullOutcomeKeepsUnknownAppliedState(
        bool explicitNull
    )
    {
        using var wire = new ConfigureWireFixture(
            "{\"success\":false,\"failureCategory\":\"worker_operation_failed\",\"error\":\"Synthetic failure\""
                + (explicitNull ? ",\"configureNetworkDeviceOutcome\":null}" : "}")
        );
        var response = await wire.Transport.SendAsync(
            new() { Method = "configure_network_device" }
        );
        Assert.Equal("worker_operation_failed", response.FailureCategory);
        Assert.Null(response.ConfigureNetworkDeviceOutcome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfigureFailure_LiveL11cAndL13miniOutcomesPreserveCapturedSubset(
        bool partial
    )
    {
        // Exact result and Siemens messages from the committed 2026-10-29 rerun inputs.
        var outcome = partial
            ? """{"appliedSettings":{"Address":"192.168.203.42","SubnetMask":"255.255.254.0"},"deviceName":"S7-1500/ET200MP station_2","messages":[]}"""
            : """{"appliedSettings":{},"deviceName":"S7-1500/ET200MP station_2","messages":[]}""";
        var message = partial
            ? "Error when calling method 'ConnectToSubnet' of type 'Siemens.Engineering.HW.Node'.\r\n\r\nAssignment to subnet failed."
            : "Error when calling method 'set_Address' of type 'Siemens.Engineering.HW.Node'.\r\n\r\nnot-an-ip is not a valid IP address";
        var raw =
            "{\"success\":false,\"failureCategory\":\"engineering_rejected\",\"error\":"
            + JsonSerializer.Serialize("TIA Portal rejected the operation: " + message)
            + ",\"engineeringError\":{\"type\":\"EngineeringTargetInvocationException\",\"message\":"
            + JsonSerializer.Serialize(message)
            + ",\"inner\":[]},\"configureNetworkDeviceOutcome\":"
            + outcome
            + "}";
        using var wire = new ConfigureWireFixture(raw);

        var response = await wire.Transport.SendAsync(
            new() { Method = "configure_network_device" }
        );

        Assert.False(response.Success);
        Assert.Equal("engineering_rejected", response.FailureCategory);
        Assert.Equal(message, response.EngineeringError!.Message);
        Assert.Equal("EngineeringTargetInvocationException", response.EngineeringError.Type);
        Assert.Empty(response.EngineeringError.Inner);
        Assert.Equal(
            "S7-1500/ET200MP station_2",
            response.ConfigureNetworkDeviceOutcome!.DeviceName
        );
        Assert.Empty(response.ConfigureNetworkDeviceOutcome.Messages);
        if (partial)
        {
            Assert.Equal(2, response.ConfigureNetworkDeviceOutcome.AppliedSettings.Count);
            Assert.Equal(
                "192.168.203.42",
                response.ConfigureNetworkDeviceOutcome.AppliedSettings["Address"]
            );
            Assert.Equal(
                "255.255.254.0",
                response.ConfigureNetworkDeviceOutcome.AppliedSettings["SubnetMask"]
            );
        }
        else
            Assert.Empty(response.ConfigureNetworkDeviceOutcome.AppliedSettings);
    }

    [Fact]
    public async Task SendAfterDispose_ThrowsDisposedBeforeStartingAWorker()
    {
        // A missing executable would surface as Win32Exception if a start were attempted.
        var transport = new PersistentWorkerTransport(
            Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".exe"),
            requestTimeout: TimeSpan.FromSeconds(5)
        );
        transport.Dispose();

        await Assert.ThrowsAsync<PersistentWorkerTransport.WorkerTransportDisposedException>(() =>
            transport.SendAsync(
                new WorkerRequest { Method = "get_project_status", ProjectPath = "ok" }
            )
        );
    }

    [Fact]
    public async Task DisposeDuringInFlightRequest_EndsItWithoutObjectDisposedException()
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var transport = new PersistentWorkerTransport(
            FakeWorkerLocator.Locate(),
            requestTimeout: TimeSpan.FromMinutes(5)
        );

        var inFlight = transport.SendAsync(
            new WorkerRequest { Method = "get_project_status", ProjectDirectory = "hang" }
        );
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!WorkerReceived(requests, "get_project_status") && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
        Assert.True(WorkerReceived(requests, "get_project_status"));

        transport.Dispose();

        var exception = await Record.ExceptionAsync(() =>
            inFlight.WaitAsync(TimeSpan.FromSeconds(30))
        );
        Assert.NotNull(exception);
        Assert.IsNotAssignableFrom<ObjectDisposedException>(exception);
        Assert.IsNotType<TimeoutException>(exception);
    }

    [Fact]
    public async Task RequestLogHeldByReader_WorkerWaitsInsteadOfCrashing()
    {
        using var directory = new TempAuditDirectory();
        Directory.CreateDirectory(directory.Path);
        using var requests = new FakeWorkerRequestLog(directory.Path);
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var transport = new PersistentWorkerTransport(
            FakeWorkerLocator.Locate(),
            requestTimeout: TimeSpan.FromSeconds(30)
        );
        File.WriteAllText(requests.Path, "");

        Task<WorkerResponse> send;
        // Opened the way File.ReadAllLines opens it, as a polling test does mid-request.
        using (new FileStream(requests.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            send = transport.SendAsync(
                new WorkerRequest { Method = "get_project_status", ProjectPath = "ok" }
            );
            await Task.WhenAny(send, Task.Delay(TimeSpan.FromSeconds(1)));
        }

        var response = await send;
        Assert.True(response.Success, response.Error);
        Assert.Contains("get_project_status", requests.Methods());
    }

    [Fact]
    public async Task HangingRequest_TimesOutKillsWorkerAndNextRequestStartsFresh()
    {
        using var uiOpen = FakeWorkerUiOpenProject.ForWorkerRelativePath("ok");
        using var transport = new PersistentWorkerTransport(
            FakeWorkerLocator.Locate(),
            requestTimeout: TimeSpan.FromSeconds(2)
        );
        Assert.True(
            (
                await transport.SendAsync(
                    new WorkerRequest { Method = "get_project_status", ProjectPath = "ok" }
                )
            ).Success
        );

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() =>
            transport.SendAsync(
                new WorkerRequest { Method = "get_project_status", ProjectDirectory = "hang" }
            )
        );
        var recovered = await transport.SendAsync(
            new WorkerRequest { Method = "get_project_status", ProjectPath = "ok" }
        );

        Assert.Contains("did not respond within 2 seconds", timeout.Message);
        Assert.True(recovered.Success, recovered.Error);
        Assert.Equal("{\"seq\":1}", recovered.Payload);
    }

    private static bool WorkerReceived(FakeWorkerRequestLog requests, string method)
    {
        try
        {
            return requests.Methods().Contains(method);
        }
        catch (IOException)
        {
            return false; // The worker is appending to the log right now.
        }
    }

    private sealed class ConfigureWireFixture : IDisposable
    {
        private readonly string directory = Path.Combine(
            Path.GetTempPath(),
            "configure-wire-" + Guid.NewGuid().ToString("N")
        );
        public PersistentWorkerTransport Transport { get; }
        public string RequestLog => Path.Combine(directory, "requests");

        public ConfigureWireFixture(string response)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "response"), response);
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
            Transport = ScriptedWorker.CreateTransport(
                "transport-lifetime",
                directory,
                TimeSpan.FromSeconds(15)
            );
        }

        public void Dispose()
        {
            Transport.Dispose();
            Directory.Delete(directory, true);
        }
    }
}
