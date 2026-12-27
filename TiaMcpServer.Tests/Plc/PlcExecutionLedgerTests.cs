using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Plc;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

/// <summary>Execution identity and uncertainty are independent of preview effects and inventory.</summary>
public sealed class PlcExecutionLedgerTests
{
    [Fact]
    public void CanonicalIdentityUnifiesDeviceAndSoftwareSelectors()
    {
        var ledger = new PlcExecutionLedger();
        var first = Block("first", "update_block_logic", "Station/Blocks/Line/Motor");
        var later = Block("later", "delete_block", "Runtime/Motor");
        Record(ledger, first, BlockTarget("Blocks/Line/Motor"));
        Record(ledger, later, BlockTarget("Blocks/Line/Motor"));

        Assert.True(Supersedes(ledger, first, later));
        Assert.Equal(
            ledger.ObjectKeys(first, false).ToArray(),
            ledger.ObjectKeys(later, true).ToArray()
        );
    }

    [Fact]
    public void SimilarOwnerAliasesDoNotMergeDistinctResolvedPlcs()
    {
        var ledger = new PlcExecutionLedger();
        var first = Block("first", "update_block_logic", "Station/Blocks/Motor");
        var later = Block("later", "delete_block", "Other/Blocks/Motor");
        Record(ledger, first, BlockTarget("Blocks/Motor", plc: "Runtime", device: "Station"));
        Record(ledger, later, BlockTarget("Blocks/Motor", plc: "Other", device: "Runtime"));

        Assert.False(Supersedes(ledger, first, later));
    }

    [Fact]
    public void BlockAndGroupWithTheSameNameHaveDistinctIdentities()
    {
        var ledger = new PlcExecutionLedger();
        var block = Block("block", "create_block", "Station/Blocks/Shared");
        var group = Block("group", "delete_block_group", "Station/Blocks/Shared");
        Record(ledger, block, BlockTarget("Blocks/Shared"));
        Record(ledger, group, BlockTarget("Blocks/Shared", "BlockGroup"));

        Assert.False(Supersedes(ledger, block, group));
        Assert.False(Supersedes(ledger, group, block));
    }

    [Theory]
    [InlineData("Blocks/Line/Child/Motor", "Blocks/Line", true)]
    [InlineData("Blocks/Line2/Motor", "Blocks/Line", false)]
    [InlineData("Units/First/Blocks/Line/Motor", "Blocks/Line", false)]
    [InlineData("Units/First/Blocks/Line/Motor", "Units/First/Blocks/Line", true)]
    [InlineData("Units/First/Blocks/Line/Motor", "Units/Second/Blocks/Line", false)]
    public void GroupDeletionCoversDescendantsWithinItsOwnerRoot(
        string ownPath,
        string groupPath,
        bool expected
    )
    {
        var ledger = new PlcExecutionLedger();
        var first = Block("first", "update_block_logic", "Station/" + ownPath);
        var later = Block("later", "delete_block_group", "Station/" + groupPath);
        Record(ledger, first, BlockTarget(ownPath));
        Record(ledger, later, BlockTarget(groupPath, "BlockGroup"));

        Assert.Equal(expected, Supersedes(ledger, first, later));
    }

    [Fact]
    public void GroupDeletionAlsoCoversARecordedNestedGroup()
    {
        var ledger = new PlcExecutionLedger();
        var child = Block("child", "create_block_group", "Station/Blocks/Line/Child");
        var parent = Block("parent", "delete_block_group", "Runtime/Blocks/Line");
        Record(ledger, child, BlockTarget("Blocks/Line/Child", "BlockGroup"));
        Record(ledger, parent, BlockTarget("Blocks/Line", "BlockGroup"));

        Assert.True(Supersedes(ledger, child, parent));
    }

