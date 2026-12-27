using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Openness.Plc;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;
using SiemensProject = Siemens.Engineering.Project;

namespace TiaMcpServer.Tests.Worker;

public sealed class PlcWriteExecutionEvidenceTests
{
    private sealed class Fixture
    {
        public SiemensProject Project { get; } = new() { Path = new FileInfo(@"C:\p\p.ap21") };
        public PlcSoftware Plc { get; } = new() { Name = "PLC_1" };
        public PlcTagTable Table { get; }
        public PlcTag Tag => Table.Tags.Single();
        public PlcBlockUserGroup Area { get; } = new() { Name = "Area" };

        public Fixture()
        {
            var device = new Device { Name = "ActualDevice" };
            device.DeviceItems.Items.Add(
                new DeviceItem { Container = new SoftwareContainer { Software = Plc } }
            );
            Project.Devices.Items.Add(device);
            var folder = new PlcTagTableGroup { Name = "Area" };
            Plc.TagTableGroup.Groups.Items.Add(folder);
            Table = folder.TagTables.Create("Main");
            Table.Tags.Create("ExistingTag", "Bool", "%I0.0");
            Table.UserConstants.Create("ExistingConstant");
            Plc.BlockGroup.Groups.Items.Add(Area);
            Area.Blocks.Items.Add(new FB { Name = "ExistingBlock" });
        }

        public TagMutationResultInfo UpdateTag(
            string? newName = null,
            string? dataType = null,
            string? logicalAddress = null,
            bool? externalAccessible = null,
            bool? externalVisible = null,
            bool? externalWritable = null,
            PlcComment[]? comment = null
        ) =>
            TagMutationService.UpdateTag(
                Project,
                "ActualDevice",
                "Main",
                "/Area",
                "ExistingTag",
                newName,
                dataType,
                logicalAddress,
                externalAccessible,
                externalVisible,
                externalWritable,
                comment
            );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CommentCreateAndUpdate_PreserveUnspecifiedLanguagesAndClear(bool tag)
    {
        var f = new Fixture();
        f.Project.LanguageSettings.ActiveLanguages.Add(Language.Of("en-US"));
        f.Project.LanguageSettings.ActiveLanguages.Add(Language.Of("pl-PL"));
        f.Table.Tags.Created = created => created.Comment.With("en-US", "").With("pl-PL", "");
        f.Table.UserConstants.Created = created =>
            created.Comment.With("en-US", "").With("pl-PL", "");
        PlcComment[] initial = [new("pl-PL", " Załącz "), new("en-US", "Start")];
        PlcComment[] clear = [new("en-US", "")];
        MultilingualText text;
        if (tag)
        {
            TagMutationService.CreateTag(
                f.Project,
                null,
                "Main",
                "/Area",
                "Added",
                "Bool",
                "%M1.1",
                initial
            );
            text = f.Table.Tags.Find("Added")!.Comment;
            Assert.Equal("Start", text.Items.First().Text);
            var result = TagMutationService.UpdateTag(
                f.Project,
                null,
                "Main",
                "/Area",
                "Added",
                "Changed",
                null,
                null,
                null,
                null,
                null,
                clear
            );
            Assert.Equal("Changed", result.TagName);
            Assert.Equal("Start", result.Before!.Comment!.Single(x => x.Culture == "en-US").Text);
            Assert.Equal("", result.Observed!.Comment!.Single(x => x.Culture == "en-US").Text);
        }
        else
        {
            TagMutationService.CreateUserConstant(
                f.Project,
                null,
                "Main",
                "/Area",
                "Added",
                "Int",
                "1",
                initial
            );
            text = f.Table.UserConstants.Find("Added")!.Comment;
            Assert.Equal("Start", text.Items.First().Text);
            TagMutationService.UpdateUserConstant(
                f.Project,
                null,
                "Main",
                "/Area",
                "Added",
                null,
                null,
                clear
            );
        }
        Assert.Equal(["", " Załącz "], text.Items.Select(x => x.Text));
    }

