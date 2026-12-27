using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Plc;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

public class PlcOperationCatalogTests
{
    [Theory]
    [InlineData(256, false)]
    [InlineData(257, false)]
    [InlineData(200000, false)]
    [InlineData(256, true)]
    [InlineData(257, true)]
    [InlineData(200000, true)]
    public void OperationNameDiagnosticLimit_PreservesBoundaryAndBoundsUnknownNames(
        int length,
        bool write
    )
    {
        var name = new string('n', length);
        var item = new PlcOperationRequest { OperationId = "id", Operation = name };

        var validation = write
            ? PlcOperationCatalog.ValidateWrite([item])
            : PlcOperationCatalog.ValidateRead([item]);

        Assert.False(validation.IsValid);
        Assert.Equal("validation_error", validation.Category);
        if (length <= 256)
            Assert.Contains(name, validation.Error);
        else
        {
            Assert.Equal("Each operation name must be at most 256 characters.", validation.Error);
            Assert.DoesNotContain(name, validation.Error);
        }
    }

    private static PlcOperationRequest Block(string id = "a") =>
        new()
        {
            OperationId = id,
            Operation = "get_block_content",
            BlockPath = "PLC_1/Main",
        };

    [Fact]
    public void AcceptsEachReadOperation()
    {
        var ops = new[]
        {
            Block("a"),
            new PlcOperationRequest
            {
                OperationId = "b",
                Operation = "get_type_content",
                TypePath = "PLC_1/Types/T",
                Format = "XML",
                WithDependencies = true,
            },
            new PlcOperationRequest
            {
                OperationId = "c",
                Operation = "list_tag_tables",
                PlcName = "PLC_1",
            },
            new PlcOperationRequest
            {
                OperationId = "d",
                Operation = "list_opcua_server_interfaces",
                PlcName = "PLC_1",
                ExportDirectory = OpcUaExportDirectory,
            },
        };

        Assert.True(PlcOperationCatalog.ValidateRead(ops).IsValid);
    }

    private const string OpcUaExportDirectory = @"C:\TiaMcpTests\opcua-export";

    [Fact]
    public void RejectsOpcUaServerInterfacesWithoutExportDirectory()
    {
        var op = new PlcOperationRequest
        {
            OperationId = "a",
            Operation = "list_opcua_server_interfaces",
        };

        Assert.Contains(
            "missing required field(s): exportDirectory",
            PlcOperationCatalog.ValidateReadItem(op)
        );
    }

    [Theory]
    [InlineData("relative\\path")]
    [InlineData("C:\\")]
    public void RejectsOpcUaServerInterfacesWithInvalidExportDirectory(string exportDirectory)
    {
        var op = new PlcOperationRequest
        {
            OperationId = "a",
            Operation = "list_opcua_server_interfaces",
            ExportDirectory = exportDirectory,
        };

        Assert.Contains("exportDirectory", PlcOperationCatalog.ValidateReadItem(op));
    }

    [Fact]
    public void RejectsExportDirectoryOnOtherOperations()
    {
        var op = Block();
        op.ExportDirectory = OpcUaExportDirectory;

        Assert.Contains(
            "'exportDirectory' is not valid for get_block_content",
            PlcOperationCatalog.ValidateReadItem(op)
        );
    }

