using System.Reflection;
using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Json;
using Xunit;

namespace TiaMcpServer.Tests.Json;

/// <summary>
/// Register of every Contracts property declared conditional with
/// <see cref="JsonIgnoreCondition.WhenWritingNull"/> — the repository's one convention for "this
/// worker-payload member may legitimately be absent" that
/// <c>CanonicalJson.DeserializeWorkerPayload{T}</c>'s required-member rule exempts. The register
/// only grows deliberately: adding (or removing) a conditional member without updating this test
/// fails it, so the change is always reviewed here.
/// </summary>
public sealed class ConditionalMemberRegisterTests
{
    private static readonly IReadOnlyList<string> Expected = new[]
    {
        "DeviceItemInfo.IoDetails",
        "HardwareConfigInfo.Pagination",
        // New ordinary reads report the root collection count; older/paged reads may omit it.
        "HardwareConfigInfo.RootDeviceCount",
        // Structural traversal evidence appears on new ordinary reads; paged/legacy reads may omit it.
        "HardwareConfigInfo.DiscoveryEvidence",
        // Node selectors carry an owner path when it can be captured; older selectors may omit it.
        "NetworkObjectSelectorInfo.InterfacePath",
        // Relationship identities carry owner evidence on new ordinary reads; older reads may omit it.
        "NetworkNodeIdentityInfo.InterfacePath",
        "NetworkNodeIdentityInfo.InterfaceName",
        // Owner path segments carry a type identifier only when that optional scalar can be read.
        "NetworkInterfacePathSegmentInfo.TypeIdentifier",
        "HardwarePaginationInfo.NextCursor",
        // New ordinary reads report relationship evidence; older/legacy reads may omit it.
        "NodeInfo.ConnectionEvidence",
        "SubnetInfo.ConnectionEvidence",
        "WorkerResponse.BlockImportOutcome",
        // plc_write: canonical target and mutation-boundary evidence on PLC mutation responses.
        "WorkerResponse.PlcWriteExecution",
        // network_write: canonical target and mutation-boundary evidence on Network mutation responses.
        "WorkerResponse.NetworkWriteExecution",
        // hmi_write: present on a worker failure after a mutation attempt, including portal_lost.
        "WorkerResponse.HmiWriteOutcome",
        // hmi_write: canonical target and mutation-boundary evidence on HMI mutation responses.
        "WorkerResponse.HmiWriteExecution",
        // delete_tag_table: previously written tags when the host has candidates to verify.
        "HmiWriteRequestInfo.TagCandidates",
        // network_write: present on a rejected configure_network_device item; carries the settings applied before the rejection.
        "WorkerResponse.ConfigureNetworkDeviceOutcome",
        // vci_write: present after a VCI mutation attempt, including portal_lost.
        "WorkerResponse.VciWriteOutcome",
        // library_write: present after a saved close fails or a master-copy name changes, including portal_lost.
        "WorkerResponse.LibraryWriteOutcome",
        // Present only for global inspect_library with includeMetadata:true.
        "LibraryEntryInfo.Metadata",
        // Present only after create_global succeeds and reads metadata.
        "LibraryWriteResultInfo.Metadata",
        // Present when a metadata operation has a planned or observed comment/language change.
        "LibraryWritePlanInfo.MetadataChange",
        "LibraryWriteResultInfo.MetadataChange",
        // Present when a failed metadata attempt retains before/after observations.
        "LibraryWriteOutcomeInfo.MetadataChange",
        // Present on an effect carrying metadata plan or mutation observations.
        "LibraryWriteEffect.MetadataChange",
        // Present when creation succeeded but metadata collection failed after identity capture.
        "LibraryWriteOutcomeInfo.Library",
        // library_write type operations: typed plan/result evidence only for type operations.
        "LibraryWritePlanInfo.Type",
        "LibraryWriteResultInfo.Type",
        // Present when a failed type mutation retains typed partial evidence.
        "LibraryWriteOutcomeInfo.Type",
        // Present when a type plan observes blocking instances or dependencies.
        "LibraryWritePlanInfo.BlockingInstances",
        "LibraryWritePlanInfo.Dependencies",
        // Present when a type plan depends on a type created by an earlier batch item.
        "LibraryWritePlanInfo.CreatedByItem",
        // Dry-run plans identify exact missing objects for earlier-item matching, tool guards and native evidence.
        "LibraryWritePlanInfo.MissingTargets",
        "LibraryWritePlanInfo.GuardIds",
        "LibraryWritePlanInfo.MasterCopiesContainingInstances",
        "LibraryWritePlanInfo.Notes",
        // Present when a planned type operation has resolved type evidence.
        "LibraryWriteEffect.Type",
        // Present when a type/version delete preview inventories PLC instances.
        "LibraryWriteEffect.BlockingInstances",
        // Present when a type/version delete preview inventories containing master copies.
        "LibraryWriteEffect.MasterCopiesContainingInstances",
        // Present when an instantiate/synchronize preview computes the dependency closure.
        "LibraryWriteEffect.Dependencies",
        // Present for conversion, multi-PLC test-instance uncertainty, or global instantiation notes.
        "LibraryWriteEffect.Notes",
        // Present when every unresolved target is supplied by earlier items; identifies the latest producer.
        "LibraryWriteEffect.CreatedByItem",
        // plc_write: present only on a failed content-import item (update_block_logic).
        "StructuredOperationFailure.BlockImportOutcome",
        // Worker mutation failures: present only when a Siemens exception caused the failure.
        "WorkerResponse.EngineeringError",
        // Write item failures: present only when a Siemens exception caused the item failure.
        "StructuredOperationFailure.EngineeringError",
        // Only explicit bind_project inspection actions add this host value; default binding omits it.
        "ProjectBindingResult.Inspection",
        // Local-session owners carry typed context; standalone and unbound values omit it.
        "WorkerSessionIdentity.Context",
        "ProjectStatusInfo.Context",
        "ProjectBindingSnapshot.Context",
        "ProjectBindingInfo.Context",
        // A local-session open/rebind probe carries its source context; standalone probes omit it.
        "ProjectRebindStateInfo.SourceContext",
        // Lifecycle effects include typed source context only for an active local owner.
        "LifecycleEffects.SourceContext",
        // hmi_read, worker to host only: present when the worker held a snapshot because more rows exist.
        "HmiPage.SnapshotId",
        // hmi_read, host to caller only: present when more rows exist.
        "HmiPage.NextCursor",
        // read_cross_references: present only on a provisional HMI tag selector; path selectors omit it.
        "CrossReferenceSelectorInfo.Hmi",
        // read_cross_references: present only on an internal PLC data type selector.
        "CrossReferenceSelectorInfo.PlcType",
        // Supplied only on public patch requests; absent for other operations and normalized execution requests.
        "PlcOperationRequest.Edits",
        // Only supplied when setting per-culture text on a tag or user constant.
        "PlcOperationRequest.Comment",
        // PLC inventory includes comment texts only when requested and readable.
        "TagInfo.Comment",
        "UserConstantInfo.Comment",
        // Tag update snapshots only include comment texts for a requested comment write.
        "PlcTagStateInfo.Comment",
        // Tag-state flags appear when the property could be read from Portal.
        "PlcTagStateInfo.ExternalAccessible",
        "PlcTagStateInfo.ExternalVisible",
        "PlcTagStateInfo.ExternalWritable",
        // Failed update_tag only, when the tag could be read both before the update and after the failure.
        "PlcWriteExecutionInfo.TagUpdate",
        // update_tag worker payload only, when the corresponding before or after state was read.
        "TagMutationResultInfo.Before",
        "TagMutationResultInfo.Observed",
        // update_tag worker payload only, when a recoverable read error leaves a state unavailable.
        "TagMutationResultInfo.ReadBackError",
        // Present only when written PLC content has a nonempty fresh export to compare with execution content.
        "PlcOperationVerification.ReadBack",
        // Present only for a tagState check after both update_tag snapshots were available.
        "PlcOperationVerification.TagStateDifferences",
        // Type delete previews include users only when a cross-reference report or in-call evidence is available.
        "PlcRemoval.Users",
        // Type-group delete previews only: the types the group and its subgroups hold.
        "PlcRemoval.Types",
        // Resolved input selected immediately before an attempted patch mutation; absent previews, denials, skipped items and failed replans.
        "WriteAuditItem.ResolvedOperation",
        // Import-outcome compile rows only, when the PLC's import target object node was located; compile_check omits it.
        "CompileMessageInfo.Owner",
        // Import-outcome compile rows only, when the row lies inside an object node (`Group/Sub/Name (FC1)`); compile_check omits it.
        "CompileMessageInfo.Object",
        // Import-outcome PLC compile info only, when the target was located and the walk was not truncated; compile_check omits both.
        "PlcCompileInfo.TargetErrorCount",
        "PlcCompileInfo.OtherErrorCount",
        // Any compile-report PLC only when the compiler invocation failed before a result was produced.
        "PlcCompileInfo.EngineeringError",
    };