    [Fact]
    public void Comment_MissingLanguageCannotPartiallyCreateOrUpdate()
    {
        var f = new Fixture();
        f.Project.LanguageSettings.ActiveLanguages.Add(Language.Of("en-US"));
        f.Tag.Comment.With("en-US", "original");
        var constant = f.Table.UserConstants.Single();
        constant.Comment.With("en-US", "original");
        PlcComment[] change = [new("en-US", "changed"), new("pl-PL", "opis")];
        using var scope = new PlcWriteExecutionScope("update_tag");
        Assert.Throws<WorkerOperationException>(() => f.UpdateTag("Renamed", comment: change));
        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
        Assert.Null(scope.Snapshot()!.TagUpdate);
        Assert.Equal("ExistingTag", f.Tag.Name);
        Assert.Equal("original", f.Tag.Comment.Items.Single().Text);
        Assert.Throws<WorkerOperationException>(() =>
            TagMutationService.UpdateUserConstant(
                f.Project,
                null,
                "Main",
                "/Area",
                constant.Name,
                null,
                "42",
                change
            )
        );
        Assert.NotEqual("42", constant.Value);
        Assert.Throws<WorkerOperationException>(() =>
            TagMutationService.CreateTag(
                f.Project,
                null,
                "Main",
                "/Area",
                "Added",
                "Bool",
                "%M1.1",
                change
            )
        );
        Assert.Throws<WorkerOperationException>(() =>
            TagMutationService.CreateUserConstant(
                f.Project,
                null,
                "Main",
                "/Area",
                "Added",
                "Int",
                "1",
                change
            )
        );
        Assert.Single(f.Table.Tags);
        Assert.Single(f.Table.UserConstants);
    }

    [Fact]
    public void Comment_LaterSetterFailurePreservesEvidenceAndOriginalException()
    {
        var f = new Fixture();
        f.Tag.Comment.With("en-US", "old").With("pl-PL", "stary");
        var failure = new EngineeringTargetInvocationException("refused");
        f.Tag.Comment.Items.Last().TextSetAction = _ => throw failure;
        using var scope = new PlcWriteExecutionScope("update_tag");
        Assert.Same(
            failure,
            Assert.Throws<EngineeringTargetInvocationException>(() =>
                f.UpdateTag(comment: [new("en-US", "new"), new("pl-PL", "nowy")])
            )
        );
        var evidence = scope.Snapshot()!.TagUpdate!;
        Assert.Equal("old", evidence.Before.Comment!.First().Text);
        Assert.Equal("new", evidence.Observed.Comment!.First().Text);
        Assert.Equal("stary", evidence.Observed.Comment!.Last().Text);
    }

    [Fact]
    public void Comment_UnrequestedSideEffectIsObservableInTagState()
    {
        var f = new Fixture();
        var items = f.Tag.Comment.With("en-US", "old").With("pl-PL", "stary").Items;
        items.First().TextSetAction = _ => items.Last().Text = "";
        var result = f.UpdateTag(comment: [new("en-US", "new")]);
        Assert.True(result.Success);
        Assert.Equal("stary", result.Before!.Comment!.Last().Text);
        Assert.Equal("", result.Observed!.Comment!.Last().Text);
    }

    [Fact]
    public void Comment_RecoverableTagSnapshotFailureKeepsTheOriginalSetterOutcome()
    {
        var f = new Fixture();
        var items = f.Tag.Comment.With("en-US", "old").With("pl-PL", "stary").Items;
        items.Last().TextFailure = new EngineeringNotSupportedException("unreadable");
        var result = f.UpdateTag(comment: [new("en-US", "new")]);
        Assert.True(result.Success);
        Assert.Equal("new", items.First().Text);
        Assert.Contains("unreadable", result.ReadBackError);
        Assert.Null(result.Observed);
    }

    [Fact]
    public void Comment_OmittedDoesNotReadAnyTranslation()
    {
        var f = new Fixture();
        f.Tag.Comment.Items.EnumerationFailure = new NonRecoverableException("unexpected");
        f.Project.LanguageSettings.ActiveLanguages.EnumerationFailure = new NonRecoverableException(
            "unexpected"
        );
        Assert.Null(f.UpdateTag("Renamed").Before!.Comment);
        Assert.True(
            TagMutationService
                .CreateUserConstant(f.Project, null, "Main", "/Area", "Added", "Int", "1")
                .Success
        );
    }

