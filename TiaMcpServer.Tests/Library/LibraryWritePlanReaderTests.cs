using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.Library;
using Siemens.Engineering.Library.MasterCopies;
using Siemens.Engineering.Library.Types;
using Siemens.Engineering.Multiuser;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using Siemens.Engineering.SW.Types;
using TiaMcpServer.Contracts.Library;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OpennessWorker.Openness.Library;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Library;

public sealed class LibraryWritePlanReaderTests
{
    [Theory]
    [InlineData("set_comments")]
    [InlineData("set_languages")]
    public void MetadataPreview_NeverMutates(string operation)
    {
        var library = AddLibrary();
        var settings = library.LanguageSettings;
        foreach (var culture in new[] { "en-US", "de-DE", "pl-PL", "fr-FR" })
            settings.Languages.Items.Add(Language.Of(culture));
        settings.ActiveLanguages.Items.Add(settings.Languages.Items[0]);
        settings.EditingLanguage = settings.ReferenceLanguage = settings.Languages.Items[0];
        library.Comment.With("en-US", "before").With("de-DE", "unrelated");
        library.SaveAction = () =>
            throw new InvalidOperationException("Preview saved the library.");
        library.ReadOnlyFailure = new InvalidOperationException("Portal owns write refusal.");
        settings.ActiveLanguages.AddAction = _ =>
            throw new InvalidOperationException("Preview activated a language.");
        settings.EditingLanguageSetAction = settings.ReferenceLanguageSetAction = _ =>
            throw new InvalidOperationException("Preview changed a language.");
        foreach (var comment in library.Comment.Items.Items)
            comment.TextSetAction = _ =>
                throw new InvalidOperationException("Preview changed a comment.");
        var item = new LibraryWriteRequestInfo
        {
            Operation = operation,
            Scope = "global",
            LibraryName = "Fixture",
        };
        if (operation == "set_comments")
            item.Comments = [new() { Culture = "EN-us", Text = "after" }];
        else
        {
            item.ActivateLanguages = ["en-US", "PL-pl"];
            item.EditingLanguage = "fr-FR";
            item.ReferenceLanguage = "pl-PL";
        }

        var plan = Plan(item);
        Assert.Null(plan.Target);
        var json = System.Text.Json.JsonSerializer.SerializeToElement(
            plan,
            TiaMcpServer.Contracts.Json.WorkerJson.ExplicitNullPayload
        );
        var change = json.GetProperty("metadataChange");
        if (operation == "set_comments")
        {
            var comment = Assert.Single(change.GetProperty("comments").EnumerateArray());
            Assert.Equal("en-US", comment.GetProperty("culture").GetString());
            Assert.Equal("before", comment.GetProperty("before").GetString());
            Assert.Equal("after", comment.GetProperty("after").GetString());
            Assert.Equal(
                System.Text.Json.JsonValueKind.Null,
                change.GetProperty("activatedLanguages").ValueKind
            );
        }
        else
        {
            Assert.Equal(
                new[] { "pl-PL", "fr-FR" },
                change.GetProperty("activatedLanguages").EnumerateArray().Select(x => x.GetString())
            );
            Assert.Equal(
                "en-US",
                change.GetProperty("editingLanguage").GetProperty("before").GetString()
            );
            Assert.Equal(
                "fr-FR",
                change.GetProperty("editingLanguage").GetProperty("after").GetString()
            );
            Assert.Equal(
                "pl-PL",
                change.GetProperty("referenceLanguage").GetProperty("after").GetString()
            );
        }
        Assert.Empty(portal.Transactions);
        Assert.Equal(new[] { "en-US" }, settings.ActiveLanguages.Items.Select(x => x.Culture.Name));
        Assert.Equal("before", library.Comment.Items.Items[0].Text);
        Assert.Null(plan.Unverifiable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MetadataPreview_NativeFailureEscapesTolerantObserve(bool invocation)
    {
        var library = AddLibrary();
        EngineeringException failure = invocation
            ? new EngineeringTargetInvocationException("native")
            : new EngineeringNotSupportedException("native");
        library.MetadataFailures["LanguageSettings"] = failure;
        var item = new LibraryWriteRequestInfo
        {
            Operation = "set_languages",
            Scope = "global",
            LibraryName = "Fixture",
            EditingLanguage = "en-US",
        };
        Assert.Same(failure, Assert.ThrowsAny<EngineeringException>(() => Plan(item)));
        Assert.Equal(
            WorkerFailureCategories.WorkerOperationFailed,
            WorkerExecution.Classify(failure, false)
        );
        Assert.Empty(portal.Transactions);
    }

    [Fact]
    public void MetadataPreview_InactiveCommentHasExactMissingIdentity_UnsupportedOrActiveMissingFails()
    {
        var library = AddLibrary();
        var settings = library.LanguageSettings;
        settings.Languages.Items.Add(Language.Of("pl-PL"));
        var item = new LibraryWriteRequestInfo
        {
            Operation = "set_comments",
            Scope = "global",
            LibraryName = "Fixture",
            Comments = [new() { Culture = "PL-pl", Text = "new" }],
        };
        var plan = Plan(item);
        var missing = Assert.Single(plan.MissingTargets!);
        Assert.Equal("comment", missing.Kind);
        Assert.Equal("pl-PL", missing.Name);
        Assert.Equal("global", missing.Scope);
        Assert.Equal(plan.Library!.LibraryPath, missing.LibraryPath);
        Assert.Empty(missing.FolderPath);
        Assert.Null(missing.FolderKind);
        settings.ActiveLanguages.Items.Add(settings.Languages.Items[0]);
        var missingComment = Assert.Throws<WorkerOperationException>(() => Plan(item));
        Assert.Equal(WorkerFailureCategories.TargetNotFound, missingComment.FailureCategory);
        Assert.Equal(
            "Library 'Fixture' has no comment for 'pl-PL'; activate the language with set_languages first.",
            missingComment.Message
        );
        settings.ActiveLanguages.Items.Clear();
        settings.Languages.Items.Clear();
        var missingLanguage = Assert.Throws<WorkerOperationException>(() => Plan(item));
        Assert.Equal(WorkerFailureCategories.TargetNotFound, missingLanguage.FailureCategory);
        Assert.Equal(
            "Language 'pl-PL' is not supported by library 'Fixture'.",
            missingLanguage.Message
        );
    }

    [Fact]
    public void MetadataCalls_UnplannedActivationMakesCommentAvailableToNextItem()
    {
        var library = AddLibrary();
        var settings = library.LanguageSettings;
        settings.Languages.Items.Add(Language.Of("en-US"));
        settings.Languages.Items.Add(Language.Of("pl-PL"));
        settings.ActiveLanguages.Items.Add(settings.Languages.Items[0]);
        settings.EditingLanguage = settings.ReferenceLanguage = settings.Languages.Items[0];
        library.Comment.With("en-US", "before");
        settings.ActiveLanguages.AddAction = language =>
            library.Comment.With(language.Culture.Name, "");
        var activation = new LibraryWriteRequestInfo
        {
            Operation = "set_languages",
            Scope = "global",
            LibraryName = "Fixture",
            ActivateLanguages = ["pl-PL"],
        };
        var comment = new LibraryWriteRequestInfo
        {
            Operation = "set_comments",
            Scope = "global",
            LibraryName = "Fixture",
            Comments = [new() { Culture = "pl-PL", Text = "new" }],
        };
        foreach (var item in new[] { activation, comment })
            Assert.NotNull(
                LibraryWriter
                    .Write(portal, project, LibraryWriteMethods.ForItem(item), item)
                    .MetadataChange
            );
        Assert.Equal(
            "new",
            library.Comment.Items.Items.Single(x => x.Language.Culture.Name == "pl-PL").Text
        );
        Assert.Equal(2, portal.Transactions.Count);
        Assert.All(portal.Transactions, transaction => Assert.True(transaction.Committed));
    }

    [Fact]
    public void Plan_MissingType_DoesNotHideMissingPlcDestinationFolder()
    {
        AddPlc();
        Assert.Equal(
            WorkerFailureCategories.TargetNotFound,
            Failure(
                new()
                {
                    Operation = "instantiate_type_version",
                    SourceScope = "project",
                    TypeName = "New",
                    PlcName = "PLC",
                    PlcFolderPath = ["Missing"],
                }
            )
        );
    }

    [Fact]
    public void Plan_MissingDestinationFolder_DoesNotHideMissingPlcSource()
    {
        AddLibrary();
        AddPlc();
        Assert.Equal(
            WorkerFailureCategories.TargetNotFound,
            Failure(
                new()
                {
                    Operation = "create_master_copy",
                    Scope = "global",
                    LibraryName = "Fixture",
                    FolderPath = ["New"],
                    PlcName = "PLC",
                    PlcKind = "block",
                    PlcObjectName = "Missing",
                }
            )
        );
    }

    [Fact]
    public void Plan_CreateType_ReportsIndependentToolGuardsWithMissingFolder()
    {
        var plc = AddPlc();
        var type = project.ProjectLibrary!.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion { Parent = type, TypeObject = type };
        plc.BlockGroup.Blocks.Items.Add(
            new FB
            {
                Name = "Motor",
                Parent = plc,
                LibraryTypeInstanceInfo = new() { LibraryTypeVersion = version },
            }
        );
        var plan = Plan(
            new()
            {
                Operation = "create_type",
                PlcName = "PLC",
                PlcKind = "block",
                PlcObjectName = "Motor",
                FolderPath = ["New"],
            }
        );
        Assert.Equal(
            new[] { "library_type_name_exists", "library_source_is_type_instance" },
            plan.GuardIds
        );
        Assert.Equal("New", Assert.Single(plan.MissingTargets!).Name);
    }

    [Fact]
    public void Plan_Release_ShowsPrefilledNumberDefaultMoveAndNumberGuard()
    {
        var type = project.ProjectLibrary!.TypeFolder.AddType("Motor");
        var current = new CodeBlockLibraryTypeVersion
        {
            Parent = type,
            TypeObject = type,
            Guid = Guid.NewGuid(),
            VersionNumber = new(1, 0, 0),
            State = LibraryTypeVersionState.InWork,
        };
        type.Versions.Items.Add(current);
        type.Versions.Items.Add(
            new CodeBlockLibraryTypeVersion
            {
                Parent = type,
                TypeObject = type,
                VersionNumber = new(2, 0, 0),
                State = LibraryTypeVersionState.Committed,
                IsDefault = true,
            }
        );
        var plan = Plan(
            new()
            {
                Operation = "release_type_version",
                Scope = "project",
                TypeName = "Motor",
            }
        );
        Assert.Equal("1.0.0", plan.Type!.VersionNumber);
        Assert.Equal("2.0.0", plan.Type.DefaultBefore);
        Assert.Equal("1.0.0", plan.Type.DefaultAfter);
        Assert.Contains("library_version_not_higher", plan.GuardIds!);
        Assert.Empty(current.ReleaseCalls);
    }

    [Fact]
    public void Plan_Instantiate_TraversesDependencyClosureWithoutMutation()
    {
        AddPlc();
        var library = AddLibrary();
        var type = library.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion
        {
            Parent = type,
            TypeObject = type,
            Guid = Guid.NewGuid(),
            IsDefault = true,
        };
        type.Versions.Items.Add(version);
        var dependency = new CodeBlockLibraryTypeVersion
        {
            TypeObject = library.TypeFolder.AddType("Dependency"),
            Guid = Guid.NewGuid(),
        };
        version.Dependencies.Items.Add(dependency);
        dependency.Dependencies.Items.Add(version);
        var plan = Plan(
            new()
            {
                Operation = "instantiate_type_version",
                SourceScope = "global",
                SourceLibraryName = "Fixture",
                TypeName = "Motor",
                PlcName = "PLC",
            }
        );
        Assert.Contains("Dependency", Assert.Single(plan.Dependencies!));
        Assert.Contains("project library", Assert.Single(plan.Notes!));
        Assert.Empty(version.FindInstancesCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Plan_Delete_UnreadableEvidenceBlocksButFatalLossEscapes(bool fatal)
    {
        AddPlc();
        var type = project.ProjectLibrary!.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion { Parent = type, TypeObject = type };
        type.Versions.Items.Add(version);
        version.FindInstancesAction = _ =>
            throw (
                fatal
                    ? new NonRecoverableException("lost")
                    : new EngineeringNotSupportedException("unreadable")
            );
        var item = new LibraryWriteRequestInfo
        {
            Operation = "delete_type",
            Scope = "project",
            TypeName = "Motor",
        };
        if (fatal)
            Assert.Throws<NonRecoverableException>(() => Plan(item));
        else
            Assert.NotNull(Plan(item).Unverifiable);
    }

    [Fact]
    public void Plan_DeleteType_ListsBlockingInstancesAndMasterCopies()
    {
        var plc = AddPlc();
        var block = new FB { Name = "Motor", Parent = plc };
        var type = project.ProjectLibrary!.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion
        {
            TypeObject = type,
            Parent = type,
            Guid = Guid.NewGuid(),
            VersionNumber = new(1, 0, 0),
            State = LibraryTypeVersionState.Committed,
        };
        type.Versions.Items.Add(version);
        version.MasterCopiesContainingInstances.Items.Add(
            project.ProjectLibrary.MasterCopyFolder.AddCopy("Held")
        );
        version.FindInstancesAction = _ => new List<LibraryTypeInstanceInfo>
        {
            new() { LibraryTypeInstance = block, LibraryTypeVersion = version },
        };
        var plan = Plan(
            new()
            {
                Operation = "delete_type",
                Scope = "project",
                TypeName = "Motor",
            }
        );
        Assert.Equal(type.Guid.ToString("D"), plan.Type!.TypeGuid);
        Assert.Contains("PLC/Motor", plan.BlockingInstances!);
        Assert.Contains("Held", plan.MasterCopiesContainingInstances!);
        Assert.Single(version.FindInstancesCalls);
    }

    [Theory]
    [InlineData("delete_type")]
    [InlineData("delete_type_version")]
    public void Plan_GlobalDelete_ListsMasterCopiesWithoutSearchingProjectInstances(
        string operation
    )
    {
        AddPlc();
        var library = AddLibrary();
        var type = library.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion
        {
            TypeObject = type,
            Parent = type,
            Guid = Guid.NewGuid(),
            VersionNumber = new(1, 0, 0),
            State = LibraryTypeVersionState.Committed,
            IsDefault = true,
        };
        type.Versions.Items.Add(version);
        version.FindInstancesAction = _ =>
            throw new EngineeringTargetInvocationException(
                "The version does not belong to the project."
            );
        version.MasterCopiesContainingInstances.Items.Add(library.MasterCopyFolder.AddCopy("Held"));

        var plan = Plan(
            new()
            {
                Operation = operation,
                Scope = "global",
                LibraryName = "Fixture",
                TypeName = "Motor",
            }
        );

        Assert.Null(plan.Unverifiable);
        Assert.Empty(version.FindInstancesCalls);
        Assert.Empty(plan.BlockingInstances!);
        Assert.Equal(new[] { "Held" }, plan.MasterCopiesContainingInstances);
    }

    [Theory]
    [InlineData("delete_type", false)]
    [InlineData("delete_type", true)]
    [InlineData("delete_type_version", false)]
    [InlineData("delete_type_version", true)]
    public void Plan_GlobalDelete_UnreadableMasterCopiesBlocksButFatalLossEscapes(
        string operation,
        bool fatal
    )
    {
        AddPlc();
        var library = AddLibrary();
        var type = library.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion
        {
            TypeObject = type,
            Parent = type,
            IsDefault = true,
        };
        type.Versions.Items.Add(version);
        version.MasterCopiesContainingInstances.EnumerationFailure = fatal
            ? new NonRecoverableException("lost")
            : new EngineeringNotSupportedException("unreadable");
        var item = new LibraryWriteRequestInfo
        {
            Operation = operation,
            Scope = "global",
            LibraryName = "Fixture",
            TypeName = "Motor",
        };

        if (fatal)
            Assert.Throws<NonRecoverableException>(() => Plan(item));
        else
            Assert.NotNull(Plan(item).Unverifiable);
        Assert.Empty(version.FindInstancesCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void Plan_CreateTypeVersion_ReplacedInWorkOnlyWithReplaceInWork(bool? replaceInWork)
    {
        var (item, _, _) = CreateTypeVersionFixture();
        item.ReplaceInWork = replaceInWork;
        var plan = Plan(item);
        Assert.Equal(replaceInWork == true, plan.Type!.ReplacedInWork);
        Assert.Equal(
            replaceInWork != true,
            plan.Notes?.Any(note => note.Contains("replaceInWork")) == true
        );
    }

    [Fact]
    public void Plan_Instantiate_GlobalVersionAlreadyInProject_NoProjectLibraryNote()
    {
        AddPlc();
        var library = AddLibrary();
        var type = library.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion
        {
            Parent = type,
            TypeObject = type,
            Guid = Guid.NewGuid(),
            IsDefault = true,
        };
        type.Versions.Items.Add(version);
        var local = project.ProjectLibrary!.TypeFolder.AddType("Motor");
        local.Guid = type.Guid;
        local.Versions.Items.Add(
            new CodeBlockLibraryTypeVersion
            {
                Parent = local,
                TypeObject = local,
                Guid = version.Guid,
            }
        );
        var plan = Plan(
            new()
            {
                Operation = "instantiate_type_version",
                SourceScope = "global",
                SourceLibraryName = "Fixture",
                TypeName = "Motor",
                PlcName = "PLC",
            }
        );
        Assert.Null(plan.Notes);
    }

    [Fact]
    public void Plan_Synchronize_SourceTypeFromEarlierItem_DescribesSelector()
    {
        AddLibrary();
        var plan = Plan(
            new()
            {
                Operation = "synchronize_type",
                SourceScope = "project",
                TypeName = "New",
                Scope = "global",
                LibraryName = "Fixture",
            }
        );
        Assert.Equal("type", Assert.Single(plan.MissingTargets!).Kind);
        Assert.Equal("New", plan.Type!.TypeName);
        Assert.Equal("global", plan.Library!.Scope);
    }

    [Fact]
    public void Plan_CreateTypeVersion_EditedCompanion_FailsLikeApply()
    {
        var (item, block, _) = CreateTypeVersionFixture();
        block.ExportAsDocumentsAction = (directory, _) =>
        {
            var file = new FileInfo(Path.Combine(directory.FullName, "Motor.s7dcl"));
            File.WriteAllText(file.FullName, "companion");
            return new() { ExportedDocuments = new List<FileInfo> { file } };
        };
        var docs = new[]
        {
            new TiaMcpServer.Contracts.Block.BlockImportDocument(
                "Motor.xml",
                "Motor.xml",
                "<Document />"
            ),
            new TiaMcpServer.Contracts.Block.BlockImportDocument(
                "Motor.s7dcl",
                "Motor.s7dcl",
                "companion"
            ),
        };
        item.ExpectedContentHash = TiaMcpServer.Contracts.Shared.ContentHashRules.Compute(
            "xml",
            TiaMcpServer.OpennessWorker.Openness.Block.BlockBundleFormat.Compose(docs)
        );
        docs[1] = new("Motor.s7dcl", "Motor.s7dcl", "edited");
        item.Content = TiaMcpServer.OpennessWorker.Openness.Block.BlockBundleFormat.Compose(docs);
        Assert.Equal(WorkerFailureCategories.ValidationError, Failure(item));
    }

    private (
        LibraryWriteRequestInfo Item,
        FB Block,
        CodeBlockLibraryTypeVersion Version
    ) CreateTypeVersionFixture()
    {
        var plc = AddPlc();
        var type = project.ProjectLibrary!.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion
        {
            TypeObject = type,
            Parent = type,
            Guid = Guid.NewGuid(),
            VersionNumber = new(1, 0, 1),
            State = LibraryTypeVersionState.InWork,
        };
        type.Versions.Items.Add(version);
        plc.BlockGroup.Parent = plc;
        const string xml = "<Document />";
        var block = new FB
        {
            Name = "Motor",
            Parent = plc.BlockGroup,
            LibraryTypeInstanceInfo = new() { LibraryTypeVersion = version },
            ExportAction = (file, _) => File.WriteAllText(file.FullName, xml),
            ExportAsDocumentsAction = (_, _) => new(),
        };
        plc.BlockGroup.Blocks.Items.Add(block);
        var item = new LibraryWriteRequestInfo
        {
            Operation = "create_type_version",
            PlcName = "PLC",
            PlcKind = "block",
            PlcObjectName = "Motor",
            Content = xml,
            ExpectedContentHash = TiaMcpServer.Contracts.Shared.ContentHashRules.Compute(
                "xml",
                TiaMcpServer.OpennessWorker.Openness.Block.BlockBundleFormat.Compose(
                    new[]
                    {
                        new TiaMcpServer.Contracts.Block.BlockImportDocument(
                            "Motor.xml",
                            "Motor.xml",
                            xml
                        ),
                    }
                )
            ),
        };
        return (item, block, version);
    }

    [Fact]
    public void Plan_CreateTypeVersion_ShowsReplacedInWorkAndMultiPlcNote()
    {
        var plc = AddPlc();
        var other = AddPlc();
        other.Name = "Other";
        var type = project.ProjectLibrary!.TypeFolder.AddType("Motor");
        var version = new CodeBlockLibraryTypeVersion
        {
            TypeObject = type,
            Parent = type,
            Guid = Guid.NewGuid(),
            VersionNumber = new(1, 0, 1),
            State = LibraryTypeVersionState.InWork,
        };
        type.Versions.Items.Add(version);
        plc.BlockGroup.Parent = plc;
        const string xml = "<Document />";
        var block = new FB
        {
            Name = "Motor",
            Parent = plc.BlockGroup,
            LibraryTypeInstanceInfo = new() { LibraryTypeVersion = version },
            ExportAction = (file, _) => File.WriteAllText(file.FullName, xml),
            ExportAsDocumentsAction = (_, _) => new(),
        };
        plc.BlockGroup.Blocks.Items.Add(block);
        version.FindInstancesAction = scope => new List<LibraryTypeInstanceInfo>
        {
            new()
            {
                LibraryTypeInstance = new FB { Name = "Motor", Parent = (PlcSoftware)scope },
                LibraryTypeVersion = version,
            },
        };
        var plan = Plan(
            new()
            {
                Operation = "create_type_version",
                PlcName = "PLC",
                PlcKind = "block",
                PlcObjectName = "Motor",
                ReplaceInWork = true,
                Content = xml,
                ExpectedContentHash = TiaMcpServer.Contracts.Shared.ContentHashRules.Compute(
                    "xml",
                    TiaMcpServer.OpennessWorker.Openness.Block.BlockBundleFormat.Compose(
                        new[]
                        {
                            new TiaMcpServer.Contracts.Block.BlockImportDocument(
                                "Motor.xml",
                                "Motor.xml",
                                xml
                            ),
                        }
                    )
                ),
            }
        );
        Assert.Equal(version.Guid.ToString("D"), plan.Type!.VersionGuid);
        Assert.True(plan.Type.ReplacedInWork);
        Assert.Contains("PLC/Motor", plan.Type.InstancePaths);
        Assert.Contains(
            "more than one PLC",
            TiaMcpServer.Contracts.Json.WorkerJson.SerializePayload(plan)
        );
    }

    private readonly TiaPortal portal = new();
    private readonly Siemens.Engineering.Project project = new()
    {
        Name = "Bound",
        ProjectLibrary = new ProjectLibrary(),
    };

    private UserGlobalLibrary AddLibrary(string path = @"C:\Libs\Fixture.al21")
    {
        var library = new UserGlobalLibrary { Name = "Fixture", Path = new FileInfo(path) };
        portal.GlobalLibraries.Items.Add(library);
        return library;
    }

    private static LibraryWriteRequestInfo Item(string operation = "create_folder") =>
        new()
        {
            Operation = operation,
            Scope = "global",
            LibraryName = "Fixture",
            FolderKind = "masterCopies",
            Name = "Target",
        };

    private LibraryWritePlanInfo Plan(
        LibraryWriteRequestInfo item,
        ProjectBase? root = null,
        string? method = null
    ) =>
        LibraryWritePlanReader.Plan(
            portal,
            root ?? project,
            method ?? LibraryWriteMethods.PlanFor(item),
            item
        );

    private string Failure(
        LibraryWriteRequestInfo item,
        ProjectBase? root = null,
        string? method = null
    ) => Assert.Throws<WorkerOperationException>(() => Plan(item, root, method)).FailureCategory;

    private PlcSoftware AddPlc()
    {
        var plc = new PlcSoftware { Name = "PLC" };
        var device = new Device { Name = "Device" };
        device.DeviceItems.Items.Add(
            new DeviceItem { Container = new SoftwareContainer { Software = plc } }
        );
        project.Devices.Items.Add(device);
        return plc;
    }

    [Fact]
    public void Plan_MasterCopyNameDiffersOnlyInCase_SetsMasterCopyExists()
    {
        var library = AddLibrary();
        library.MasterCopyFolder.AddCopy("TARGET");
        var item = Item("copy_master_copy");
        item.FolderKind = null;
        item.SourceScope = "global";
        item.SourceLibraryName = "Fixture";
        item.Name = "target";
        var source = library.MasterCopyFolder.AddFolder("Source");
        source.AddCopy("target");
        item.SourceFolderPath = new() { "Source" };

        Assert.True(Plan(item).MasterCopyExists);
    }

    [Fact]
    public void Plan_CreateMasterCopy_UsesPlcSelectorNameForCollision()
    {
        var library = AddLibrary();
        library.MasterCopyFolder.AddCopy("SOURCE");
        AddPlc().BlockGroup.Blocks.Items.Add(new FB { Name = "Source" });
        var item = new LibraryWriteRequestInfo
        {
            Operation = "create_master_copy",
            Scope = "global",
            LibraryName = "Fixture",
            PlcName = "PLC",
            PlcKind = "block",
            PlcObjectName = "Source",
        };

        var plan = Plan(item);
        Assert.True(plan.MasterCopyExists);
        Assert.Equal("Source", plan.Target!.Name);
    }

    [Theory]
    [InlineData("block")]
    [InlineData("plcType")]
    [InlineData("tagTable")]
    public void Plan_CreateMasterCopy_CaseAliasUsesActualSourceSpelling(string kind)
    {
        var library = AddLibrary();
        library.MasterCopyFolder.AddCopy("SOURCE");
        var plc = AddPlc();
        if (kind == "block")
            plc.BlockGroup.Blocks.Items.Add(new FB { Name = "Source" });
        else if (kind == "plcType")
            plc.TypeGroup.Types.Items.Add(new PlcType { Name = "Source" });
        else
            plc.TagTableGroup.TagTables.Items.Add(new PlcTagTable { Name = "Source" });
        var plan = Plan(
            new()
            {
                Operation = "create_master_copy",
                Scope = "global",
                LibraryName = "Fixture",
                PlcName = "PLC",
                PlcKind = kind,
                PlcObjectName = "source",
            }
        );
        Assert.Equal("Source", plan.Target!.Name);
        Assert.True(plan.MasterCopyExists);
    }

    [Fact]
    public void Plan_FolderWithSameName_IsNotMasterCopyCollision()
    {
        var library = AddLibrary();
        library.MasterCopyFolder.AddFolder("Source");
        AddPlc().BlockGroup.Blocks.Items.Add(new FB { Name = "Source" });
        Assert.False(
            Plan(
                new()
                {
                    Operation = "create_master_copy",
                    Scope = "global",
                    LibraryName = "Fixture",
                    PlcName = "PLC",
                    PlcKind = "block",
                    PlcObjectName = "Source",
                }
            ).MasterCopyExists
        );
    }

    [Fact]
    public void Plan_DuplicateGlobalName_NameOnly_TargetAmbiguous()
    {
        AddLibrary();
        AddLibrary(@"C:\Other\Fixture.al21");
        Assert.Equal(WorkerFailureCategories.TargetAmbiguous, Failure(Item()));
    }

    [Fact]
    public void Plan_DuplicateGlobalName_PathSelector_Resolves()
    {
        AddLibrary();
        AddLibrary(@"C:\Other\Fixture.al21");
        var item = Item();
        item.LibraryPath = @"c:\libs\nested\..\FIXTURE.al21";
        Assert.Equal(@"C:\Libs\Fixture.al21", Plan(item).Library!.LibraryPath);
    }

    [Fact]
    public void Plan_UnopenedGlobalLibrary_TargetNotFound()
    {
        portal.GlobalLibraries.Available.Add(
            new() { Name = "Fixture", Path = new FileInfo(@"C:\Libs\Fixture.al21") }
        );
        Assert.Equal(WorkerFailureCategories.TargetNotFound, Failure(Item()));
    }

    [Fact]
    public void Plan_SaveOnCorporateLibrary_TargetKindUnsupported()
    {
        portal.GlobalLibraries.Items.Add(new GlobalLibrary { Name = "Fixture" });
        Assert.Equal(
            WorkerFailureCategories.TargetKindUnsupported,
            Failure(
                new()
                {
                    Operation = "save_global",
                    Scope = "global",
                    LibraryName = "Fixture",
                }
            )
        );
    }

    [Theory]
    [InlineData("masterCopies")]
    [InlineData("types")]
    public void Plan_DeleteFolder_ListsNestedContents_TruncatesAt200(string kind)
    {
        var library = AddLibrary();
        if (kind == "masterCopies")
        {
            var folder = library.MasterCopyFolder.AddFolder("Target").AddFolder("Nested");
            for (var i = 0; i < 205; i++)
                folder.AddCopy($"Entry{i:000}");
        }
        else
        {
            var folder = library.TypeFolder.AddFolder("Target").AddFolder("Nested");
            for (var i = 0; i < 205; i++)
                folder.AddType($"Entry{i:000}");
        }
        var item = Item("delete_folder");
        item.FolderKind = kind;
        var plan = Plan(item);

        Assert.Equal(200, plan.FolderContents.Count);
        Assert.True(plan.ContentsTruncated);
        Assert.Null(plan.Unverifiable);
        Assert.Equal(new[] { "Target", "Nested" }, plan.FolderContents[0].FolderPath);
        Assert.Equal("folder", plan.FolderContents[0].Kind);
        Assert.Equal("Entry000", plan.FolderContents[1].Name);
        if (kind == "types")
            Assert.NotNull(plan.FolderContents[1].TypeGuid);
    }

    [Fact]
    public void Plan_DeleteFolder_Exactly200Contents_IsComplete()
    {
        var folder = AddLibrary().MasterCopyFolder.AddFolder("Target");
        for (var i = 0; i < 200; i++)
            folder.AddCopy($"Entry{i:000}");
        var plan = Plan(Item("delete_folder"));
        Assert.Equal(200, plan.FolderContents.Count);
        Assert.False(plan.ContentsTruncated);
    }

    [Fact]
    public void Plan_UnreadableFolder_SetsUnverifiable()
    {
        var folder = AddLibrary().MasterCopyFolder.AddFolder("Target");
        folder.MasterCopies.EnumerationFailure = new EngineeringNotSupportedException(
            "Unavailable"
        );
        Assert.Contains(
            nameof(EngineeringNotSupportedException),
            Plan(Item("delete_folder")).Unverifiable
        );
    }

    [Fact]
    public void Plan_FatalFolderFailure_Propagates()
    {
        var folder = AddLibrary().MasterCopyFolder.AddFolder("Target");
        var fatal = new NonRecoverableException("Portal lost");
        folder.MasterCopies.EnumerationFailure = fatal;
        Assert.Same(
            fatal,
            Assert.Throws<NonRecoverableException>(() => Plan(Item("delete_folder")))
        );
    }

    [Fact]
    public void Plan_IdentityFailure_Propagates()
    {
        var folder = AddLibrary().MasterCopyFolder.AddFolder("Target");
        var failure = new WorkerOperationException(
            WorkerFailureCategories.BindingConflict,
            "Owner changed"
        );
        folder.MasterCopies.EnumerationFailure = failure;
        Assert.Same(
            failure,
            Assert.Throws<WorkerOperationException>(() => Plan(Item("delete_folder")))
        );
    }

    [Fact]
    public void Plan_OpenAlreadyOpenPath_AlreadyOpenTrue()
    {
        AddLibrary();
        var plan = Plan(
            new()
            {
                Operation = "open_global",
                FilePath = @"c:\libs\sub\..\FIXTURE.al21",
                OpenMode = "readWrite",
            }
        );
        Assert.True(plan.AlreadyOpen);
        Assert.Equal("Fixture", plan.Library!.LibraryName);
    }

    [Fact]
    public void Plan_OpenMatchedLibrary_UnreadableIdentity_Propagates()
    {
        var library = AddLibrary();
        var failure = new EngineeringNotSupportedException("Identity unavailable");
        library.NameFailure = failure;
        Assert.Same(
            failure,
            Assert.Throws<EngineeringNotSupportedException>(() =>
                Plan(
                    new()
                    {
                        Operation = "open_global",
                        FilePath = @"C:\Libs\Fixture.al21",
                        OpenMode = "readWrite",
                    }
                )
            )
        );
    }

    [Fact]
    public void Plan_UnreadableCollisionListing_SetsUnverifiable()
    {
        var library = AddLibrary();
        library.MasterCopyFolder.MasterCopies.EnumerationFailure =
            new EngineeringTargetInvocationException("Unavailable");
        AddPlc().BlockGroup.Blocks.Items.Add(new FB { Name = "Source" });
        Assert.NotNull(
            Plan(
                new()
                {
                    Operation = "create_master_copy",
                    Scope = "global",
                    LibraryName = "Fixture",
                    PlcName = "PLC",
                    PlcKind = "block",
                    PlcObjectName = "Source",
                }
            ).Unverifiable
        );
    }

    [Fact]
    public void Plan_OpenClosedPath_AlreadyOpenFalseWithoutInventedIdentity()
    {
        var plan = Plan(
            new()
            {
                Operation = "open_global",
                FilePath = @"C:\Libs\Fixture.al21",
                OpenMode = "readWrite",
            }
        );
        Assert.False(plan.AlreadyOpen);
        Assert.Null(plan.Library);
        Assert.Null(plan.Target);
    }

    [Fact]
    public void Plan_CreateAndRetrieve_LeaveUnknownNativeIdentityNull()
    {
        foreach (
            var item in new[]
            {
                new LibraryWriteRequestInfo
                {
                    Operation = "create_global",
                    Directory = @"C:\Libs",
                    Name = "New",
                },
                new LibraryWriteRequestInfo
                {
                    Operation = "retrieve_global",
                    Directory = @"C:\Libs",
                    FilePath = @"C:\Libs\Old.zal21",
                    OpenMode = "readWrite",
                },
            }
        )
        {
            var plan = Plan(item);
            Assert.Null(plan.AlreadyOpen);
            Assert.Null(plan.Library);
            Assert.Null(plan.Target);
        }
    }

    [Fact]
    public void Plan_ProjectScope_LocalSession_UnsupportedCapability()
    {
        var item = Item();
        item.Scope = "project";
        item.LibraryName = null;
        Assert.Equal(
            WorkerFailureCategories.UnsupportedCapability,
            Failure(item, new MultiuserProject())
        );
    }

    private sealed class UnknownProject : ProjectBase { }

    [Fact]
    public void Plan_UnknownRoot_UnsupportedCapabilityBeforePortalAccess()
    {
        portal.GlobalLibrariesFailure = new NonRecoverableException("Must not touch Portal");
        Assert.Equal(
            WorkerFailureCategories.UnsupportedCapability,
            Failure(Item(), new UnknownProject())
        );
    }

    [Fact]
    public void Plan_MethodItemMismatch_ValidationErrorBeforeNativeAccess()
    {
        portal.GlobalLibrariesFailure = new NonRecoverableException("Must not touch Portal");
        Assert.Equal(
            WorkerFailureCategories.ValidationError,
            Failure(Item(), method: LibraryWriteMethods.ProjectPlan)
        );
    }

    [Fact]
    public void Plan_MissingAndDuplicateMasterCopy_KeepTargetFailures()
    {
        var folder = AddLibrary().MasterCopyFolder;
        var item = new LibraryWriteRequestInfo
        {
            Operation = "delete_master_copy",
            Scope = "global",
            LibraryName = "Fixture",
            Name = "Copy",
        };
        Assert.Equal("Copy", Assert.Single(Plan(item).MissingTargets!).Name);
        folder.AddCopy("Copy");
        folder.AddCopy("Copy");
        Assert.Equal(WorkerFailureCategories.TargetAmbiguous, Failure(item));
    }

    [Theory]
    [InlineData("block", "blockGroup")]
    [InlineData("plcType", "typeGroup")]
    [InlineData("tagTable", "tagTableGroup")]
    public void PlcTargets_KeepLiteralSegmentsAndCaseInsensitiveMatching(
        string sourceKind,
        string destinationKind
    )
    {
        var plc = AddPlc();
        var blocks = new PlcBlockUserGroup { Name = "Area/One" };
        var types = new PlcTypeUserGroup { Name = "Area/One" };
        var tags = new PlcTagTableGroup { Name = "Area/One" };
        var block = new FB { Name = "Source" };
        var type = new PlcType { Name = "Source" };
        var table = new PlcTagTable { Name = "Source" };
        blocks.Blocks.Items.Add(block);
        types.Types.Items.Add(type);
        tags.TagTables.Items.Add(table);
        plc.BlockGroup.Groups.Items.Add(blocks);
        plc.TypeGroup.Groups.Items.Add(types);
        plc.TagTableGroup.Groups.Items.Add(tags);
        var item = new LibraryWriteRequestInfo
        {
            PlcName = "plc",
            PlcKind = sourceKind,
            PlcFolderPath = new() { "area/one" },
            PlcObjectName = "source",
        };
        var expected =
            sourceKind == "block" ? (IMasterCopySource)block
            : sourceKind == "plcType" ? type
            : table;
        Assert.Same(expected, LibraryWriteTargets.PlcSource(project, item));
        item.PlcKind = destinationKind;
        var (group, kind) = LibraryWriteTargets.PlcDestination(project, item);
        Assert.Same(
            destinationKind == "blockGroup" ? (object)blocks
                : destinationKind == "typeGroup" ? types
                : tags,
            group
        );
        Assert.Equal(destinationKind, kind);
    }

    [Fact]
    public void PlcSource_BaseBlockWithoutMarker_TargetKindUnsupported()
    {
        AddPlc().BlockGroup.Blocks.Items.Add(new PlcBlock { Name = "Source" });
        var item = new LibraryWriteRequestInfo
        {
            PlcName = "PLC",
            PlcKind = "block",
            PlcObjectName = "Source",
        };
        Assert.Equal(
            WorkerFailureCategories.TargetKindUnsupported,
            Assert
                .Throws<WorkerOperationException>(() =>
                    LibraryWriteTargets.PlcSource(project, item)
                )
                .FailureCategory
        );
    }

    [Fact]
    public void Plan_CallsNoMutatingMemberOrUnusedFlag()
    {
        var library = AddLibrary();
        library.ReadOnlyFailure = new NonRecoverableException("Unused flag must not be read");
        var folder = library.MasterCopyFolder.AddFolder("Target");
        var copy = folder.AddCopy("Copy");
        Assert.NotNull(Plan(Item()).Target);
        Assert.Single(Plan(Item("delete_folder")).FolderContents);
        Assert.True(
            Plan(
                new()
                {
                    Operation = "close_global",
                    Scope = "global",
                    LibraryName = "Fixture",
                    CloseAction = "discard",
                }
            ).AlreadyOpen
        );
        Assert.False(folder.Disposed);
        Assert.False(copy.Disposed);
        Assert.Single(library.MasterCopyFolder.Folders.Items);
    }
}