    [Fact]
    public void ConditionalMembers_AreExactlyTheRegisteredSet()
    {
        // The contracts assembly, plus the host response members that share the convention.
        var actual = typeof(WorkerJson)
            .Assembly.GetTypes()
            .Append(typeof(TiaMcpServer.OperationBatches.StructuredOperationFailure))
            .Append(typeof(TiaMcpServer.Tools.ProjectBindingResult))
            .Append(typeof(TiaMcpServer.Tools.ProjectBindingInfo))
            .Append(typeof(TiaMcpServer.ProjectLifecycle.LifecycleEffects))
            .Append(typeof(TiaMcpServer.Library.LibraryWriteEffect))
            .Append(typeof(TiaMcpServer.Plc.PlcOperationRequest))
            .Append(typeof(TiaMcpServer.Plc.PlcOperationVerification))
            .Append(typeof(TiaMcpServer.Plc.PlcRemoval))
            .Append(typeof(TiaMcpServer.Safety.Pipeline.WriteAuditItem))
            .SelectMany(type =>
                type.GetProperties(
                        BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly
                    )
                    .Where(IsWhenWritingNullConditional)
                    .Select(property => $"{type.Name}.{property.Name}")
            )
            .OrderBy(entry => entry, StringComparer.Ordinal)
            .ToList();

        var expected = Expected.OrderBy(entry => entry, StringComparer.Ordinal).ToList();

        var missing = expected.Except(actual, StringComparer.Ordinal).ToList();
        var unregistered = actual.Except(expected, StringComparer.Ordinal).ToList();

        Assert.True(
            missing.Count == 0 && unregistered.Count == 0,
            "TiaMcpServer.Contracts' set of [JsonIgnore(Condition = WhenWritingNull)] members no "
                + "longer matches this register. A new conditional member must be added here (as "
                + "\"TypeName.PropertyName\"), with its description stating when the member "
                + "appears; remove an entry only when its member is no longer conditional. "
                + $"Registered but no longer conditional: [{string.Join(", ", missing)}]. "
                + $"Conditional but not registered: [{string.Join(", ", unregistered)}]."
        );
    }

    private static bool IsWhenWritingNullConditional(PropertyInfo property) =>
        property
            .GetCustomAttributes<JsonIgnoreAttribute>(inherit: false)
            .Any(attribute => attribute.Condition == JsonIgnoreCondition.WhenWritingNull);
}
