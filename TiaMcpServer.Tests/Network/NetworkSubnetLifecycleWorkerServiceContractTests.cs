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
        var body = source[source.IndexOf("public static SubnetLifecycleResultInfo Update(", StringComparison.Ordinal)..source.IndexOf("public static SubnetLifecycleResultInfo Delete(", StringComparison.Ordinal)];
        var prepare = body.IndexOf("ResolveSupportedSubnet(project, subnetId)", StringComparison.Ordinal);
        var transaction = body.IndexOf("exclusiveAccess.Transaction(project, \"update_subnet\")", StringComparison.Ordinal);
        var recheck = body.IndexOf("RecheckSubnet(project, subnetId, \"update_subnet\", prepared)", StringComparison.Ordinal);
        Assert.InRange(prepare, 0, transaction - 1);
        Assert.InRange(recheck, transaction + 1, body.Length - 1);
    }

    [Fact]
    public void Lifecycle_HasNoDeviceCountOrAffectedNodeCapture()
    {
        Assert.DoesNotContain("project.Devices.Count", ServiceSource, StringComparison.Ordinal);
        Assert.DoesNotContain("CaptureAffectedNodes", ServiceSource, StringComparison.Ordinal);
        Assert.DoesNotContain("NetworkMutationVerifier", ServiceSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Update_DoesNotRejectProfibusAttributesByType()
    {
        var source = ServiceSource;
        var body = source[source.IndexOf("public static SubnetLifecycleResultInfo Update(", StringComparison.Ordinal)..source.IndexOf("public static SubnetLifecycleResultInfo Delete(", StringComparison.Ordinal)];
        Assert.DoesNotContain("ProfibusTypeIdentifier, StringComparison.Ordinal))", body, StringComparison.Ordinal);
    }

    private static string ServiceSource => File.ReadAllText(
        RepositoryFiles.Path("TiaMcpServer.OpennessWorker", "Openness", "Network", "SubnetLifecycleService.cs"));

    [Fact]
    public void Service_MapsOnlyTheTwoApprovedTypeIdentifiers()
    {
        var source = ServiceSource;
        Assert.Contains("SubnetLifecycleContract.TypeIdentifierFor(networkType)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("private const string EthernetTypeIdentifier", source, StringComparison.Ordinal);
        Assert.DoesNotContain("private const string ProfibusTypeIdentifier", source, StringComparison.Ordinal);
        Assert.Contains("WorkerFailureCategories.ValidationError", source, StringComparison.Ordinal);
        Assert.Contains("NetworkType '{networkType}' is not supported. Valid values: ", source, StringComparison.Ordinal);
        Assert.Contains("{SubnetLifecycleContract.Ethernet}, {SubnetLifecycleContract.Profibus}.", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_DeclaresTheThreeTypedEntryPoints()
    {
        var source = ServiceSource;
        Assert.Contains(
            "public static SubnetLifecycleResultInfo Create(",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "public static SubnetLifecycleResultInfo Update(",
            source,
            StringComparison.Ordinal);
        Assert.Contains(
            "public static SubnetLifecycleResultInfo Delete(",
            source,
            StringComparison.Ordinal);
        Assert.Contains("TiaPortal tiaPortal", source, StringComparison.Ordinal);
        Assert.Contains("ProjectBase project", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_RechecksTheExactSubnetAndTypeWithoutFallback()
    {
        var source = ServiceSource;
        Assert.Contains("NetworkSubnetSelection.Resolve(project, subnetId)", source, StringComparison.Ordinal);
        Assert.Contains("object.Equals(prepared.Subnet, current.Subnet)", source, StringComparison.Ordinal);
        Assert.Contains("string.Equals(prepared.NetworkType, current.NetworkType, StringComparison.Ordinal)", source, StringComparison.Ordinal);
        var lookup = RepositoryFiles.ReadSource("TiaMcpServer.OpennessWorker", "Openness", "Network", "NetworkSubnetSelection.cs");
        Assert.Contains("string.Equals(candidateId, subnetId, StringComparison.Ordinal)", lookup, StringComparison.Ordinal);
        Assert.DoesNotContain("FirstOrDefault", lookup, StringComparison.Ordinal);
        Assert.DoesNotContain("First()", lookup, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_UsesOneExclusiveAccessTransactionPerOperationWithCommitOnDisposeAfterEverySetter()
    {
        var source = ServiceSource;
        Assert.Equal(3, RepositoryFiles.CountOccurrences(source, "tiaPortal.ExclusiveAccess("));
        Assert.Equal(3, RepositoryFiles.CountOccurrences(source, "exclusiveAccess.Transaction(project,"));
        Assert.Equal(3, RepositoryFiles.CountOccurrences(source, "transaction.CommitOnDispose();"));
    }

    [Fact]
    public void Service_DeleteResolvesAndCapturesNameInsideTransactionBeforeDelete()
    {
        var deleteBody = ExtractPublicMethodBody(ServiceSource, "Delete");

        Assert.DoesNotContain("var existing =", deleteBody, StringComparison.Ordinal);
        Assert.Equal(1, RepositoryFiles.CountOccurrences(deleteBody, "RecheckSubnet("));

        var transactionIndex = deleteBody.IndexOf(
            "exclusiveAccess.Transaction(project, \"delete_subnet\")",
            StringComparison.Ordinal);
        var resolveIndex = deleteBody.IndexOf(
            "RecheckSubnet(project, subnetId, \"delete_subnet\", prepared)",
            StringComparison.Ordinal);
        var nameIndex = deleteBody.IndexOf(
            "ReadRequiredSubnetNameOrThrow(subnet, subnetId)",
            StringComparison.Ordinal);
        var deleteIndex = deleteBody.IndexOf("subnet.Delete();", StringComparison.Ordinal);
        var commitIndex = deleteBody.IndexOf("transaction.CommitOnDispose();", StringComparison.Ordinal);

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
        var commitIndex = methodBody.IndexOf("transaction.CommitOnDispose();", StringComparison.Ordinal);
        var mutatingCallIndex = methodBody.IndexOf(mutatingCall, StringComparison.Ordinal);

        Assert.True(commitIndex >= 0, "Expected 'transaction.CommitOnDispose();' in the method body.");
        Assert.True(mutatingCallIndex >= 0, $"Expected '{mutatingCall}' in the method body.");
        Assert.True(
            mutatingCallIndex < commitIndex,
            $"Expected '{mutatingCall}' (at index {mutatingCallIndex}) to occur before "
            + $"'transaction.CommitOnDispose();' (at index {commitIndex}) — a commit must never run "
            + "before the mutation it is supposed to be committing.");
    }

    [Fact]
    public void Service_SetsHighestAddressViaSetAttributeAndParsesTransmissionSpeedFromTheCurrentAttributeType()
    {
        var source = ServiceSource;
        Assert.Contains("engineeringObject.SetAttribute(\"HighestAddress\",", source, StringComparison.Ordinal);
        Assert.Contains("engineeringObject.GetAttribute(\"TransmissionSpeed\")", source, StringComparison.Ordinal);
        Assert.Contains(
            "Enum.Parse(currentValue.GetType(), transmissionSpeed, ignoreCase: false)",
            source,
            StringComparison.Ordinal);

        // Never bound to a guessed/hardcoded Siemens enum type name.
        Assert.DoesNotContain("typeof(TransmissionSpeed", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Siemens.Engineering.HW.TransmissionSpeed", source, StringComparison.Ordinal);
    }

    private static string ExtractPublicMethodBody(string source, string methodName)
    {
        var marker = $"public static SubnetLifecycleResultInfo {methodName}(";
        var declarationIndex = source.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(declarationIndex >= 0, $"Expected a declaration of '{methodName}' in SubnetLifecycleService.cs.");

        var nextMethodIndex = source.IndexOf(
            "\n    public static",
            declarationIndex + marker.Length,
            StringComparison.Ordinal);
        var nextPrivateIndex = source.IndexOf(
            "\n    private static",
            declarationIndex + marker.Length,
            StringComparison.Ordinal);
        var candidates = new[] { nextMethodIndex, nextPrivateIndex }.Where(index => index >= 0).ToArray();
        var end = candidates.Length > 0 ? candidates.Min() : source.Length;

        return source[declarationIndex..end];
    }

    [Fact]
    public void Service_NeverCallsSaveCompileOrDeletesADevice()
    {
        var source = ServiceSource;
        Assert.DoesNotContain(".Save(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Compile", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowDialog", source, StringComparison.Ordinal);
        Assert.DoesNotContain("MessageBox", source, StringComparison.Ordinal);

        // subnet.Delete() is the only Delete() call — a device is never deleted.
        Assert.Equal(1, RepositoryFiles.CountOccurrences(source, ".Delete()"));
        Assert.Contains("subnet.Delete();", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_DeleteRejectsUnreadableOrBlankNameBeforeDelete()
    {
        var source = ServiceSource;
        var deleteBody = ExtractPublicMethodBody(source, "Delete");
        var helperIndex = source.IndexOf(
            "private static string ReadRequiredSubnetNameOrThrow(",
            StringComparison.Ordinal);

        Assert.True(helperIndex >= 0);
        Assert.Contains("catch (EngineeringException exception)", source[helperIndex..], StringComparison.Ordinal);
        Assert.Contains("string.IsNullOrWhiteSpace(name)", source[helperIndex..], StringComparison.Ordinal);
        Assert.Contains("throw PostconditionFailed(", source[helperIndex..], StringComparison.Ordinal);
        Assert.DoesNotContain("capturedName = string.Empty;", deleteBody, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_DoesNotTraverseConnectionsBeforeDeletingASubnet()
    {
        var source = ServiceSource;
        Assert.DoesNotContain(".Nodes", source, StringComparison.Ordinal);
        Assert.DoesNotContain(".IoSystems", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ConnectedNodeNames", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_NeverRetriesAndNeverCatchesNonRecoverableException()
    {
        var source = ServiceSource;

        // No automatic retry loop or retry policy anywhere. (The prose "before retrying" in a
        // postcondition-failure message is human guidance, not machinery, so it is deliberately
        // not what these checks look for.)
        Assert.DoesNotContain("while (", source, StringComparison.Ordinal);
        Assert.DoesNotContain("for (", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RetryPolicy", source, StringComparison.Ordinal);
        Assert.DoesNotContain("MaxRetries", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RetryCount", source, StringComparison.Ordinal);

        // Never caught at all — an uncaught NonRecoverableException propagates straight to
        // Program.Execute's dedicated catch rather than being swallowed here.
        Assert.DoesNotContain("NonRecoverableException", source, StringComparison.Ordinal);

        // A broad catch would intercept fatal exceptions before the shared classifier.
        Assert.DoesNotContain("catch (Exception", source, StringComparison.Ordinal);
        Assert.DoesNotContain("catch (SystemException", source, StringComparison.Ordinal);
        Assert.DoesNotContain("catch (ApplicationException", source, StringComparison.Ordinal);
        Assert.DoesNotMatch(new Regex(@"catch\s*\{"), source); // bare "catch { ... }" with no type at all

        var caughtTypes = Regex.Matches(source, @"catch\s*\(\s*([A-Za-z0-9_.]+)")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(caughtTypes);
        Assert.All(caughtTypes, caughtType => Assert.Contains(caughtType, new[] { "EngineeringException", "WorkerOperationException" }));
    }
}
