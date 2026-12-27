using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Plc;

namespace TiaMcpServer.Worker;

public partial class OpennessWorkerClient
{
    public Task<WorkerCallResult> GetBlockContentAsync(
        string blockPath,
        string? format = null,
        bool? withDependencies = null
    )
    {
        return SendBoundProjectRequestAsync(
            "get_block_content",
            null,
            request =>
            {
                request.BlockPath = blockPath;
                request.Format = format;
                request.WithDependencies = withDependencies;
            },
            string.Empty
        );
    }

    public async Task<WorkerCallResult> UpdateBlockLogicAsync(
        string blockPath,
        string yamlContent,
        string? format = null,
        string? expectedContentHash = null,
        bool deferCompilation = false
    )
    {
        var hasNormalizedFormat = SourceFormatNames.TryNormalize(
            format,
            SourceFormatNames.Xml,
            out var normalizedFormat,
            out _
        );
        var requestFormat = hasNormalizedFormat ? normalizedFormat : format;
        var validationFormat = hasNormalizedFormat ? normalizedFormat : null;

        var result = await SendBoundProjectRequestAsync(
                "update_block_logic",
                null,
                request =>
                {
                    request.BlockPath = blockPath;
                    request.Content = yamlContent;
                    request.ExpectedContentHash = expectedContentHash;
                    request.Format = requestFormat;
                    request.DeferBlockCompilation = deferCompilation;
                },
                string.Empty
            )
            .ConfigureAwait(false);

        return NormalizeBlockImportOutcome(result, validationFormat, deferCompilation);
    }

    internal static WorkerCallResult NormalizeBlockImportOutcome(
        WorkerCallResult result,
        string? validationFormat,
        bool deferCompilation = false
    )
    {
        if (
            result.PlcWriteExecution is { MutationState: PlcWriteMutationStates.None }
            && result.BlockImportOutcome?.TargetMutationCommitted == true
        )
            return PlcWriteExecutionContract.Normalize(result);

        if (result.DispatchState != WorkerDispatchState.Sent)
        {
            return result with
            {
                BlockImportOutcome = BlockImportOutcomeSynthesizer.Synthesize(
                    result.DispatchState,
                    validationFormat
                ),
            };
        }

        // A preflight refusal before any native mutation has no import outcome to describe.
        if (
            !result.Success
            && result.BlockImportOutcome is null
            && result.PlcWriteExecution is { MutationState: PlcWriteMutationStates.None }
            && !PlcWriteExecutionContract.MayHaveMutated(result)
        )
            return result;

        if (
            BlockImportOutcomeValidator.Validate(
                result.BlockImportOutcome,
                validationFormat,
                deferCompilation
            )
        )
        {
            return result;
        }

        return WorkerCallResult.Fail(
            WorkerFailureCategories.ProtocolError,
            "The TIA Openness worker returned invalid import outcome evidence.",
            result.Warnings
        ) with
        {
            ResolvedProjectPath = result.ResolvedProjectPath,
            SessionIdentity = result.SessionIdentity,
            PortalProcessId = result.PortalProcessId,
            IsPostOperationFailure = result.IsPostOperationFailure,
            PlcWriteExecution = new()
            {
                Target = result.PlcWriteExecution?.Target,
                MutationState = PlcWriteMutationStates.Possible,
            },
            DispatchState = WorkerDispatchState.Sent,
            BlockImportOutcome = BlockImportOutcomeSynthesizer.Synthesize(
                WorkerDispatchState.Sent,
                validationFormat
            ),
        };
    }

    /// <summary>
    /// Reads a PLC data type's exported source. Mirrors <see cref="GetBlockContentAsync"/>: same
    /// <see cref="SendBoundProjectRequestAsync"/> construction, same result handling, no bespoke logic.
    /// </summary>
    public Task<WorkerCallResult> GetTypeContentAsync(
        string typePath,
        string? format,
        bool? withDependencies = null
    )
    {
        return SendBoundProjectRequestAsync(
            "get_type_content",
            null,
            request =>
            {
                request.TypePath = typePath;
                request.Format = format;
                request.WithDependencies = withDependencies;
            },
            string.Empty
        );
    }

    /// <summary>
    /// Writes a PLC data type's exported source. Mirrors <see cref="UpdateBlockLogicAsync"/>,
    /// including the typed import outcome check; an omitted format defaults to source.
    /// </summary>
    public Task<WorkerCallResult> UpdateTypeContentAsync(
        string typePath,
        string sourceContent,
        string? format,
        string? expectedContentHash = null
    ) =>
        WriteTypeContentAsync(
            "update_type_content",
            typePath,
            sourceContent,
            format,
            expectedContentHash
        );

    public Task<WorkerCallResult> CreateTypeAsync(
        string typePath,
        string content,
        string? format
    ) => WriteTypeContentAsync("create_type", typePath, content, format, expectedContentHash: null);

    public Task<WorkerCallResult> DeleteTypeAsync(string typePath) =>
        SendBoundProjectRequestAsync(
            "delete_type",
            null,
            request => request.TypePath = typePath,
            string.Empty
        );

    public Task<WorkerCallResult> CreateTypeGroupAsync(string typePath) =>
        SendBoundProjectRequestAsync(
            "create_type_group",
            null,
            request => request.TypePath = typePath,
            string.Empty
        );