    [Theory]
    [InlineData("Types/Line/Child/UDT", "Types/Line", true)]
    [InlineData("Types/Line/Child", "Types/Line", true)]
    [InlineData("Types/Line2/UDT", "Types/Line", false)]
    [InlineData("Types/ Line /UDT", "Types/Line", false)]
    [InlineData("Units/First/Types/Line/UDT", "Types/Line", false)]
    [InlineData("Units/First/Types/Line/UDT", "Units/First/Types/Line", true)]
    [InlineData("Blocks/Line/Motor", "Types/Line", false)]
    public void TypeGroupDeletionCoversDescendantTypesAndGroups(
        string ownPath,
        string groupPath,
        bool expected
    )
    {
        var ledger = new PlcExecutionLedger();
        var ownIsGroup = ownPath.EndsWith("Child", StringComparison.Ordinal);
        var first = ownPath.StartsWith("Blocks", StringComparison.Ordinal)
            ? Block("first", "update_block_logic", "Station/" + ownPath)
            : Type(
                "first",
                ownIsGroup ? "create_type_group" : "update_type_content",
                "Station/" + ownPath
            );
        var later = Type("later", "delete_type_group", "Station/" + groupPath);
        Record(
            ledger,
            first,
            ownPath.StartsWith("Blocks", StringComparison.Ordinal) ? BlockTarget(ownPath)
                : ownIsGroup ? TypeTarget("Runtime/" + ownPath, "TypeGroup")
                : TypeTarget("Runtime/" + ownPath)
        );
        Record(ledger, later, TypeTarget("Runtime/" + groupPath, "TypeGroup"));

        Assert.Equal(expected, Supersedes(ledger, first, later));
    }

    [Theory]
    [InlineData("Types/Line/UDT", "Type", true)]
    [InlineData("Types/Line/Child/UDT", "Type", true)]
    [InlineData("Types/Line/Child", "TypeGroup", true)]
    [InlineData("Types/Line", "TypeGroup", true)]
    [InlineData("Types/Line2/UDT", "Type", false)]
    [InlineData("Units/First/Types/Line/UDT", "Type", false)]
    [InlineData("Blocks/Line/Motor", "Block", false)]
    public void UncertainTypeGroupDeletionReachesPriorTypesAndGroupsBelowIt(
        string priorPath,
        string priorKind,
        bool expected
    )
    {
        var ledger = new PlcExecutionLedger();
        var prior =
            priorKind == "Block"
                ? Block("prior", "update_block_logic", "Station/" + priorPath)
                : Type("prior", "update_type_content", "Station/" + priorPath);
        var uncertain = Type("delete", "delete_type_group", "Station/Types/Line");
        Record(
            ledger,
            prior,
            priorKind == "Block"
                ? BlockTarget(priorPath)
                : TypeTarget("Runtime/" + priorPath, priorKind)
        );
        ledger.Record(uncertain, uncertain, Uncertain());

        Assert.Equal(expected, Supersedes(ledger, prior, uncertain));
    }

    [Fact]
    public void UncertainTypeUpdateDoesNotReachAPriorTypeGroupOfTheSameName()
    {
        var ledger = new PlcExecutionLedger();
        var group = Type("group", "create_type_group", "Station/Types/Line");
        var uncertain = Type("update", "update_type_content", "Station/Types/Line");
        Record(ledger, group, TypeTarget("Runtime/Types/Line", "TypeGroup"));
        ledger.Record(uncertain, uncertain, Uncertain());

        Assert.False(Supersedes(ledger, group, uncertain));
    }

    [Theory]
    [InlineData("Before", true)]
    [InlineData("Observed", true)]
    [InlineData("Requested", false)]
    public void APartialRenameUsesOldAndObservedIdentityRatherThanUnachievedRequestedName(
        string laterName,
        bool expected
    )
    {
        var ledger = new PlcExecutionLedger();
        var rename = Member("rename", "update_tag", "Before", newName: "Requested");
        var later = Member("later", "delete_tag", laterName);
        ledger.Record(
            rename,
            rename,
            Failed(
                MemberTarget("Observed"),
                PlcWriteMutationStates.Possible,
                WorkerFailureCategories.PostconditionFailed
            )
        );
        Record(ledger, later, MemberTarget(laterName));

        Assert.True(ledger.MayHaveChanged(rename));
        Assert.Equal(expected, Supersedes(ledger, rename, later));
    }

