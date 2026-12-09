using TiaMcpServer.Tests.TestSupport;

namespace TiaMcpServer.Tests.Network;

using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

/// <summary>
/// Task 5, Step 1: source-contract tests for the production
/// <c>TiaMcpServer.OpennessWorker.Openness.Network.SubnetLifecycleService</c>. The worker cannot instantiate
/// Siemens Openness objects in an ordinary unit test (Openness uses .NET remoting that only works
/// inside a real TIA Portal-attached process), so these tests read the production source text and
/// assert structural properties instead of exercising runtime behavior.
/// </summary>
public class NetworkSubnetLifecycleWorkerServiceContractTests
{
    [Fact]
    public void Update_ResolvesTheSubnetBeforeAndInsideItsTransaction()
    {
        var source = ServiceSource;
        var body = source[
            SourcePins.IndexOf(
                source,
                "public static SubnetLifecycleResultInfo Update("
            )..SourcePins.IndexOf(source, "public static SubnetLifecycleResultInfo Delete(")
        ];
        var prepare = SourcePins.IndexOf(body, "ResolveSupportedSubnet(project, subnetId)");
        var transaction = SourcePins.IndexOf(
            body,
            "exclusiveAccess.Transaction(project, \"update_subnet\")"
        );
        var recheck = SourcePins.IndexOf(
            body,
            "RecheckSubnet(project, subnetId, \"update_subnet\", prepared)"
        );
        Assert.InRange(prepare, 0, transaction - 1);
        Assert.InRange(recheck, transaction + 1, body.Length - 1);
    }

    [Fact]
    public void Lifecycle_HasNoDeviceCountOrAffectedNodeCapture()
    {
        SourcePins.DoesNotContain("project.Devices.Count", ServiceSource);
        SourcePins.DoesNotContain("CaptureAffectedNodes", ServiceSource);
        SourcePins.DoesNotContain("NetworkMutationVerifier", ServiceSource);
    }

    [Fact]
    public void Update_DoesNotRejectProfibusAttributesByType()
    {
        var source = ServiceSource;
        var body = source[
            SourcePins.IndexOf(
                source,
                "public static SubnetLifecycleResultInfo Update("
            )..SourcePins.IndexOf(source, "public static SubnetLifecycleResultInfo Delete(")
        ];
        SourcePins.DoesNotContain("ProfibusTypeIdentifier, StringComparison.Ordinal))", body);
    }

