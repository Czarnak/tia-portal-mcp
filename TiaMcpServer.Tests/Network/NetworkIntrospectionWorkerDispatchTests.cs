namespace TiaMcpServer.Tests.Network;

using System.Text.Json;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Network;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

public class NetworkIntrospectionWorkerDispatchTests
{
    [Fact]
    public void WorkerProgram_DispatchesListNetworkObjectsToTheNarrowHandler()
    {
        var source =
            SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.cs")
            + SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.NetworkDispatch.cs");

        SourcePins.Contains(
            "\"list_network_objects\" => NetworkWorkerDispatch.ListNetworkObjects(request)",
            source
        );
        SourcePins.Contains(
            "public static WorkerResponse ListNetworkObjects(WorkerRequest request)",
            source
        );
        SourcePins.Contains("NetworkObjectIndexReader", source);
        SourcePins.Contains("ValidateListNetworkObjectsRequest(request)", source);
        SourcePins.Contains("NetworkObjectKinds.Subnet", source);
        SourcePins.Contains("NetworkObjectKinds.IoSystem", source);
    }

    [Fact]
    public void WorkerProgram_PreservesRequiredNullMembersInNetworkObjectListPayloads()
    {
        var payload = WorkerSerializationHarness.Serialize(new NetworkObjectListInfo()).Payload!;
        using var json = JsonDocument.Parse(payload);

        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("nextCursor").ValueKind);
    }

    // A successfully read CLR null is a typed value of kind "null", and the host contract requires
    // its "value" member, so the worker's bytes must keep it explicit for the host to decode it.
    [Fact]
    public void WorkerProgram_InspectionWithANullAttributeValue_PassesTheHostPayloadContract()
    {
        var payload = WorkerSerializationHarness
            .Serialize(
                new NetworkObjectInspectionInfo
                {
                    Target = new NetworkObjectSelectorInfo
                    {
                        Kind = NetworkObjectKinds.Node,
                        DeviceName = "PLC_1",
                        NodeId = "node-1",
                    },
                    Evidence = new NetworkObjectEvidenceInfo { Name = "X1" },
                    Attributes = new List<NetworkAttributeInfo>
                    {
                        new()
                        {
                            Name = "nullAttribute",
                            Source = "modeled",
                            Access = "readOnly",
                            Availability = "available",
                            Value = new NetworkAttributeValueInfo { Kind = "null", Value = null },
                        },
                    },
                }
            )
            .Payload!;
        var diagnostics = new List<string>();

        var item = NetworkPayloadContract.Project(
            new NetworkOperationRequest
            {
                OperationId = "inspect-1",
                Operation = "inspect_network_object",
            },
            WorkerCallResult.Ok(payload),
            diagnostics.Add
        );

        Assert.Empty(diagnostics);
        Assert.Equal("succeeded", item.Status);
    }

    [Fact]
    public void WorkerProgram_DispatchesInspectNetworkObjectThroughResolverAndInspector()
    {
        var source =
            SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.cs")
            + SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.NetworkDispatch.cs");

        SourcePins.Contains(
            "\"inspect_network_object\" => NetworkWorkerDispatch.InspectNetworkObject(request)",
            source
        );
        SourcePins.Contains(
            "public static WorkerResponse InspectNetworkObject(WorkerRequest request)",
            source
        );
        SourcePins.Contains("NetworkObjectSelectorResolver.Resolve", source);
        SourcePins.Contains("NetworkObjectInspector.Inspect", source);
    }

    [Fact]
    public void SelectorResolver_UsesTypedTraversalAndStableSelectionCategories()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkObjectSelectorResolver.cs"
        );

        SourcePins.Contains("GetService<NetworkInterface>()", source);
        SourcePins.Contains("ItemAt(siblings, requestedSegment.Index)", source);
        SourcePins.Contains("requestedSegment.PositionNumber != positionNumber", source);
        SourcePins.Contains("StringComparison.Ordinal", source);
        SourcePins.Contains("WorkerFailureCategories.TargetNotFound", source);
        SourcePins.Contains("WorkerFailureCategories.TargetAmbiguous", source);
        SourcePins.Contains("WorkerFailureCategories.TargetEvidenceMismatch", source);
        SourcePins.Contains("WorkerFailureCategories.TargetKindUnsupported", source);
        SourcePins.DoesNotContain("System.Reflection", source);
    }

    [Fact]
    public void IoSystemDiscoverySelector_CarriesNameEvidenceUsedToDisambiguateDuplicateNumbers()
    {
        var discoverySource = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkObjectIndexReader.cs"
        );
        var resolverSource = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkObjectSelectorResolver.cs"
        );

        SourcePins.Contains("NetworkSelectorFactory.IoSystem(", discoverySource);
        SourcePins.Contains("ioSystemIndex,", discoverySource);
        SourcePins.Contains("ioSystemName.IsUsable ? ioSystemName.Value : null", discoverySource);
        SourcePins.Contains("target.IoSystemIndex", resolverSource);
        SourcePins.Contains("candidateIndex", resolverSource);
        SourcePins.Contains("target.IoSystemName", resolverSource);
        SourcePins.Contains("candidate.Name", resolverSource);
    }

    [Fact]
    public void NodeDiscoverySelector_CarriesExactOwnerNamespaceIndependentlyOfType()
    {
        var device = NetworkDiscoveryRepairFixture
            .Metadata(new() { Scope = "project", Complete = true })
            .Devices[0];
        TiaMcpServer.OpennessWorker.Openness.Network.NetworkNodeReadSelectorBuilder.Apply(
            device,
            true
        );
        var target = device.Items[0].Items[1].NetworkInterfaces[0].Nodes[0].Selector!;
        var owner = NetworkInterfacePathMatcher.Match(
            device.Items,
            target.InterfacePath!,
            item => item.Items,
            item => item.Name,
            item => item.PositionNumber,
            item => item.TypeIdentifier
        );
        Assert.True(owner.Success, owner.Error);
        Assert.Equal(33024, owner.Item!.PositionNumber);
        Assert.Null(target.NodeIndex);
        Assert.Null(target.ItemPath);
    }

    [Fact]
    public void NodeDiscoverySelector_UnreadableSiblingPreventsOwnerProof()
    {
        var device = NetworkDiscoveryRepairFixture
            .Metadata(new() { Scope = "project", Complete = true })
            .Devices[0];
        device.Items[0].Items[0].PositionNumber = null;
        var path = new List<NetworkInterfacePathSegmentInfo>
        {
            new() { Name = "PLC_DP", PositionNumber = 1 },
            new() { Name = "PROFINET interface_2", PositionNumber = 33024 },
        };
        var result = NetworkInterfacePathMatcher.Match(
            device.Items,
            path,
            item => item.Items,
            item => item.Name,
            item => item.PositionNumber,
            item => item.TypeIdentifier
        );
        Assert.False(result.Success);
        Assert.Equal(WorkerFailureCategories.TargetEvidenceMismatch, result.FailureCategory);
    }

    [Fact]
    public void ModeledAdapters_DoNotUseReflectionOrArbitraryToStringPublication()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkModeledAttributeAdapters.cs"
        );

        SourcePins.DoesNotContain("System.Reflection", source);
        SourcePins.DoesNotContain("GetProperty(", source);
        SourcePins.DoesNotContain("ToString(", source);
    }

    [Fact]
    public void DiscoveryReader_UsesTypedV21TraversalAndExactDynamicStringReads()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkObjectIndexReader.cs"
        );

        SourcePins.Contains("device.Name", source);
        SourcePins.Contains("item.Name", source);
        SourcePins.Contains("item.PositionNumber", source);
        SourcePins.Contains("item.TypeIdentifier", source);
        SourcePins.Contains("node.Name", source);
        SourcePins.Contains("node.NodeId", source);
        SourcePins.Contains("subnet.Name", source);
        SourcePins.Contains("foreach (IoSystem ioSystem in subnet.IoSystems)", source);
        SourcePins.Contains("ioSystem.Name", source);
        SourcePins.Contains("ioSystem.Number", source);
        SourcePins.Contains("ReadExactStringIdentityAttribute(networkInterface, \"Name\"", source);
        SourcePins.Contains("SubnetIdentity.Read(subnet)", source);
        SourcePins.Contains("ReadTypedIdentityString", source);
        SourcePins.Contains("ReadTypedIdentityInt", source);
        SourcePins.DoesNotContain("OpennessReflection", source);
        SourcePins.DoesNotContain("ReadEnumerableProperty", source);
        SourcePins.DoesNotContain("ToString(", source);
        SourcePins.DoesNotContain("System.Reflection", source);
    }

    [Fact]
    public void DiscoveryReader_OptionalNamesDoNotGateOtherwiseCompleteSelectors()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkObjectIndexReader.cs"
        );

        SourcePins.DoesNotContain("interfaceName.Diagnostic", source);
        SourcePins.DoesNotContain("nodeName.Diagnostic", source);
        SourcePins.DoesNotContain("subnetName.Diagnostic", source);
        SourcePins.DoesNotContain("ioSystemName.Diagnostic", source);
    }

    [Fact]
    public void HardwareReader_UsesTypedIdentityReadsWithoutReflectionOrStringCoercion()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareConfigReader.cs"
        );

        SourcePins.Contains("item.Name", source);
        SourcePins.Contains("item.PositionNumber", source);
        SourcePins.Contains("item.TypeIdentifier", source);
        SourcePins.Contains("node.NodeId", source);
        SourcePins.Contains("ioSystem.Number", source);
        SourcePins.Contains("ReadExactStringAttribute", source);
        SourcePins.DoesNotContain("ReadPropertyOrAttribute", source);
        SourcePins.DoesNotContain("ReadEnumerableProperty", source);
        SourcePins.DoesNotContain("OpennessReflection", source);
        SourcePins.DoesNotContain("value.ToString()", source);
    }

    [Fact]
    public void HardwareReader_NormalizesNegativeIoAddressesAndCoercesDynamic64BitChannelAttributes()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareIoMapReader.cs"
        );

        // Diagnosis-type addresses can report StartAddress = -1 (and Length = -1) on V21; the
        // worker turns those into null without a message, and other I/O types into null plus a
        // messages entry, never a negative payload member (see NetworkOpennessReadTests).
        Assert.Equal(2, SourcePins.Count(source, "ReadOptionalIoAddressInt("));
        SourcePins.Contains("() => address.StartAddress, ioType,", source);
        SourcePins.Contains("() => address.Length, ioType,", source);
        SourcePins.DoesNotContain("ReadOptionalNonNegativeInt", source);

        // Context exists on only some addresses; the helper turns Portal's "not supported" into
        // null without a message (see NetworkOpennessReadTests).
        SourcePins.Contains("ReadOptionalDynamicAttribute(", source);
        SourcePins.Contains("GetAttribute(\"Context\")", source);

        // Dynamic ChannelAddress/ChannelWidth values are coerced through the pure helper (which
        // accepts Int64/UInt64 within the DTO range) instead of an exact `is int`/`is uint` test.
        SourcePins.Contains("DynamicNumericAttribute.CoerceInt32", source);
        SourcePins.Contains("DynamicNumericAttribute.CoerceUInt32", source);
        SourcePins.DoesNotContain("value is int", source);
        SourcePins.DoesNotContain("value is uint", source);
        SourcePins.DoesNotContain("value.ToString()", source);
        SourcePins.DoesNotContain("System.Reflection", source);
    }

    [Fact]
    public void EngineeringAttributeInspector_UsesReadOnlyDynamicMetadataSurface()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "EngineeringAttributeInspector.cs"
        );

        Assert.Equal(1, SourcePins.Count(source, "GetAttributeInfos()"));
        SourcePins.Contains("GetAttribute(", source);
        SourcePins.Contains("NetworkAttributeMetadataProcessor.Process", source);
        SourcePins.Contains("ReadName = () => info.Name", source);
        SourcePins.Contains("ReadAccess = () => Access(info.AccessMode)", source);
        SourcePins.Contains("ReadSupportedTypes", source);
        SourcePins.DoesNotContain("SetAttribute(", source);
        SourcePins.DoesNotContain("SetAttributes(", source);
        SourcePins.DoesNotContain("System.Reflection", source);
    }

    [Fact]
    public void ConnectionReader_RoutesLocalIdReadFailureIntoSelectorIdentityDiagnostics()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "CommunicationConnectionReader.cs"
        );

        SourcePins.Contains("RequiresLocalConnectionId(connectionType)", source);
        SourcePins.Contains("AddDiagnostic(identityDiagnostics, idDiagnostic)", source);
        SourcePins.DoesNotContain("AddMessage(messages, idDiagnostic)", source);
    }

    [Fact]
    public void SelectorResolver_RequiresAndVerifiesNonHmiLocalConnectionIdEvidence()
    {
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkObjectSelectorResolver.cs"
        );

        SourcePins.Contains("RequiresLocalConnectionId(connectionType!)", source);
        SourcePins.Contains("string.IsNullOrWhiteSpace(target.LocalConnectionId)", source);
        SourcePins.Contains("localConnectionId,", source);
        SourcePins.Contains("target.LocalConnectionId,", source);
        SourcePins.Contains("does not expose local-ID evidence", source);
    }
}
