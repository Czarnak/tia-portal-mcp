using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Hmi;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;
using Xunit;
using static TiaMcpServer.Contracts.Hmi.HmiWriteExecutionTargetInfo;

namespace TiaMcpServer.Tests.Hmi;

public class HmiVerificationPolicyTests
{
    [Fact]
    public async Task SameNamedObjectsInDifferentScopesAreTrusted()
    {
        var (verification, _) = await Verify(
            (Item("table", "create_tag_table"), Completed(TagTable, resulting: "Target")),
            (Item("tag", "create_tag"), Completed(Tag, resulting: "Target")),
            (
                Item("discrete", "create_alarm"),
                Completed(Alarm, resulting: "Target", alarmKind: "discrete")
            ),
            (
                Item("analog", "create_alarm"),
                Completed(Alarm, resulting: "Target", alarmKind: "analog")
            ),
            (
                Item("other-owner", "create_tag"),
                Completed(Tag, resulting: "Target", device: "Second")
            )
        );
        Assert.All(verification.Operations, o =>
            Assert.Equal(WriteVerificationChecks.Trusted, o.Check)
        );
    }

    [Fact]
    public async Task RenameMatchesActualOldAndResultingNamesOnly()
    {
        var (verification, _) = await Verify(
            (Item("old", "update_tag"), Completed(Tag, "Old", "Old")),
            (Item("same-as-argument", "update_tag"), Completed(Tag, "Requested", "Requested")),
            (
                Item("rename", "update_tag", selector: "Device"),
                Completed(Tag, "Old", "Actual", attempted: "Requested")
            ),
            (Item("actual", "update_tag", selector: "HMI"), Completed(Tag, "actual", "actual"))
        );
        Assert.Equal(
            [
                WriteVerificationChecks.Superseded,
                WriteVerificationChecks.Trusted,
                WriteVerificationChecks.Superseded,
                WriteVerificationChecks.Trusted,
            ],
            Checks(verification)
        );
    }

    [Fact]
    public async Task CaseOnlyRenameUsesOneKey()
    {
        var rename = Item("rename", "update_tag");
        var (verification, policy) = await Verify(
            (Item("create", "create_tag"), Completed(Tag, resulting: "motor")),
            (rename, Completed(Tag, "motor", "Motor"))
        );
        Assert.Equal(
            [WriteVerificationChecks.Superseded, WriteVerificationChecks.Trusted],
            Checks(verification)
        );
        Assert.Single(policy.ObjectKeys(rename, asLater: true));
    }

    [Fact]
    public async Task RenamedTableDeleteSupersedesOnlyObservedMembers()
    {
        var (verification, policy) = await Verify(
            (Item("tag", "update_tag"), Completed(Tag, "InCall")),
            (Item("elsewhere", "update_tag"), Completed(Tag, "Elsewhere")),
            (Item("rename", "update_tag_table"), Completed(TagTable, "Before", "After")),
            (Item("delete", "delete_tag_table"), Completed(TagTable, "After", removes: ["InCall"]))
        );
        Assert.Equal(
            [
                WriteVerificationChecks.Superseded,
                WriteVerificationChecks.Trusted,
                WriteVerificationChecks.Superseded,
                WriteVerificationChecks.Trusted,
            ],
            Checks(verification)
        );
        Assert.Equal(["InCall", "Elsewhere"], policy.TagCandidates().Select(c => c.TagName));
    }

    [Fact]
    public async Task DeleteThenRecreateSupersedesEarlierIdentity()
    {
        var (verification, policy) = await Verify(
            (Item("delete", "delete_tag"), Completed(Tag, "X")),
            (Item("create", "create_tag"), Completed(Tag, resulting: "x"))
        );
        Assert.Equal(
            [WriteVerificationChecks.Superseded, WriteVerificationChecks.Trusted],
            Checks(verification)
        );
        Assert.Equal("x", Assert.Single(policy.TagCandidates()).TagName);
    }

    [Theory]
    [InlineData(TagTable, null, null)]
    [InlineData(TagTable, null, "Before")]
    [InlineData(Tag, null, null)]
    [InlineData(Tag, null, "Before")]
    [InlineData(Alarm, "discrete", null)]
    [InlineData(Alarm, "analog", "Before")]
    public async Task UnreadableResultingNameFallsBackToTheAttemptedName(
        string kind,
        string? alarmKind,
        string? original
    )
    {
        var (verification, _) = await Verify(
            (
                Item("write", original is null ? "create_tag" : "update_tag"),
                Completed(kind, original, alarmKind: alarmKind, attempted: "Target")
            ),
            (Item("later", "delete_tag"), Completed(kind, "target", alarmKind: alarmKind))
        );
        Assert.Equal(
            [WriteVerificationChecks.Superseded, WriteVerificationChecks.Trusted],
            Checks(verification)
        );
    }