    [Fact]
    public void RejectsMoreThanFiftyItems()
    {
        var ops = Enumerable
            .Range(0, OperationBatchRules.MaxItems + 1)
            .Select(i => Block($"op{i}"))
            .ToArray();

        var result = PlcOperationCatalog.ValidateRead(ops);

        Assert.False(result.IsValid);
        Assert.Contains("maximum of 50", result.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void RejectsDuplicateOrBlankOperationId(string blank)
    {
        Assert.False(PlcOperationCatalog.ValidateRead(new[] { Block(blank) }).IsValid);
        var duplicate = PlcOperationCatalog.ValidateRead(new[] { Block("x"), Block("x") });
        Assert.False(duplicate.IsValid);
        Assert.Contains("Duplicate operationId 'x'", duplicate.Error);
    }

    [Fact]
    public void RejectsOperationIdOver256Chars()
    {
        Assert.True(
            PlcOperationCatalog.ValidateRead(new[] { Block(new string('i', 256)) }).IsValid
        );
        Assert.False(
            PlcOperationCatalog.ValidateRead(new[] { Block(new string('i', 257)) }).IsValid
        );
    }

    [Fact]
    public void RejectsInapplicableField()
    {
        var op = Block();
        op.TypePath = "PLC_1/Types/T";

        Assert.True(PlcOperationCatalog.ValidateRead(new[] { op }).IsValid);
        Assert.Contains(
            "'typePath' is not valid for get_block_content",
            PlcOperationCatalog.ValidateReadItem(op)
        );
    }

    [Fact]
    public void TagTableNarrowingIsValidOnlyForListTagTables()
    {
        var narrowed = new PlcOperationRequest
        {
            OperationId = "t",
            Operation = "list_tag_tables",
            PlcName = "PLC_1",
            TableName = "Motors",
            FolderPath = "/Line",
        };
        Assert.Null(PlcOperationCatalog.ValidateReadItem(narrowed));

        var withTable = Block("b");
        withTable.TableName = "Motors";
        var withFolder = new PlcOperationRequest
        {
            OperationId = "c",
            Operation = "get_type_content",
            TypePath = "t",
            FolderPath = "/Line",
        };
        Assert.Contains(
            "'tableName' is not valid for get_block_content",
            PlcOperationCatalog.ValidateReadItem(withTable)
        );
        Assert.Contains(
            "'folderPath' is not valid for get_type_content",
            PlcOperationCatalog.ValidateReadItem(withFolder)
        );
    }

    [Theory]
    [InlineData("", null)]
    [InlineData(null, " ")]
    public void RejectsBlankTagTableNarrowing(string? tableName, string? folderPath)
    {
        var op = new PlcOperationRequest
        {
            OperationId = "t",
            Operation = "list_tag_tables",
            TableName = tableName,
            FolderPath = folderPath,
        };

        Assert.Contains("must be nonblank", PlcOperationCatalog.ValidateReadItem(op));
    }

    [Fact]
    public void RejectsMissingRequiredFieldAndBadFormat()
    {
        var missing = new PlcOperationRequest { OperationId = "a", Operation = "get_type_content" };
        Assert.Contains(
            "missing required field(s): typePath",
            PlcOperationCatalog.ValidateReadItem(missing)
        );

        var badFormat = Block("b");
        badFormat.Format = "yaml";
        Assert.Contains("Invalid format 'yaml'", PlcOperationCatalog.ValidateReadItem(badFormat));
        Assert.True(PlcOperationCatalog.ValidateRead(new[] { missing, badFormat }).IsValid);
    }

    [Fact]
    public void RejectsMalformedReadPathsBeforeDispatch()
    {
        var block = Block("b");
        block.BlockPath = "PLC/SomeFolder/SomeBlock";
        var type = new PlcOperationRequest
        {
            OperationId = "t",
            Operation = "get_type_content",
            TypePath = "PLC/DataTypes/SomeFolder/SomeType",
        };

        Assert.Contains("Block path must be", PlcOperationCatalog.ValidateReadItem(block));
        Assert.Contains("Type path must be", PlcOperationCatalog.ValidateReadItem(type));
    }

    [Fact]
    public void RejectsUnknownMember()
    {
        const string json =
            """{"operationId":"a","operation":"get_block_content","blockPath":"x","bogus":1}""";

        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<PlcOperationRequest>(
                json,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            )
        );
    }

    [Fact]
    public void RejectsIsSafetyOnUpdateTag()
    {
        const string json =
            """{"operationId":"a","operation":"update_tag","tableName":"T","name":"X","isSafety":true}""";

        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<PlcOperationRequest>(
                json,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            )
        );
    }

    [Theory]
    [InlineData("read_cross_references")]
    [InlineData("nope")]
    public void RejectsUnknownOperationName(string name)
    {
        var op = new PlcOperationRequest { OperationId = "a", Operation = name };

        var result = PlcOperationCatalog.ValidateRead(new[] { op });

        Assert.False(result.IsValid);
        Assert.Contains($"Unknown operation '{name}'", result.Error);
    }

    [Theory]
    [InlineData(McpAccessMode.ReadOnly)]
    [InlineData(McpAccessMode.ReadWrite)]
    [InlineData(McpAccessMode.Full)]
    public void EveryReadOperationIsAllowedInEveryMode(McpAccessMode mode)
    {
        var ops = new[]
        {
            Block(),
            new PlcOperationRequest
            {
                OperationId = "b",
                Operation = "get_type_content",
                TypePath = "t",
            },
            new PlcOperationRequest { OperationId = "c", Operation = "list_tag_tables" },
        };

        Assert.Empty(PlcOperationCatalog.ValidateAccessMode(ops, mode));
    }

