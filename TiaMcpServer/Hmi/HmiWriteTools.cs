using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Hmi;

[McpServerToolType]
public class HmiWriteTools
{
    [McpServerTool(
        Name = "hmi_write",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(HmiGuardedWriteResponse)
    )]
    [Description(
        "Execute up to 50 ordered Unified HMI writes against one verified already-open project. Omitted dryRun or dryRun:false resolves current HMI targets per item and executes with empty effects. Use dryRun:true for effects, dependencies and preview guards. No confirmation prompt is sent. Operations: create_tag_table, update_tag_table, delete_tag_table, create_tag, update_tag, delete_tag, create_alarm, update_alarm, delete_alarm. Tags use connection plus plcTag for PLC binding, or dataType for an internal tag. Alarms require alarmKind (discrete or analog). Supply multilingual text as culture/text pairs using plain text; eventText must have no line breaks and the server wraps it as markup. Never send pre-wrapped EventText. Later items may target objects created or renamed earlier in the same call. Stops on first failure without rollback or automatic replay; failed items retain available appliedProperties, failedProperty and create cleanup in their typed result. TIA Portal enforces names, references and binding rules: a rejection fails the item as engineering_rejected (EngineeringTargetInvocationException) or worker_operation_failed (other Siemens exceptions) with engineeringError; portal_lost takes precedence. Completed items are verified trusted or superseded without read-back; run hmi_read validate on written tags and alarms, and compile the HMI device in TIA Portal, to find dangling references. Inspect affected objects with hmi_read before retrying. This tool never saves, downloads or controls a device."
    )]
    public static Task<CallToolResult> HmiWrite(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Ordered Unified HMI writes.")] HmiWriteOperationRequest[] operations,
        [Description("True previews without mutation; omitted or false executes.")]
            bool dryRun = false,
        CancellationToken cancellationToken = default
    ) =>
        execution.RunAsync(
            new HmiWriteDomain(workerClient),
            new WriteCall<HmiWriteOperationRequest>(operations ?? [], dryRun),
            cancellationToken: cancellationToken
        );
}
