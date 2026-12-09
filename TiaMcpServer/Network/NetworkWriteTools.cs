using System.ComponentModel;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Network;

[McpServerToolType]
public class NetworkWriteTools
{
    [McpServerTool(
        Name = "network_write",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(NetworkGuardedWriteResponse)
    )]
    [Description(
        "Execute up to 50 ordered network writes against one verified already-open project. Omitted dryRun or dryRun:false resolves each item's current targets and applies it directly with empty effects. Use dryRun:true for descriptive effects and guards from one hardware snapshot, without mutation. No confirmation prompt is sent. "
            + "Operations: add_network_device (typeIdentifier, deviceName), configure_network_device (exact target.deviceName and target.nodeId, changes), create_subnet (subnet.name, subnet.networkType), update_subnet (target.kind='subnet', exact target.subnetId, subnetChanges), delete_subnet (target.kind='subnet', exact target.subnetId). Omitted change members stay unchanged. "
            + "Connected subnet deletion removes connections while preserving devices and nodes. Preview lists connections from its snapshot and reports a block guard for incomplete deletion evidence. Apply records current target and native failures as ordered items and stops at the first failure, with no batch rollback or automatic replay. Phases: preview, applied, blocked, error. "
            + "During mutation methods, EngineeringTargetInvocationException returns engineering_rejected; other EngineeringException returns worker_operation_failed, with portal_lost taking priority. Configuration failures carry appliedSettings when available; earlier settings may remain applied. An ignored subnet rename returns postcondition_failed. Verification reports trusted or superseded for completed operations without an additional read-back. Re-read affected objects with network_read before retrying. "
            + "Use TIA hardware compilation to detect duplicate IP addresses. This tool never saves, compiles, downloads, or controls a PLC. A PROFINET device name is only settable once changes.pnDeviceNameAutoGeneration is false; pass both in the same item."
    )]
    public static Task<CallToolResult> NetworkWrite(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Ordered network write operations.")] NetworkOperationRequest[] operations,
        [Description(
            "True previews effects and guards without mutation; omitted or false executes."
        )]
            bool dryRun = false,
        CancellationToken cancellationToken = default
    ) =>
        execution.RunAsync(
            new NetworkWriteDomain(workerClient),
            new WriteCall<NetworkOperationRequest>(operations ?? [], dryRun),
            cancellationToken: cancellationToken
        );
}

internal static class NetworkWriteToolRegistration
{
    internal static JsonNode AllowNullCurrentSettings(
        AIJsonSchemaCreateContext context,
        JsonNode schema
    )
    {
        if (
            context.TypeInfo.Type == typeof(NetworkWriteEffect)
            && schema is JsonObject effectSchema
            && effectSchema["properties"]?["currentSettings"]?["additionalProperties"]
                is JsonObject values
        )
            values["type"] = new JsonArray("string", "null");
        return schema;
    }
}
