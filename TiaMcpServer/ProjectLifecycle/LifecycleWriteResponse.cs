using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tools;

namespace TiaMcpServer.ProjectLifecycle;

public sealed record LifecycleWriteResponse(
    string Tool,
    string ContractVersion,
    bool Success,
    WriteToolError? Error,
    IReadOnlyList<string> Warnings,
    string Phase,
    IReadOnlyList<WriteGuardReport> Guards,
    LifecycleEffects? Effects,
    StandaloneToolOutcome<ProjectLifecycleResultInfo>? Result,
    StandaloneToolOutcome<ProjectStatusInfo>? Verification
) : IWritePreviewResponse
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviewId { get; init; }

    bool IWritePreviewResponse.HasRequiredPreviewEvidence => Effects is not null;
}