    private static string ServiceSource =>
        SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "SubnetLifecycleService.cs"
        );

    [Fact]
    public void Service_MapsOnlyTheTwoApprovedTypeIdentifiers()
    {
        var source = ServiceSource;
        SourcePins.Contains("SubnetLifecycleContract.TypeIdentifierFor(networkType)", source);
        SourcePins.DoesNotContain("private const string EthernetTypeIdentifier", source);
        SourcePins.DoesNotContain("private const string ProfibusTypeIdentifier", source);
        SourcePins.Contains("WorkerFailureCategories.ValidationError", source);
        SourcePins.Contains("NetworkType '{networkType}' is not supported. Valid values: ", source);
        SourcePins.Contains(
            "{SubnetLifecycleContract.Ethernet}, {SubnetLifecycleContract.Profibus}.",
            source
        );
    }

    [Fact]
    public void Service_DeclaresTheThreeTypedEntryPoints()
    {
        var source = ServiceSource;
        SourcePins.Contains("public static SubnetLifecycleResultInfo Create(", source);
        SourcePins.Contains("public static SubnetLifecycleResultInfo Update(", source);
        SourcePins.Contains("public static SubnetLifecycleResultInfo Delete(", source);
        SourcePins.Contains("TiaPortal tiaPortal", source);
        SourcePins.Contains("ProjectBase project", source);
    }

    [Fact]
    public void Service_RechecksTheExactSubnetAndTypeWithoutFallback()
    {
        var source = ServiceSource;
        SourcePins.Contains("NetworkSubnetSelection.Resolve(project, subnetId)", source);
        SourcePins.Contains("object.Equals(prepared.Subnet, current.Subnet)", source);
        SourcePins.Contains(
            "string.Equals(prepared.NetworkType, current.NetworkType, StringComparison.Ordinal)",
            source
        );
        var lookup = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "NetworkSubnetSelection.cs"
        );
        SourcePins.Contains(
            "string.Equals(candidateId, subnetId, StringComparison.Ordinal)",
            lookup
        );
        SourcePins.DoesNotContain("FirstOrDefault", lookup);
        SourcePins.DoesNotContain("First()", lookup);
    }

    [Fact]
    public void Service_UsesOneExclusiveAccessTransactionPerOperationWithCommitOnDisposeAfterEverySetter()
    {
        var source = ServiceSource;
        Assert.Equal(3, SourcePins.Count(source, "tiaPortal.ExclusiveAccess("));
        Assert.Equal(3, SourcePins.Count(source, "exclusiveAccess.Transaction(project,"));
        Assert.Equal(3, SourcePins.Count(source, "transaction.CommitOnDispose();"));
    }

    [Fact]
    public void Service_DeleteResolvesAndCapturesNameInsideTransactionBeforeDelete()
    {
        var deleteBody = ExtractPublicMethodBody(ServiceSource, "Delete");

        SourcePins.DoesNotContain("var existing =", deleteBody);
        Assert.Equal(1, SourcePins.Count(deleteBody, "RecheckSubnet("));

        var transactionIndex = SourcePins.IndexOf(
            deleteBody,
            "exclusiveAccess.Transaction(project, \"delete_subnet\")"
        );
        var resolveIndex = SourcePins.IndexOf(
            deleteBody,
            "RecheckSubnet(project, subnetId, \"delete_subnet\", prepared)"
        );
        var nameIndex = SourcePins.IndexOf(
            deleteBody,
            "ReadRequiredSubnetNameOrThrow(subnet, subnetId)"
        );
        var deleteIndex = SourcePins.IndexOf(deleteBody, "subnet.Delete();");
        var commitIndex = SourcePins.IndexOf(deleteBody, "transaction.CommitOnDispose();");

        Assert.True(transactionIndex >= 0);
        Assert.True(transactionIndex < resolveIndex);
        Assert.True(resolveIndex < nameIndex);
        Assert.True(nameIndex < deleteIndex);
        Assert.True(deleteIndex < commitIndex);
    }

    [Fact]
    public void Service_CommitsOnlyAfterEverySetterOrMutationCallHasAlreadyRunWithinEachOperation()
    {
        // The occurrence-count test above proves each shape exists once per operation, but proves
        // nothing about ORDER — an implementation that committed as the very FIRST statement inside
        // the transaction (before any setter ran) would still pass those counts. This test closes
        // that gap: within each operation's own method body, every mutating call must appear
        // strictly BEFORE that same body's "transaction.CommitOnDispose();".
        var source = ServiceSource;

        var createBody = ExtractPublicMethodBody(source, "Create");
        AssertOccursBeforeCommit(createBody, "subnets.Create(");
        AssertOccursBeforeCommit(createBody, "ApplyProfibusAttributes(");

        var updateBody = ExtractPublicMethodBody(source, "Update");
        AssertOccursBeforeCommit(updateBody, "ApplyProfibusAttributes(");
        AssertOccursBeforeCommit(updateBody, "ReadRequiredSubnetNameOrThrow(");

        var deleteBody = ExtractPublicMethodBody(source, "Delete");
        AssertOccursBeforeCommit(deleteBody, "subnet.Delete();");
    }

    private static void AssertOccursBeforeCommit(string methodBody, string mutatingCall)
    {
        var commitIndex = SourcePins.IndexOf(methodBody, "transaction.CommitOnDispose();");
        var mutatingCallIndex = SourcePins.IndexOf(methodBody, mutatingCall);

        Assert.True(
            commitIndex >= 0,
            "Expected 'transaction.CommitOnDispose();' in the method body."
        );
        Assert.True(mutatingCallIndex >= 0, $"Expected '{mutatingCall}' in the method body.");
        Assert.True(
            mutatingCallIndex < commitIndex,
            $"Expected '{mutatingCall}' (at index {mutatingCallIndex}) to occur before "
                + $"'transaction.CommitOnDispose();' (at index {commitIndex}) — a commit must never run "
                + "before the mutation it is supposed to be committing."
        );
    }

    [Fact]
    public void Service_SetsHighestAddressViaSetAttributeAndParsesTransmissionSpeedFromTheCurrentAttributeType()
    {
        var source = ServiceSource;
        SourcePins.Contains("engineeringObject.SetAttribute(\"HighestAddress\",", source);
        SourcePins.Contains("engineeringObject.GetAttribute(\"TransmissionSpeed\")", source);
        SourcePins.Contains(
            "Enum.Parse(currentValue.GetType(), transmissionSpeed, ignoreCase: false)",
            source
        );

        // Never bound to a guessed/hardcoded Siemens enum type name.
        SourcePins.DoesNotContain("typeof(TransmissionSpeed", source);
        SourcePins.DoesNotContain("Siemens.Engineering.HW.TransmissionSpeed", source);
    }

    private static string ExtractPublicMethodBody(string source, string methodName) =>
        SourcePins.Member(source, $"public static SubnetLifecycleResultInfo {methodName}(");

    [Fact]
    public void Service_NeverCallsSaveCompileOrDeletesADevice()
    {
        var source = ServiceSource;
        SourcePins.DoesNotContain(".Save(", source);
        SourcePins.DoesNotContain("Compile", source);
        SourcePins.DoesNotContain("ShowDialog", source);
        SourcePins.DoesNotContain("MessageBox", source);

        // subnet.Delete() is the only Delete() call — a device is never deleted.
        Assert.Equal(1, SourcePins.Count(source, ".Delete()"));
        SourcePins.Contains("subnet.Delete();", source);
    }

    [Fact]
    public void Service_DeleteRejectsUnreadableOrBlankNameBeforeDelete()
    {
        var source = ServiceSource;
        var deleteBody = ExtractPublicMethodBody(source, "Delete");
        var helperIndex = SourcePins.IndexOf(
            source,
            "private static string ReadRequiredSubnetNameOrThrow("
        );

        Assert.True(helperIndex >= 0);
        SourcePins.Contains("catch (EngineeringException exception)", source[helperIndex..]);
        SourcePins.Contains("string.IsNullOrWhiteSpace(name)", source[helperIndex..]);
        SourcePins.Contains("throw PostconditionFailed(", source[helperIndex..]);
        SourcePins.DoesNotContain("capturedName = string.Empty;", deleteBody);
    }

    [Fact]
    public void Service_DoesNotTraverseConnectionsBeforeDeletingASubnet()
    {
        var source = ServiceSource;
        SourcePins.DoesNotContain(".Nodes", source);
        SourcePins.DoesNotContain(".IoSystems", source);
        SourcePins.DoesNotContain("ConnectedNodeNames", source);
    }

    [Fact]
    public void Service_NeverRetriesAndNeverCatchesNonRecoverableException()
    {
        // Raw text: the catch-type regex needs the space between type and variable name.
        var source = RepositoryFiles.ReadSource(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Network",
            "SubnetLifecycleService.cs"
        );

        // No automatic retry loop or retry policy anywhere. (The prose "before retrying" in a
        // postcondition-failure message is human guidance, not machinery, so it is deliberately
        // not what these checks look for.)
        SourcePins.DoesNotContain("while (", source);
        SourcePins.DoesNotContain("for (", source);
        SourcePins.DoesNotContain("RetryPolicy", source);
        SourcePins.DoesNotContain("MaxRetries", source);
        SourcePins.DoesNotContain("RetryCount", source);

        // Never caught at all — an uncaught NonRecoverableException propagates straight to
        // Program.Execute's dedicated catch rather than being swallowed here.
        SourcePins.DoesNotContain("NonRecoverableException", source);

        // A broad catch would intercept fatal exceptions before the shared classifier.
        SourcePins.DoesNotContain("catch (Exception", source);
        SourcePins.DoesNotContain("catch (SystemException", source);
        SourcePins.DoesNotContain("catch (ApplicationException", source);
        Assert.DoesNotMatch(new Regex(@"catch\s*\{"), source); // bare "catch { ... }" with no type at all

        var caughtTypes = Regex
            .Matches(source, @"catch\s*\(\s*([A-Za-z0-9_.]+)")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(caughtTypes);
        Assert.All(
            caughtTypes,
            caughtType =>
                Assert.Contains(
                    caughtType,
                    new[] { "EngineeringException", "WorkerOperationException" }
                )
        );
    }
}