    [Fact]
    public async Task TableDeleteSupersedesTagsWhoseResultingNameWasUnreadable()
    {
        var (verification, policy) = await Verify(
            (Item("create", "create_tag"), Completed(Tag, attempted: "Created")),
            (Item("rename", "update_tag"), Completed(Tag, "Before", attempted: "Renamed")),
            (
                Item("delete", "delete_tag_table"),
                Completed(TagTable, "Table", removes: ["Created", "Renamed"])
            )
        );
        Assert.Equal(
            [
                WriteVerificationChecks.Superseded,
                WriteVerificationChecks.Superseded,
                WriteVerificationChecks.Trusted,
            ],
            Checks(verification)
        );
        Assert.Equal(["Created", "Renamed"], policy.TagCandidates().Select(c => c.TagName));
    }

    [Theory]
    [InlineData(HmiWriteExecutionInfo.None, false)]
    [InlineData(HmiWriteExecutionInfo.Possible, true)]
    public async Task FailedTargetCanSupersedeOnlyIfMutationWasPossible(
        string mutation,
        bool superseded
    )
    {
        var failure = WorkerCallResult.Fail(
            "target_not_found",
            "Text culture 'zu-ZA' was not found."
        ) with
        {
            HmiWriteExecution = Evidence(
                Tag,
                "X",
                resulting: superseded ? "Renamed" : null,
                mutation: mutation
            ),
            HmiWriteOutcome = new()
            {
                ObjectName = "Renamed",
                AppliedProperties = superseded ? ["Name"] : [],
                FailedProperty = "Comment",
            },
        };
        var (verification, _) = await Verify(
            (Item("first", "update_tag"), Completed(Tag, "X", "X")),
            (Item("later", "update_tag"), failure)
        );
        var result = Assert.Single(verification.Operations);
        Assert.Equal(
            superseded ? WriteVerificationChecks.Superseded : WriteVerificationChecks.Trusted,
            result.Check
        );
        if (superseded)
            Assert.Contains(
                "the later operation failed and may have changed the object",
                result.Message
            );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnavailableEvidenceUsesCompatibleOwnerOnly(bool sent)
    {
        var failure = WorkerCallResult.Fail("worker_timeout", "No response.") with
        {
            DispatchState = sent ? WorkerDispatchState.Sent : WorkerDispatchState.NotSent,
        };
        var (verification, _) = await Verify(
            (Item("target", "update_tag"), Completed(Tag, "X", "X")),
            (Item("different", "update_tag"), Completed(Tag, "X", "X", device: "Second")),
            (Item("later", "update_tag", selector: "Device", tagName: "X"), failure)
        );
        Assert.Equal(
            [
                sent ? WriteVerificationChecks.Superseded : WriteVerificationChecks.Trusted,
                WriteVerificationChecks.Trusted,
            ],
            Checks(verification)
        );
    }

    private static async Task<(WriteVerification, HmiVerificationPolicy)> Verify(
        params (HmiWriteOperationRequest Item, WorkerCallResult Result)[] steps
    )
    {
        var policy = new HmiVerificationPolicy();
        foreach (var (item, result) in steps)
            policy.Record(item, result);
        var batch = StructuredOperationBatch.FromItems(
            steps
                .Select(s =>
                    s.Result.Success
                        ? new StructuredOperationItem(
                            s.Item.OperationId,
                            s.Item.Operation,
                            OperationBatchStatus.Succeeded,
                            null,
                            null,
                            null,
                            null,
                            []
                        )
                        : HmiWritePayloadContract.Project(s.Item, s.Result)
                )
                .ToArray()
        );
        var verification = await new TrustedWriteVerifier<HmiWriteOperationRequest>(
            policy.Items,
            policy
        ).VerifyAsync(batch);
        Assert.True(verification.Success);
        Assert.Equal(
            steps.Where(s => s.Result.Success).Select(s => s.Item.OperationId),
            verification.Operations.Select(o => o.OperationId)
        );
        return (verification, policy);
    }

    private static string[] Checks(WriteVerification verification) =>
        verification.Operations.Select(o => o.Check).ToArray();

    private static HmiWriteOperationRequest Item(
        string id,
        string operation,
        string? selector = null,
        string? tagName = null
    ) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            HmiName = selector,
            TagName = tagName,
        };

    private static WorkerCallResult Completed(
        string kind,
        string? original = null,
        string? resulting = null,
        string? alarmKind = null,
        string? attempted = null,
        string device = "Device",
        string[]? removes = null
    ) =>
        WorkerCallResult.Ok("{}") with
        {
            HmiWriteExecution = Evidence(
                kind,
                original,
                resulting,
                alarmKind,
                attempted,
                device,
                removes
            ),
        };

    private static HmiWriteExecutionInfo Evidence(
        string kind,
        string? original = null,
        string? resulting = null,
        string? alarmKind = null,
        string? attempted = null,
        string device = "Device",
        string[]? removes = null,
        string mutation = HmiWriteExecutionInfo.Possible
    ) =>
        new()
        {
            MutationState = mutation,
            AffectedTagNames = removes?.ToList() ?? [],
            Target = new()
            {
                DeviceName = device,
                SoftwareName = "HMI",
                Kind = kind,
                AlarmKind = alarmKind,
                OriginalName = original,
                AttemptedName = attempted,
                ResultingName = resulting,
            },
        };
}
