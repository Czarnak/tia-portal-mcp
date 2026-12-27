using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

[McpServerToolType]
public class PlcWriteTools
{
    [McpServerTool(
        Name = "plc_write",
        ReadOnly = false,
        Destructive = true,
        OpenWorld = false,
        UseStructuredContent = true,
        OutputSchemaType = typeof(PlcGuardedWriteResponse)
    )]
    [Description(
        "Execute up to 50 ordered PLC software writes against one verified already-open project. Actual apply prepares current items directly without descriptive planning or replanning and returns an empty effects array. Omitted dryRun or dryRun:false executes; use dryRun:true to preview effects, dependsOn and guards without mutation. No confirmation prompt is sent. TIA Portal decides whether linked-instance content replacement and in-work instance deletion are accepted. Successful committed-instance replacement may remove library linkage; use library_write create_type_version when the intent is a managed version change. A native refusal can open a Portal dialog that needs acknowledgement; whether the call waits for it is unverified, so an unattended call may hold until the worker timeout, which restarts the worker and invalidates the binding. The 19 operations are update_block_logic (blockPath, content, expectedContentHash), patch_block_logic (blockPath, expectedContentHash, edits: [{oldText,newText}], optional format default xml), update_type_content (typePath, content, expectedContentHash), create_type (deterministic typePath, content, optional format defaults to source), delete_type (typePath), create_tag_table/delete_tag_table (tableName), create_tag/update_tag/delete_tag, create_user_constant/update_user_constant/delete_user_constant (tableName, name), create_block (blockPath, blockType, language, obEventClass for OB), delete_block, create_block_group, delete_block_group (blockPath), create_type_group, delete_type_group (typePath). When creating or updating tags and user constants, optional comment entries [{culture,text}] set only the listed languages. Empty text clears a language. Supply a fresh whole-export expectedContentHash in the write's format, normally the contentHash from plc_read. A mismatch fails that item with state_changed; earlier changes remain. Response-size budgets limit delivery and do not add a write-size admission limit. Patch anchors match exactly once against the unchanged original base, counting overlapping matches; edit spans must not overlap. CRLF and LF compare equally. XML patches edit only the authoritative .xml document; source patches edit the complete source. The expected hash covers the whole served export, including XML bundle companions and separators. Use dryRun:true for a bounded content diff. Later items may use objects created earlier in the same call. Current target or patch preparation failure stops at that item, preserving earlier changes and skipping later items. An entered execution batch reports applied with error:null; inspect item failures. A completed, verified block content import (full update or patch) or type content import (create_type or update_type_content) succeeds independently of post-import compilation; inspect result.importOutcome.compileStage and compileReport: each compiler row carries the compiler text, owner (target for the written object, other for anything else) and object (its group chain and label), and targetErrorCount/otherErrorCount tell whether the written object itself failed; owner fields are absent when the target's node was not recognized. Compiler errors alone do not skip later items. A duplicate singleton OB reaches TIA; block-only creation compilation does not establish whole-PLC multiplicity validity. dryRun reports info guard plc_ob_singleton_number_held when the number is held, and each completed singleton OB creation warns to run compile_check for the whole PLC. Descriptive inventory, diff and consequence reads run only for preview. Before generating a source-format create_type, the worker checks for an existing type name in the owning PLC or software unit. TIA Portal decides collisions for other creates. A delete_type preview lists direct cross-reference users in removal.users and reports the plc_deletes_type guard. Native semantic refusals fail the attempted item. A native EngineeringTargetInvocationException reports engineering_rejected and any other native Siemens EngineeringException reports worker_operation_failed, both with the Siemens message in failure.engineeringError; a failed block or type content import also carries bounded failure.blockImportOutcome evidence. Rejection behavior across namespaces is not guaranteed. A same-table update_tag rename collision was observed to be silently ignored; the rename is read back and fails that item as postcondition_failed before any other property changes. Phases: preview, applied, blocked, error. Stops on first failure, with no rollback or automatic replay; re-read affected objects with plc_read before retrying. This tool never saves, downloads, or controls a PLC. Two or more source-format update_block_logic/patch_block_logic items defer compilation to one compile_check per PLC selector after the mutation loop; compilationMode and sharedCompilations describe this shared compilation. Compiler results remain informational and do not change item status, verification or root success. Cancellation leaves deferred imports uncompiled; run compile_check explicitly."
    )]
    public static Task<CallToolResult> PlcWrite(
        OpennessWorkerClient workerClient,
        WriteExecution execution,
        [Description("Ordered PLC write operations.")] PlcOperationRequest[] operations,
        [Description(
            "True previews effects and guards without mutation; omitted or false executes."
        )]
            bool dryRun = false,
        CancellationToken cancellationToken = default
    ) =>
        execution.RunAsync(
            new PlcWriteDomain(workerClient),
            new WriteCall<PlcOperationRequest>(operations ?? [], dryRun),
            cancellationToken: cancellationToken
        );
}