    [Fact]
    public void APartialRenameSupersedesEarlierWorkAtItsOriginalName()
    {
        var ledger = new PlcExecutionLedger();
        var first = Member("first", "create_tag", "Before");
        var rename = Member("rename", "update_tag", "Before", newName: "After");
        Record(ledger, first, MemberTarget("Before"));
        ledger.Record(
            rename,
            rename,
            Failed(
                MemberTarget("After"),
                PlcWriteMutationStates.Possible,
                WorkerFailureCategories.WorkerOperationFailed
            )
        );

        Assert.True(Supersedes(ledger, first, rename));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UncertainUnqualifiedBlockDispatchCanSupersedeMatchingNamesOnEitherPlc(
        bool hasEnvelope
    )
    {
        var ledger = new PlcExecutionLedger();
        var first = Block("first", "update_block_logic", "First/Blocks/Line/Motor");
        var second = Block("second", "update_block_logic", "Second/Blocks/Other/Motor");
        var differentName = Block("different", "update_block_logic", "First/Blocks/Pump");
        var uncertain = Block("uncertain", "delete_block", "Motor");
        Record(ledger, first, BlockTarget("Blocks/Line/Motor", plc: "First", device: "DeviceOne"));
        Record(
            ledger,
            second,
            BlockTarget("Blocks/Other/Motor", plc: "Second", device: "DeviceTwo")
        );
        Record(
            ledger,
            differentName,
            BlockTarget("Blocks/Pump", plc: "First", device: "DeviceOne")
        );
        var failure = WorkerCallResult.Fail(
            WorkerFailureCategories.WorkerCrashed,
            "Uncertain dispatch"
        ) with
        {
            DispatchState = WorkerDispatchState.Sent,
            PlcWriteExecution = hasEnvelope
                ? new() { MutationState = PlcWriteMutationStates.Possible }
                : null,
        };
        ledger.Record(uncertain, uncertain, failure);

        Assert.True(Supersedes(ledger, first, uncertain));
        Assert.True(Supersedes(ledger, second, uncertain));
        Assert.False(Supersedes(ledger, differentName, uncertain));
        Assert.Empty(ledger.ObjectKeys(uncertain, asLater: false));
        Assert.Contains(uncertain, ledger.VerificationItems);
    }

    [Fact]
    public void UnknownDispatchWithADeviceSelectorDoesNotReachAnotherPlc()
    {
        var ledger = new PlcExecutionLedger();
        var first = Block("first", "update_block_logic", "First/Blocks/Motor");
        var second = Block("second", "update_block_logic", "Second/Blocks/Motor");
        var uncertain = Block("uncertain", "delete_block", "DeviceOne/Motor");
        Record(ledger, first, BlockTarget("Blocks/Motor", plc: "First", device: "DeviceOne"));
        Record(ledger, second, BlockTarget("Blocks/Motor", plc: "Second", device: "DeviceTwo"));
        ledger.Record(
            uncertain,
            uncertain,
            WorkerCallResult.Fail(WorkerFailureCategories.WorkerTimeout, "Uncertain") with
            {
                DispatchState = WorkerDispatchState.Unknown,
            }
        );

        Assert.True(Supersedes(ledger, first, uncertain));
        Assert.False(Supersedes(ledger, second, uncertain));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmedNoMutationDoesNotSupersedeOrEnterVerification(bool sent)
    {
        var ledger = new PlcExecutionLedger();
        var first = Block("first", "update_block_logic", "Station/Blocks/Motor");
        var refused = Block("refused", "update_block_logic", "Runtime/Blocks/Motor");
        Record(ledger, first, BlockTarget("Blocks/Motor"));
        ledger.Record(
            refused,
            refused,
            Failed(
                BlockTarget("Blocks/Motor"),
                PlcWriteMutationStates.None,
                WorkerFailureCategories.StateChanged
            ) with
            {
                DispatchState = sent ? WorkerDispatchState.Sent : WorkerDispatchState.NotSent,
            }
        );

        Assert.False(ledger.MayHaveChanged(refused));
        Assert.False(Supersedes(ledger, first, refused));
        Assert.DoesNotContain(refused, ledger.VerificationItems);
    }

    [Fact]
    public void MissingEnvelopeOnAProvedNotSentCallIsNotAPossibleMutation()
    {
        var ledger = new PlcExecutionLedger();
        var item = Block("refused", "delete_block", "Motor");
        ledger.Record(
            item,
            item,
            WorkerCallResult.Fail(WorkerFailureCategories.BindingConflict, "Not sent") with
            {
                DispatchState = WorkerDispatchState.NotSent,
            }
        );

        Assert.False(ledger.MayHaveChanged(item));
        Assert.Empty(ledger.ObjectKeys(item, true));
        Assert.Empty(ledger.VerificationItems);
    }

    [Fact]
    public void APreconditionCategoryDoesNotEraseKnownPossibleMutation()
    {
        var ledger = new PlcExecutionLedger();
        var first = Block("first", "update_block_logic", "Station/Blocks/Motor");
        var stoppedAfterSourceRegistration = Block(
            "later",
            "update_block_logic",
            "Runtime/Blocks/Motor"
        );
        Record(ledger, first, BlockTarget("Blocks/Motor"));
        ledger.Record(
            stoppedAfterSourceRegistration,
            stoppedAfterSourceRegistration,
            Failed(
                BlockTarget("Blocks/Motor"),
                PlcWriteMutationStates.Possible,
                WorkerFailureCategories.StateChanged
            )
        );

        Assert.True(Supersedes(ledger, first, stoppedAfterSourceRegistration));
        Assert.Contains(stoppedAfterSourceRegistration, ledger.VerificationItems);
    }

    [Theory]
    [InlineData("update_block_logic", "Station/Blocks/Line/Motor")]
    [InlineData("patch_block_logic", "Runtime/Motor")]
    public void ContentUpdatesRecognizeEarlierCreationsThroughOwnerAndPathAliases(
        string operation,
        string path
    )
    {
        var ledger = new PlcExecutionLedger();
        var create = Block("create", "create_block", "Station/Blocks/Line/Motor");
        var actual = BlockTarget("Blocks/Line/Motor");
        Record(ledger, create, actual);

        Assert.Same(actual, ledger.EarlierCreatedBlock(Block("content", operation, path)));
        Assert.Null(
            ledger.EarlierCreatedBlock(Block("other", operation, "Other/Blocks/Line/Motor"))
        );
    }

    [Theory]
    [InlineData("delete_type", "Station/Types/Group/UDT", true)]
    [InlineData("delete_type", "Station/UDT", true)]
    [InlineData("delete_type", "UDT", true)]
    [InlineData("delete_type", "Other/UDT", false)]
    [InlineData("delete_type", "Station/Types/Other/UDT", false)]
    [InlineData("create_type", "Station/Types/Group/UDT", true)]
    public void UncertainTypeWriteMatchesEarlierCanonicalTargets(
        string operation,
        string path,
        bool matches
    )
    {
        var ledger = new PlcExecutionLedger();
        var create = Type("create", "create_type", "Runtime/Types/Group/UDT");
        var uncertain = Type("uncertain", operation, path);
        Record(ledger, create, TypeTarget("Runtime/Types/Group/UDT"));
        ledger.Record(
            uncertain,
            uncertain,
            WorkerCallResult.Fail(WorkerFailureCategories.WorkerTimeout, "Uncertain") with
            {
                DispatchState = WorkerDispatchState.Sent,
            }
        );

        Assert.Equal(matches, Supersedes(ledger, create, uncertain));
    }

    [Fact]
    public void EscapedTypeIdentitySurvivesAliasChecksAndUncertainGroupDeletes()
    {
        const string path = "Run%2Ftime/Units/U%2F1/Types/G%2FH/A%2FB";
        var ledger = new PlcExecutionLedger();
        var create = Type("create", "create_type", path);
        var actual = TypeTarget(path);
        actual.PlcName = "Run/time";
        actual.Name = "A/B";
        Record(ledger, create, actual);

        PlcWriteExecutionTargetInfo? Earlier(string alias) =>
            ledger.EarlierCreatedType(Type("update", "update_type_content", alias));
        Assert.Same(actual, Earlier("Station/Units/U%2f1/Types/G%2FH/A%2fB"));
        Assert.Same(actual, Earlier("A%2FB"));
        Assert.Null(Earlier("A%252FB"));
        Assert.Null(Earlier("Station/Units/U%2F1/Types/G/H/A%2FB"));
        Assert.Null(Earlier("Station/Units/U%2F1/Types/G%2FH/A/B"));

        var other = Type("other", "delete_type_group", "Station/Units/U%2F1/Types/G");
        ledger.Record(other, other, Uncertain());
        Assert.False(Supersedes(ledger, create, other));
        var parent = Type("parent", "delete_type_group", "Station/Units/U%2F1/Types/G%2fH");
        ledger.Record(parent, parent, Uncertain());
        Assert.True(Supersedes(ledger, create, parent));
    }

    [Fact]
    public void EarlierCreationUsesActualReturnedNameRatherThanRequestedSpelling()
    {
        var ledger = new PlcExecutionLedger();
        var create = Block("create", "create_block", "Station/Blocks/Requested");
        var actual = BlockTarget("Blocks/Actual");
        Record(ledger, create, actual);

        Assert.Same(
            actual,
            ledger.EarlierCreatedBlock(Block("actual", "patch_block_logic", "Runtime/Actual"))
        );
        Assert.Null(
            ledger.EarlierCreatedBlock(Block("requested", "patch_block_logic", "Station/Requested"))
        );
    }

    [Fact]
    public void FailedCreationDoesNotCreateAContentUpdateRestriction()
    {
        var ledger = new PlcExecutionLedger();
        var create = Block("create", "create_block", "Station/Blocks/Motor");
        ledger.Record(
            create,
            create,
            Failed(
                BlockTarget("Blocks/Motor"),
                PlcWriteMutationStates.Possible,
                WorkerFailureCategories.EngineeringRejected
            )
        );

        Assert.Null(
            ledger.EarlierCreatedBlock(Block("content", "patch_block_logic", "Runtime/Motor"))
        );
    }

    [Fact]
    public void CanonicalSoftwareNameContainingSlashIsRemovedAsAWholePrefix()
    {
        var ledger = new PlcExecutionLedger();
        var first = Block("first", "update_block_logic", "Station/Blocks/Line/Motor");
        var later = Block("later", "delete_block_group", "Station/Blocks/Line");
        Record(ledger, first, BlockTarget("Blocks/Line/Motor", plc: "Runtime/Software"));
        Record(ledger, later, BlockTarget("Blocks/Line", "BlockGroup", plc: "Runtime/Software"));

        Assert.True(Supersedes(ledger, first, later));
    }

    [Fact]
    public void TableDeletionCoversItsMembersWithoutMergingOtherFolders()
    {
        var ledger = new PlcExecutionLedger();
        var first = Member("first", "create_tag", "Motor", folder: "/Line");
        var elsewhere = Member("elsewhere", "create_user_constant", "Motor", folder: "/Other");
        var delete = Member("delete", "delete_tag_table", null, folder: "/Line");
        Record(ledger, first, MemberTarget("Motor", folder: "/Line"));
        Record(ledger, elsewhere, MemberTarget("Motor", "UserConstant", "/Other"));
        Record(ledger, delete, MemberTarget(null, "TagTable", "/Line"));

        Assert.True(Supersedes(ledger, first, delete));
        Assert.False(Supersedes(ledger, elsewhere, delete));
    }

    [Fact]
    public void ResolvedPatchInputIsUsedForVerificationAndClearDropsAllExecutionState()
    {
        var ledger = new PlcExecutionLedger();
        var patch = Block("patch", "patch_block_logic", "Station/Blocks/Motor");
        var resolved = Block("patch", "update_block_logic", "Station/Blocks/Motor");
        resolved = new PlcOperationRequest
        {
            OperationId = resolved.OperationId,
            Operation = resolved.Operation,
            BlockPath = resolved.BlockPath,
            Format = "source",
            Content = "complete resolved source",
            ExpectedContentHash = "source:sha256:" + new string('a', 64),
        };
        ledger.Record(patch, resolved, Success(BlockTarget("Blocks/Motor")));

        Assert.Same(resolved, ledger.ExecutionItem(patch));
        Assert.Same(resolved, Assert.Single(ledger.VerificationItems));
        ledger.Clear();
        Assert.Empty(ledger.VerificationItems);
        Assert.Empty(ledger.ObjectKeys(patch, false));
        Assert.False(ledger.MayHaveChanged(patch));
        Assert.Same(patch, ledger.ExecutionItem(patch));
    }

    [Fact]
    public void IgnoredRenameDoesNotSupersedeTheDifferentOccupiedTag()
    {
        var ledger = new PlcExecutionLedger();
        var earlier = Member("earlier", "update_tag", "Occupied");
        var ignoredRename = Member("rename", "update_tag", "Start", newName: "Occupied");
        Record(ledger, earlier, MemberTarget("Occupied"));
        ledger.Record(
            ignoredRename,
            ignoredRename,
            Failed(
                MemberTarget("Start"),
                PlcWriteMutationStates.Possible,
                WorkerFailureCategories.PostconditionFailed
            )
        );

        Assert.True(ledger.MayHaveChanged(ignoredRename));
        Assert.False(Supersedes(ledger, earlier, ignoredRename));
    }

    [Fact]
    public void TagAndUserConstantHaveDistinctLeavesWhileTableDeletionCoversBoth()
    {
        var ledger = new PlcExecutionLedger();
        var tag = Member("tag", "create_tag", "Shared");
        var constant = Member("constant", "create_user_constant", "Shared");
        var tableDelete = Member("table", "delete_tag_table", null);
        Record(ledger, tag, MemberTarget("Shared"));
        Record(ledger, constant, MemberTarget("Shared", "UserConstant"));
        Record(ledger, tableDelete, MemberTarget(null, "TagTable"));

        Assert.False(Supersedes(ledger, tag, constant));
        Assert.False(Supersedes(ledger, constant, tag));
        Assert.True(Supersedes(ledger, tag, tableDelete));
        Assert.True(Supersedes(ledger, constant, tableDelete));
    }

    [Theory]
    [InlineData("Start")]
    [InlineData("Occupied")]
    public void UncertainRenameCanReachOldOrRequestedTagsWithoutCrossingConstantKind(
        string priorName
    )
    {
        var ledger = new PlcExecutionLedger();
        var tag = Member("tag", "create_tag", priorName);
        var constant = Member("constant", "create_user_constant", priorName);
        var uncertainRename = Member("rename", "update_tag", "Start", newName: "Occupied");
        Record(ledger, tag, MemberTarget(priorName));
        Record(ledger, constant, MemberTarget(priorName, "UserConstant"));
        ledger.Record(
            uncertainRename,
            uncertainRename,
            WorkerCallResult.Fail(
                WorkerFailureCategories.WorkerTimeout,
                "No target identity returned"
            ) with
            {
                DispatchState = WorkerDispatchState.Sent,
                PlcWriteExecution = new PlcWriteExecutionInfo
                {
                    Target = null,
                    MutationState = PlcWriteMutationStates.Possible,
                },
            }
        );

        Assert.True(ledger.MayHaveChanged(uncertainRename));
        Assert.True(Supersedes(ledger, tag, uncertainRename));
        Assert.False(Supersedes(ledger, constant, uncertainRename));
        Assert.Empty(ledger.ObjectKeys(uncertainRename, asLater: false));
        Assert.Contains(uncertainRename, ledger.VerificationItems);
    }

    private static bool Supersedes(
        PlcExecutionLedger ledger,
        PlcOperationRequest earlier,
        PlcOperationRequest later
    ) =>
        ledger.MayHaveChanged(later)
        && ledger
            .ObjectKeys(later, asLater: true)
            .Any(laterKey =>
                ledger
                    .ObjectKeys(earlier, asLater: false)
                    .Any(ownKey =>
                        ownKey == laterKey
                        || ownKey.StartsWith(laterKey + "\n", StringComparison.Ordinal)
                    )
            );

    private static PlcOperationRequest Block(string id, string operation, string path) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            BlockPath = path,
        };

    private static PlcOperationRequest Type(string id, string operation, string path) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            TypePath = path,
        };

