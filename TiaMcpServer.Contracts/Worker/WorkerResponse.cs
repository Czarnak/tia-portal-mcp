using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Contracts.Library;
using TiaMcpServer.Contracts.Network;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Vci;

namespace TiaMcpServer.Contracts.Worker;

public class WorkerResponse
{
    /// <summary>Set by the pre-Siemens hello response.</summary>
    public string? ProtocolVersion { get; set; }

    /// <summary>Capabilities advertised by the pre-Siemens hello response.</summary>
    public List<string>? Capabilities { get; set; }

    public bool Success { get; set; }

    public string? Payload { get; set; }

    public string? Error { get; set; }

    /// <summary>
    /// Closed failure category from <see cref="WorkerFailureCategories"/>, set once at the point
    /// the failure is constructed and never mutated afterward — unlike <see cref="Warnings"/> and
    /// <see cref="ResolvedProjectPath"/>, which are patched in after the fact. Null on success.
    /// </summary>
    public string? FailureCategory { get; init; }

    /// <summary>The Siemens exception behind a failure; omitted unless one caused it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EngineeringErrorInfo? EngineeringError { get; set; }

    /// <summary>Settings applied before a configure_network_device rejection; omitted for unrelated methods.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ConfigureNetworkDeviceResultInfo? ConfigureNetworkDeviceOutcome { get; set; }

    /// <summary>Canonical Network target and mutation-boundary evidence; omitted for unrelated calls.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NetworkWriteExecutionInfo? NetworkWriteExecution { get; set; }

    /// <summary>Typed evidence for update_block_logic and update_type_content; omitted for unrelated methods.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BlockImportOutcomeInfo? BlockImportOutcome { get; set; }

    /// <summary>Canonical PLC target and mutation-boundary evidence; omitted for unrelated calls.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlcWriteExecutionInfo? PlcWriteExecution { get; set; }

    /// <summary>Partial HMI mutation evidence; omitted for unrelated methods.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HmiWriteOutcomeInfo? HmiWriteOutcome { get; set; }

    /// <summary>Canonical HMI target and mutation-boundary evidence; omitted for unrelated calls.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HmiWriteExecutionInfo? HmiWriteExecution { get; set; }

    /// <summary>Typed VCI mutation evidence; omitted for unrelated methods.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public VciWriteOutcomeInfo? VciWriteOutcome { get; set; }

    /// <summary>Partial library mutation evidence; omitted unless a saved close or renamed master copy fails.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LibraryWriteOutcomeInfo? LibraryWriteOutcome { get; set; }

    /// <summary>
    /// Non-fatal degradation notes captured from the worker's Console.Error while THIS
    /// request was being handled (e.g. "Skipping device X: access denied"). Null when none.
    /// </summary>
    public List<string>? Warnings { get; set; }

    /// <summary>
    /// Absolute path of the project the worker actually operated on, or null when no project was
    /// attached. This is ground truth for session binding: the host binds to THIS, never to the
    /// path the caller requested, so a mistyped-but-real path cannot silently retarget a session.
    /// </summary>
    public string? ResolvedProjectPath { get; set; }

    /// <summary>
    /// Full identity of the worker/TIA/project session after this operation. A successful bound
    /// operation without this value is a broken postcondition; the host must never fall back to
    /// <see cref="ResolvedProjectPath"/> or caller input for guarded writes.
    /// </summary>
    public WorkerSessionIdentity? SessionIdentity { get; set; }

    /// <summary>Observed Portal attachment for inventory, independent of project adoption or binding.</summary>
    public int? PortalProcessId { get; set; }
}
