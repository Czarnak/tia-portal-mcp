using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockImportOutcomeValidatorTests
{
    private static BlockImportOutcomeInfo Valid() =>
        new()
        {
            ImportStage = "not_started",
            ImportResultState = "unavailable",
            TargetMutationCommitted = false,
            CompileStage = "not_started",
            FinalReadStage = "not_started",
            TemporarySourceState = "not_applicable",
            ContentRelation = "unknown",
        };

    private static BlockImportOutcomeInfo Completed() =>
        Valid() with
        {
            ImportStage = "completed",
            ImportResultState = "success",
            TargetMutationCommitted = true,
            CompileStage = "unavailable",
            FinalReadStage = "unavailable",
        };

    private static BlockImportOutcomeInfo Unknown() =>
        Valid() with
        {
            ImportStage = "unknown",
            TargetMutationCommitted = null,
            CompileStage = "unavailable",
            FinalReadStage = "unavailable",
        };

    private static BlockImportOutcomeInfo Deferred() =>
        Completed() with
        {
            CompileStage = "deferred",
            FinalReadStage = "succeeded",
            TargetPresent = true,
            TemporarySourceState = "removed",
        };

    [Fact]
    public void Validate_DeferredStage_AcceptsCompletedSourceWithNoCompileEvidence() =>
        Assert.True(
            BlockImportOutcomeValidator.Validate(
                Deferred(),
                SourceFormatNames.Source,
                compilationDeferred: true
            )
        );

    [Theory]
    [InlineData("request")]
    [InlineData("xml")]
    [InlineData("unknown-format")]
    [InlineData("not_started")]
    [InlineData("unknown")]
    [InlineData("report")]
    [InlineData("details-omitted")]
    public void Validate_DeferredStage_RequiresRequestCompletedSourceAndNoReport(string violation)
    {
        var outcome = Deferred();
        string? format = SourceFormatNames.Source;
        var requested = true;
        switch (violation)
        {
            case "request":
                requested = false;
                break;
            case "xml":
                format = SourceFormatNames.Xml;
                outcome = outcome with { TemporarySourceState = "not_applicable" };
                break;
            case "unknown-format":
                format = null;
                outcome = outcome with { TemporarySourceState = "unknown" };
                break;
            case "not_started":
                outcome = Valid() with
                {
                    CompileStage = "deferred",
                    TemporarySourceState = "not_created",
                };
                break;
            case "unknown":
                outcome = Unknown() with
                {
                    CompileStage = "deferred",
                    TemporarySourceState = "unknown",
                };
                break;
            case "report":
                outcome = outcome with { CompileReport = CompleteReport() };
                break;
            case "details-omitted":
                outcome = outcome with { CompileDetailsOmitted = true };
                break;
        }

        Assert.False(BlockImportOutcomeValidator.Validate(outcome, format, requested));
    }

    [Fact]
    public void Validate_DeferredStageWithoutRequest_IsRejected() =>
        Assert.False(BlockImportOutcomeValidator.Validate(Deferred(), SourceFormatNames.Source));

    [Theory]
    [InlineData("succeeded")]
    [InlineData("failed")]
    [InlineData("unavailable")]
    public void Validate_DeferralRequestedButCompiled_IsRejected(string stage)
    {
        var report = stage == "unavailable" ? null : CompleteReport();
        if (stage == "failed")
        {
            report!.OverallState = "Error";
            report.TotalErrorCount = 1;
        }
        var outcome = Deferred() with { CompileStage = stage, CompileReport = report };

        Assert.False(
            BlockImportOutcomeValidator.Validate(
                outcome,
                SourceFormatNames.Source,
                compilationDeferred: true
            )
        );
    }

    [Theory]
    [InlineData("not_started")]
    [InlineData("unknown")]
    public void Validate_DeferralRequested_FailedGenerationKeepsExistingStages(string importStage)
    {
        var outcome = AtImportStage(importStage) with
        {
            TemporarySourceState = importStage == "not_started" ? "not_created" : "unknown",
        };
        Assert.True(
            BlockImportOutcomeValidator.Validate(
                outcome,
                SourceFormatNames.Source,
                compilationDeferred: true
            )
        );
    }

    private static BlockImportOutcomeInfo AtImportStage(string stage) =>
        stage switch
        {
            "completed" => Completed(),
            "unknown" => Unknown(),
            _ => Valid(),
        };

    private static CompileCheckReport CompleteReport() =>
        new()
        {
            Scope = "plc",
            OverallState = "Success",
            Plcs = new List<PlcCompileInfo>
            {
                new()
                {
                    PlcName = "PLC_1",
                    State = "Success",
                    Messages = new List<CompileMessageInfo>
                    {
                        new()
                        {
                            Description = "checked",
                            Path = "Blocks/FB1",
                            Severity = "Information",
                        },
                    },
                    DiagnosticNotes = new List<string> { "available" },
                },
            },
        };

    [Theory]
    [InlineData("report.scope")]
    [InlineData("plc.plcName")]
    [InlineData("plc.state")]
    [InlineData("message.description")]
    [InlineData("message.path")]
    [InlineData("message.severity")]
    [InlineData("plc.diagnosticNotes[0]")]
    public void Validate_MalformedWorkerJson_NullRequiredReportStringReturnsFalse(string field)
    {
        var report = CompleteReport();
        var plc = report.Plcs[0];
        var message = plc.Messages[0];
        switch (field)
        {
            case "report.scope":
                report.Scope = null!;
                break;
            case "plc.plcName":
                plc.PlcName = null!;
                break;
            case "plc.state":
                plc.State = null!;
                break;
            case "message.description":
                message.Description = null!;
                break;
            case "message.path":
                message.Path = null!;
                break;
            case "message.severity":
                message.Severity = null!;
                break;
            case "plc.diagnosticNotes[0]":
                plc.DiagnosticNotes[0] = null!;
                break;
        }

        var wireOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };
        var wireJson = JsonSerializer.Serialize(report, wireOptions);
        var wireReport = JsonSerializer.Deserialize<CompileCheckReport>(wireJson, wireOptions)!;
        var outcome = Completed() with { CompileStage = "succeeded", CompileReport = wireReport };
        Assert.False(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Fact]
    public void Validate_NullOptionalBlockPathAndDeviceNameAreAccepted()
    {
        var report = CompleteReport();
        report.BlockPath = null;
        report.Plcs[0].DeviceName = null;
        Assert.True(
            BlockImportOutcomeValidator.Validate(
                Completed() with
                {
                    CompileStage = "succeeded",
                    CompileReport = report,
                },
                SourceFormatNames.Xml
            )
        );
    }

    [Theory]
    [InlineData("not_started", false, "unavailable")]
    [InlineData("unknown", null, "unavailable")]
    [InlineData("completed", true, "success")]
    [InlineData("completed", true, "non_success")]
    public void Validate_AcceptsClosedTargetMatrix(string stage, bool? committed, string result)
    {
        var outcome = AtImportStage(stage) with
        {
            TargetMutationCommitted = committed,
            ImportResultState = result,
        };
        Assert.True(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Theory]
    [InlineData("not_started", "unavailable", "not_started")]
    [InlineData("not_started", "not_started", "unavailable")]
    [InlineData("unknown", "not_started", "unavailable")]
    [InlineData("unknown", "unavailable", "not_started")]
    [InlineData("completed", "not_started", "unavailable")]
    [InlineData("completed", "unavailable", "not_started")]
    public void Validate_RejectsCrossStageNotStartedOrUnavailableContradictions(
        string importStage,
        string compileStage,
        string finalReadStage
    )
    {
        var outcome = AtImportStage(importStage) with
        {
            CompileStage = compileStage,
            FinalReadStage = finalReadStage,
        };
        Assert.False(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Theory]
    [InlineData("succeeded")]
    [InlineData("failed")]
    public void Validate_UnknownImportRejectsObservedCompileCompletion(string compileStage)
    {
        var report = CompleteReport();
        if (compileStage == "failed")
        {
            report.OverallState = "Error";
            report.TotalErrorCount = 1;
        }
        var outcome = Unknown() with { CompileStage = compileStage, CompileReport = report };
        Assert.False(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Fact]
    public void Validate_UnavailableFinalReadRejectsObservedAbsence() =>
        Assert.False(
            BlockImportOutcomeValidator.Validate(
                Completed() with
                {
                    TargetPresent = false,
                },
                SourceFormatNames.Xml
            )
        );

    [Theory]
    [InlineData("unknown")]
    [InlineData("completed")]
    public void Validate_SucceededFinalReadRequiresTargetPresence(string importStage) =>
        Assert.False(
            BlockImportOutcomeValidator.Validate(
                AtImportStage(importStage) with
                {
                    FinalReadStage = "succeeded",
                    TargetPresent = null,
                },
                SourceFormatNames.Xml
            )
        );

    [Theory]
    [InlineData("unknown", "unavailable", null)]
    [InlineData("unknown", "unavailable", true)]
    [InlineData("unknown", "succeeded", true)]
    [InlineData("unknown", "succeeded", false)]
    [InlineData("completed", "unavailable", null)]
    [InlineData("completed", "unavailable", true)]
    [InlineData("completed", "succeeded", true)]
    [InlineData("completed", "succeeded", false)]
    public void Validate_AcceptsPostImportFinalReadEvidence(
        string importStage,
        string finalReadStage,
        bool? targetPresent
    )
    {
        var outcome = AtImportStage(importStage) with
        {
            FinalReadStage = finalReadStage,
            TargetPresent = targetPresent,
        };
        Assert.True(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Theory]
    [InlineData("succeeded", "Success", 0)]
    [InlineData("failed", "Error", 1)]
    public void Validate_CompletedImportAcceptsObservedCompileResult(
        string compileStage,
        string overallState,
        int errors
    )
    {
        var report = CompleteReport();
        report.OverallState = overallState;
        report.TotalErrorCount = errors;
        var outcome = Completed() with { CompileStage = compileStage, CompileReport = report };
        Assert.True(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Theory]
    [InlineData("not_started", "not_created")]
    [InlineData("not_started", "removed")]
    [InlineData("not_started", "residue_possible")]
    [InlineData("not_started", "unknown")]
    [InlineData("unknown", "removed")]
    [InlineData("unknown", "residue_possible")]
    [InlineData("unknown", "unknown")]
    [InlineData("completed", "removed")]
    [InlineData("completed", "residue_possible")]
    [InlineData("completed", "unknown")]
    public void Validate_AcceptsSourceLifecycleStates(string stage, string sourceState)
    {
        var (committed, result) = stage switch
        {
            "completed" => ((bool?)true, "success"),
            "unknown" => ((bool?)null, "unavailable"),
            _ => ((bool?)false, "unavailable"),
        };
        var outcome = AtImportStage(stage) with
        {
            TargetMutationCommitted = committed,
            ImportResultState = result,
            TemporarySourceState = sourceState,
        };
        Assert.True(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Source));
    }

    [Theory]
    [InlineData("ImportStage", "future")]
    [InlineData("ImportResultState", "future")]
    [InlineData("CompileStage", "future")]
    [InlineData("FinalReadStage", "future")]
    [InlineData("TemporarySourceState", "future")]
    [InlineData("ContentRelation", "future")]
    [InlineData("ContentRelation", "requested")]
    [InlineData("ContentRelation", "prior")]
    public void Validate_RejectsUnknownOrUnprovenClosedValue(string field, string value)
    {
        var outcome = field switch
        {
            "ImportStage" => Valid() with { ImportStage = value },
            "ImportResultState" => Valid() with { ImportResultState = value },
            "CompileStage" => Valid() with { CompileStage = value },
            "FinalReadStage" => Valid() with { FinalReadStage = value },
            "TemporarySourceState" => Valid() with { TemporarySourceState = value },
            _ => Valid() with { ContentRelation = value },
        };
        Assert.False(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Theory]
    [InlineData("not_started", false, "success")]
    [InlineData("unknown", null, "non_success")]
    [InlineData("completed", true, "unavailable")]
    [InlineData("not_started", true, "unavailable")]
    [InlineData("not_started", null, "unavailable")]
    [InlineData("unknown", false, "unavailable")]
    [InlineData("completed", false, "success")]
    public void Validate_RejectsContradictoryTargetMatrix(
        string stage,
        bool? committed,
        string result
    )
    {
        var outcome = AtImportStage(stage) with
        {
            TargetMutationCommitted = committed,
            ImportResultState = result,
        };
        Assert.False(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Theory]
    [InlineData("not_created")]
    [InlineData("removed")]
    [InlineData("residue_possible")]
    [InlineData("unknown")]
    public void Validate_XmlRejectsNonApplicableSourceState(string sourceState) =>
        Assert.False(
            BlockImportOutcomeValidator.Validate(
                Valid() with
                {
                    TemporarySourceState = sourceState,
                },
                SourceFormatNames.Xml
            )
        );

    [Theory]
    [InlineData("not_applicable")]
    [InlineData("not_created")]
    public void Validate_SourceRejectsImpossibleLifecycle(string sourceState) =>
        Assert.False(
            BlockImportOutcomeValidator.Validate(
                Completed() with
                {
                    TemporarySourceState = sourceState,
                },
                SourceFormatNames.Source
            )
        );

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    public void Validate_UnnormalizedFormatRequiresUnknownSourceState(string? format)
    {
        Assert.False(BlockImportOutcomeValidator.Validate(Valid(), format));
        Assert.True(
            BlockImportOutcomeValidator.Validate(
                Valid() with
                {
                    TemporarySourceState = "unknown",
                },
                format
            )
        );
    }

    [Fact]
    public void Validate_NotStartedCompileRejectsReport() =>
        Assert.False(
            BlockImportOutcomeValidator.Validate(
                Valid() with
                {
                    CompileReport = new CompileCheckReport(),
                },
                SourceFormatNames.Xml
            )
        );

    [Fact]
    public void Validate_NotStartedFinalReadRejectsPresence() =>
        Assert.False(
            BlockImportOutcomeValidator.Validate(
                Valid() with
                {
                    TargetPresent = true,
                },
                SourceFormatNames.Xml
            )
        );

    [Fact]
    public void Validate_WarningOnlyReportMaySucceed()
    {
        var report = new CompileCheckReport { OverallState = "Warning", TotalWarningCount = 2 };
        Assert.True(
            BlockImportOutcomeValidator.Validate(
                Completed() with
                {
                    CompileStage = "succeeded",
                    CompileReport = report,
                },
                SourceFormatNames.Xml
            )
        );
    }

    [Fact]
    public void Validate_UnavailableCompileMayLackReport() =>
        Assert.True(BlockImportOutcomeValidator.Validate(Completed(), SourceFormatNames.Xml));

    [Theory]
    [InlineData("not_started", false, "unavailable")]
    [InlineData("unknown", null, "unavailable")]
    public void Validate_NonCompletedImportRejectsCompletedCompile(
        string importStage,
        bool? committed,
        string resultState
    )
    {
        var report = new CompileCheckReport { OverallState = "Success" };
        var outcome = AtImportStage(importStage) with
        {
            TargetMutationCommitted = committed,
            ImportResultState = resultState,
            CompileStage = "succeeded",
            CompileReport = report,
        };
        Assert.False(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Fact]
    public void Validate_NonCompletedImportRejectsPartialCompileReport()
    {
        var outcome = Unknown() with { CompileReport = new CompileCheckReport() };
        Assert.False(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Theory]
    [InlineData("succeeded", "Error", 1, 0)]
    [InlineData("succeeded", "Success", 1, 0)]
    [InlineData("failed", "Success", 0, 0)]
    [InlineData("failed", "Warning", 0, 2)]
    public void Validate_RejectsCompileStageContradictingP1TotalsOrState(
        string stage,
        string overallState,
        int errors,
        int warnings
    )
    {
        var report = new CompileCheckReport
        {
            OverallState = overallState,
            TotalErrorCount = errors,
            TotalWarningCount = warnings,
        };
        Assert.False(
            BlockImportOutcomeValidator.Validate(
                Completed() with
                {
                    CompileStage = stage,
                    CompileReport = report,
                },
                SourceFormatNames.Xml
            )
        );
    }

    private static bool ValidateReport(CompileCheckReport report, string stage = "succeeded") =>
        BlockImportOutcomeValidator.Validate(
            Completed() with
            {
                CompileStage = stage,
                CompileReport = report,
            },
            SourceFormatNames.Xml
        );

    private static CompileCheckReport AttributedReport(int messages, int descriptionLength)
    {
        var plc = new PlcCompileInfo
        {
            PlcName = "PLC_1",
            State = "Error",
            ErrorCount = messages,
            TargetErrorCount = 1,
            OtherErrorCount = messages - 1,
        };
        for (var index = 0; index < messages; index++)
            plc.Messages.Add(
                new CompileMessageInfo
                {
                    Description = new string('d', descriptionLength),
                    Path = "Network 1",
                    Severity = "Error",
                    Owner = index == 0 ? "target" : "other",
                    Object = "Group/Main (FC1)",
                }
            );
        var report = new CompileCheckReport
        {
            Scope = "plc",
            OverallState = "Error",
            TotalErrorCount = messages,
        };
        report.Plcs.Add(plc);
        return report;
    }

    [Fact]
    public void Validate_AcceptsTheMaximumAttributedShape()
    {
        // 200 rows, 30,000 characters of diagnostic text, owners, objects and counts.
        var report = AttributedReport(200, 150 - "Network 1".Length - "Group/Main (FC1)".Length);

        Assert.True(ValidateReport(report, "failed"));
    }

    [Fact]
    public void Validate_RejectsExcessPlcsMessagesNotesAndDecodedFields()
    {
        var report = new CompileCheckReport();
        for (var i = 0; i < 9; i++)
            report.Plcs.Add(new PlcCompileInfo { PlcName = $"PLC{i}" });
        Assert.False(ValidateReport(report));

        report.Plcs.RemoveAt(8);
        report
            .Plcs[0]
            .Messages.AddRange(
                Enumerable
                    .Range(0, 201)
                    .Select(_ => new CompileMessageInfo { Description = "message" })
            );
        Assert.False(ValidateReport(report));

        report.Plcs[0].Messages.Clear();
        report.Plcs[0].DiagnosticNotes.AddRange(Enumerable.Repeat("note", 9));
        Assert.False(ValidateReport(report));

        report.Plcs[0].DiagnosticNotes.Clear();
        report.Plcs[0].PlcName = new string('x', 257);
        Assert.False(ValidateReport(report));

        report.Plcs[0].PlcName = "PLC0";
        report.Plcs[0].Messages.Add(new CompileMessageInfo { Description = new string('x', 1025) });
        Assert.False(ValidateReport(report));
        report.Plcs[0].Messages[0] = new CompileMessageInfo { Object = new string('x', 1025) };
        Assert.False(ValidateReport(report));
    }

    [Fact]
    public void Validate_InvocationErrorRequiresAnUnavailableErrorReport()
    {
        var plc = new PlcCompileInfo { State = "Error", EngineeringError = "Locked." };
        var report = new CompileCheckReport { OverallState = "Error", Plcs = { plc } };

        Assert.True(ValidateReport(report, "unavailable"));
        Assert.False(ValidateReport(report, "failed"));
        report.OverallState = "Success";
        Assert.False(ValidateReport(report, "unavailable"));
        report.OverallState = "Error";
        plc.ErrorCount = 1;
        Assert.False(ValidateReport(report, "unavailable"));
    }

    [Fact]
    public void Validate_InvocationErrorsCountTowardsFieldAndAggregateLimits()
    {
        var plc = new PlcCompileInfo
        {
            State = "Error",
            EngineeringError = new string('x', EngineeringErrorInfo.MaxMessageChars + 1),
        };
        var report = new CompileCheckReport { OverallState = "Error", Plcs = { plc } };
        Assert.False(ValidateReport(report, "unavailable"));

        plc.EngineeringError = new string('x', EngineeringErrorInfo.MaxMessageChars);
        report.Plcs = Enumerable.Repeat(plc, 8).ToList();
        Assert.True(ValidateReport(report, "unavailable"));
        report.BlockPath = "x";
        Assert.False(ValidateReport(report, "unavailable"));
    }

    [Fact]
    public void Validate_RejectsCombinedDiagnosticCharactersAbove32000()
    {
        var report = new CompileCheckReport();
        report.Plcs.Add(
            new PlcCompileInfo
            {
                Messages = Enumerable
                    .Range(0, 40)
                    .Select(_ => new CompileMessageInfo { Description = new string('x', 801) })
                    .ToList(),
            }
        );
        Assert.False(ValidateReport(report));
    }

    [Fact]
    public void Validate_RejectsEscapeExpandedOutcomeAbove48000SerializedCharacters()
    {
        var report = new CompileCheckReport();
        var plc = new PlcCompileInfo();
        for (var i = 0; i < 200; i++)
            plc.Messages.Add(new CompileMessageInfo { Description = new string('"', 150) });
        report.Plcs.Add(plc);
        var outcome = Completed() with { CompileStage = "succeeded", CompileReport = report };
        Assert.True(JsonSerializer.Serialize(outcome, TiaJson.Presentation).Length > 48_000);
        Assert.False(BlockImportOutcomeValidator.Validate(outcome, SourceFormatNames.Xml));
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("negative")]
    [InlineData("target-only")]
    [InlineData("other-only")]
    public void Validate_RejectsMalformedOwnerEvidence(string violation)
    {
        var report = AttributedReport(2, 10);
        var plc = report.Plcs[0];
        switch (violation)
        {
            case "owner":
                plc.Messages[0].Owner = "Target";
                break;
            case "negative":
                plc.OtherErrorCount = -1;
                break;
            case "target-only":
                plc.OtherErrorCount = null;
                break;
            default:
                plc.TargetErrorCount = null;
                break;
        }

        Assert.False(ValidateReport(report, "failed"));
    }
}
