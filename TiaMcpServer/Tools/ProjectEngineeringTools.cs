using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Tools;

/// <summary>Project engineering actions exposed in read-write and full modes.</summary>
[McpServerToolType]
public class ProjectEngineeringTools
{
    [McpServerTool(
        Name = "compile_check",
        ReadOnly = false,
        Destructive = false,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(CompileCheckResponse)
    )]
    [Description(
        "Compile a PLC or selected block scope of the bound project and return compiler messages. Available in read-write and full modes."
    )]
    public static async Task<CallToolResult> CompileCheck(
        OpennessWorkerClient workerClient,
        [Description("Optional PLC software name to compile.")] string? plcName = null,
        [Description("Optional PLC block path to compile only that block.")]
            string? blockPath = null
    )
    {
        var accessDenial = workerClient.AccessPolicy.Authorize("compile_check");
        if (accessDenial is not null)
            return StructuredStandaloneResult.Create<CompileCheckReport>(
                "compile_check",
                null,
                accessDenial.Warnings,
                StandalonePayloadContract.Failure(accessDenial)
            );

        var bindingGate = await workerClient.RequireVerifiedBindingAsync().ConfigureAwait(false);
        if (!bindingGate.Success)
        {
            return StructuredStandaloneResult.Create<CompileCheckReport>(
                "compile_check",
                null,
                bindingGate.Warnings,
                StandalonePayloadContract.Failure(bindingGate)
            );
        }

        var execution = await workerClient
            .ExecuteWithPinnedBindingAsync(
                workerClient.BindingSnapshot,
                () => workerClient.CompileCheckAsync(blockPath: blockPath, plcName: plcName)
            )
            .ConfigureAwait(false);
        var result = execution.Success ? execution.Value! : execution.Failure!;
        var rejection = StandalonePayloadContract.Rejection(result);
        return StructuredStandaloneResult.Create(
            "compile_check",
            rejection is null ? StandalonePayloadContract.DecodeCompile(result) : null,
            result.Warnings,
            rejection
        );
    }
}
