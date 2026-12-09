using System.Text.Json;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Safety.Pipeline;

public sealed class WriteExecutionTests
{
    private const string Ack = FakeWriteDomain.AcknowledgeGuard;
    private const string Block = FakeWriteDomain.BlockGuard;
    private const string Info = FakeWriteDomain.InfoGuard;

    private static readonly string[] ApplyA =
    {
        "validate",
        "plan",
        "guards",
        "mutate:a",
        "project:a",
        "verify",
        "compose",
    };

    private readonly FakeWriteBindingGate _gate = new() { AccessMode = McpAccessMode.Full };
    private readonly FakeWriteDomain _domain;
    private readonly RecordingAuditSink _audit;
    private readonly WriteExecution _execution;

    public WriteExecutionTests()
    {
        _domain = new FakeWriteDomain(_gate);
        _audit = new RecordingAuditSink(_gate);
        _execution = new WriteExecution(
            _gate,
            _audit,
            FakeWriteDomain.Catalog,
            new SteppingTimeProvider(TimeSpan.FromMilliseconds(7))
        );
    }

    [Theory]
    [InlineData(McpAccessMode.Full, "policy")]
    [InlineData(McpAccessMode.ReadWrite, "none")]
    public async Task Apply_DomainOptsOut_DoesNotCallPlanAsync(
        McpAccessMode mode,
        string confirmationBy
    )
    {
        _gate.AccessMode = mode;
        _domain.PlanBeforeApply = false;
        _domain.ThrowOnCall = "plan";
        if (mode == McpAccessMode.ReadWrite)
            _domain.DirectPreparationOverride = (_, _) =>
                throw new InvalidOperationException("Read-write must not use policy preparation.");

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.True(doc.GetProperty("success").GetBoolean());
        Assert.Equal(
            new[] { "validate", "mutate:a", "project:a", "verify", "compose" },
            _domain.Calls
        );
        Assert.Empty(doc.GetProperty("effects").EnumerateArray());
        var audit = Assert.Single(_audit.Records);
        Assert.Equal(confirmationBy, audit.Confirmation.By);
        Assert.Equal("not_requested", audit.Confirmation.Outcome);
        AssertAuditedInsideLease();
    }

    [Theory]
    [InlineData("ready", WritePhases.Applied, null)]
    [InlineData("error", WritePhases.Error, WorkerFailureCategories.ProtocolError)]
    [InlineData("block", WritePhases.Blocked, WorkerFailureCategories.GuardBlocked)]
    public async Task FullDirectApply_PreparationRunsInsideLeaseAndControlsAdmission(
        string preparation,
        string phase,
        string? category
    )
    {
        ProjectBindingSnapshot? validated = null;
        _domain.PlanBeforeApply = false;
        _domain.ThrowOnCall = "plan";
        _domain.ValidateBoundOverride = binding =>
        {
            Assert.True(_gate.LeaseActive);
            validated = binding;
            _domain.Calls.Add("validate bound");
            return null;
        };
        _domain.DirectPreparationOverride = (binding, _) =>
        {
            Assert.True(_gate.LeaseActive);
            Assert.Same(validated, binding);
            _domain.Calls.Add("prepare");
            return Task.FromResult(
                preparation switch
                {
                    "error" => new DirectApplyPreparation(
                        new(WorkerFailureCategories.ProtocolError, "Probe refused."),
                        []
                    ),
                    "block" => new DirectApplyPreparation(
                        null,
                        [new(Block, "a", "Destination occupied.")]
                    ),
                    _ => new DirectApplyPreparation(null, [new(Ack, "a", "Discard change.")]),
                }
            );
        };
        _audit.OnAppend = () => _domain.Calls.Add("audit");

        var (result, doc) = await RunAsync([Item("a")]);

        var admitted = category is null;
        AssertOutcome(result, doc, phase, isError: !admitted, category: category);
        Assert.Equal(admitted, doc.GetProperty("success").GetBoolean());
        Assert.Equal(
            admitted
                ? new[]
                {
                    "validate",
                    "validate bound",
                    "prepare",
                    "mutate:a",
                    "project:a",
                    "verify",
                    "compose",
                    "audit",
                }
                : new[] { "validate", "validate bound", "prepare", "compose", "audit" },
            _domain.Calls
        );
        Assert.Empty(doc.GetProperty("effects").EnumerateArray());
        var audit = Assert.Single(_audit.Records);
        Assert.Equal(2, audit.RecordVersion);
        Assert.Equal(
            new WriteAuditConfirmation(admitted ? "policy" : "none", "not_requested"),
            audit.Confirmation
        );
        Assert.Equal(doc.GetRawText(), audit.ResponseText);
        Assert.Equal(
            "sha256:" + ContentHashRules.Sha256Hex(audit.ResponseText),
            audit.ResponseHash
        );
        var item = Assert.Single(audit.Items);
        Assert.Null(item.Target);
        Assert.Empty(item.Preconditions);
        Assert.Null(item.ResolvedOperation);
        Assert.Equal(
            admitted ? OperationBatchStatus.Succeeded : OperationBatchStatus.Skipped,
            item.Status
        );
        if (admitted)
        {
            Assert.NotNull(item.DurationMs);
            var guard = Assert.Single(audit.Guards);
            Assert.Equal(Ack, guard.Id);
            Assert.True(guard.Acknowledged);
            Assert.Equal(GuardSatisfactions.Policy, guard.SatisfiedBy);
        }
        else
        {
            Assert.Null(item.DurationMs);
            if (preparation == "block")
                Assert.Null(Assert.Single(audit.Guards).SatisfiedBy);
            else
                Assert.Empty(audit.Guards);
        }
        AssertAuditedInsideLease();
    }