    private static PlcWriteExecutionTargetInfo TypeTarget(string path, string kind = "Type") =>
        new()
        {
            Kind = kind,
            DeviceName = "Station",
            PlcName = "Runtime",
            Name = path.Split('/')[^1],
            TypePath = path,
        };

    private static PlcOperationRequest Member(
        string id,
        string operation,
        string? name,
        string? newName = null,
        string folder = "/"
    ) =>
        new()
        {
            OperationId = id,
            Operation = operation,
            PlcName = "Station",
            FolderPath = folder,
            TableName = "Signals",
            Name = name,
            NewName = newName,
        };

    private static PlcWriteExecutionTargetInfo BlockTarget(
        string path,
        string kind = "Block",
        string plc = "Runtime",
        string device = "Station"
    ) =>
        new()
        {
            Kind = kind,
            DeviceName = device,
            PlcName = plc,
            Name = path.Split('/')[^1],
            BlockPath = plc + "/" + path,
        };

    private static PlcWriteExecutionTargetInfo MemberTarget(
        string? name,
        string kind = "Tag",
        string folder = "/"
    ) =>
        new()
        {
            Kind = kind,
            DeviceName = "Station",
            PlcName = "Runtime",
            FolderPath = folder,
            TableName = "Signals",
            Name = name,
        };

    private static void Record(
        PlcExecutionLedger ledger,
        PlcOperationRequest item,
        PlcWriteExecutionTargetInfo target
    ) => ledger.Record(item, item, Success(target));

    private static WorkerCallResult Uncertain() =>
        WorkerCallResult.Fail(
            WorkerFailureCategories.WorkerTimeout,
            "No target identity returned"
        ) with
        {
            DispatchState = WorkerDispatchState.Sent,
            PlcWriteExecution = new PlcWriteExecutionInfo
            {
                Target = null,
                MutationState = PlcWriteMutationStates.Possible,
            },
        };

    private static WorkerCallResult Success(PlcWriteExecutionTargetInfo target) =>
        WorkerCallResult.Ok("unused typed result") with
        {
            DispatchState = WorkerDispatchState.Sent,
            PlcWriteExecution = new()
            {
                Target = target,
                MutationState = PlcWriteMutationStates.Possible,
            },
        };

    private static WorkerCallResult Failed(
        PlcWriteExecutionTargetInfo target,
        string state,
        string category
    ) =>
        WorkerCallResult.Fail(category, "Scripted execution failure") with
        {
            DispatchState = WorkerDispatchState.Sent,
            PlcWriteExecution = new() { Target = target, MutationState = state },
        };
}