    public Task<WorkerCallResult> DeleteTypeGroupAsync(string typePath) =>
        SendBoundProjectRequestAsync(
            "delete_type_group",
            null,
            request => request.TypePath = typePath,
            string.Empty
        );

    private async Task<WorkerCallResult> WriteTypeContentAsync(
        string method,
        string typePath,
        string content,
        string? format,
        string? expectedContentHash
    )
    {
        var hasNormalizedFormat = SourceFormatNames.TryNormalize(
            format,
            SourceFormatNames.Source,
            out var normalizedFormat,
            out _
        );

        var result = await SendBoundProjectRequestAsync(
                method,
                null,
                request =>
                {
                    request.TypePath = typePath;
                    request.Content = content;
                    request.ExpectedContentHash = expectedContentHash;
                    request.Format = format;
                },
                string.Empty
            )
            .ConfigureAwait(false);

        return NormalizeBlockImportOutcome(result, hasNormalizedFormat ? normalizedFormat : null);
    }

    public Task<WorkerCallResult> ListTagTablesAsync(
        string? plcName,
        string? tableName = null,
        string? folderPath = null,
        bool includeComments = false,
        PlcCommentTarget[]? commentTargets = null
    )
    {
        return SendBoundProjectRequestAsync(
            "list_tag_tables",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.IncludeComments = includeComments;
                request.PlcCommentTargets = commentTargets;
            },
            "[]"
        );
    }

    public Task<WorkerCallResult> ListOpcUaServerInterfacesAsync(
        string? plcName,
        string exportDirectory
    )
    {
        return SendBoundProjectRequestAsync(
            "list_opcua_server_interfaces",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.OpcUaExportDirectory = exportDirectory;
            },
            "[]"
        );
    }

    public Task<WorkerCallResult> CompileCheckAsync(string? blockPath, string? plcName)
    {
        return SendBoundProjectRequestAsync(
            "compile_check",
            null,
            request =>
            {
                request.BlockPath = blockPath;
                request.PlcName = plcName;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> CreateTagTableAsync(
        string? plcName,
        string tableName,
        string? folderPath
    )
    {
        return SendBoundProjectRequestAsync(
            "create_tag_table",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> DeleteTagTableAsync(
        string? plcName,
        string tableName,
        string? folderPath
    )
    {
        return SendBoundProjectRequestAsync(
            "delete_tag_table",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> CreateTagAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string dataType,
        string? logicalAddress,
        PlcComment[]? comment = null
    )
    {
        return SendBoundProjectRequestAsync(
            "create_tag",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.DataType = dataType;
                request.LogicalAddress = logicalAddress;
                request.PlcComments = comment;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> UpdateTagAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? newName,
        string? dataType,
        string? logicalAddress,
        bool? externalAccessible,
        bool? externalVisible,
        bool? externalWritable,
        PlcComment[]? comment = null
    )
    {
        return SendBoundProjectRequestAsync(
            "update_tag",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.NewName = newName;
                request.DataType = dataType;
                request.LogicalAddress = logicalAddress;
                request.ExternalAccessible = externalAccessible;
                request.ExternalVisible = externalVisible;
                request.ExternalWritable = externalWritable;
                request.PlcComments = comment;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> DeleteTagAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name
    )
    {
        return SendBoundProjectRequestAsync(
            "delete_tag",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> CreateUserConstantAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string dataType,
        string value,
        PlcComment[]? comment = null
    )
    {
        return SendBoundProjectRequestAsync(
            "create_user_constant",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.DataType = dataType;
                request.Value = value;
                request.PlcComments = comment;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> UpdateUserConstantAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name,
        string? dataType,
        string? value,
        PlcComment[]? comment = null
    )
    {
        return SendBoundProjectRequestAsync(
            "update_user_constant",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
                request.DataType = dataType;
                request.Value = value;
                request.PlcComments = comment;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> DeleteUserConstantAsync(
        string? plcName,
        string tableName,
        string? folderPath,
        string name
    )
    {
        return SendBoundProjectRequestAsync(
            "delete_user_constant",
            null,
            request =>
            {
                request.PlcName = plcName;
                request.TableName = tableName;
                request.FolderPath = folderPath;
                request.Name = name;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> CreateBlockAsync(
        string blockPath,
        string blockType,
        string? language,
        string? obEventClass
    )
    {
        return SendBoundProjectRequestAsync(
            "create_block",
            null,
            request =>
            {
                request.BlockPath = blockPath;
                request.BlockType = blockType;
                request.Language = language;
                request.OBEventClass = obEventClass;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> DeleteBlockAsync(string blockPath)
    {
        return SendBoundProjectRequestAsync(
            "delete_block",
            null,
            request =>
            {
                request.BlockPath = blockPath;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> CreateBlockGroupAsync(string blockPath)
    {
        return SendBoundProjectRequestAsync(
            "create_block_group",
            null,
            request =>
            {
                request.BlockPath = blockPath;
            },
            "{}"
        );
    }

    public Task<WorkerCallResult> DeleteBlockGroupAsync(string blockPath)
    {
        return SendBoundProjectRequestAsync(
            "delete_block_group",
            null,
            request =>
            {
                request.BlockPath = blockPath;
            },
            "{}"
        );
    }
}
