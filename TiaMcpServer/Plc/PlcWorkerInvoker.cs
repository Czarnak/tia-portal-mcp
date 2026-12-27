using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

/// <summary>Dispatches validated PLC read and write operations to the worker client.</summary>
public static class PlcWorkerInvoker
{
    public static Task<WorkerCallResult> InvokeReadAsync(
        OpennessWorkerClient client,
        PlcOperationRequest operation,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return operation.Operation switch
            {
                "get_block_content" => client.GetBlockContentAsync(
                    operation.BlockPath!,
                    format: PlcFormatNames.Normalize(operation.Operation, operation.Format),
                    withDependencies: operation.WithDependencies
                ),
                "get_type_content" => client.GetTypeContentAsync(
                    operation.TypePath!,
                    format: PlcFormatNames.Normalize(operation.Operation, operation.Format),
                    withDependencies: operation.WithDependencies
                ),
                "list_tag_tables" => client.ListTagTablesAsync(
                    operation.PlcName,
                    tableName: operation.TableName,
                    folderPath: operation.FolderPath,
                    includeComments: operation.IncludeComments == true
                ),
                "list_opcua_server_interfaces" => client.ListOpcUaServerInterfacesAsync(
                    operation.PlcName,
                    operation.ExportDirectory!
                ),
                _ => Task.FromResult(
                    WorkerCallResult.Fail(
                        WorkerFailureCategories.ValidationError,
                        $"Unsupported PLC read operation '{operation.Operation}'."
                    )
                ),
            };
        }
        catch (ArgumentException exception)
        {
            return Task.FromResult(
                WorkerCallResult.Fail(WorkerFailureCategories.ValidationError, exception.Message)
            );
        }
    }

    /// <summary>Executes one validated write operation against the worker.</summary>
    public static Task<WorkerCallResult> InvokeWriteAsync(
        OpennessWorkerClient client,
        PlcOperationRequest op,
        bool deferCompilation = false
    )
    {
        return op.Operation switch
        {
            "update_block_logic" => InvokeUpdateBlockLogic(client, op, deferCompilation),
            "update_type_content" or "create_type" => InvokeTypeContent(client, op),
            "delete_type" => client.DeleteTypeAsync(op.TypePath!),
            "create_tag_table" => client.CreateTagTableAsync(
                op.PlcName,
                op.TableName!,
                op.FolderPath
            ),
            "delete_tag_table" => client.DeleteTagTableAsync(
                op.PlcName,
                op.TableName!,
                op.FolderPath
            ),
            "create_tag" => client.CreateTagAsync(
                op.PlcName,
                op.TableName!,
                op.FolderPath,
                op.Name!,
                op.DataType!,
                op.LogicalAddress,
                op.Comment
            ),
            "update_tag" => client.UpdateTagAsync(
                op.PlcName,
                op.TableName!,
                op.FolderPath,
                op.Name!,
                op.NewName,
                op.DataType,
                op.LogicalAddress,
                op.ExternalAccessible,
                op.ExternalVisible,
                op.ExternalWritable,
                op.Comment
            ),
            "delete_tag" => client.DeleteTagAsync(
                op.PlcName,
                op.TableName!,
                op.FolderPath,
                op.Name!
            ),
            "create_user_constant" => client.CreateUserConstantAsync(
                op.PlcName,
                op.TableName!,
                op.FolderPath,
                op.Name!,
                op.DataType!,
                op.Value!,
                op.Comment
            ),
            "update_user_constant" => client.UpdateUserConstantAsync(
                op.PlcName,
                op.TableName!,
                op.FolderPath,
                op.Name!,
                op.DataType,
                op.Value,
                op.Comment
            ),
            "delete_user_constant" => client.DeleteUserConstantAsync(
                op.PlcName,
                op.TableName!,
                op.FolderPath,
                op.Name!
            ),
            "create_block" => client.CreateBlockAsync(
                op.BlockPath!,
                op.BlockType!,
                op.Language,
                op.ObEventClass
            ),
            "delete_block" => client.DeleteBlockAsync(op.BlockPath!),
            "create_block_group" => client.CreateBlockGroupAsync(op.BlockPath!),
            "delete_block_group" => client.DeleteBlockGroupAsync(op.BlockPath!),
            "create_type_group" => client.CreateTypeGroupAsync(op.TypePath!),
            "delete_type_group" => client.DeleteTypeGroupAsync(op.TypePath!),
            _ => Task.FromResult(
                WorkerCallResult.Fail(
                    WorkerFailureCategories.ValidationError,
                    $"Unsupported PLC write operation '{op.Operation}'."
                )
            ),
        };
    }

    private static Task<WorkerCallResult> InvokeUpdateBlockLogic(
        OpennessWorkerClient client,
        PlcOperationRequest op,
        bool deferCompilation
    ) =>
        PlcFormatNames.TryNormalize(op.Operation, op.Format, out var format, out var error)
            ? client.UpdateBlockLogicAsync(
                op.BlockPath!,
                op.Content!,
                format: format,
                expectedContentHash: op.ExpectedContentHash,
                deferCompilation: deferCompilation
            )
            : FormatRejected(error!);

    private static Task<WorkerCallResult> InvokeTypeContent(
        OpennessWorkerClient client,
        PlcOperationRequest op
    )
    {
        if (!PlcFormatNames.TryNormalize(op.Operation, op.Format, out var format, out var error))
            return FormatRejected(error!);

        return op.Operation == "create_type"
            ? client.CreateTypeAsync(op.TypePath!, op.Content!, format)
            : client.UpdateTypeContentAsync(
                op.TypePath!,
                op.Content!,
                format: format,
                expectedContentHash: op.ExpectedContentHash
            );
    }

    /// <summary>
    /// A content import rejected before any worker call: the import never started, and the caller
    /// gets typed evidence of that.
    /// </summary>
    private static Task<WorkerCallResult> FormatRejected(string error) =>
        Task.FromResult(
            WorkerCallResult.Fail(WorkerFailureCategories.ValidationError, error) with
            {
                DispatchState = WorkerDispatchState.NotSent,
                BlockImportOutcome = BlockImportOutcomeSynthesizer.Synthesize(
                    WorkerDispatchState.NotSent,
                    normalizedFormatOrNull: null
                ),
            }
        );
}
