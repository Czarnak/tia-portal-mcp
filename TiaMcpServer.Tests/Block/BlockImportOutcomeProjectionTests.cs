using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class BlockImportOutcomeProjectionTests
{
    private static BlockImportOutcomeInfo Outcome(
        CompileCheckReport report,
        string compileStage = "failed"
    ) =>
        new BlockImportOutcomeInfo
        {
            ImportStage = "completed",
            ImportResultState = "success",
            TargetMutationCommitted = true,
            CompileStage = compileStage,
            CompileReport = report,
            FinalReadStage = "succeeded",
            TargetPresent = true,
            ContentRelation = "unknown",
            TemporarySourceState = "not_applicable",
        };

    private static CompileCheckReport IssueReport() =>
        new CompileCheckReport
        {
            Scope = "plc",
            OverallState = "Error",
            TotalErrorCount = 2,
            Plcs =
            {
                new PlcCompileInfo
                {
                    PlcName = "PLC_1",
                    DeviceName = "Station_1",
                    State = "Error",
                    ErrorCount = 2,
                    TargetErrorCount = 1,
                    OtherErrorCount = 1,
                    Messages =
                    {
                        new CompileMessageInfo
                        {
                            Description = "Expression expected.",
                            Path = "Network 1",
                            Severity = "Error",
                            Owner = "target",
                            Object = "Group/Main (FC1)",
                        },
                        new CompileMessageInfo
                        {
                            Description = "Tag #X not defined.",
                            Path = "Network 2",
                            Severity = "Error",
                            Owner = "other",
                            Object = "Helper (FC2)",
                        },
                    },
                },
            },
        };

    [Fact]
    public void UnavailableCompilationRetainsTheInvocationError()
    {
        var report = InvocationFailures(1, "The safety program is locked.");

        var projected = BlockImportOutcomeProjection.Project(Outcome(report, "unavailable"));

        var plc = Assert.Single(projected.CompileReport!.Plcs);
        Assert.Equal("The safety program is locked.", plc.EngineeringError);
        Assert.Equal("Compilation failed.", Assert.Single(plc.DiagnosticNotes));
        Assert.False(projected.CompileDetailsOmitted);
        Assert.True(BlockImportOutcomeValidator.Validate(projected, "xml"));
    }

    [Fact]
    public void InvocationErrorIsSanitizedAndBoundedBeforeDelivery()
    {
        var report = InvocationFailures(
            1,
            @"Locked C:\private\project.ap21 "
                + new string('x', EngineeringErrorInfo.MaxMessageChars)
        );

        var projected = BlockImportOutcomeProjection.Project(Outcome(report, "unavailable"));

        var error = Assert.Single(projected.CompileReport!.Plcs).EngineeringError;
        Assert.StartsWith("Locked [removed] ", error, StringComparison.Ordinal);
        Assert.Equal(EngineeringErrorInfo.MaxMessageChars, error!.Length);
        Assert.True(projected.CompileDetailsOmitted);
        Assert.True(BlockImportOutcomeValidator.Validate(projected, "xml"));
    }

    [Theory]
    [InlineData('x')]
    [InlineData('界')]
    public void InvocationErrorsRespectTextAndSerializedLimitsWithoutLosingPlcs(char character)
    {
        var report = InvocationFailures(
            8,
            new string(character, EngineeringErrorInfo.MaxMessageChars)
        );

        var projected = BlockImportOutcomeProjection.Project(Outcome(report, "unavailable"));

        var plcs = projected.CompileReport!.Plcs;
        Assert.Equal(report.Plcs.Select(p => p.PlcName), plcs.Select(p => p.PlcName));
        Assert.Contains(plcs, p => p.EngineeringError is not null);
        Assert.True(projected.CompileDetailsOmitted);
        Assert.InRange(JsonSerializer.Serialize(projected, TiaJson.Presentation).Length, 1, 48_000);
        Assert.True(BlockImportOutcomeValidator.Validate(projected, "xml"));
    }

    private static CompileCheckReport InvocationFailures(int count, string error) =>
        new()
        {
            Scope = "plc",
            OverallState = "Error",
            Plcs = Enumerable
                .Range(1, count)
                .Select(i => new PlcCompileInfo
                {
                    PlcName = $"PLC_{i}",
                    State = "Error",
                    EngineeringError = error,
                    DiagnosticNotes = { "Compilation failed." },
                })
                .ToList(),
        };

    [Fact]
    public void OutcomeKeepsDescriptionsPathsAndObjects()
    {
        // Catches (#268): the outcome replacing the compiler's own text with a fixed placeholder.
        var projected = BlockImportOutcomeProjection.Project(Outcome(IssueReport()));

        var plc = Assert.Single(projected.CompileReport!.Plcs);
        var target = plc.Messages[0];
        Assert.Equal("Expression expected.", target.Description);
        Assert.Equal("Network 1", target.Path);
        Assert.Equal("Error", target.Severity);
        Assert.Equal("target", target.Owner);
        Assert.Equal("Group/Main (FC1)", target.Object);
        Assert.Equal("other", plc.Messages[1].Owner);
        Assert.Equal("Helper (FC2)", plc.Messages[1].Object);
        Assert.Equal(1, plc.TargetErrorCount);
        Assert.Equal(1, plc.OtherErrorCount);
        Assert.True(BlockImportOutcomeValidator.Validate(projected, "xml"));
    }

    [Fact]
    public void OutcomeOmittedFalseWhenComplete()
    {
        // Catches: compileDetailsOmitted staying true although nothing was cut or removed.
        var projected = BlockImportOutcomeProjection.Project(Outcome(IssueReport()));

        Assert.False(projected.CompileDetailsOmitted);
    }

    [Fact]
    public void OutcomeRemovesStagingAndLocalPaths()
    {
        // Project-relative text is kept; staging names and local paths are removed.
        var report = new CompileCheckReport
        {
            Scope = "block",
            BlockPath = "PLC/Blocks/SecretNode",
            OverallState = "Warning",
            TotalWarningCount = 1,
            Plcs =
            {
                new PlcCompileInfo
                {
                    PlcName = "PLC A",
                    DeviceName = "Device A",
                    State = "Warning",
                    WarningCount = 1,
                    Messages =
                    {
                        new CompileMessageInfo
                        {
                            Description = "pw",
                            Path = "Project/PLC/Blocks/SecretNode",
                            Severity = "Warning",
                        },
                        new CompileMessageInfo
                        {
                            Description = @"Source tia-mcp-import-0123 at C:\Users\me\x.scl",
                            Path = @"\\server\share\y",
                            Severity = "Information",
                        },
                    },
                    DiagnosticNotes = { "Compiler note." },
                },
            },
        };

        var projected = BlockImportOutcomeProjection.Project(Outcome(report, "succeeded"));

        var projectedReport = projected.CompileReport!;
        var plc = Assert.Single(projectedReport.Plcs);
        Assert.Equal("PLC/Blocks/SecretNode", projectedReport.BlockPath);
        Assert.Equal("pw", plc.Messages[0].Description);
        Assert.Equal("Project/PLC/Blocks/SecretNode", plc.Messages[0].Path);
        Assert.Equal("Source [removed] at [removed]", plc.Messages[1].Description);
        Assert.Equal("[removed]", plc.Messages[1].Path);
        Assert.Equal("Compiler note.", Assert.Single(plc.DiagnosticNotes));
        Assert.True(projected.CompileDetailsOmitted);
        var json = JsonSerializer.Serialize(projected, TiaJson.Presentation);
        Assert.DoesNotContain("tia-mcp-", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Users", json, StringComparison.Ordinal);
        Assert.DoesNotContain("server", json, StringComparison.Ordinal);
    }

    [Fact]
    public void BlockOutcomeProjectionCopiesAndBoundsEveryComponentWithoutMutatingInput()
    {
        var report = new CompileCheckReport
        {
            Scope = new string('s', 400),
            BlockPath = "C:\\private\\" + new string('p', 400),
            OverallState = "Error",
            TotalErrorCount = 25,
            TotalWarningCount = 9,
        };
        for (var plcIndex = 0; plcIndex < 10; plcIndex++)
        {
            var plc = new PlcCompileInfo
            {
                PlcName = "PLC-" + plcIndex + "-" + new string('n', 300),
                DeviceName = "Device-" + new string('d', 300),
                State = "Error",
                ErrorCount = plcIndex == 0 ? 25 : 0,
                WarningCount = plcIndex == 0 ? 9 : 0,
            };
            for (var messageIndex = 0; messageIndex < 30; messageIndex++)
            {
                plc.Messages.Add(
                    new CompileMessageInfo
                    {
                        Description = "CONTENT-" + new string('x', 1100),
                        Path = "C:\\private\\Fixture\\" + new string('y', 300),
                        Severity = "Error",
                    }
                );
            }
            for (var noteIndex = 0; noteIndex < 2; noteIndex++)
                plc.DiagnosticNotes.Add("\\\\server\\share\\private " + new string('z', 300));
            report.Plcs.Add(plc);
        }

        var projected = BlockImportOutcomeProjection.Project(Outcome(report));

        Assert.NotSame(report, projected.CompileReport);
        Assert.Equal(10, report.Plcs.Count);
        Assert.Equal(30, report.Plcs[0].Messages.Count);
        Assert.True(projected.CompileDetailsOmitted);
        Assert.InRange(projected.CompileReport!.Plcs.Count, 1, 8);
        Assert.Equal("[removed]", projected.CompileReport.BlockPath);
        Assert.InRange(projected.CompileReport.Plcs.Sum(plc => plc.Messages.Count), 1, 200);
        Assert.InRange(projected.CompileReport.Plcs.Sum(plc => plc.DiagnosticNotes.Count), 0, 8);
        Assert.Equal(25, projected.CompileReport.TotalErrorCount);
        Assert.Equal(9, projected.CompileReport.TotalWarningCount);
        Assert.All(projected.CompileReport.Plcs, plc =>
        {
            Assert.InRange(plc.PlcName.Length, 0, 256);
            Assert.All(plc.Messages, message =>
            {
                Assert.InRange(message.Description.Length, 0, 1024);
                Assert.StartsWith("CONTENT-", message.Description, StringComparison.Ordinal);
                Assert.DoesNotContain("private", message.Path, StringComparison.Ordinal);
            });
            Assert.All(plc.DiagnosticNotes, note =>
                Assert.DoesNotContain("server", note, StringComparison.Ordinal)
            );
        });
        Assert.True(BlockImportOutcomeValidator.Validate(projected, "xml"));
    }

    [Fact]
    public void OutcomeTrimsLowestRankedRowsFirst()
    {
        // Catches: trailing removal dropping the (ranked-first) target error instead of the tail.
        var report = IssueReport();
        var plc = report.Plcs[0];
        for (var index = 0; index < 198; index++)
            plc.Messages.Add(
                new CompileMessageInfo
                {
                    Description = $"tail-{index:D3} " + new string('"', 150),
                    Path = "Network",
                    Severity = "Information",
                    Owner = "other",
                }
            );

        var projected = BlockImportOutcomeProjection.Project(Outcome(report));

        var messages = projected.CompileReport!.Plcs[0].Messages;
        Assert.InRange(messages.Count, 3, 199);
        Assert.Equal("Expression expected.", messages[0].Description);
        Assert.DoesNotContain(messages, m =>
            m.Description.StartsWith("tail-197", StringComparison.Ordinal)
        );
        Assert.True(projected.CompileDetailsOmitted);
        Assert.Equal(1, projected.CompileReport.Plcs[0].TargetErrorCount);
    }

    [Fact]
    public void OutcomeStaysUnderSerializedBoundWithEscapeHeavyText()
    {
        var report = new CompileCheckReport
        {
            Scope = new string('"', 256),
            BlockPath = new string('<', 1024),
            OverallState = "Warning",
            TotalWarningCount = 200,
        };
        for (var plcIndex = 0; plcIndex < 8; plcIndex++)
        {
            var plc = new PlcCompileInfo
            {
                PlcName = new string('"', 256),
                DeviceName = new string('<', 256),
                State = "Warning",
                WarningCount = plcIndex == 0 ? 200 : 0,
            };
            for (var messageIndex = 0; messageIndex < 25; messageIndex++)
                plc.Messages.Add(
                    new CompileMessageInfo
                    {
                        Description = new string('<', 100),
                        Path = new string('"', 50),
                        Object = new string('>', 10),
                        Owner = "other",
                        Severity = "Warning",
                    }
                );
            plc.DiagnosticNotes.Add(new string('<', 256));
            report.Plcs.Add(plc);
        }

        var projected = BlockImportOutcomeProjection.Project(Outcome(report, "succeeded"));

        var json = JsonSerializer.Serialize(projected, TiaJson.Presentation);
        Assert.InRange(json.Length, 1, 48_000);
        Assert.True(projected.CompileDetailsOmitted);
        Assert.True(BlockImportOutcomeValidator.Validate(projected, "xml"));
    }

    [Fact]
    public void BlockOutcomeProjectionUsesTheHostNullInclusiveBudgetNearTheLimit()
    {
        // The worker sizes with default escaping; the host validator measures the presentation
        // document. Every projection must pass the host bound, and the largest should approach it.
        var maximumHostLength = 0;
        for (var descriptionLength = 20; descriptionLength <= 160; descriptionLength += 20)
        {
            var report = new CompileCheckReport
            {
                Scope = "plc",
                OverallState = "Warning",
                TotalWarningCount = 200,
            };
            for (var plcIndex = 0; plcIndex < 8; plcIndex++)
            {
                var plc = new PlcCompileInfo
                {
                    PlcName = "PLC_" + plcIndex,
                    State = "Warning",
                    WarningCount = plcIndex == 0 ? 200 : 0,
                };
                for (var messageIndex = 0; messageIndex < 25; messageIndex++)
                    plc.Messages.Add(
                        new CompileMessageInfo
                        {
                            Description = new string('"', descriptionLength),
                            Path = "Network 1",
                            Severity = "Warning",
                        }
                    );
                report.Plcs.Add(plc);
            }

            var projected = BlockImportOutcomeProjection.Project(Outcome(report, "succeeded"));

            var hostLength = JsonSerializer.Serialize(projected, TiaJson.Presentation).Length;
            maximumHostLength = Math.Max(maximumHostLength, hostLength);
            Assert.InRange(hostLength, 1, 48_000);
            Assert.True(BlockImportOutcomeValidator.Validate(projected, "xml"));
        }

        Assert.InRange(maximumHostLength, 45_000, 48_000);
    }
}