    // ---- plc_write validation ----

    private const string XmlHash =
        "xml:sha256:0000000000000000000000000000000000000000000000000000000000000000";
    private const string SourceHash =
        "source:sha256:1111111111111111111111111111111111111111111111111111111111111111";

    private static PlcOperationRequest Patch(
        string? format = null,
        string hash = XmlHash,
        string edits = "[{\"oldText\":\"old\",\"newText\":\"\"}]"
    ) =>
        new()
        {
            OperationId = "patch",
            Operation = "patch_block_logic",
            BlockPath = "PLC_1/Main",
            ExpectedContentHash = hash,
            Format = format,
            Edits = JsonSerializer.Deserialize<PlcTextEdit[]>(
                edits,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }
            )!,
        };

    [Theory]
    [InlineData(null, XmlHash)]
    [InlineData("source", SourceHash)]
    public void PatchAcceptsXmlDefaultAndSourceWithEmptyReplacement(string? format, string hash) =>
        Assert.True(PlcOperationCatalog.ValidateWrite([Patch(format, hash)]).IsValid);

    [Theory]
    [InlineData("[]", "edits")]
    [InlineData("[{\"oldText\":\"  \",\"newText\":\"x\"}]", "edits[0].oldText")]
    public void PatchRejectsEmptyEditsOrBlankAnchor(string edits, string expected)
    {
        var result = PlcOperationCatalog.ValidateWrite([Patch(edits: edits)]);
        Assert.False(result.IsValid);
        Assert.Contains(expected, result.Error);
    }

    [Fact]
    public void PatchRequiresEdits()
    {
        var item = new PlcOperationRequest
        {
            OperationId = "patch",
            Operation = "patch_block_logic",
            BlockPath = "PLC_1/Main",
            ExpectedContentHash = XmlHash,
        };
        Assert.Contains(
            "missing required field(s): edits",
            PlcOperationCatalog.ValidateWrite([item]).Error
        );
    }

    [Fact]
    public void PatchFieldApplicabilityIsClosed()
    {
        var patch = Patch();
        patch.Content = "x";
        patch.TypePath = "PLC_1/Types/T";
        var error = PlcOperationCatalog.ValidateWrite([patch]).Error;
        Assert.Contains("'content' is not valid for patch_block_logic", error);
        Assert.Contains("'typePath' is not valid for patch_block_logic", error);
        patch.Operation = "update_block_logic";
        Assert.Contains(
            "'edits' is not valid for update_block_logic",
            PlcOperationCatalog.ValidateWrite([patch]).Error
        );
    }

    [Theory]
    [InlineData("deadbeef", "malformed")]
    [InlineData(SourceHash, "'xml'")]
    public void PatchRetainsHashValidation(string hash, string expected) =>
        Assert.Contains(expected, PlcOperationCatalog.ValidateWrite([Patch(hash: hash)]).Error);

    [Theory]
    [InlineData("PLC_1/Main", "PLC_1/Blocks/Main")]
    [InlineData("PLC_1/Blocks/Main", "PLC_1/Main")]
    [InlineData("PLC_1/Main", "PLC_1/Main")]
    [InlineData("PLC_1/Blocks/Main", "PLC_1/Blocks/Main")]
    public void PatchRejectsBlockCreatedEarlierWithEquivalentPath(
        string createPath,
        string patchPath
    )
    {
        var patch = Patch();
        patch.BlockPath = patchPath;
        var error = PlcOperationCatalog
            .ValidateWrite([CreateBlock("create", createPath), patch])
            .Error;
        Assert.Contains("Operation 'patch_block_logic'", error);
        Assert.Contains("created earlier in this call", error);
    }

    [Fact]
    public void PatchIsAWriteAndUsesPublicNameAuthorization()
    {
        var patch = Patch();
        Assert.Contains(
            "'patch_block_logic' is a write operation",
            PlcOperationCatalog.ValidateRead([patch]).Error
        );
        Assert.NotEmpty(PlcOperationCatalog.ValidateAccessMode([patch], McpAccessMode.ReadOnly));
        Assert.Empty(PlcOperationCatalog.ValidateAccessMode([patch], McpAccessMode.ReadWrite));
        Assert.Empty(PlcOperationCatalog.ValidateAccessMode([patch], McpAccessMode.Full));
    }

    private static PlcOperationRequest UpdateBlock(
        string id = "u",
        string? hash = XmlHash,
        string? format = null
    ) =>
        new()
        {
            OperationId = id,
            Operation = "update_block_logic",
            BlockPath = "PLC_1/Blocks/Main",
            Content = "<Document/>",
            ExpectedContentHash = hash,
            Format = format,
        };

    private static PlcOperationRequest CreateBlock(string id, string path) =>
        new()
        {
            OperationId = id,
            Operation = "create_block",
            BlockPath = path,
            BlockType = "FB",
        };

    private static PlcOperationRequest Group(string operation, string path, string id = "g") =>
        new()
        {
            OperationId = id,
            Operation = operation,
            BlockPath = operation.Contains("type", StringComparison.Ordinal) ? null : path,
            TypePath = operation.Contains("type", StringComparison.Ordinal) ? path : null,
        };

    private static PlcOperationRequest CreateTyped(
        string blockType,
        string? language = null,
        string? obEventClass = null
    ) =>
        new()
        {
            OperationId = "c",
            Operation = "create_block",
            BlockPath = "PLC_1/Main",
            BlockType = blockType,
            Language = language,
            ObEventClass = obEventClass,
        };

    [Fact]
    public void CreateBlockRejectsUnknownObEventClass()
    {
        var result = PlcOperationCatalog.ValidateWrite(
            new[] { CreateTyped("OB", obEventClass: "TimeDelay") }
        );

        Assert.False(result.IsValid);
        Assert.Contains(
            "Operation 'create_block' (operationId 'c'): obEventClass 'TimeDelay' is not valid. Valid values: ",
            result.Error
        );
        Assert.Contains("TimeDelayInterrupt", result.Error);
    }

    [Fact]
    public void CreateBlockRejectsObEventClassForFb()
    {
        var result = PlcOperationCatalog.ValidateWrite(
            new[] { CreateTyped("FB", obEventClass: "Startup") }
        );

        Assert.False(result.IsValid);
        Assert.Contains(
            "Operation 'create_block' (operationId 'c'): obEventClass applies only to blockType OB.",
            result.Error
        );
    }

    [Theory]
    [InlineData("OB", "GRAPH")]
    [InlineData("ob", "graph")]
    [InlineData("FC", "GRAPH")]
    [InlineData("fc", "graph")]
    public void CreateBlockRejectsGraphOutsideFunctionBlocks(string blockType, string language)
    {
        var result = PlcOperationCatalog.ValidateWrite(new[] { CreateTyped(blockType, language) });

        Assert.False(result.IsValid);
        Assert.Contains(
            "Operation 'create_block' (operationId 'c'): GRAPH is supported only for function blocks (FB).",
            result.Error
        );
    }

    [Theory]
    [InlineData(
        "GlobalDB",
        "SCL",
        "Block type 'GLOBALDB' uses language 'DB'; 'SCL' is not supported."
    )]
    [InlineData(
        "globaldb",
        "lad",
        "Block type 'GLOBALDB' uses language 'DB'; 'LAD' is not supported."
    )]
    [InlineData("DB", "FBD", "Block type 'DB' uses language 'DB'; 'FBD' is not supported.")]
    [InlineData("UDT", null, "Unsupported block type 'UDT'.")]
    [InlineData("FC", "CEM", "Unsupported programming language 'CEM'.")]
    public void CreateBlockRejectsUnsupportedTypeLanguagePair(
        string blockType,
        string? language,
        string expected
    )
    {
        var result = PlcOperationCatalog.ValidateWrite(new[] { CreateTyped(blockType, language) });

        Assert.False(result.IsValid);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.Category);
        Assert.Contains($"Operation 'create_block' (operationId 'c'): {expected}", result.Error);
    }

    [Theory]
    [InlineData("GlobalDB", null)]
    [InlineData("GlobalDB", "DB")]
    [InlineData("fc", "scl")]
    [InlineData("FB", null)]
    public void CreateBlockAcceptsSupportedTypeLanguagePair(string blockType, string? language) =>
        Assert.True(
            PlcOperationCatalog.ValidateWrite(new[] { CreateTyped(blockType, language) }).IsValid
        );

    [Fact]
    public void CreateBlockAcceptsNullObEventClassForFb() =>
        Assert.True(
            PlcOperationCatalog.ValidateWrite(new[] { CreateTyped("FB", "GRAPH") }).IsValid
        );

    [Fact]
    public void CreateBlockAcceptsEveryClassForOb()
    {
        foreach (var cls in ObEventClasses.All)
        {
            Assert.True(
                PlcOperationCatalog
                    .ValidateWrite(new[] { CreateTyped("OB", "SCL", cls.Name) })
                    .IsValid,
                cls.Name
            );
        }

        Assert.True(PlcOperationCatalog.ValidateWrite(new[] { CreateTyped("OB") }).IsValid);
    }

    [Fact]
    public void CreateBlockAcceptsLowerCaseObWithValidClass() =>
        Assert.True(
            PlcOperationCatalog.ValidateWrite(new[] { CreateTyped("ob", "SCL", "Startup") }).IsValid
        );

    [Fact]
    public void RejectsReadOperationInWrite()
    {
        var result = PlcOperationCatalog.ValidateWrite(new[] { Block() });

        Assert.False(result.IsValid);
        Assert.Contains("'get_block_content' is a read operation; use plc_read.", result.Error);
    }

    [Fact]
    public void ReadValidationRejectsWriteOperation()
    {
        var result = PlcOperationCatalog.ValidateRead(new[] { UpdateBlock() });

        Assert.False(result.IsValid);
        Assert.Contains("'update_block_logic' is a write operation; use plc_write.", result.Error);
    }

    [Fact]
    public void AcceptsAValidUpdateBlock() =>
        Assert.True(PlcOperationCatalog.ValidateWrite(new[] { UpdateBlock() }).IsValid);

    [Fact]
    public void RequiresContentAndExpectedContentHash()
    {
        var op = new PlcOperationRequest
        {
            OperationId = "u",
            Operation = "update_type_content",
            TypePath = "PLC_1/Types/T",
        };

        var result = PlcOperationCatalog.ValidateWrite(new[] { op });

        Assert.False(result.IsValid);
        Assert.Contains("missing required field(s): content, expectedContentHash", result.Error);
    }

    private static PlcOperationRequest CreateType(string id, string path) =>
        new()
        {
            OperationId = id,
            Operation = "create_type",
            TypePath = path,
            Content = "TYPE T",
        };

    private static PlcOperationRequest DeleteType(string id, string path) =>
        new()
        {
            OperationId = id,
            Operation = "delete_type",
            TypePath = path,
        };

    [Theory]
    [InlineData("T")]
    [InlineData("PLC/T")]
    public void CreateType_BareName_IsValidationError(string path)
    {
        var result = PlcOperationCatalog.ValidateWrite([CreateType("create", path)]);

        Assert.False(result.IsValid);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.Category);
        Assert.Contains("deterministic", result.Error);
    }

    [Theory]
    [InlineData("T")]
    [InlineData("PLC/T")]
    public void DeleteType_BareName_IsAccepted(string path) =>
        Assert.True(PlcOperationCatalog.ValidateWrite([DeleteType("delete", path)]).IsValid);

    [Theory]
    [InlineData("PLC/Types/A%2FB")]
    [InlineData("PLC/Types/A%252FB")]
    [InlineData("PLC/Types/F%2fG/T")]
    [InlineData("PLC%2F1/Units/U%2F1/Types/G%2525/T%2F1")]
    public void EscapedTypePath_IsAcceptedForReadsAndEveryTypeWrite(string path)
    {
        Assert.True(
            PlcOperationCatalog
                .ValidateRead([
                    new()
                    {
                        OperationId = "read",
                        Operation = "get_type_content",
                        TypePath = path,
                    },
                ])
                .IsValid
        );

        var writes = new[]
        {
            CreateType("w", path),
            DeleteType("w", path),
            new PlcOperationRequest
            {
                OperationId = "w",
                Operation = "update_type_content",
                TypePath = path,
                Content = "TYPE T",
                ExpectedContentHash = "source:sha256:" + new string('a', 64),
            },
            Group("create_type_group", path, "w"),
            Group("delete_type_group", path, "w"),
        };
        foreach (var write in writes)
            Assert.True(PlcOperationCatalog.ValidateWrite([write]).IsValid, write.Operation);
    }

    [Theory]
    [InlineData("PLC/Types/a%2fb", false)]
    [InlineData("PLC/Types/A/B", true)]
    [InlineData("PLC/Types/A%252FB", true)]
    public void RepeatedTypeCreatesCompareDecodedSegments(string second, bool valid)
    {
        var result = PlcOperationCatalog.ValidateWrite([
            CreateType("first", "PLC/Types/A%2FB"),
            CreateType("second", second),
        ]);
        Assert.Equal(valid, result.IsValid);
    }

    [Fact]
    public void CreateType_DefaultFormatIsSource() =>
        Assert.Equal(SourceFormatNames.Source, PlcFormatNames.Normalize("create_type", null));

    [Theory]
    [InlineData("PLC/Types/Folder/T")]
    [InlineData("t")]
    public void UpdateType_AfterCreateSameCall_IsValidationError(string updatePath)
    {
        var update = new PlcOperationRequest
        {
            OperationId = "update",
            Operation = "update_type_content",
            TypePath = updatePath,
            Content = "replacement content",
            ExpectedContentHash = SourceHash,
        };

        var result = PlcOperationCatalog.ValidateWrite([
            CreateType("create", "PLC/Types/Folder/T"),
            update,
        ]);

        Assert.False(result.IsValid);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.Category);
        Assert.Contains("no content hash can exist for it", result.Error);
    }

    [Fact]
    public void CreateType_Twice_IsValidationError()
    {
        var result = PlcOperationCatalog.ValidateWrite([
            CreateType("first", "PLC/Types/T"),
            CreateType("second", "plc/types/t"),
        ]);

        Assert.False(result.IsValid);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.Category);
        Assert.Contains("created earlier in this call", result.Error);
    }

    [Fact]
    public void DeleteType_Twice_IsValidationError()
    {
        var result = PlcOperationCatalog.ValidateWrite([
            DeleteType("first", "PLC/Types/T"),
            DeleteType("second", "T"),
        ]);

        Assert.False(result.IsValid);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.Category);
        Assert.Contains("deleted earlier in this call", result.Error);
    }

    [Theory]
    [InlineData("PLC/Types/T")]
    [InlineData("T")]
    public void CreateDeleteCreate_SameType_IsAccepted(string deletePath) =>
        Assert.True(
            PlcOperationCatalog
                .ValidateWrite([
                    CreateType("first", "PLC/Types/T"),
                    DeleteType("delete", deletePath),
                    CreateType("second", "PLC/Types/T"),
                ])
                .IsValid
        );

    [Theory]
    [InlineData("PLC/Types/G/T", "PLC/Types/G")]
    [InlineData("PLC/Types/G/T", "plc/g")]
    [InlineData("PLC/Units/U/Types/Parent/G/Child/T", "PLC/Units/U/Types/Parent/G")]
    public void CreateDeleteGroupRecreateCreate_DescendantType_IsAccepted(
        string typePath,
        string groupPath
    )
    {
        var result = PlcOperationCatalog.ValidateWrite([
            CreateType("first", typePath),
            Group("delete_type_group", groupPath, "drop"),
            Group("create_type_group", groupPath, "recreate"),
            CreateType("second", typePath),
        ]);

        Assert.True(result.IsValid, result.Error);
    }

    [Theory]
    [InlineData("PLC/Types/G2/T", "PLC/Types/G")]
    [InlineData("PLC/Units/U2/Types/G/T", "PLC/Units/U1/Types/G")]
    [InlineData("PLC/Units/U/Types/G/T", "PLC/Types/G")]
    [InlineData("OtherPLC/Types/G/T", "PLC/Types/G")]
    public void CreateType_TwiceWithUnrelatedGroupDeletion_IsValidationError(
        string typePath,
        string groupPath
    )
    {
        var result = PlcOperationCatalog.ValidateWrite([
            CreateType("first", typePath),
            Group("delete_type_group", groupPath, "drop"),
            CreateType("second", typePath),
        ]);

        Assert.False(result.IsValid);
        Assert.Equal(WorkerFailureCategories.ValidationError, result.Category);
        Assert.Contains("created earlier in this call", result.Error);
    }

    [Fact]
    public void RejectsHashFormatMismatch()
    {
        var result = PlcOperationCatalog.ValidateWrite(
            new[] { UpdateBlock(hash: SourceHash, format: "xml") }
        );

        Assert.False(result.IsValid);
        Assert.Contains("'source'", result.Error);
        Assert.Contains("'xml'", result.Error);
    }

    [Fact]
    public void RejectsHashFormatMismatchAgainstTheDefaultFormat()
    {
        var result = PlcOperationCatalog.ValidateWrite(new[] { UpdateBlock(hash: SourceHash) });

        Assert.False(result.IsValid);
        Assert.Contains("expectedContentHash", result.Error);
    }

    [Theory]
    [InlineData("deadbeef")]
    [InlineData("xml:sha256:ABC")]
    [InlineData("xml:md5:0000000000000000000000000000000000000000000000000000000000000000")]
    public void RejectsMalformedHash(string hash)
    {
        var result = PlcOperationCatalog.ValidateWrite(new[] { UpdateBlock(hash: hash) });

        Assert.False(result.IsValid);
        Assert.Contains("malformed", result.Error);
    }

    [Fact]
    public void RejectsContentOpOnBlockCreatedEarlierInCall()
    {
        var ops = new[] { CreateBlock("c", "PLC_1/Blocks/Main"), UpdateBlock("u") };

        var result = PlcOperationCatalog.ValidateWrite(ops);

        Assert.False(result.IsValid);
        Assert.Contains("created earlier in this call", result.Error);
    }

    [Fact]
    public void CrossItemCheck_DoesNotEchoOversizedOperationId()
    {
        var id = new string('o', 300);
        var ops = new[] { CreateBlock("c", "PLC_1/Blocks/Main"), UpdateBlock(id) };

        var error = PlcOperationCatalog.ValidateWrite(ops).Error;

        Assert.Contains("at most 256 characters", error);
        Assert.DoesNotContain(id, error);
        Assert.DoesNotContain("created earlier in this call", error);
    }

    [Fact]
    public void CrossItemCheck_StillReportedBesideAnUnrelatedFieldError()
    {
        var unrelated = CreateBlock("bad", "PLC_1/Blocks/Other");
        unrelated.TypePath = "PLC_1/Types/T";
        var ops = new[] { CreateBlock("c", "PLC_1/Blocks/Main"), UpdateBlock("u"), unrelated };

        var error = PlcOperationCatalog.ValidateWrite(ops).Error;

        Assert.Contains("created earlier in this call", error);
        Assert.Contains("'typePath' is not valid for create_block", error);
    }

    [Fact]
    public void RejectsNullOrEmptyBatch()
    {
        Assert.Equal(
            "Batch must contain at least one operation.",
            PlcOperationCatalog.ValidateRead(null).Error
        );
        Assert.Equal(
            "Batch must contain at least one operation.",
            PlcOperationCatalog.ValidateRead(Array.Empty<PlcOperationRequest>()).Error
        );
    }

    [Fact]
    public void AcceptsContentOpOnABlockCreatedLater()
    {
        var ops = new[] { UpdateBlock("u"), CreateBlock("c", "PLC_1/Blocks/Main") };

        Assert.True(PlcOperationCatalog.ValidateWrite(ops).IsValid);
    }

    [Theory]
    [InlineData("create_block_group")]
    [InlineData("delete_block_group")]
    [InlineData("create_type_group")]
    [InlineData("delete_type_group")]
    public void RejectsOneSegmentGroupPath(string operation)
    {
        var result = PlcOperationCatalog.ValidateWrite(new[] { Group(operation, "Main") });

        Assert.False(result.IsValid);
        Assert.Contains("PLC/Name", result.Error);
    }

    [Fact]
    public void RejectsOneSegmentCreatePath()
    {
        var result = PlcOperationCatalog.ValidateWrite(new[] { CreateBlock("c", "Main") });

        Assert.False(result.IsValid);
        Assert.Contains("PLC/Name", result.Error);
    }

    [Theory]
    [InlineData("create_block_group", "PLC_1/Group")]
    [InlineData("delete_block_group", "PLC_1/Blocks/Group")]
    [InlineData("create_type_group", "PLC_1/Group")]
    [InlineData("delete_type_group", "PLC_1/Units/U/Types/Folder/Group")]
    public void AcceptsTwoSegmentRootGroupPath(string operation, string path) =>
        Assert.True(PlcOperationCatalog.ValidateWrite(new[] { Group(operation, path) }).IsValid);

    [Theory]
    [InlineData("PLC_1/Main")]
    [InlineData("PLC_1/Blocks/Group/Main")]
    public void AcceptsTwoSegmentRootCreatePath(string path) =>
        Assert.True(PlcOperationCatalog.ValidateWrite(new[] { CreateBlock("c", path) }).IsValid);

    [Fact]
    public void RejectsInapplicableFieldsOnWrites()
    {
        var op = new PlcOperationRequest
        {
            OperationId = "d",
            Operation = "delete_block",
            BlockPath = "PLC_1/Blocks/B",
            Content = "x",
        };

        var result = PlcOperationCatalog.ValidateWrite(new[] { op });

        Assert.False(result.IsValid);
        Assert.Contains("'content' is not valid for delete_block", result.Error);
    }

    private static readonly (
        string Name,
        string[] Required,
        string[] Optional
    )[] ExpectedWriteFields =
    {
        // Dedicated PLC write catalog: patch input is distinct from full replacement content.
        (
            "patch_block_logic",
            new[] { "blockPath", "expectedContentHash", "edits" },
            new[] { "format" }
        ),
        (
            "update_block_logic",
            new[] { "blockPath", "content", "expectedContentHash" },
            new[] { "format" }
        ),
        ("create_tag_table", new[] { "tableName" }, new[] { "plcName", "folderPath" }),
        ("delete_tag_table", new[] { "tableName" }, new[] { "plcName", "folderPath" }),
        (
            "create_tag",
            new[] { "tableName", "name", "dataType" },
            new[] { "plcName", "folderPath", "logicalAddress", "comment" }
        ),
        (
            "update_tag",
            new[] { "tableName", "name" },
            new[]
            {
                "plcName",
                "folderPath",
                "newName",
                "dataType",
                "logicalAddress",
                "externalAccessible",
                "externalVisible",
                "externalWritable",
                "comment",
            }
        ),
        ("delete_tag", new[] { "tableName", "name" }, new[] { "plcName", "folderPath" }),
        (
            "create_user_constant",
            new[] { "tableName", "name", "dataType", "value" },
            new[] { "plcName", "folderPath", "comment" }
        ),
        (
            "update_user_constant",
            new[] { "tableName", "name" },
            new[] { "plcName", "folderPath", "dataType", "value", "comment" }
        ),
        ("delete_user_constant", new[] { "tableName", "name" }, new[] { "plcName", "folderPath" }),
        ("create_block", new[] { "blockPath", "blockType" }, new[] { "language", "obEventClass" }),
        ("delete_block", new[] { "blockPath" }, Array.Empty<string>()),
        ("create_block_group", new[] { "blockPath" }, Array.Empty<string>()),
        ("delete_block_group", new[] { "blockPath" }, Array.Empty<string>()),
        (
            "update_type_content",
            new[] { "typePath", "content", "expectedContentHash" },
            new[] { "format" }
        ),
        ("create_type", new[] { "typePath", "content" }, new[] { "format" }),
        ("delete_type", new[] { "typePath" }, Array.Empty<string>()),
        ("create_type_group", new[] { "typePath" }, Array.Empty<string>()),
        ("delete_type_group", new[] { "typePath" }, Array.Empty<string>()),
    };

    [Fact]
    public void WriteSpecsMatchTheDedicatedCatalogFieldSets()
    {
        Assert.Equal(19, ExpectedWriteFields.Length);
        foreach (var (name, expectedRequired, expectedOptional) in ExpectedWriteFields)
        {
            Assert.True(
                PlcOperationCatalog.TryGetWriteFields(name, out var required, out var optional),
                name
            );
            Assert.Equal(expectedRequired.OrderBy(x => x), required.OrderBy(x => x));
            Assert.Equal(expectedOptional.OrderBy(x => x), optional.OrderBy(x => x));
        }

        Assert.Equal(19, PlcOperationCatalog.WriteOperationNames.Count);
        Assert.Equal(
            ExpectedWriteFields.Select(e => e.Name).OrderBy(x => x),
            PlcOperationCatalog.WriteOperationNames.OrderBy(x => x)
        );
    }

    [Theory]
    [InlineData("start_plc")]
    [InlineData("stop_plc")]
    public void WriteValidationRejectsPlcRunStopAsUnknown(string name)
    {
        var op = new PlcOperationRequest { OperationId = "a", Operation = name };

        var result = PlcOperationCatalog.ValidateWrite(new[] { op });

        Assert.False(result.IsValid);
        Assert.Contains($"Unknown operation '{name}'", result.Error);
        Assert.False(PlcOperationCatalog.TryGetWriteFields(name, out _, out _));
    }
}