    [Fact]
    public async Task FullDirectApply_CancelledPreparationIsAuditedWithoutDispatch()
    {
        using var cancellation = new CancellationTokenSource();
        _domain.PlanBeforeApply = false;
        _domain.DirectPreparationOverride = (_, token) =>
        {
            Assert.Equal(cancellation.Token, token);
            cancellation.Cancel();
            return Task.FromResult(DirectApplyPreparation.Ready);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _execution.RunAsync(_domain, Call([Item("a")]), cancellationToken: cancellation.Token)
        );

        Assert.Equal(0, _domain.MutationCount);
        var audit = Assert.Single(_audit.Records);
        Assert.Equal(new WriteAuditConfirmation("none", "not_requested"), audit.Confirmation);
        var item = Assert.Single(audit.Items);
        Assert.Equal(OperationBatchStatus.Skipped, item.Status);
        Assert.Null(item.DurationMs);
        AssertAuditedInsideLease();
    }

    [Fact]
    public async Task DryRun_DomainOptsOut_StillPlans()
    {
        _domain.PlanBeforeApply = false;
        _domain.DirectPreparationOverride = (_, _) =>
            throw new InvalidOperationException("Preview must not prepare apply.");

        var (result, doc) = await RunAsync(
            new[] { Item("a", guards: new[] { Info }) },
            dryRun: true
        );

        AssertOutcome(result, doc, WritePhases.Preview, isError: false, category: null);
        Assert.Equal(new[] { "validate", "plan", "guards", "compose" }, _domain.Calls);
        Assert.Single(doc.GetProperty("effects").EnumerateArray());
        Assert.Equal(Info, GuardById(doc, Info).GetProperty("id").GetString());
    }

    [Fact]
    public async Task PromptingCall_DomainOptsOut_StillPlans()
    {
        _gate.AccessMode = McpAccessMode.ReadWrite;
        _domain.PlanBeforeApply = false;
        _domain.DirectPreparationOverride = (_, _) =>
            throw new InvalidOperationException("Prompting must use the planned path.");
        _domain.ConfirmsCallOverride = _ => true;
        var prompts = 0;
        var confirmation = new UserConfirmation(
            true,
            (request, _) =>
            {
                Assert.Contains("delete target-a", request.Message);
                Assert.Equal(0, _domain.MutationCount);
                prompts++;
                return ValueTask.FromResult(
                    new ElicitResult
                    {
                        Action = "accept",
                        Content = new Dictionary<string, JsonElement>
                        {
                            ["confirm"] = JsonSerializer.SerializeToElement(true),
                        },
                    }
                );
            },
            TimeSpan.FromSeconds(1)
        );

        var result = await _execution.RunAsync(
            _domain,
            Call(new[] { Item("a") }),
            new(confirmation)
        );

        Assert.False(result.IsError == true);
        Assert.Equal(1, prompts);
        Assert.Equal(
            new[]
            {
                "validate",
                "plan",
                "guards",
                "plan",
                "guards",
                "mutate:a",
                "project:a",
                "verify",
                "compose",
            },
            _domain.Calls
        );
        Assert.Equal("client", Assert.Single(_audit.Records).Confirmation.By);
    }

    [Fact]
    public async Task Apply_NoPlan_ItemsRunInOrderAndStopAtFirstFailure()
    {
        _domain.PlanBeforeApply = false;

        var (result, doc) = await RunAsync(
            new[]
            {
                Item("a"),
                Item("b", dependsOn: "a", failWith: WorkerFailureCategories.WorkerOperationFailed),
                Item("c"),
            }
        );

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.False(doc.GetProperty("success").GetBoolean());
        Assert.Equal(
            new[]
            {
                "validate",
                "mutate:a",
                "project:a",
                "mutate:b",
                "project:b",
                "verify",
                "compose",
            },
            _domain.Calls
        );
        Assert.Equal(
            new[]
            {
                OperationBatchStatus.Succeeded,
                OperationBatchStatus.Failed,
                OperationBatchStatus.Skipped,
            },
            Strings(doc.GetProperty("batch").GetProperty("operations"), "status")
        );
    }

    [Theory]
    [InlineData(WorkerFailureCategories.GuardBlocked, false)]
    [InlineData(WorkerFailureCategories.GuardBlocked, true)]
    [InlineData(WorkerFailureCategories.StateChanged, false)]
    [InlineData(WorkerFailureCategories.StateChanged, true)]
    [InlineData(WorkerFailureCategories.TargetNotFound, false)]
    [InlineData(WorkerFailureCategories.TargetNotFound, true)]
    public async Task PartialWrite_PreconditionRefusalWithoutOutcome_NotCountedAsMutated(
        string category,
        bool earlierSuccess
    )
    {
        _domain.PlanBeforeApply = false;
        var items = new List<FakeWriteItem>();
        if (earlierSuccess)
            items.Add(Item("a"));
        items.Add(Item("b", failWith: category));
        items.Add(Item("c"));

        var (result, doc) = await RunAsync(items);

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        var failed = doc.GetProperty("batch").GetProperty("operations")[earlierSuccess ? 1 : 0];
        Assert.Equal(category, failed.GetProperty("failure").GetProperty("category").GetString());
        Assert.DoesNotContain(
            WriteExecution.PartialWriteMessage,
            Strings(failed.GetProperty("warnings"))
        );
        if (earlierSuccess)
        {
            Assert.Equal(
                WriteExecution.PartialWriteNotMutatedMessage,
                GuardById(doc, WriteGuardCatalog.PartialWriteGuardId)
                    .GetProperty("message")
                    .GetString()
            );
        }
        else
        {
            Assert.Empty(doc.GetProperty("guards").EnumerateArray());
        }
    }

