using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Vci;

[McpServerToolType]
public class VciWriteTools
{
    [McpServerTool(
        Name = "vci_write",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(VciGuardedWriteResponse)
    )]
    [Description(
        "Execute up to 50 ordered standalone-project VCI writes using contract 3.0. "
            + "Operations are create_workspace, delete_workspace, export, sync_to_workspace, sync_to_project and delete_mapping. "
            + "Omitted dryRun or false applies directly, resolving each item's current workspace and leaves and returning empty effects. "
            + "With dryRun true, preview inventories and guards describe the first item per case-insensitive workspace without reading status. "
            + "Later preview items retain operation advisories and appear in a dependency warning. Neither writable mode sends a confirmation prompt. "
            + "Software units and system blocks are skipped during scope expansion. Direct selection of either is unsupported. "
            + "Export defaults to SimaticML. Unsupported formats fall back per leaf. Effective SimaticSD export is refused for an SCL safety "
            + "cyclic-interrupt OB uniquely identified by its owning CPU's runtime group, before directory creation or native export. "
            + "Portal owns overwrite and may replace files, delete companions or disturb another mapping. "
            + "Import locks the TIA UI for its transaction. Run compile_check after sync_to_project and call save_project to persist project changes, workspaces and mappings. "
            + "Apply stops after the first failed item without batch rollback or automatic replay. Outcomes retain exact counts and up to 20 leaf failures "
            + "in recording order, with category, engineeringErrorType, a message trimmed to 500 characters, and failuresOmitted counting the rest. "
            + "The first recorded leaf failure determines the item category unless a later top-level failure stops the item. "
            + "Native EngineeringTargetInvocationException failures on mutation paths are engineering_rejected. Other Siemens failures and read-only "
            + "planning and create rechecks are worker_operation_failed. The local SimaticSD refusal carries no Siemens exception. portal_lost takes precedence. "
            + "Verification marks completed items trusted or superseded by later attempts on the same workspace without native read-back. "
            + "Use vci_read list_mappings with withStatus after writes to inspect state before retrying. Already mapped leaves are skipped on export. "
            + "Client request timeouts must allow the full operation duration."
    )]
    public static Task<CallToolResult> VciWrite(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        VciBreadcrumbLocation breadcrumbLocation,
        [Description("Ordered VCI writes.")] VciOperationRequest[] operations,
        [Description("True previews without mutation; omitted or false executes.")]
            bool dryRun = false,
        CancellationToken cancellationToken = default
    ) =>
        execution.RunAsync(
            new VciWriteDomain(workerClient, breadcrumbLocation),
            new WriteCall<VciOperationRequest>(operations ?? [], dryRun),
            cancellationToken: cancellationToken
        );
}
