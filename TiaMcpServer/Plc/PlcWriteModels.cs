using System.ComponentModel;
using System.Text.Json.Serialization;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;

namespace TiaMcpServer.Plc;

/// <summary>
/// What one plc_write item does, or would do: the resolved target, current → requested field
/// changes, where a created object goes, what a delete removes, bounded content diff evidence, and
/// the earlier item it depends on.
/// </summary>
public sealed record PlcWriteEffect(
    string Operation,
    PlcTargetIdentity Target,
    IReadOnlyList<PlcFieldChange> Changes,
    string? Placement,
    PlcRemoval? Removes,
    PlcContentDiffEvidence? ContentDiff,
    string? DependsOn
);

/// <summary>Kind is Tag, UserConstant, TagTable, Block, BlockGroup, Type or TypeGroup; inapplicable members are null.</summary>
public sealed record PlcTargetIdentity(
    string Kind,
    string PlcName,
    string? DeviceName,
    string? FolderPath,
    string? TableName,
    string? Name,
    string? BlockPath,
    string? TypePath
);

public sealed record PlcFieldChange(string Field, string? Current, string? Requested);

public sealed record PlcReference(
    string Name,
    string TypeName,
    string? Path,
    IReadOnlyList<string> ReferenceTypes
);

public sealed record PlcTypeUsers(int Total, bool Complete, IReadOnlyList<PlcReference> Listed)
{
    public const int MaxListed = 50;
}

public sealed record PlcRemoval(
    int TagCount,
    int UserConstantCount,
    IReadOnlyList<string> Blocks,
    IReadOnlyList<string> Groups,
    string? BlockType,
    string? Language,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        PlcTypeUsers? Users = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        IReadOnlyList<string>? Types = null
);

public sealed record PlcWriteEffectPresentation(
    string OperationId,
    PlcWriteEffect? Effect,
    StructuredOperationOmission? Omission
);

/// <summary>Informational compilation for one exact PLC selector after committed source imports.</summary>
public sealed record PlcSharedCompilation(
    string? PlcName,
    IReadOnlyList<string> OperationIds,
    string Stage,
    CompileCheckReport? Report,
    StructuredOperationFailure? Failure,
    StructuredOperationOmission? Omission
);

/// <summary>The plc_write response document; <see cref="Omission"/> is set when diagnostics were compacted.</summary>
public sealed record PlcGuardedWriteResponse(
    string Tool,
    string ContractVersion,
    string Phase,
    bool Success,
    WriteToolError? Error,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<WriteGuardReport> Guards,
    IReadOnlyList<PlcWriteEffectPresentation> Effects,
    StructuredOperationBatch? Batch,
    PlcWriteVerification? Verification,
    string CompilationMode,
    IReadOnlyList<PlcSharedCompilation>? SharedCompilations,
    StructuredOperationOmission? Omission
) : IWritePreviewResponse
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviewId { get; init; }

    // The effect can still describe the operation when its diagnostic diff was omitted.
    bool IWritePreviewResponse.HasRequiredPreviewEvidence =>
        Effects.Count > 0 && Effects.All(item => item.Effect is not null);
}

/// <summary>One item resolved against the working state: an effect with its guards, or a call-stopping error.</summary>
public sealed record PlcResolution(
    PlcWriteEffect? Effect,
    IReadOnlyList<FiredGuard> Guards,
    WriteToolError? Error
)
{
    internal bool HasUnverifiedTarget { get; init; }
}

/// <summary>
/// One post-write check of one attempted item. <see cref="Check"/> is <c>contentHash</c> (a content
/// item reports its new <see cref="ContentHash"/>), <c>tagState</c> (the tag properties were read
/// before and after an update, including a failed one), <c>trusted</c> (the Openness call completed without rejection,
/// without read-back evidence), or <c>superseded</c>.
/// </summary>
public sealed record PlcOperationVerification(
    string OperationId,
    bool Success,
    string Check,
    string? Expected,
    string? Actual,
    string? ContentHash,
    string? Message
)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [Description(
        "Present only when written PLC content was successfully re-exported and compared with the submitted execution content."
    )]
    public PlcReadBackEvidence? ReadBack { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [Description(
        "Present only for a tagState check. Lists requested mismatches and unrequested property changes observed after update_tag; for a failed update_tag, also 'applied' rows for requested properties that had already changed."
    )]
    public IReadOnlyList<PlcTagStateDifference>? TagStateDifferences { get; init; }
}

/// <summary>Selected-text comparison; side hashes are diagnostics, not concurrency hashes.</summary>
public sealed record PlcReadBackEvidence(
    string ComparisonScope,
    bool RawTextEqual,
    bool NormalizedLinesEqual,
    bool LineEndingOnly,
    PlcContentDiffSide Submitted,
    PlcContentDiffSide Observed,
    int SubmittedChangedSpanLineCount,
    int ObservedChangedSpanLineCount,
    bool BudgetExhausted,
    StructuredOperationOmission? Omission
);

public sealed record PlcWriteVerification(
    bool Success,
    IReadOnlyList<PlcOperationVerification> Operations,
    StructuredOperationOmission? Omission
)
{
    /// <summary>ContentHash = Actual for "contentHash" entries, null otherwise.</summary>
    public static PlcWriteVerification From(
        WriteVerification shared,
        IReadOnlyDictionary<string, PlcReadBackEvidence>? readBack = null
    ) =>
        new(
            shared.Success,
            shared
                .Operations.Select(o => new PlcOperationVerification(
                    o.OperationId,
                    o.Success,
                    o.Check,
                    o.Expected,
                    o.Actual,
                    o.Check == "contentHash" ? o.Actual : null,
                    o.Message
                )
                {
                    ReadBack =
                        readBack is not null
                        && readBack.TryGetValue(o.OperationId, out var evidence)
                            ? evidence
                            : null,
                })
                .ToArray(),
            shared.Omission
        );
}