    [Fact]
    public async Task PartialWrite_PreconditionRefusalWithOutcome_CountedAsMutated()
    {
        _domain.PlanBeforeApply = false;
        _domain.FailureOutcome = JsonSerializer.SerializeToElement(new { changed = true });

        var (_, doc) = await RunAsync(
            new[] { Item("a", failWith: WorkerFailureCategories.TargetNotFound), Item("b") }
        );

        Assert.Equal(
            WriteExecution.PartialWriteMessage,
            GuardById(doc, WriteGuardCatalog.PartialWriteGuardId).GetProperty("message").GetString()
        );
    }

    [Theory]
    [InlineData(WorkerFailureCategories.StateChanged)]
    [InlineData(WorkerFailureCategories.TargetNotFound)]
    public async Task PartialWrite_ExplicitMutationEvidence_OverridesPreconditionCategory(
        string category
    )
    {
        _domain.PlanBeforeApply = false;
        _domain.MutationEvidenceOverride = (_, _) => true;

        var (_, doc) = await RunAsync(new[] { Item("a", failWith: category), Item("b") });

        Assert.Contains(
            doc.GetProperty("guards").EnumerateArray(),
            guard => guard.GetProperty("message").GetString() == WriteExecution.PartialWriteMessage
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartialWrite_ExplicitNoMutationEvidence_OverridesFailureCategory(
        bool earlierSuccess
    )
    {
        _domain.PlanBeforeApply = false;
        _domain.MutationEvidenceOverride = (_, _) => false;
        var items = new List<FakeWriteItem>();
        if (earlierSuccess)
            items.Add(Item("a"));
        items.Add(Item("b", failWith: WorkerFailureCategories.WorkerOperationFailed));
        items.Add(Item("c"));

        var (_, doc) = await RunAsync(items);

        Assert.DoesNotContain(
            doc.GetProperty("guards").EnumerateArray(),
            guard => guard.GetProperty("message").GetString() == WriteExecution.PartialWriteMessage
        );
        if (earlierSuccess)
            Assert.Equal(
                WriteExecution.PartialWriteNotMutatedMessage,
                GuardById(doc, WriteGuardCatalog.PartialWriteGuardId)
                    .GetProperty("message")
                    .GetString()
            );
        else
            Assert.Empty(doc.GetProperty("guards").EnumerateArray());
    }

    [Fact]
    public async Task DefaultDomain_StillPlansOnApply()
    {
        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.Equal(ApplyA, _domain.Calls);
    }

    [Fact]
    public async Task EmptyCall_IsRejectedBeforeTheGate()
    {
        var (result, doc) = await RunAsync(Array.Empty<FakeWriteItem>());

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.ValidationError
        );
        Assert.Equal(0, _gate.GateCalls);
        Assert.Equal(new[] { "compose" }, _domain.Calls);
        AssertAuditedOutsideLease();
    }

    [Fact]
    public async Task DuplicateOperationIds_AreRejectedBeforeTheGate()
    {
        var (result, doc) = await RunAsync(new[] { Item("a"), Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.ValidationError
        );
        Assert.Contains("'a'", ErrorMessage(doc));
        Assert.Equal(0, _gate.GateCalls);
        Assert.Equal(new[] { "compose" }, _domain.Calls);
    }

    [Fact]
    public async Task DuplicateOversizedOperationId_IsRejectedWithoutEcho()
    {
        var id = new string('o', 300);

        var (result, doc) = await RunAsync(new[] { Item(id), Item(id) });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.ValidationError
        );
        Assert.Equal("Each operationId must be at most 256 characters.", ErrorMessage(doc));
        Assert.DoesNotContain(id, doc.GetRawText());
    }

    [Fact]
    public async Task MoreThanFiftyItems_IsRejectedAtEntry()
    {
        var (result, doc) = await RunAsync(
            Enumerable.Range(0, 51).Select(i => Item($"id{i}")).ToArray()
        );

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.ValidationError
        );
        Assert.Equal(
            "Batch exceeds the maximum of 50 operations (received 51).",
            ErrorMessage(doc)
        );
        Assert.Equal(new[] { "compose" }, _domain.Calls);
    }

    [Fact]
    public async Task NullItemOrBlankOperationId_IsRejectedBeforeTheGate()
    {
        var (nullResult, nullDoc) = await RunAsync(new[] { Item("a"), null! });
        AssertOutcome(
            nullResult,
            nullDoc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.ValidationError
        );
        Assert.Equal("Batch contains a null operation.", ErrorMessage(nullDoc));

        var blank = new WriteExecutionTests();
        var (blankResult, blankDoc) = await blank.RunAsync(new[] { Item(" ") });
        AssertOutcome(
            blankResult,
            blankDoc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.ValidationError
        );
        Assert.Equal("Each operation requires a unique operationId.", ErrorMessage(blankDoc));

        Assert.Equal(0, _gate.GateCalls + blank._gate.GateCalls);
        Assert.Equal(new[] { "compose" }, _domain.Calls);
        Assert.Equal(new[] { "compose" }, blank._domain.Calls);
    }