    [Fact]
    public void UpdateTag_ReportsBeforeAndObservedState()
    {
        var f = new Fixture();

        var result = f.UpdateTag("Renamed", "Word", "%IW2", true, true, true);

        var before = Assert.IsType<PlcTagStateInfo>(result.Before);
        Assert.Equal("ExistingTag", before.Name);
        Assert.Equal("Bool", before.DataTypeName);
        Assert.Equal("%I0.0", before.LogicalAddress);
        Assert.False(before.ExternalAccessible);
        Assert.False(before.ExternalVisible);
        Assert.False(before.ExternalWritable);

        var observed = Assert.IsType<PlcTagStateInfo>(result.Observed);
        Assert.Equal("Renamed", observed.Name);
        Assert.Equal("Word", observed.DataTypeName);
        Assert.Equal("%IW2", observed.LogicalAddress);
        Assert.True(observed.ExternalAccessible);
        Assert.True(observed.ExternalVisible);
        Assert.True(observed.ExternalWritable);
        Assert.Null(result.ReadBackError);
    }

    [Fact]
    public void UpdateTag_ObservedShowsPortalSideEffect()
    {
        var f = new Fixture();
        f.Tag.EnableAccessWhenWritable = true;

        var result = f.UpdateTag(externalWritable: true);

        Assert.False(result.Before!.ExternalAccessible);
        Assert.False(result.Before.ExternalWritable);
        Assert.True(result.Observed!.ExternalAccessible);
        Assert.True(result.Observed.ExternalWritable);
    }

    [Fact]
    public void UpdateTag_UnreadableFlag_IsNullNotFailure()
    {
        var f = new Fixture();
        f.Tag.ExternalVisibleFailure = new EngineeringNotSupportedException("unsupported flag");

        var result = f.UpdateTag(externalWritable: true);

        Assert.Null(result.Before!.ExternalVisible);
        Assert.Null(result.Observed!.ExternalVisible);
        Assert.False(result.Before.ExternalWritable);
        Assert.True(result.Observed.ExternalWritable);
        Assert.Null(result.ReadBackError);
    }

    [Fact]
    public void UpdateTag_RecoverableBeforeReadFailure_StillUpdatesWithReadBackError()
    {
        var f = new Fixture();
        var reads = 0;
        var failure = new EngineeringException("before getter failed");
        f.Tag.ReadDataTypeFailure = () => reads++ == 0 ? failure : null;

        var result = f.UpdateTag(dataType: "Word");

        Assert.Null(result.Before);
        Assert.Equal("Word", Assert.IsType<PlcTagStateInfo>(result.Observed).DataTypeName);
        Assert.Equal("EngineeringException: before getter failed", result.ReadBackError);
    }

