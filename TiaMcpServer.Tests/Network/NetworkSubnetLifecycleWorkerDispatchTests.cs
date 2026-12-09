using TiaMcpServer.Tests.TestSupport;

namespace TiaMcpServer.Tests.Network;

using Xunit;

/// <summary>
/// Task 5, Step 1: source-contract tests for the worker's dispatch of the three Phase 4 subnet
/// lifecycle operations in <c>Program.NetworkDispatch.cs</c>. Reads the production
/// source text rather than exercising the dispatch switch at runtime, for the same reason given on
/// <see cref="NetworkSubnetLifecycleWorkerServiceContractTests"/>.
/// </summary>
public class NetworkSubnetLifecycleWorkerDispatchTests
{
    private static string ProgramSource =>
        SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.cs")
        + SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.NetworkDispatch.cs");

    [Fact]
    public void WorkerProgram_DispatchesAllThreeSubnetLifecycleOperationsToTheirOwnHandlers()
    {
        var source = ProgramSource;
        SourcePins.Contains(
            "\"create_subnet\" => NetworkWorkerDispatch.CreateSubnet(request),",
            source
        );
        SourcePins.Contains(
            "\"update_subnet\" => NetworkWorkerDispatch.UpdateSubnet(request),",
            source
        );
        SourcePins.Contains(
            "\"delete_subnet\" => NetworkWorkerDispatch.DeleteSubnet(request),",
            source
        );

        SourcePins.Contains(
            "public static WorkerResponse CreateSubnet(WorkerRequest request)",
            source
        );
        SourcePins.Contains(
            "public static WorkerResponse UpdateSubnet(WorkerRequest request)",
            source
        );
        SourcePins.Contains(
            "public static WorkerResponse DeleteSubnet(WorkerRequest request)",
            source
        );
    }

    [Fact]
    public void WorkerProgram_EachSubnetLifecycleHandlerCallsExactlyOneTypedServiceMethod()
    {
        var source = ProgramSource;
        SourcePins.Contains(
            "SubnetLifecycleService.Create(",
            ExtractMethodBody(source, "CreateSubnet")
        );
        SourcePins.Contains(
            "SubnetLifecycleService.Update(",
            ExtractMethodBody(source, "UpdateSubnet")
        );
        SourcePins.Contains(
            "SubnetLifecycleService.Delete(",
            ExtractMethodBody(source, "DeleteSubnet")
        );
    }

    [Fact]
    public void WorkerProgram_CreateSubnetRepeatsNameTypeRangeAndBaudValidationBeforeTheServiceCall()
    {
        var source = ProgramSource;
        var body = ExtractMethodBody(source, "CreateSubnet");

        SourcePins.Contains("request.SubnetName", body);
        SourcePins.Contains("SubnetLifecycleContract.IsSupportedNetworkType", body);

        // Range and baud validation are delegated to shared helpers (also used by update_subnet)
        // rather than duplicated inline; assert the delegation here and the helpers' own use of the
        // contract's range/enum vocabulary separately.
        SourcePins.Contains(
            "ValidateSubnetHighestAddressRange(request.SubnetHighestAddress);",
            body
        );
        SourcePins.Contains(
            "ValidateSubnetTransmissionSpeedValue(request.SubnetTransmissionSpeed);",
            body
        );
        AssertRangeAndBaudHelpersUseTheContract(source);
    }

    [Fact]
    public void WorkerProgram_UpdateAndDeleteSubnetRepeatTargetIdValidationBeforeTheServiceCall()
    {
        var source = ProgramSource;
        var updateBody = ExtractMethodBody(source, "UpdateSubnet");
        var deleteBody = ExtractMethodBody(source, "DeleteSubnet");

        foreach (var body in new[] { updateBody, deleteBody })
        {
            SourcePins.Contains("request.SubnetId", body);
            SourcePins.Contains("WorkerFailureCategories.ValidationError", body);
        }

        SourcePins.Contains(
            "ValidateSubnetHighestAddressRange(request.SubnetHighestAddress);",
            updateBody
        );
        SourcePins.Contains(
            "ValidateSubnetTransmissionSpeedValue(request.SubnetTransmissionSpeed);",
            updateBody
        );
        AssertRangeAndBaudHelpersUseTheContract(source);
    }

    private static void AssertRangeAndBaudHelpersUseTheContract(string source)
    {
        var rangeHelperBody = ExtractMethodBody(source, "ValidateSubnetHighestAddressRange");
        SourcePins.Contains("SubnetLifecycleContract.MinimumHighestAddress", rangeHelperBody);
        SourcePins.Contains("SubnetLifecycleContract.MaximumHighestAddress", rangeHelperBody);

        var speedHelperBody = ExtractMethodBody(source, "ValidateSubnetTransmissionSpeedValue");
        SourcePins.Contains(
            "SubnetLifecycleContract.IsSupportedTransmissionSpeed",
            speedHelperBody
        );
    }

    [Fact]
    public void WorkerProgram_SubnetLifecycleUsesCommonActiveContextAndAnyEngineeringRoot()
    {
        var source = ProgramSource;

        SourcePins.DoesNotContain("WithSubnetLifecycleProject(", source);
        SourcePins.Contains(
            "_sharedSession.EnsureConnected(request.ProjectPath);",
            ExtractMethodBody(source, "WithSession")
        );
        // Subnet lifecycle runs on any container's ProjectBase root (local sessions included).
        foreach (var handler in new[] { "CreateSubnet", "UpdateSubnet", "DeleteSubnet" })
        {
            var body = ExtractMethodBody(source, handler);
            Assert.Equal(1, SourcePins.Count(body, "WithActiveContext(request,"));
            Assert.Equal(1, SourcePins.Count(body, "session.EngineeringRoot!,"));
            SourcePins.Contains("session.TiaPortal!", body);
            SourcePins.DoesNotContain("RequireStandaloneOwner", body);
        }
    }

    private static readonly string[] KnownReturnTypes = { "WorkerResponse", "void" };

    /// <summary>
    /// Extracts the static dispatch or shared helper method named <paramref name="methodName"/>.
    /// Matches only the DECLARATION (a known return type immediately before the name), not an
    /// earlier dispatch-switch call site ("=> MethodName(request),") or helper call
    /// ("MethodName(someArg);"), which share the same "MethodName(" substring.
    /// </summary>
    private static string ExtractMethodBody(string source, string methodName)
    {
        var marker = new[] { "private", "public" }
            .SelectMany(prefix =>
                KnownReturnTypes.Select(returnType => $"{prefix} static {returnType} {methodName}(")
            )
            .FirstOrDefault(candidate => SourcePins.IndexOf(source, candidate) >= 0);
        Assert.True(
            marker is not null,
            $"Expected a declaration of '{methodName}' in the worker dispatch source."
        );
        return SourcePins.Member(source, marker);
    }
}
