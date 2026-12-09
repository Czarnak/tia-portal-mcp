using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Network;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Network;

public class HardwarePaginationWorkerSourceContractTests
{
    private const string WorkerMethod = "read_hardware_page_candidates";

    [Fact]
    public void InternalCandidateMethod_IsDispatchedAndIdentityValidatedBeforeReaderMaterialization()
    {
        var source = SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.cs");
        var handler = ExtractMethod(
            SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.NetworkDispatch.cs"),
            "public static WorkerResponse ReadHardwarePageCandidates(WorkerRequest request)",
            "public static WorkerResponse ListNetworkObjects(WorkerRequest request)"
        );

        SourcePins.Contains(
            $"\"{WorkerMethod}\" => NetworkWorkerDispatch.ReadHardwarePageCandidates(request)",
            source
        );
        SourcePins.Contains("WithEngineeringRoot(request", handler);
        AssertBefore(
            handler,
            "ValidateHardwarePageContinuationIdentity(request)",
            "HardwarePageCandidateReader.Read("
        );
        SourcePins.Contains("Success(HardwarePageCandidateReader.Read(", handler);
    }

    [Fact]
    public void InternalCandidateMethod_IsObserveOnlyButNotAPublicNetworkOperation()
    {
        Assert.Equal(
            OperationCapability.Observe,
            OperationPolicyCatalog.GetCapability(WorkerMethod)
        );
        Assert.True(OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, WorkerMethod));
        Assert.DoesNotContain(WorkerMethod, NetworkOperationCatalog.ReadOperationNames);
        Assert.DoesNotContain(WorkerMethod, NetworkOperationCatalog.WriteOperationNames);
    }

    [Fact]
    public void CandidatePayload_LeavesObservedSessionIdentityOnTheWorkerEnvelope()
    {
        Assert.DoesNotContain(
            typeof(HardwarePageCandidateResultInfo).GetProperties(),
            property =>
                string.Equals(
                    property.Name,
                    nameof(WorkerResponse.SessionIdentity),
                    StringComparison.Ordinal
                )
        );
        Assert.NotNull(typeof(WorkerResponse).GetProperty(nameof(WorkerResponse.SessionIdentity)));
    }

    [Fact]
    public void SiemensWiring_EnumeratesDescriptorsAndUsesNarrowCandidateMaterializers()
    {
        var factorySource = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwarePageCandidateSourceFactory.cs"
        );
        var readerSource = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "HardwareConfigReader.cs"
        );

        SourcePins.Contains("ProjectDeviceEnumerator", factorySource);
        SourcePins.Contains("EnumerateWithLocations(project)", factorySource);
        SourcePins.Contains("new HardwarePageDescriptorSet(descriptors)", factorySource);
        SourcePins.Contains("HardwareConfigReader.ReadDevicePageCandidate(", factorySource);
        SourcePins.Contains("HardwareConfigReader.ReadSubnetPageCandidate(", factorySource);
        SourcePins.Contains(
            "ReadDevice(device, nameEvidence, messages, includeIoDetails, tagIndex,",
            readerSource
        );
        SourcePins.Contains("ReadSubnet(subnet, subnetId, messages,", readerSource);
    }

    private static void AssertBefore(string source, string first, string second)
    {
        var firstIndex = SourcePins.IndexOf(source, first);
        var secondIndex = SourcePins.IndexOf(source, second);
        Assert.True(firstIndex >= 0, $"Expected to find '{first}'.");
        Assert.True(secondIndex >= 0, $"Expected to find '{second}'.");
        Assert.True(firstIndex < secondIndex, $"Expected '{first}' before '{second}'.");
    }

    private static string ExtractMethod(string source, string startMarker, string endMarker)
    {
        var start = SourcePins.IndexOf(source, startMarker);
        var end = SourcePins.IndexOf(source, endMarker, start);
        Assert.True(start >= 0, $"Expected to find method marker '{startMarker}'.");
        Assert.True(end > start, $"Expected to find method boundary '{endMarker}'.");
        return source[start..end];
    }
}