    [Fact]
    public void UpdateTag_RecoverableAfterReadFailure_SucceedsWithReadBackError()
    {
        var f = new Fixture();
        var failure = new EngineeringException(
            new string('x', EngineeringErrorInfo.MaxMessageChars)
        );
        var tag = f.Tag;
        tag.AfterPropertyWrite = () => tag.ReadDataTypeFailure = () => failure;

        var result = f.UpdateTag(externalWritable: true);

        Assert.True(tag.ExternalWritable);
        Assert.Equal("Bool", result.Before!.DataTypeName);
        Assert.Null(result.Observed);
        Assert.NotNull(result.ReadBackError);
        Assert.StartsWith("EngineeringException: ", result.ReadBackError);
        Assert.Equal(EngineeringErrorInfo.MaxMessageChars, result.ReadBackError.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpdateTag_AfterReadFailureAfterPortalDisposal_Propagates(bool flagRead)
    {
        var f = new Fixture();
        long revision = 12;
        using var scope = new PlcWriteExecutionScope("update_tag", () => revision);
        var failure = new EngineeringNotSupportedException("read failed");
        var tag = f.Tag;
        tag.AfterPropertyWrite = () =>
        {
            revision++;
            if (flagRead)
                tag.ExternalAccessibleFailure = failure;
            else
                tag.ReadDataTypeFailure = () => failure;
        };

        Assert.Same(
            failure,
            Assert.Throws<EngineeringNotSupportedException>(() =>
                f.UpdateTag(externalWritable: true)
            )
        );
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void UpdateTag_NonRecoverableAfterReadFailure_Propagates()
    {
        var f = new Fixture();
        var failure = new NonRecoverableException("read failed");
        var tag = f.Tag;
        tag.AfterPropertyWrite = () => tag.ReadDataTypeFailure = () => failure;

        Assert.Same(
            failure,
            Assert.Throws<NonRecoverableException>(() => f.UpdateTag(externalWritable: true))
        );
    }

    [Fact]
    public void UpdateTag_SetterFailure_StillFailsItem()
    {
        var f = new Fixture();
        var failure = new EngineeringTargetInvocationException("setter failed");
        f.Tag.AfterPropertyWrite = () => throw failure;
        using var scope = new PlcWriteExecutionScope("update_tag");

        Assert.Same(
            failure,
            Assert.Throws<EngineeringTargetInvocationException>(() =>
                f.UpdateTag(dataType: "Word", externalWritable: true)
            )
        );
        Assert.False(f.Tag.ExternalWritable);
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
    }

    [Fact]
    public void UpdateTag_LaterSetterFailure_CapturesWhatWasAlreadyApplied()
    {
        var f = new Fixture();
        var failure = new EngineeringTargetInvocationException("flag is not supported");
        f.Tag.ExternalAccessibleWriteFailure = failure;
        using var scope = new PlcWriteExecutionScope("update_tag");

        Assert.Same(
            failure,
            Assert.Throws<EngineeringTargetInvocationException>(() =>
                f.UpdateTag("Renamed", "Word", "%IW2", true, true, true)
            )
        );

        var execution = scope.Snapshot()!;
        Assert.Equal("Renamed", execution.Target!.Name);
        var evidence = execution.TagUpdate!;
        Assert.Equal(
            ("ExistingTag", "Bool", "%I0.0"),
            (evidence.Before.Name, evidence.Before.DataTypeName, evidence.Before.LogicalAddress)
        );
        Assert.Equal(
            ("Renamed", "Word", "%IW2"),
            (
                evidence.Observed.Name,
                evidence.Observed.DataTypeName,
                evidence.Observed.LogicalAddress
            )
        );
        Assert.False(evidence.Observed.ExternalAccessible);
        Assert.False(evidence.Observed.ExternalVisible);
        Assert.False(evidence.Observed.ExternalWritable);
    }

    [Fact]
    public void UpdateTag_Success_LeavesFailureEvidenceNull()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("update_tag");

        f.UpdateTag(dataType: "Word");

        Assert.Null(scope.Snapshot()!.TagUpdate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpdateTag_SetterFailure_WithUnreadableState_KeepsTheSetterFailure(bool beforeRead)
    {
        var f = new Fixture();
        var failure = new EngineeringTargetInvocationException("setter failed");
        var unreadable = new EngineeringException("read failed");
        var tag = f.Tag;
        if (beforeRead)
            tag.ReadDataTypeFailure = () => unreadable;
        tag.AfterPropertyWrite = () =>
        {
            tag.ReadDataTypeFailure = beforeRead ? null : () => unreadable;
            throw failure;
        };
        using var scope = new PlcWriteExecutionScope("update_tag");

        Assert.Same(
            failure,
            Assert.Throws<EngineeringTargetInvocationException>(() => f.UpdateTag(dataType: "Word"))
        );
        Assert.Null(scope.Snapshot()!.TagUpdate);
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpdateTag_PortalLossInSetter_ReadsNothingBack(bool disposedByEvent)
    {
        var f = new Fixture();
        long revision = 12;
        Exception failure = disposedByEvent
            ? new EngineeringTargetInvocationException("portal gone")
            : new NonRecoverableException("portal gone");
        var reads = 0;
        var tag = f.Tag;
        tag.AfterPropertyWrite = () =>
        {
            if (disposedByEvent)
                revision++;
            tag.ReadDataTypeFailure = () =>
            {
                reads++;
                return null;
            };
            throw failure;
        };
        using var scope = new PlcWriteExecutionScope("update_tag", () => revision);

        Assert.Same(failure, Assert.ThrowsAny<Exception>(() => f.UpdateTag(dataType: "Word")));
        Assert.Equal(0, reads);
        Assert.Null(scope.Snapshot()!.TagUpdate);
    }

    [Fact]
    public void UpdateTag_PortalLossDuringFailureReadBack_TakesPrecedence()
    {
        var f = new Fixture();
        var loss = new NonRecoverableException("portal gone");
        var tag = f.Tag;
        tag.AfterPropertyWrite = () =>
        {
            tag.ReadDataTypeFailure = () => loss;
            throw new EngineeringTargetInvocationException("setter failed");
        };

        Assert.Same(
            loss,
            Assert.Throws<NonRecoverableException>(() => f.UpdateTag(dataType: "Word"))
        );
    }

    [Fact]
    public void CreateTag_LeavesTagStateNull()
    {
        var f = new Fixture();

        var result = TagMutationService.CreateTag(
            f.Project,
            "ActualDevice",
            "Main",
            "/Area",
            "CreatedTag",
            "Bool",
            null
        );

        Assert.Null(result.Before);
        Assert.Null(result.Observed);
        Assert.Null(result.ReadBackError);
    }

    [Theory]
    [InlineData("create_tag_table", "TagTable", null)]
    [InlineData("delete_tag_table", "TagTable", null)]
    [InlineData("create_tag", "Tag", "CreatedTag")]
    [InlineData("update_tag", "Tag", "RenamedTag")]
    [InlineData("delete_tag", "Tag", "ExistingTag")]
    [InlineData("create_user_constant", "UserConstant", "CreatedConstant")]
    [InlineData("update_user_constant", "UserConstant", "ExistingConstant")]
    [InlineData("delete_user_constant", "UserConstant", "ExistingConstant")]
    public void TagWrites_CaptureResolvedOwnerFolderAndActualMember(
        string operation,
        string kind,
        string? name
    )
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope(operation);

        switch (operation)
        {
            case "create_tag_table":
                TagMutationService.CreateTagTable(
                    f.Project,
                    "actualdevice",
                    "CreatedTable",
                    "/area"
                );
                break;
            case "delete_tag_table":
                TagMutationService.DeleteTagTable(f.Project, "actualdevice", "main", "/area");
                break;
            case "create_tag":
                TagMutationService.CreateTag(
                    f.Project,
                    "actualdevice",
                    "main",
                    "/area",
                    "CreatedTag",
                    "Bool",
                    null
                );
                break;
            case "update_tag":
                TagMutationService.UpdateTag(
                    f.Project,
                    "actualdevice",
                    "main",
                    "/area",
                    "existingtag",
                    "RenamedTag",
                    "Int",
                    "%IW2",
                    true,
                    true,
                    true
                );
                break;
            case "delete_tag":
                TagMutationService.DeleteTag(
                    f.Project,
                    "actualdevice",
                    "main",
                    "/area",
                    "existingtag"
                );
                break;
            case "create_user_constant":
                TagMutationService.CreateUserConstant(
                    f.Project,
                    "actualdevice",
                    "main",
                    "/area",
                    "CreatedConstant",
                    "Int",
                    "2"
                );
                break;
            case "update_user_constant":
                TagMutationService.UpdateUserConstant(
                    f.Project,
                    "actualdevice",
                    "main",
                    "/area",
                    "existingconstant",
                    "Int",
                    "2"
                );
                break;
            case "delete_user_constant":
                TagMutationService.DeleteUserConstant(
                    f.Project,
                    "actualdevice",
                    "main",
                    "/area",
                    "existingconstant"
                );
                break;
        }

        var evidence = Assert.IsType<PlcWriteExecutionInfo>(scope.Snapshot());
        Assert.Equal(PlcWriteMutationStates.Possible, evidence.MutationState);
        var target = Assert.IsType<PlcWriteExecutionTargetInfo>(evidence.Target);
        Assert.Equal("ActualDevice", target.DeviceName);
        Assert.Equal("PLC_1", target.PlcName);
        Assert.Equal("/Area", target.FolderPath);
        Assert.Equal(operation == "create_tag_table" ? "CreatedTable" : "Main", target.TableName);
        Assert.Equal(kind, target.Kind);
        Assert.Equal(name, target.Name);
    }

    [Theory]
    [InlineData("create_block", "Block", "PLC_1/Blocks/Area/CREATED")]
    [InlineData("delete_block", "Block", "PLC_1/Blocks/Area/ExistingBlock")]
    [InlineData("create_block_group", "BlockGroup", "PLC_1/Blocks/Area/CreatedGroup")]
    [InlineData("delete_block_group", "BlockGroup", "PLC_1/Blocks/Area")]
    public void BlockWrites_CaptureCanonicalPathInsteadOfCallerAlias(
        string operation,
        string kind,
        string path
    )
    {
        var f = new Fixture();
        var created = new FB
        {
            Name = "CREATED",
            Number = 19,
            CompilerService = new SuccessCompiler(),
        };
        f.Area.Blocks.ImportResult.Add(created);
        using var scope = new PlcWriteExecutionScope(operation);

        switch (operation)
        {
            case "create_block":
                BlockMutationService.CreateBlock(
                    f.Project,
                    "actualdevice/Blocks/area/created",
                    "FB",
                    "SCL",
                    null
                );
                break;
            case "delete_block":
                BlockMutationService.DeleteBlock(
                    f.Project,
                    "actualdevice/Blocks/area/existingblock"
                );
                break;
            case "create_block_group":
                BlockMutationService.CreateBlockGroup(
                    f.Project,
                    "actualdevice/Blocks/area/CreatedGroup"
                );
                break;
            case "delete_block_group":
                BlockMutationService.DeleteBlockGroup(f.Project, "actualdevice/area");
                break;
        }

        var evidence = Assert.IsType<PlcWriteExecutionInfo>(scope.Snapshot());
        Assert.Equal(PlcWriteMutationStates.Possible, evidence.MutationState);
        var target = Assert.IsType<PlcWriteExecutionTargetInfo>(evidence.Target);
        Assert.Equal("ActualDevice", target.DeviceName);
        Assert.Equal("PLC_1", target.PlcName);
        Assert.Equal(kind, target.Kind);
        Assert.Equal(path, target.BlockPath);
    }

    [Theory]
    [InlineData(
        "create_type_group",
        "actualdevice/Types/area/CreatedGroup",
        "PLC_1/Types/Area/CreatedGroup"
    )]
    [InlineData(
        "delete_type_group",
        "actualdevice/Types/area/existinggroup",
        "PLC_1/Types/Area/ExistingGroup"
    )]
    [InlineData("delete_type_group", "actualdevice/area", "PLC_1/Types/Area")]
    public void TypeGroupWrites_CaptureCanonicalPathInsteadOfCallerAlias(
        string operation,
        string requestedPath,
        string path
    )
    {
        var f = new Fixture();
        var area = new Siemens.Engineering.SW.Types.PlcTypeUserGroup { Name = "Area" };
        var existing = new Siemens.Engineering.SW.Types.PlcTypeUserGroup { Name = "ExistingGroup" };
        area.Groups.Items.Add(existing);
        f.Plc.TypeGroup.Groups.Items.Add(area);
        using var scope = new PlcWriteExecutionScope(operation);

        var result =
            operation == "create_type_group"
                ? PlcTypeMutationService.CreateTypeGroup(f.Project, requestedPath)
                : PlcTypeMutationService.DeleteTypeGroup(f.Project, requestedPath);

        var evidence = Assert.IsType<PlcWriteExecutionInfo>(scope.Snapshot());
        Assert.Equal(PlcWriteMutationStates.Possible, evidence.MutationState);
        var target = Assert.IsType<PlcWriteExecutionTargetInfo>(evidence.Target);
        Assert.Equal(
            ("ActualDevice", "PLC_1", PlcNameRules.TypeGroup, path),
            (target.DeviceName, target.PlcName, target.Kind, target.TypePath)
        );
        Assert.Equal((operation, path.Split('/')[^1]), (result.Operation, result.TypeName));
        if (operation == "create_type_group")
            Assert.Contains(area.Groups.Items, g => g.Name == "CreatedGroup");
        else if (path.EndsWith("ExistingGroup", StringComparison.Ordinal))
            Assert.Equal(1, existing.DeleteCalls);
        else
            Assert.DoesNotContain(area, f.Plc.TypeGroup.Groups.Items);
    }

    [Theory]
    [InlineData("actualdevice/Ghost")]
    [InlineData("actualdevice/Types/Ghost")]
    [InlineData("actualdevice/Types/NoFolder/Ghost")]
    [InlineData("actualdevice/Units/NoUnit/Types/Ghost")]
    public void DeleteTypeGroup_MissingTargetFailsBeforeMutation(string path)
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("delete_type_group");

        var exception = Assert.Throws<WorkerOperationException>(() =>
            PlcTypeMutationService.DeleteTypeGroup(f.Project, path)
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, exception.FailureCategory);
        Assert.NotEqual(PlcWriteMutationStates.Possible, scope.Snapshot()?.MutationState);
    }

    [Fact]
    public void NativeRenameRefusal_RetainsActualNameAndPossibleMutationBeforeOtherProperties()
    {
        var f = new Fixture();
        var tag = f.Table.Tags.Single();
        tag.IgnoreNameWrites = true;
        using var scope = new PlcWriteExecutionScope("update_tag");

        var exception = Assert.Throws<WorkerOperationException>(() =>
            TagMutationService.UpdateTag(
                f.Project,
                "ActualDevice",
                "Main",
                "/Area",
                "ExistingTag",
                "CollidingName",
                "Int",
                "%IW2",
                true,
                true,
                true
            )
        );

        Assert.Equal(WorkerFailureCategories.PostconditionFailed, exception.FailureCategory);
        Assert.Equal("Bool", tag.DataTypeName);
        Assert.Equal("%I0.0", tag.LogicalAddress);
        Assert.False(tag.ExternalVisible);
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
        Assert.Equal("ExistingTag", scope.Snapshot()!.Target!.Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InterruptedRename_DoesNotReportCachedOldNameAsObservedTarget(bool throwInSetter)
    {
        var f = new Fixture();
        var tag = f.Table.Tags.Single();
        var failure = new EngineeringException(
            throwInSetter ? "setter failed after renaming" : "rename read-back failed"
        );
        tag.AfterNameWrite = () =>
        {
            if (throwInSetter)
                throw failure;
            tag.NameFailure = failure;
        };
        using var scope = new PlcWriteExecutionScope("update_tag");

        var observed = Assert.Throws<EngineeringException>(() =>
            TagMutationService.UpdateTag(
                f.Project,
                "ActualDevice",
                "Main",
                "/Area",
                "ExistingTag",
                "RenamedTag",
                "Int",
                "%IW2",
                true,
                true,
                true
            )
        );

        Assert.Same(failure, observed);
        tag.AfterNameWrite = null;
        tag.NameFailure = null;
        Assert.Equal("RenamedTag", tag.Name);
        Assert.Equal("Bool", tag.DataTypeName);
        Assert.Equal("%I0.0", tag.LogicalAddress);
        Assert.False(tag.ExternalVisible);
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
        Assert.Null(scope.Snapshot()!.Target);
    }

    [Fact]
    public void NoSetterConstantUpdate_SucceedsWithKnownTargetAndNoMutation()
    {
        var f = new Fixture();
        f.Table.UserConstants.Single().ValueFailure = new EngineeringException(
            "old value is descriptive"
        );
        using var scope = new PlcWriteExecutionScope("update_user_constant");

        TagMutationService.UpdateUserConstant(
            f.Project,
            "ActualDevice",
            "Main",
            "/Area",
            "ExistingConstant",
            null,
            null
        );

        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
        Assert.Equal("ExistingConstant", scope.Snapshot()!.Target!.Name);
    }

    [Fact]
    public void MissingMemberRefusal_HasNoMutationAndDoesNotInventTarget()
    {
        var f = new Fixture();
        using var scope = new PlcWriteExecutionScope("delete_tag");

        var exception = Assert.Throws<WorkerOperationException>(() =>
            TagMutationService.DeleteTag(f.Project, "ActualDevice", "Main", "/Area", "Missing")
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, exception.FailureCategory);
        Assert.Equal(PlcWriteMutationStates.None, scope.Snapshot()!.MutationState);
        Assert.Null(scope.Snapshot()!.Target);
        Assert.Single(f.Table.Tags);
    }

    [Fact]
    public void ClassifiedPortalLoss_AttachesCachedTargetAndPossibleMutation()
    {
        using var scope = new PlcWriteExecutionScope("delete_tag");
        PlcWriteExecutionScope.SetTarget(Target("BeforeLoss"));
        var response = scope.Complete(
            WorkerExecution.Execute(
                () =>
                {
                    PlcWriteExecutionScope.MarkPossible();
                    throw new NonRecoverableException("lost");
                },
                () => 0,
                mutates: true
            )
        );

        Assert.Equal(WorkerFailureCategories.PortalLost, response.FailureCategory);
        Assert.Equal(PlcWriteMutationStates.Possible, response.PlcWriteExecution!.MutationState);
        Assert.Equal("BeforeLoss", response.PlcWriteExecution.Target!.Name);
    }

    [Fact]
    public void NestedReadAndSubsequentRequest_DoNotLeakOrResetEvidence()
    {
        using (var outer = new PlcWriteExecutionScope("create_tag"))
        {
            PlcWriteExecutionScope.SetTarget(Target("Outer"));
            PlcWriteExecutionScope.MarkPossible();
            using (var read = new PlcWriteExecutionScope("compile_check"))
            {
                PlcWriteExecutionScope.SetTarget(Target("Ignored"));
                PlcWriteExecutionScope.MarkPossible();
                Assert.Null(read.Snapshot());
            }
            Assert.Equal("Outer", outer.Snapshot()!.Target!.Name);
            Assert.Equal(PlcWriteMutationStates.Possible, outer.Snapshot()!.MutationState);
        }
        using var next = new PlcWriteExecutionScope("create_tag");
        Assert.Null(next.Snapshot()!.Target);
        Assert.Equal(PlcWriteMutationStates.None, next.Snapshot()!.MutationState);
    }

    [Fact]
    public void Snapshot_DoesNotChangeWhenSourceOrLaterTargetChanges()
    {
        using var scope = new PlcWriteExecutionScope("update_tag");
        var target = Target("Original");
        PlcWriteExecutionScope.SetTarget(target);
        var snapshot = scope.Snapshot()!;
        target.Name = "CallerChanged";
        PlcWriteExecutionScope.SetTarget(Target("Later"));
        PlcWriteExecutionScope.MarkPossible();

        Assert.Equal("Original", snapshot.Target!.Name);
        Assert.Equal(PlcWriteMutationStates.None, snapshot.MutationState);
        Assert.Equal("Later", scope.Snapshot()!.Target!.Name);
        Assert.Equal(PlcWriteMutationStates.Possible, scope.Snapshot()!.MutationState);
    }

    private static PlcWriteExecutionTargetInfo Target(string name) =>
        new()
        {
            DeviceName = "Device",
            PlcName = "PLC",
            Kind = "Tag",
            FolderPath = "/",
            TableName = "Main",
            Name = name,
        };

    private sealed class SuccessCompiler : ICompilable
    {
        public CompilerResult Compile() => new() { State = CompilerResultState.Success };
    }
}