    [Fact]
    public async Task DomainValidation_KeepsItsCategory()
    {
        _domain.Validation = WriteValidation.Invalid(
            WorkerFailureCategories.AccessDenied,
            "Read-only session."
        );

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.AccessDenied
        );
        Assert.Equal("Read-only session.", ErrorMessage(doc));
        Assert.Equal(0, _gate.GateCalls);
        Assert.Equal(new[] { "validate", "compose" }, _domain.Calls);
    }

    [Theory]
    [InlineData(WorkerFailureCategories.WorkerTimeout, false)]
    [InlineData(WorkerFailureCategories.WorkerTimeout, true)]
    [InlineData(WorkerFailureCategories.WorkerCrashed, false)]
    [InlineData(WorkerFailureCategories.WorkerCrashed, true)]
    [InlineData(WorkerFailureCategories.PortalLost, false)]
    [InlineData(WorkerFailureCategories.PortalLost, true)]
    [InlineData(WorkerFailureCategories.ProtocolError, false)]
    [InlineData(WorkerFailureCategories.ProtocolError, true)]
    [InlineData(WorkerFailureCategories.BindingConflict, false)]
    [InlineData(null, false)]
    public async Task GateFailure_StopsBeforePlanning_WithItsCategory(string? category, bool dryRun)
    {
        _gate.GateResult = new WorkerCallResult(
            false,
            string.Empty,
            "No verified binding.",
            category,
            []
        );

        var (result, doc) = await RunAsync(new[] { Item("a") }, dryRun);

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            category ?? WorkerFailureCategories.BindingConflict
        );
        Assert.Equal("No verified binding.", ErrorMessage(doc));
        Assert.Equal(0, _gate.LeaseCalls);
        Assert.Equal(0, _domain.MutationCount);
        Assert.Equal(new[] { "validate", "compose" }, _domain.Calls);
        Assert.Equal(doc.GetRawText(), Assert.Single(_audit.Records).ResponseText);
        AssertAuditedOutsideLease();
    }

    [Fact]
    public async Task RefusedLease_StopsBeforePlanning_WithTheLeaseCategory()
    {
        _gate.LeaseRefusal = new WriteToolError(
            WorkerFailureCategories.BindingConflict,
            "Binding changed."
        );

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.BindingConflict
        );
        Assert.Equal("Binding changed.", ErrorMessage(doc));
        Assert.Equal(1, _gate.GateCalls);
        Assert.Equal(new[] { "validate", "compose" }, _domain.Calls);
        AssertAuditedOutsideLease();
    }

    [Fact]
    public async Task RebindBetweenGateAndLease_IsRefusedBeforeTheLease()
    {
        var rebound = FakeWriteBindingGate.Snapshot(
            ProjectBindingSnapshot.VerifiedState,
            "binding-2",
            4,
            @"C:\Projects\Other\Other.ap21"
        );
        _gate.OnGate = gate => gate.CurrentBinding = rebound;

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.BindingConflict
        );
        Assert.Equal(0, _gate.LeaseCalls);
        Assert.Equal(new[] { "validate", "compose" }, _domain.Calls);
        Assert.Equal("binding-2", _audit.Records[0].Binding!.BindingId);
        AssertAuditedOutsideLease();
    }

    [Theory]
    [InlineData(FakeWriteBindingGate.ProjectPath)]
    [InlineData("c:/projects/fake/fake.ap21")]
    public async Task GateThatVerifiesTheStartupBinding_PinsTheVerifiedSnapshot(string verifiedPath)
    {
        _gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
            ProjectBindingSnapshot.ConfiguredUnverifiedState,
            "binding-0",
            1,
            FakeWriteBindingGate.ProjectPath
        );
        _gate.OnGate = gate =>
            gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
                ProjectBindingSnapshot.VerifiedState,
                "binding-1",
                2,
                verifiedPath
            );

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.Equal(ApplyA, _domain.Calls);
        Assert.Equal("binding-1", _gate.LeasedBinding!.BindingId);
        Assert.Equal(2, _audit.Records[0].Binding!.Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task GateThatVerifiesStartupBinding_RejectsUnexpectedRevision(long revision)
    {
        _gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
            ProjectBindingSnapshot.ConfiguredUnverifiedState,
            "binding-0",
            1,
            FakeWriteBindingGate.ProjectPath
        );
        _gate.OnGate = gate =>
            gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
                ProjectBindingSnapshot.VerifiedState,
                "binding-1",
                revision,
                FakeWriteBindingGate.ProjectPath
            );

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.BindingConflict
        );
        Assert.Equal(0, _gate.LeaseCalls);
        Assert.Equal(new[] { "validate", "compose" }, _domain.Calls);
        AssertAuditedOutsideLease();
    }

    [Theory]
    [InlineData(ProjectBindingSnapshot.UnboundState)]
    [InlineData(ProjectBindingSnapshot.InvalidatedState)]
    public async Task GateThatVerifiesAnUnconfiguredBinding_IsRefused(string state)
    {
        _gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
            state,
            "binding-0",
            1,
            FakeWriteBindingGate.ProjectPath
        );
        _gate.OnGate = gate =>
            gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
                ProjectBindingSnapshot.VerifiedState,
                "binding-1",
                2,
                FakeWriteBindingGate.ProjectPath
            );

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.BindingConflict
        );
        Assert.Equal(0, _gate.LeaseCalls);
        Assert.Equal(new[] { "validate", "compose" }, _domain.Calls);
        AssertAuditedOutsideLease();
    }

    [Theory]
    [InlineData("state")]
    [InlineData("path")]
    [InlineData("worker")]
    [InlineData("generation")]
    [InlineData("portal")]
    public async Task VerifiedBindingIdentityChange_IsRefusedBeforeTheLease(string changed)
    {
        var before = _gate.CurrentBinding;
        _gate.OnGate = gate =>
            gate.CurrentBinding = new ProjectBindingSnapshot(
                changed == "state" ? ProjectBindingSnapshot.InvalidatedState : before.State,
                before.BindingId,
                before.Revision,
                changed == "path" ? @"C:\Projects\Other\Other.ap21" : before.ProjectPath,
                changed == "worker" ? "session-2" : before.WorkerSessionId,
                changed == "generation" ? before.SessionGeneration + 1 : before.SessionGeneration,
                changed == "portal" ? 4243 : before.PortalProcessId,
                null
            );

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.BindingConflict
        );
        Assert.Equal(0, _gate.LeaseCalls);
        Assert.Equal(new[] { "validate", "compose" }, _domain.Calls);
        AssertAuditedOutsideLease();
    }

    [Fact]
    public async Task GateThatVerifiesADifferentProject_IsRefused()
    {
        _gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
            ProjectBindingSnapshot.ConfiguredUnverifiedState,
            "binding-0",
            1,
            FakeWriteBindingGate.ProjectPath
        );
        _gate.OnGate = gate =>
            gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
                ProjectBindingSnapshot.VerifiedState,
                "binding-1",
                2,
                @"C:\Projects\Other\Other.ap21"
            );

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.BindingConflict
        );
        Assert.Equal(0, _gate.LeaseCalls);
        Assert.Equal(new[] { "validate", "compose" }, _domain.Calls);
    }

    [Fact]
    public async Task PlanFailure_MutatesNothing()
    {
        _domain.PlanFailure = new WriteToolError(
            WorkerFailureCategories.TargetNotFound,
            "No such target."
        );

        var (result, doc) = await RunAsync(new[] { Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.TargetNotFound
        );
        Assert.Equal(new[] { "validate", "plan", "compose" }, _domain.Calls);
        AssertAuditedInsideLease();
    }

    [Fact]
    public async Task NullItemPlan_Throws_AndIsAudited()
    {
        _domain.ReturnNullPlan = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.RunAsync(_domain, Call(new[] { Item("a") }))
        );

        Assert.Equal(new[] { "validate", "plan" }, _domain.Calls);
        var record = Assert.Single(_audit.Records);
        Assert.Equal(WritePhases.Error, record.Phase);
        AssertAuditedInsideLease();
    }

    [Fact]
    public async Task DryRun_ReportsEffectsAndGuards_AndMutatesNothing()
    {
        _gate.AccessMode = McpAccessMode.ReadWrite;
        var (result, doc) = await RunAsync(
            new[] { Item("a", guards: new[] { Ack, Info }), Item("b") },
            dryRun: true
        );

        AssertOutcome(result, doc, WritePhases.Preview, isError: false, category: null);
        Assert.True(doc.GetProperty("success").GetBoolean());
        Assert.Equal(new[] { "validate", "plan", "guards", "compose" }, _domain.Calls);
        Assert.Equal(new[] { "a", "b" }, Strings(doc.GetProperty("effects"), "operationId"));
        var guard = GuardById(doc, Ack);
        Assert.False(guard.GetProperty("acknowledged").GetBoolean());
        Assert.Equal(JsonValueKind.Null, doc.GetProperty("batch").ValueKind);
        Assert.Equal(new[] { $"{Info} on target-a." }, Strings(doc.GetProperty("warnings")));
        Assert.All(_audit.Records[0].Guards, g => Assert.Null(g.SatisfiedBy));
    }

    [Fact]
    public async Task UnacknowledgedGuard_IsBlocked()
    {
        _gate.AccessMode = McpAccessMode.ReadWrite;
        var (result, doc) = await RunAsync(new[] { Item("a", guards: new[] { Ack }) });

        AssertOutcome(
            result,
            doc,
            WritePhases.Blocked,
            isError: true,
            WorkerFailureCategories.AccessDenied
        );
        Assert.Equal(new[] { "validate", "plan", "guards", "compose" }, _domain.Calls);
        Assert.False(GuardById(doc, Ack).GetProperty("acknowledged").GetBoolean());
        Assert.Null(Assert.Single(_audit.Records[0].Guards).SatisfiedBy);
    }

    [Fact]
    public async Task AcknowledgedGuard_IsApplied_AndAuditedAsSatisfiedByPolicy()
    {
        var (result, doc) = await RunAsync(new[] { Item("a", guards: new[] { Ack }) });

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.True(doc.GetProperty("success").GetBoolean());
        Assert.Equal(ApplyA, _domain.Calls);
        Assert.True(GuardById(doc, Ack).GetProperty("acknowledged").GetBoolean());
        Assert.Equal(
            GuardSatisfactions.Policy,
            Assert.Single(_audit.Records[0].Guards).SatisfiedBy
        );
    }

    [Fact]
    public async Task BlockGuard_RefusesDespiteAcknowledgements()
    {
        var (result, doc) = await RunAsync(new[] { Item("a", guards: new[] { Ack, Block }) });

        AssertOutcome(
            result,
            doc,
            WritePhases.Blocked,
            isError: true,
            WorkerFailureCategories.GuardBlocked
        );
        Assert.Equal(new[] { "validate", "plan", "guards", "compose" }, _domain.Calls);
        Assert.Equal(0, _domain.MutationCount);
        Assert.Contains(Block, ErrorMessage(doc));
    }

    [Fact]
    public async Task InfoGuard_LandsInWarnings_AndDoesNotStopTheWrite()
    {
        var (result, doc) = await RunAsync(new[] { Item("a", guards: new[] { Info }) });

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.Equal(new[] { $"{Info} on target-a." }, Strings(doc.GetProperty("warnings")));
        Assert.Equal(ApplyA, _domain.Calls);
    }

    [Fact]
    public async Task FailedMiddleItem_StopsTheCall_WithPartialWriteGuard_AndStillVerifies()
    {
        var (result, doc) = await RunAsync(
            new[]
            {
                Item("a"),
                Item("b", failWith: WorkerFailureCategories.WorkerOperationFailed),
                Item("c"),
            }
        );

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.False(doc.GetProperty("success").GetBoolean());
        var operations = doc.GetProperty("batch").GetProperty("operations");
        Assert.Equal(
            new[]
            {
                OperationBatchStatus.Succeeded,
                OperationBatchStatus.Failed,
                OperationBatchStatus.Skipped,
            },
            Strings(operations, "status")
        );
        Assert.Contains(
            WriteExecution.PartialWriteMessage,
            Strings(operations[1].GetProperty("warnings"))
        );
        var partial = GuardById(doc, WriteGuardCatalog.PartialWriteGuardId);
        Assert.Equal("b", partial.GetProperty("operationId").GetString());
        Assert.Equal(WriteGuardSeverities.Info, partial.GetProperty("severity").GetString());
        Assert.Contains(WriteExecution.PartialWriteMessage, Strings(doc.GetProperty("warnings")));
        Assert.Equal(
            new[]
            {
                "validate",
                "plan",
                "guards",
                "mutate:a",
                "project:a",
                "mutate:b",
                "project:b",
                "verify",
                "compose",
            },
            _domain.Calls
        );
        Assert.Equal(2, doc.GetProperty("verification").GetProperty("mutationCount").GetInt32());
    }

    [Fact]
    public async Task EngineeringRejectedItem_CarriesTheSiemensErrorOnThatItemOnly()
    {
        _domain.FailureEngineeringError = new EngineeringErrorInfo
        {
            Type = "EngineeringTargetInvocationException",
            Message = "Siemens says no.",
            Inner =
            {
                new EngineeringInnerErrorInfo
                {
                    Type = "InvalidOperationException",
                    Message = "deeper",
                },
            },
        };

        var (result, doc) = await RunAsync(
            new[]
            {
                Item("a"),
                Item("b", failWith: WorkerFailureCategories.EngineeringRejected),
                Item("c"),
            }
        );

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        var operations = doc.GetProperty("batch").GetProperty("operations");
        Assert.False(
            operations[0].TryGetProperty("failure", out var succeeded)
                && succeeded.ValueKind != JsonValueKind.Null
        );
        var failure = operations[1].GetProperty("failure");
        Assert.Equal("engineering_rejected", failure.GetProperty("category").GetString());
        var error = failure.GetProperty("engineeringError");
        Assert.Equal("EngineeringTargetInvocationException", error.GetProperty("type").GetString());
        Assert.Equal("Siemens says no.", error.GetProperty("message").GetString());
        var inner = Assert.Single(error.GetProperty("inner").EnumerateArray());
        Assert.Equal("InvalidOperationException", inner.GetProperty("type").GetString());
        Assert.Equal("deeper", inner.GetProperty("message").GetString());
        Assert.Equal(OperationBatchStatus.Skipped, operations[2].GetProperty("status").GetString());
    }

    [Fact]
    public async Task FailureWithoutSiemensEvidence_OmitsTheEngineeringErrorMember()
    {
        var (_, doc) = await RunAsync(
            new[] { Item("a", failWith: WorkerFailureCategories.WorkerOperationFailed) }
        );

        var failure = doc.GetProperty("batch").GetProperty("operations")[0].GetProperty("failure");
        Assert.False(failure.TryGetProperty("engineeringError", out _));
    }

    [Fact]
    public async Task HostSideRejection_NeverCarriesAnEngineeringError()
    {
        _domain.FailureEngineeringError = new EngineeringErrorInfo
        {
            Type = "X",
            Message = "stale",
        };
        _domain.PlanFailure = new WriteToolError(
            WorkerFailureCategories.TargetNotFound,
            "No such target."
        );

        var (_, doc) = await RunAsync(
            new[] { Item("a", failWith: WorkerFailureCategories.EngineeringRejected) }
        );

        Assert.DoesNotContain("engineeringError", doc.GetRawText());
    }

    [Fact]
    public async Task SingleItemFailure_HasNoPartialWriteGuard()
    {
        var (result, doc) = await RunAsync(
            new[] { Item("a", failWith: WorkerFailureCategories.WorkerOperationFailed) }
        );

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.False(doc.GetProperty("success").GetBoolean());
        Assert.Empty(doc.GetProperty("guards").EnumerateArray());
        Assert.Empty(doc.GetProperty("warnings").EnumerateArray());
        Assert.Equal(ApplyA, _domain.Calls);
    }

    [Fact]
    public async Task DependentItem_IsReplannedAfterTheEarlierMutation()
    {
        var (result, doc) = await RunAsync(new[] { Item("a"), Item("b", dependsOn: "a") });

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.Equal(
            new[]
            {
                "validate",
                "plan",
                "guards",
                "mutate:a",
                "project:a",
                "replan:b",
                "guards",
                "mutate:b",
                "project:b",
                "verify",
                "compose",
            },
            _domain.Calls
        );
        Assert.Equal(new[] { "a", "b" }, Strings(doc.GetProperty("effects"), "operationId"));
    }

    [Fact]
    public async Task DependentItemGuard_FiredAtPlanAndReplan_IsReportedOnce()
    {
        _domain.PlansDependentEffects = true;
        var (result, doc) = await RunAsync(
            new[]
            {
                Item("a"),
                Item(
                    "b",
                    dependsOn: "a",
                    guards: new[] { FakeWriteDomain.InfoGuard },
                    lateGuards: new[] { FakeWriteDomain.InfoGuard }
                ),
            }
        );

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.Equal(new[] { "b" }, Strings(doc.GetProperty("guards"), "operationId"));
        Assert.Single(Assert.Single(_audit.Records).Guards);
    }

    [Fact]
    public async Task PolicyGuard_CoversItsLateFiring_AndTheDependentItemIsApplied()
    {
        var (result, doc) = await RunAsync(
            new[]
            {
                Item("a", guards: new[] { Ack }),
                Item("b", dependsOn: "a", lateGuards: new[] { Ack }),
            }
        );

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.True(doc.GetProperty("success").GetBoolean());
        Assert.Equal(
            new[]
            {
                "validate",
                "plan",
                "guards",
                "mutate:a",
                "project:a",
                "replan:b",
                "guards",
                "mutate:b",
                "project:b",
                "verify",
                "compose",
            },
            _domain.Calls
        );
        var guards = doc.GetProperty("guards");
        Assert.Equal(new[] { "a", "b" }, Strings(guards, "operationId"));
        Assert.All(
            guards.EnumerateArray(),
            guard =>
            {
                Assert.Equal(Ack, guard.GetProperty("id").GetString());
                Assert.True(guard.GetProperty("acknowledged").GetBoolean());
            }
        );
        Assert.All(
            Assert.Single(_audit.Records).Guards,
            guard => Assert.Equal(GuardSatisfactions.Policy, guard.SatisfiedBy)
        );
    }

    [Fact]
    public async Task LateUnacknowledgedGuard_FailsTheDependentItem_WithGuardBlocked()
    {
        _gate.AccessMode = McpAccessMode.ReadWrite;
        var (result, doc) = await RunAsync(
            new[] { Item("a"), Item("b", dependsOn: "a", lateGuards: new[] { Ack }), Item("c") }
        );

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        var operations = doc.GetProperty("batch").GetProperty("operations");
        Assert.Equal(
            new[]
            {
                OperationBatchStatus.Succeeded,
                OperationBatchStatus.Failed,
                OperationBatchStatus.Skipped,
            },
            Strings(operations, "status")
        );
        Assert.Equal(
            WorkerFailureCategories.GuardBlocked,
            operations[1].GetProperty("failure").GetProperty("category").GetString()
        );
        var warnings = Strings(operations[1].GetProperty("warnings"));
        Assert.Contains(WriteExecution.PartialWriteNotMutatedMessage, warnings);
        Assert.DoesNotContain(WriteExecution.PartialWriteMessage, warnings);
        Assert.False(GuardById(doc, Ack).GetProperty("acknowledged").GetBoolean());
        Assert.Equal(
            new[]
            {
                "validate",
                "plan",
                "guards",
                "mutate:a",
                "project:a",
                "replan:b",
                "guards",
                "verify",
                "compose",
            },
            _domain.Calls
        );
    }

    [Fact]
    public async Task FailedReplan_FailsTheDependentItem_WithItsCategory()
    {
        _domain.ReplanFailure = new WriteToolError(WorkerFailureCategories.TargetNotFound, "Gone.");

        var (result, doc) = await RunAsync(new[] { Item("a"), Item("b", dependsOn: "a") });

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.False(doc.GetProperty("success").GetBoolean());
        Assert.Equal(
            new[]
            {
                "validate",
                "plan",
                "guards",
                "mutate:a",
                "project:a",
                "replan:b",
                "verify",
                "compose",
            },
            _domain.Calls
        );
        Assert.Equal(
            WriteExecution.PartialWriteNotMutatedMessage,
            GuardById(doc, WriteGuardCatalog.PartialWriteGuardId).GetProperty("message").GetString()
        );
    }

    [Fact]
    public async Task EveryMutation_AndTheAudit_RunInsideTheLease()
    {
        var (result, doc) = await RunAsync(
            new[] { Item("a"), Item("b", dependsOn: "a"), Item("c") }
        );

        AssertOutcome(result, doc, WritePhases.Applied, isError: false, category: null);
        Assert.Equal(
            new[]
            {
                "validate",
                "plan",
                "guards",
                "mutate:a",
                "project:a",
                "replan:b",
                "guards",
                "mutate:b",
                "project:b",
                "mutate:c",
                "project:c",
                "verify",
                "compose",
            },
            _domain.Calls
        );
        Assert.Equal(3, _domain.MutationCount);
        Assert.Equal(0, _domain.MutationsOutsideLease);
        Assert.Equal(1, _gate.LeaseCalls);
        AssertAuditedInsideLease();
    }

    [Fact]
    public async Task ExceptionAfterAMutation_IsAuditedInsideTheLease_AndRethrown()
    {
        _domain.ThrowOnMutate = "b";

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.RunAsync(_domain, Call(new[] { Item("a"), Item("b"), Item("c") }))
        );

        Assert.Equal("b exploded.", thrown.Message);
        Assert.Equal(
            new[] { "validate", "plan", "guards", "mutate:a", "project:a", "mutate:b" },
            _domain.Calls
        );
        var record = Assert.Single(_audit.Records);
        Assert.Equal(WritePhases.Error, record.Phase);
        Assert.Equal(
            new[]
            {
                OperationBatchStatus.Succeeded,
                OperationBatchStatus.Failed,
                OperationBatchStatus.Skipped,
            },
            record.Items.Select(i => i.Status)
        );
        Assert.Equal(
            WorkerFailureCategories.WorkerOperationFailed,
            record.Items[1].FailureCategory
        );
        Assert.Contains("b exploded.", record.Items[1].FailureMessage);
        Assert.True(record.Items[1].DurationMs > 0);
        Assert.Contains("b exploded.", record.ResponseText);
        AssertAuditedInsideLease();
    }

    [Fact]
    public async Task AuditRecord_CarriesTheCallAndPerItemDetail()
    {
        var items = new[]
        {
            Item("a"),
            Item("b", failWith: WorkerFailureCategories.WorkerOperationFailed),
            Item("c"),
        };
        var (result, _) = await RunAsync(items);

        var record = Assert.Single(_audit.Records);
        Assert.Equal(WriteAuditRecord.Kind, record.RecordKind);
        Assert.Equal(WriteAuditRecord.CurrentVersion, record.RecordVersion);
        Assert.Equal(SteppingTimeProvider.Start, record.Timestamp);
        Assert.Equal("fake_write_tool", record.Tool);
        Assert.Equal("fake/1", record.ContractVersion);
        Assert.Equal("full", record.AccessMode);
        Assert.Equal(FakeWriteBindingGate.ProjectPath, record.ProjectPath);
        Assert.Equal("binding-1", record.Binding!.BindingId);
        Assert.Equal(WritePhases.Applied, record.Phase);
        Assert.Equal(
            new[] { "a", "b", "c" },
            Strings(record.RequestedOperations!.Value, "operationId")
        );
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Equal(text, record.ResponseText);
        Assert.Equal("sha256:" + ContentHashRules.Sha256Hex(text), record.ResponseHash);
        Assert.True(record.DurationMs > 0);

        Assert.Equal(new[] { "a", "b", "c" }, record.Items.Select(i => i.OperationId));
        Assert.Equal(
            new[]
            {
                OperationBatchStatus.Succeeded,
                OperationBatchStatus.Failed,
                OperationBatchStatus.Skipped,
            },
            record.Items.Select(i => i.Status)
        );
        Assert.Contains("target-a", record.Items[0].Target);
        var precondition = Assert.Single(record.Items[0].Preconditions);
        Assert.Equal(FakeWriteDomain.Precondition, precondition.Name);
        Assert.Equal(FakeWriteDomain.HashFor(items[0]), precondition.Actual);
        Assert.True(record.Items[0].DurationMs > 0);
        Assert.True(record.Items[1].DurationMs > 0);
        Assert.Null(record.Items[2].DurationMs);
        Assert.Equal(
            WorkerFailureCategories.WorkerOperationFailed,
            record.Items[1].FailureCategory
        );
        Assert.Equal("b failed.", record.Items[1].FailureMessage);
        Assert.Contains(WriteExecution.PartialWriteMessage, record.Items[1].Warnings);
    }

    [Fact]
    public async Task AuditProjectPath_IsPinnedBindingPath()
    {
        var result = await _execution.RunAsync(_domain, Call(new[] { Item("a") }));

        Assert.False(result.IsError);
        var record = Assert.Single(_audit.Records);
        Assert.Equal(FakeWriteBindingGate.ProjectPath, record.Binding!.ProjectPath);
        Assert.Equal(record.Binding.ProjectPath, record.ProjectPath);
    }

    [Fact]
    public async Task AuditProjectPath_OnGateRejection_IsPreGateSnapshotPath()
    {
        _gate.CurrentBinding = FakeWriteBindingGate.Snapshot(
            ProjectBindingSnapshot.UnboundState,
            "binding-0",
            0,
            null
        );
        _gate.GateResult = new WorkerCallResult(
            false,
            string.Empty,
            "No verified binding.",
            WorkerFailureCategories.BindingConflict,
            []
        );

        var result = await _execution.RunAsync(_domain, Call(new[] { Item("a") }));

        Assert.True(result.IsError);
        var record = Assert.Single(_audit.Records);
        Assert.Null(record.ProjectPath);
        Assert.Equal(ProjectBindingSnapshot.UnboundState, record.Binding!.State);
    }

    [Fact]
    public async Task PreGateRejection_IsAuditedWithEveryItemSkipped()
    {
        var (result, doc) = await RunAsync(new[] { Item("a"), Item("a") });

        AssertOutcome(
            result,
            doc,
            WritePhases.Error,
            isError: true,
            WorkerFailureCategories.ValidationError
        );
        Assert.Equal(new[] { "compose" }, _domain.Calls);
        var record = Assert.Single(_audit.Records);
        Assert.Equal(WritePhases.Error, record.Phase);
        Assert.All(record.Items, item => Assert.Equal(OperationBatchStatus.Skipped, item.Status));
        Assert.All(record.Items, item => Assert.Null(item.DurationMs));
        AssertAuditedOutsideLease();
    }

    private static FakeWriteItem Item(
        string id,
        string? dependsOn = null,
        string[]? guards = null,
        string[]? lateGuards = null,
        string? failWith = null
    ) => new(id, DependsOn: dependsOn, Guards: guards, LateGuards: lateGuards, FailWith: failWith);

    private static WriteCall<FakeWriteItem> Call(
        IReadOnlyList<FakeWriteItem> items,
        bool dryRun = false
    ) => new(items, dryRun);

    private async Task<(CallToolResult Result, JsonElement Document)> RunAsync(
        IReadOnlyList<FakeWriteItem> items,
        bool dryRun = false
    )
    {
        var recordsBefore = _audit.Records.Count;
        var result = await _execution.RunAsync(_domain, Call(items, dryRun));
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        var structured = Assert.IsType<JsonElement>(result.StructuredContent);
        Assert.Equal(text, structured.GetRawText());
        Assert.Equal(recordsBefore + 1, _audit.Records.Count);
        return (result, JsonDocument.Parse(text).RootElement.Clone());
    }

    private static void AssertOutcome(
        CallToolResult result,
        JsonElement doc,
        string phase,
        bool isError,
        string? category
    )
    {
        Assert.Equal(phase, doc.GetProperty("phase").GetString());
        Assert.Equal(isError, result.IsError == true);
        var error = doc.GetProperty("error");
        if (category is null)
        {
            Assert.Equal(JsonValueKind.Null, error.ValueKind);
            return;
        }

        Assert.Equal(category, error.GetProperty("category").GetString());
    }

    private void AssertAuditedOutsideLease() =>
        Assert.False(Assert.Single(_audit.LeaseActiveAtAppend));

    private void AssertAuditedInsideLease() =>
        Assert.True(Assert.Single(_audit.LeaseActiveAtAppend));

    private static string ErrorMessage(JsonElement doc) =>
        doc.GetProperty("error").GetProperty("message").GetString()!;

    private static JsonElement GuardById(JsonElement doc, string id) =>
        Assert.Single(
            doc.GetProperty("guards").EnumerateArray(),
            g => g.GetProperty("id").GetString() == id
        );

    private static string[] Strings(JsonElement array) =>
        array.EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static string[] Strings(JsonElement array, string member) =>
        array.EnumerateArray().Select(e => e.GetProperty(member).GetString()!).ToArray();
}
