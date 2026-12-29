using System.Text.Json;
using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.OpennessWorker.Openness.Block;
using TiaMcpServer.OpennessWorker.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Block;

public class CompileCheckerTests
{
    [Fact]
    public void Compile_PreservesTopLevelMessageAndReportedTotals()
    {
        // Catches lost compiler fields or totals recomputed from the visible message rows.
        var result = new CompilerResult
        {
            State = CompilerResultState.Error,
            ErrorCount = 7,
            WarningCount = 3,
            Messages =
            {
                new CompilerResultMessage
                {
                    Description = "Undefined tag 'MissingTag'.",
                    Path = "PLC_DP/Blocks/Main",
                    State = CompilerResultState.Error,
                    ErrorCount = 1,
                },
            },
        };

        var report = CompileChecker.Compile(ProjectWithCompiler(result), "PLC_DP", null);

        var plc = Assert.Single(report.Plcs);
        var message = Assert.Single(plc.Messages);
        Assert.Equal("Undefined tag 'MissingTag'.", message.Description);
        Assert.Equal("PLC_DP/Blocks/Main", message.Path);
        Assert.Equal("Error", message.Severity);
        Assert.Equal("plc", report.Scope);
        Assert.Equal("Error", plc.State);
        Assert.Equal("Error", report.OverallState);
        Assert.Equal(7, plc.ErrorCount);
        Assert.Equal(3, plc.WarningCount);
        Assert.Equal(7, report.TotalErrorCount);
        Assert.Equal(3, report.TotalWarningCount);
    }

    [Fact]
    public void CompileObservedAttributesRowsToTheOwnerAndCompileCheckDoesNot()
    {
        // Catches: owner/counts not threaded from CompileObserved to the PLC info, or leaking
        // into compile_check.
        CompilerResult Result() =>
            new CompilerResult
            {
                State = CompilerResultState.Error,
                ErrorCount = 1,
                Messages =
                {
                    new CompilerResultMessage
                    {
                        Description = "",
                        Path = "PLC_DP",
                        Messages =
                        {
                            new CompilerResultMessage
                            {
                                Description = "",
                                Path = "Program blocks",
                                Messages =
                                {
                                    new CompilerResultMessage
                                    {
                                        Description = "",
                                        Path = "Main (FC1)",
                                        Messages =
                                        {
                                            new CompilerResultMessage
                                            {
                                                Description = "Expression expected.",
                                                Path = "Network 1",
                                                State = CompilerResultState.Error,
                                            },
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
            };
        var owner = new CompileOwner(
            "PLC_DP",
            Array.Empty<string>(),
            "Main",
            CompileOwnerKind.Block
        );

        var observed = CompileChecker.CompileObserved(
            ProjectWithCompiler(Result()),
            "PLC_DP",
            null,
            owner
        );
        var checkedReport = CompileChecker.Compile(ProjectWithCompiler(Result()), "PLC_DP", null);

        var plc = Assert.Single(observed.Report!.Plcs);
        var row = Assert.Single(plc.Messages);
        Assert.Equal("target", row.Owner);
        Assert.Equal("Main (FC1)", row.Object);
        Assert.Equal(1, plc.TargetErrorCount);
        Assert.Equal(0, plc.OtherErrorCount);
        var checkedPlc = Assert.Single(checkedReport.Plcs);
        Assert.Equal(4, checkedPlc.Messages.Count);
        Assert.All(checkedPlc.Messages, m => Assert.Null(m.Owner));
        Assert.Null(checkedPlc.TargetErrorCount);
    }

    [Fact]
    public void Compile_ProjectsNestedMessagesInParentFirstOrder()
    {
        // Catches the production mapper dropping descendants beneath a blank compiler header.
        var result = new CompilerResult
        {
            State = CompilerResultState.Error,
            ErrorCount = 7,
            WarningCount = 3,
            Messages =
            {
                new CompilerResultMessage
                {
                    Description = "",
                    Path = "PLC_DP/Blocks",
                    Messages =
                    {
                        new CompilerResultMessage
                        {
                            Description = "Undefined tag 'MissingTag'.",
                            Path = "PLC_DP/Blocks/Main",
                            State = CompilerResultState.Error,
                            ErrorCount = 1,
                            Messages =
                            {
                                new CompilerResultMessage
                                {
                                    Description = "Implicit conversion.",
                                    Path = "PLC_DP/Blocks/Helper",
                                    State = CompilerResultState.Warning,
                                    WarningCount = 1,
                                },
                            },
                        },
                    },
                },
            },
        };

        var report = CompileChecker.Compile(ProjectWithCompiler(result), "PLC_DP", null);

        var plc = Assert.Single(report.Plcs);
        Assert.Equal(7, plc.ErrorCount);
        Assert.Equal(3, plc.WarningCount);
        Assert.Equal(7, report.TotalErrorCount);
        Assert.Equal(3, report.TotalWarningCount);
        Assert.Equal("Error", report.OverallState);
        Assert.Collection(
            plc.Messages,
            header =>
            {
                Assert.Equal("", header.Description);
                Assert.Equal("PLC_DP/Blocks", header.Path);
                Assert.Equal("Information", header.Severity);
            },
            error =>
            {
                Assert.Equal("Undefined tag 'MissingTag'.", error.Description);
                Assert.Equal("PLC_DP/Blocks/Main", error.Path);
                Assert.Equal("Error", error.Severity);
            },
            warning =>
            {
                Assert.Equal("Implicit conversion.", warning.Description);
                Assert.Equal("PLC_DP/Blocks/Helper", warning.Path);
                Assert.Equal("Warning", warning.Severity);
            }
        );
    }

    [Fact]
    public void Compile_UsesMessageStateInsteadOfAggregatedChildCounts()
    {
        var result = new CompilerResult
        {
            State = CompilerResultState.Error,
            ErrorCount = 1,
            Messages =
            {
                new CompilerResultMessage
                {
                    Description = "Warning with a child error",
                    State = CompilerResultState.Warning,
                    ErrorCount = 1,
                    WarningCount = 1,
                },
            },
        };

        var report = CompileChecker.Compile(ProjectWithCompiler(result), null, null);

        Assert.Equal("Warning", Assert.Single(Assert.Single(report.Plcs).Messages).Severity);
        Assert.Equal("Error", report.OverallState);
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("\u0001\"\\\r\n<>&\U0001F600")]
    public void Compile_BoundsWholeSerializedReportAcrossPlcs(string text)
    {
        var result = new CompilerResult
        {
            State = CompilerResultState.Error,
            ErrorCount = 9,
            WarningCount = 4,
        };
        for (var i = 0; i < 210; i++)
            result.Messages.Add(
                new CompilerResultMessage
                {
                    Description = string.Concat(Enumerable.Repeat(text, 1100)),
                    Path = string.Concat(Enumerable.Repeat(text, 1100)),
                    State = CompilerResultState.Error,
                    ErrorCount = 1,
                }
            );
        var project = ProjectWithCompiler(result);
        AddPlc(project, result, "PLC_2", "Station_2");

        var report = CompileChecker.Compile(project, null, null);
        var json = JsonSerializer.Serialize(report, TiaJson.Presentation);

        Assert.True(json.Length < 60000, $"Serialized report has {json.Length} characters.");
        using var document = JsonDocument.Parse(json);
        Assert.Equal(2, document.RootElement.GetProperty("plcs").GetArrayLength());
        Assert.Equal(18, report.TotalErrorCount);
        Assert.Equal(8, report.TotalWarningCount);
        Assert.Equal("Error", report.OverallState);
        Assert.NotEmpty(report.Plcs[0].Messages);
        Assert.InRange(report.Plcs.Sum(p => p.Messages.Count), 1, 200);
        Assert.InRange(
            report.Plcs.SelectMany(p => p.Messages).Sum(m => m.Description.Length + m.Path.Length),
            1,
            32000
        );
        Assert.All(report.Plcs, p => Assert.Single(p.DiagnosticNotes));
        Assert.All(report.Plcs.SelectMany(p => p.Messages), m =>
        {
            Assert.InRange(m.Description.Length, 0, 1024);
            Assert.InRange(m.Path.Length, 0, 1024);
        });
    }

    [Fact]
    public void Compile_AccountsForJsonEscapesEvenWhenRawProjectionFits()
    {
        // Neither field length nor the 32,000-character projection budget is exhausted.
        // Only complete JSON sizing can detect this two-PLC payload overflow.
        var result = new CompilerResult { ErrorCount = 5, State = CompilerResultState.Error };
        for (var i = 0; i < 10; i++)
            result.Messages.Add(
                new CompilerResultMessage
                {
                    // '<' is not a control character but the default encoder escapes it to six characters.
                    Description = new string('<', 500),
                    Path = new string('<', 500),
                    State = CompilerResultState.Error,
                }
            );
        var project = ProjectWithCompiler(result);
        AddPlc(project, result, "PLC_2", "Station_2");

        var report = CompileChecker.Compile(project, null, null);

        Assert.True(JsonSerializer.Serialize(report, TiaJson.Presentation).Length < 60000);
        Assert.Equal(10, report.TotalErrorCount);
        Assert.InRange(report.Plcs[0].Messages.Count, 1, 9);
        Assert.Empty(report.Plcs[1].Messages);
        Assert.All(report.Plcs, plc => Assert.Single(plc.DiagnosticNotes));
    }

    [Fact]
    public void Compile_ReportsReflectionOmissionsWithoutLeakingExceptions()
    {
        var result = new CompilerResult
        {
            ErrorCount = 3,
            State = CompilerResultState.Error,
            Messages =
            {
                new UnreadablePathMessage
                {
                    Description = "retained first",
                    State = CompilerResultState.Error,
                },
                new UnreadablePathMessage
                {
                    Description = "retained second",
                    State = CompilerResultState.Error,
                },
            },
        };

        var report = CompileChecker.Compile(ProjectWithCompiler(result), null, null);

        var plc = Assert.Single(report.Plcs);
        Assert.Equal(
            new[] { "retained first", "retained second" },
            plc.Messages.Select(m => m.Description)
        );
        Assert.All(plc.Messages, m => Assert.Equal("", m.Path));
        Assert.Single(plc.DiagnosticNotes);
        Assert.DoesNotContain(
            "private-project-path",
            JsonSerializer.Serialize(report, TiaJson.Presentation)
        );
        Assert.Equal(3, report.TotalErrorCount);
    }

    [Fact]
    public void Compile_RejectsOversizedIdentityMetadataWithoutReturningMalformedJson()
    {
        var project = new Siemens.Engineering.Project();
        AddPlc(project, new CompilerResult(), "PLC_DP", new string('x', 60000));

        var error = Assert.Throws<InvalidOperationException>(() =>
            CompileChecker.Compile(project, null, null)
        );

        Assert.Contains("response limit", error.Message);
        Assert.Contains("Compilation may have run", error.Message);
        Assert.Contains("inspect", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("in-memory", error.Message);
        Assert.DoesNotContain(
            "select a single PLC",
            error.Message,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.DoesNotContain(new string('x', 100), error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Compile_BlockCompilerExceptionReturnsSanitizedIdentityReport(
        bool engineeringFailure
    )
    {
        // Catches block compilation escaping to Program's raw exception-message response.
        const string privateDetail =
            "C:\\private-project-path\\fixture.ap21: sensitive compiler detail";
        Exception failure = engineeringFailure
            ? new EngineeringException(privateDetail)
            : new InvalidOperationException(privateDetail);
        var project = new Siemens.Engineering.Project();
        var software = AddPlc(project, new CompilerResult(), "PLC_DP", "Station_1");
        software.BlockGroup.Blocks.Items.Add(
            new FC
            {
                Name = "Main",
                CompilerService = new FixtureCompiler(new CompilerResult(), failure),
            }
        );

        var report = CompileChecker.Compile(project, null, "Station_1/Blocks/Main");

        var plc = Assert.Single(report.Plcs);
        AssertIdentity(plc);
        Assert.Equal("block", report.Scope);
        Assert.Equal("Station_1/Blocks/Main", report.BlockPath);
        Assert.Equal("Error", plc.State);
        Assert.Equal("Error", report.OverallState);
        Assert.Empty(plc.Messages);
        Assert.NotEmpty(Assert.Single(plc.DiagnosticNotes));
        // The sanitized free text is exposed only through EngineeringError, never the drive path.
        Assert.NotNull(plc.EngineeringError);
        Assert.Contains("[removed]", plc.EngineeringError!);
        Assert.Contains("sensitive compiler detail", plc.EngineeringError!);
        Assert.DoesNotContain("private-project-path", plc.EngineeringError!);
        // The top-level report JSON never carries the drive path either.
        var json = JsonSerializer.Serialize(report, TiaJson.Presentation);
        Assert.DoesNotContain("private-project-path", json);
        Assert.True(json.Length < 60000);
    }

    [Fact]
    public void CompileCallFailure_SanitizesDrivePathAndBoundsLength()
    {
        // A compiler invocation failure exposes the sanitized message, drops the drive path and
        // cuts the text at the EngineeringErrorInfo message cap.
        var oversized =
            "C:\\private-project-path\\fixture.ap21: "
            + new string('x', EngineeringErrorInfo.MaxMessageChars + 500);
        var project = new Siemens.Engineering.Project();
        AddPlc(project, new CompilerResult(), "PLC_DP", "Station_1").CompilerService =
            new FixtureCompiler(new CompilerResult(), new EngineeringException(oversized));

        var report = CompileChecker.Compile(project, null, null);

        var plc = Assert.Single(report.Plcs);
        AssertIdentity(plc);
        Assert.NotNull(plc.EngineeringError);
        Assert.Contains("[removed]", plc.EngineeringError!);
        Assert.DoesNotContain("private-project-path", plc.EngineeringError!);
        Assert.True(plc.EngineeringError!.Length <= 4000);
        Assert.Equal(EngineeringErrorInfo.MaxMessageChars, plc.EngineeringError!.Length);
    }

    [Theory]
    [InlineData(3, '界')]
    [InlineData(15, 'x')]
    public void Compile_BoundsInvocationErrorsWithoutLosingPlcsOrTotals(int count, char character)
    {
        var known = new CompilerResult { State = CompilerResultState.Error, ErrorCount = 7 };
        known.Messages.Add(new CompilerResultMessage { Description = "Keep this diagnostic" });
        var project = ProjectWithCompiler(known);
        var reason = new string(character, EngineeringErrorInfo.MaxMessageChars);
        for (var i = 1; i <= count; i++)
            AddPlc(project, new CompilerResult(), $"Failed_{i}", $"Device_{i}").CompilerService =
                new FixtureCompiler(new CompilerResult(), new EngineeringException(reason));

        var report = CompileChecker.Compile(project, null, null);

        Assert.True(JsonSerializer.Serialize(report, TiaJson.Presentation).Length < 60_000);
        Assert.Equal("Error", report.OverallState);
        Assert.Equal(7, report.TotalErrorCount);
        Assert.Equal(count + 1, report.Plcs.Count);
        Assert.Equal("Keep this diagnostic", Assert.Single(report.Plcs[0].Messages).Description);
        var failures = report.Plcs.Skip(1).ToList();
        Assert.Equal(reason, failures[0].EngineeringError);
        Assert.InRange(failures.Sum(p => p.EngineeringError?.Length ?? 0), 1, 32_000);
        Assert.All(failures, (plc, index) =>
        {
            Assert.Equal($"Failed_{index + 1}", plc.PlcName);
            Assert.Equal($"Device_{index + 1}", plc.DeviceName);
            Assert.Equal("Error", plc.State);
            Assert.Contains(
                "Compilation failed; compiler details are unavailable.",
                plc.DiagnosticNotes
            );
            if (plc.EngineeringError is null)
                Assert.Single(plc.DiagnosticNotes);
            else if (plc.EngineeringError != reason)
                Assert.Contains(plc.DiagnosticNotes, note => note.Contains("omitted"));
        });
    }

    [Fact]
    public void Compile_OmittingManyShortReasonsDoesNotGrowTheReport()
    {
        var project = new Siemens.Engineering.Project();
        var reason = new string('x', 100);
        for (var i = 1; i <= 200; i++)
            AddPlc(project, new CompilerResult(), $"Failed_{i}", $"Device_{i}").CompilerService =
                new FixtureCompiler(new CompilerResult(), new EngineeringException(reason));

        var report = CompileChecker.Compile(project, null, null);

        Assert.Equal(200, report.Plcs.Count);
        Assert.True(JsonSerializer.Serialize(report, TiaJson.Presentation).Length < 60_000);
        Assert.Equal(reason, report.Plcs[0].EngineeringError);
        Assert.Null(report.Plcs.Last().EngineeringError);
        Assert.All(report.Plcs, plc =>
            Assert.Contains(
                "Compilation failed; compiler details are unavailable.",
                plc.DiagnosticNotes
            )
        );
    }

    [Fact]
    public void CompileObserved_InvocationErrorCutPreservesUnicodeAndReportsOmission()
    {
        var prefix = new string('x', EngineeringErrorInfo.MaxMessageChars - 1);
        var project = new Siemens.Engineering.Project();
        AddPlc(project, new CompilerResult(), "PLC_DP", "Station_1").CompilerService =
            new FixtureCompiler(
                new CompilerResult(),
                new EngineeringException(prefix + "\U0001F600")
            );

        var observed = CompileChecker.CompileObserved(project, "PLC_DP", null, owner: null);

        Assert.Equal(prefix, Assert.Single(observed.Report!.Plcs).EngineeringError);
        Assert.True(observed.DetailsOmitted);
        Assert.False(observed.AllInvocationsAvailable);
    }

    [Fact]
    public void Compile_BlankInvocationReasonKeepsOnlyTheFixedNote()
    {
        var project = new Siemens.Engineering.Project();
        AddPlc(project, new CompilerResult(), "PLC_DP", "Station_1").CompilerService =
            new FixtureCompiler(new CompilerResult(), new InvalidOperationException("\r\n "));

        var plc = Assert.Single(CompileChecker.Compile(project, null, null).Plcs);

        Assert.Null(plc.EngineeringError);
        Assert.Single(plc.DiagnosticNotes);
    }

    [Theory]
    [InlineData(null, false, "Warning", 0, 7)]
    [InlineData(null, true, "Error", 3, 7)]
    [InlineData("PLC_DP/Blocks/Main", false, "Warning", 0, 7)]
    [InlineData("PLC_DP/Blocks/Main", true, "Error", 3, 7)]
    public void Compile_MessageCollectionGetterFailurePreservesKnownCompilerResult(
        string? blockPath,
        bool engineeringFailure,
        string state,
        int errorCount,
        int warningCount
    )
    {
        // Catches a message getter failure incorrectly erasing the already-read compiler totals.
        const string privateDetail =
            "C:\\private-project-path\\fixture.ap21: message collection unavailable";
        var result = new CompilerResult
        {
            State = Enum.Parse<CompilerResultState>(state),
            ErrorCount = errorCount,
            WarningCount = warningCount,
            MessagesFailure = engineeringFailure
                ? new EngineeringException(privateDetail)
                : new InvalidOperationException(privateDetail),
        };
        var project = new Siemens.Engineering.Project();
        var software = AddPlc(project, result, "PLC_DP", "Station_1");
        software.BlockGroup.Blocks.Items.Add(
            new FC { Name = "Main", CompilerService = new FixtureCompiler(result) }
        );

        var report = CompileChecker.Compile(project, null, blockPath);

        var plc = Assert.Single(report.Plcs);
        AssertIdentity(plc);
        Assert.Equal(state, plc.State);
        Assert.Equal(state, report.OverallState);
        Assert.Equal(errorCount, plc.ErrorCount);
        Assert.Equal(warningCount, plc.WarningCount);
        Assert.Equal(errorCount, report.TotalErrorCount);
        Assert.Equal(warningCount, report.TotalWarningCount);
        Assert.Empty(plc.Messages);
        Assert.NotEmpty(Assert.Single(plc.DiagnosticNotes));
        var json = JsonSerializer.Serialize(report, TiaJson.Presentation);
        Assert.DoesNotContain("private-project-path", json);
        Assert.DoesNotContain("message collection unavailable", json);
        Assert.True(json.Length < 60000);
    }

    [Theory]
    [InlineData("PLC_DP")]
    [InlineData("Station_1")]
    public void Compile_ReturnsSoftwareAndDeviceIdentityForEitherSelector(string selector)
    {
        var result = new CompilerResult { State = CompilerResultState.Success };

        var report = CompileChecker.Compile(ProjectWithCompiler(result), selector, null);

        AssertIdentity(Assert.Single(report.Plcs));
    }

    [Theory]
    [InlineData("PLC_DP", false)]
    [InlineData("PLC_DP", true)]
    [InlineData("Station_1", false)]
    [InlineData("Station_1", true)]
    public void Compile_PreservesIdentityWhenCompilerFails(string selector, bool engineeringFailure)
    {
        var project = new Siemens.Engineering.Project();
        var software = AddPlc(project, new CompilerResult(), "PLC_DP", "Station_1");
        Exception failure = engineeringFailure
            ? new EngineeringException("private-project-path")
            : new InvalidOperationException("private-project-path");
        software.CompilerService = new FixtureCompiler(new CompilerResult(), failure);

        var report = CompileChecker.Compile(project, selector, null);

        var plc = Assert.Single(report.Plcs);
        AssertIdentity(plc);
        Assert.Equal("Error", plc.State);
        Assert.Equal("Error", report.OverallState);
        Assert.DoesNotContain("private-project-path", Assert.Single(plc.DiagnosticNotes));
    }

    [Theory]
    [InlineData(null, false, "session")]
    [InlineData(null, false, "io")]
    [InlineData(null, false, "cancel")]
    [InlineData(null, true, "session")]
    [InlineData(null, true, "io")]
    [InlineData(null, true, "cancel")]
    [InlineData("PLC_DP/Blocks/Main", false, "session")]
    [InlineData("PLC_DP/Blocks/Main", false, "io")]
    [InlineData("PLC_DP/Blocks/Main", false, "cancel")]
    [InlineData("PLC_DP/Blocks/Main", true, "session")]
    [InlineData("PLC_DP/Blocks/Main", true, "io")]
    [InlineData("PLC_DP/Blocks/Main", true, "cancel")]
    public void Compile_PropagatesInfrastructureAndInterruptionFailures(
        string? blockPath,
        bool messageAccessFailure,
        string failureKind
    )
    {
        // A typed compiler report must not hide loss of the session, I/O failure, or cancellation.
        Exception failure = failureKind switch
        {
            "session" => new NonRecoverableException("session lost"),
            "io" => new IOException("transport unavailable"),
            "cancel" => new OperationCanceledException("operation interrupted"),
            _ => throw new ArgumentOutOfRangeException(nameof(failureKind)),
        };
        var result = new CompilerResult
        {
            State = CompilerResultState.Warning,
            WarningCount = 7,
            MessagesFailure = messageAccessFailure ? failure : null,
        };
        var compiler = new FixtureCompiler(result, messageAccessFailure ? null : failure);
        var project = new Siemens.Engineering.Project();
        var software = AddPlc(project, result, "PLC_DP", "Station_1");
        software.CompilerService = compiler;
        software.BlockGroup.Blocks.Items.Add(new FC { Name = "Main", CompilerService = compiler });

        var propagated = Assert.ThrowsAny<Exception>(() =>
            CompileChecker.Compile(project, null, blockPath)
        );

        Assert.Same(failure, propagated);
    }

    [Theory]
    [InlineData(null, "PLC_DP/Blocks/Main")]
    [InlineData(null, "Station_1/Blocks/Main")]
    [InlineData("PLC_DP", "Main")]
    [InlineData("Station_1", "Main")]
    [InlineData(null, "Main")]
    public void Compile_BlockScopeUsesSelectedSoftwareForIdentityAndCompilation(
        string? selector,
        string blockPath
    )
    {
        var project = new Siemens.Engineering.Project();
        if (blockPath != "Main" || selector != null)
        {
            var decoy = AddPlc(project, new CompilerResult(), "Other_PLC", "Other_Station");
            decoy.BlockGroup.Blocks.Items.Add(
                new FC
                {
                    Name = "Main",
                    CompilerService = new FixtureCompiler(new CompilerResult { ErrorCount = 99 }),
                }
            );
        }
        var software = AddPlc(
            project,
            new CompilerResult { ErrorCount = 42 },
            "PLC_DP",
            "Station_1"
        );
        software.BlockGroup.Blocks.Items.Add(
            new FC
            {
                Name = "Main",
                CompilerService = new FixtureCompiler(
                    new CompilerResult { State = CompilerResultState.Error, ErrorCount = 7 }
                ),
            }
        );

        var report = CompileChecker.Compile(project, selector, blockPath);

        Assert.Equal("block", report.Scope);
        Assert.Equal(blockPath, report.BlockPath);
        Assert.Equal(7, report.TotalErrorCount);
        var plc = Assert.Single(report.Plcs);
        AssertIdentity(plc);
        Assert.Empty(plc.DiagnosticNotes);
    }

    [Fact]
    public void Compile_PlcScopeIncludesPlcsInDeviceGroups()
    {
        var project = ProjectWithCompiler(new CompilerResult { ErrorCount = 1 });
        AddGroupedPlc(
            project,
            new CompilerResult { ErrorCount = 2 },
            "Grouped_PLC",
            "Grouped_Station"
        );

        var report = CompileChecker.Compile(project, null, null);

        Assert.Equal(new[] { "PLC_DP", "Grouped_PLC" }, report.Plcs.Select(p => p.PlcName));
        Assert.Equal(3, report.TotalErrorCount);
    }

    [Theory]
    [InlineData("Grouped_PLC")]
    [InlineData("Grouped_Station")]
    public void Compile_PlcScopeSelectsGroupedPlcByName(string selector)
    {
        var project = ProjectWithCompiler(new CompilerResult { ErrorCount = 1 });
        AddGroupedPlc(
            project,
            new CompilerResult { ErrorCount = 2 },
            "Grouped_PLC",
            "Grouped_Station"
        );

        var report = CompileChecker.Compile(project, selector, null);

        var plc = Assert.Single(report.Plcs);
        Assert.Equal("Grouped_PLC", plc.PlcName);
        Assert.Equal("Grouped_Station", plc.DeviceName);
    }

    [Fact]
    public void Compile_PlcScopeFailsClosedWhenADeviceItemIsUnreadable()
    {
        // An unreadable device item could hide a PLC, so nothing is compiled.
        var compiler = new CountingCompiler();
        var project = new Siemens.Engineering.Project();
        AddPlc(project, new CompilerResult(), "PLC_DP", "Station_1").CompilerService = compiler;
        var bad = new Device { Name = "Station_2" };
        bad.DeviceItems.Items.Add(
            new DeviceItem
            {
                Name = "CPU_2",
                ServiceFailure = new EngineeringException("item unreadable"),
            }
        );
        project.Devices.Items.Add(bad);

        var error = Assert.Throws<WorkerOperationException>(() =>
            CompileChecker.Compile(project, null, null)
        );

        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, error.FailureCategory);
        Assert.Equal(0, compiler.Calls);
    }

    [Fact]
    public void Compile_BlockScopeFindsBlockInGroupedPlc()
    {
        var project = new Siemens.Engineering.Project();
        var software = AddGroupedPlc(project, new CompilerResult(), "PLC_DP", "Station_1");
        software.BlockGroup.Blocks.Items.Add(
            new FC
            {
                Name = "Main",
                CompilerService = new FixtureCompiler(
                    new CompilerResult { State = CompilerResultState.Error, ErrorCount = 7 }
                ),
            }
        );

        var report = CompileChecker.Compile(project, null, "Station_1/Blocks/Main");

        AssertIdentity(Assert.Single(report.Plcs));
        Assert.Equal(7, report.TotalErrorCount);
    }

    [Fact]
    public void Compile_BlockScopeWithoutPlcQualifierRejectsSeveralPlcs()
    {
        var project = new Siemens.Engineering.Project();
        foreach (
            var (plcName, deviceName) in new[] { ("PLC_DP", "Station_1"), ("PLC_2", "Station_2") }
        )
        {
            AddPlc(project, new CompilerResult(), plcName, deviceName)
                .BlockGroup.Blocks.Items.Add(
                    new FC
                    {
                        Name = "Main",
                        CompilerService = new FixtureCompiler(new CompilerResult()),
                    }
                );
        }

        var error = Assert.Throws<WorkerOperationException>(() =>
            CompileChecker.Compile(project, null, "Main")
        );

        Assert.Equal(WorkerFailureCategories.TargetAmbiguous, error.FailureCategory);
    }

    [Theory]
    [InlineData("Main")]
    [InlineData(null)]
    public void CompileObserved_ReportsAmbiguousOrIncompleteSelectionAsUnavailableTarget(
        string? blockPath
    )
    {
        // Block path: two PLCs make "Main" ambiguous. PLC scope: an unreadable device item.
        var project = new Siemens.Engineering.Project();
        AddPlc(project, new CompilerResult(), "PLC_DP", "Station_1")
            .BlockGroup.Blocks.Items.Add(new FC { Name = "Main" });
        if (blockPath is null)
        {
            var bad = new Device { Name = "Station_2" };
            bad.DeviceItems.Items.Add(
                new DeviceItem
                {
                    Name = "CPU_2",
                    ServiceFailure = new EngineeringException("item unreadable"),
                }
            );
            project.Devices.Items.Add(bad);
        }
        else
        {
            AddPlc(project, new CompilerResult(), "PLC_2", "Station_2")
                .BlockGroup.Blocks.Items.Add(new FC { Name = "Main" });
        }

        var observed = CompileChecker.CompileObserved(project, null, blockPath, owner: null);

        Assert.Null(observed.Report);
        Assert.False(observed.TargetSelectionAvailable);
        Assert.True(observed.SessionAvailable);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(null, "PLC_DP", false)]
    [InlineData(null, "PLC_2", false)]
    [InlineData("PLC_DP/Blocks/Main", null, true)]
    [InlineData("PLC_DP/Blocks/Main", "PLC_DP", false)]
    public void CompileObserved_ReportsWhetherEveryInvocationWasAvailable(
        string? blockPath,
        string? failingPlc,
        bool expected
    )
    {
        // Catches: a failed compiler call of any PLC, in either order, lost from the evidence.
        var project = new Siemens.Engineering.Project();
        foreach (
            var (plcName, deviceName) in new[] { ("PLC_DP", "Station_1"), ("PLC_2", "Station_2") }
        )
        {
            var compiler = new FixtureCompiler(
                new CompilerResult(),
                plcName == failingPlc ? new EngineeringException("compiler unavailable") : null
            );
            var software = AddPlc(project, new CompilerResult(), plcName, deviceName);
            software.CompilerService = compiler;
            software.BlockGroup.Blocks.Items.Add(
                new FC { Name = "Main", CompilerService = compiler }
            );
        }

        var observed = CompileChecker.CompileObserved(project, null, blockPath, owner: null);

        Assert.Equal(expected, observed.AllInvocationsAvailable);
        Assert.True(observed.TargetSelectionAvailable);
        Assert.True(observed.SessionAvailable);
        Assert.Equal(blockPath is null ? 2 : 1, observed.Report!.Plcs.Count);
    }

    [Theory]
    [InlineData(null, "none", false)]
    [InlineData(null, "unreadable-row", true)]
    [InlineData(null, "unreadable-messages", true)]
    [InlineData(null, "serialized-size", true)]
    [InlineData("PLC_DP/Blocks/Main", "none", false)]
    [InlineData("PLC_DP/Blocks/Main", "unreadable-row", true)]
    [InlineData("PLC_DP/Blocks/Main", "unreadable-messages", true)]
    [InlineData("PLC_DP/Blocks/Main", "serialized-size", true)]
    public void CompileObserved_ReportsOmittedDetails(
        string? blockPath,
        string omission,
        bool expected
    )
    {
        // Catches: an incomplete report presented as complete. The incomplete PLC comes first,
        // so a later complete PLC must not reset the evidence.
        var result = new CompilerResult { State = CompilerResultState.Error, ErrorCount = 1 };
        switch (omission)
        {
            case "none":
                result.Messages.Add(new CompilerResultMessage { Description = "complete" });
                break;
            case "unreadable-row":
                result.Messages.Add(new UnreadablePathMessage { Description = "retained" });
                break;
            case "unreadable-messages":
                result.MessagesFailure = new EngineeringException("messages unavailable");
                break;
            case "serialized-size":
                // Fits the raw text budget; only the escaped JSON exceeds the report limit.
                for (var i = 0; i < 12; i++)
                    result.Messages.Add(
                        new CompilerResultMessage { Description = new string('<', 1000) }
                    );
                break;
        }
        var project = new Siemens.Engineering.Project();
        AddPlc(project, result, "PLC_DP", "Station_1")
            .BlockGroup.Blocks.Items.Add(
                new FC { Name = "Main", CompilerService = new FixtureCompiler(result) }
            );
        AddPlc(project, new CompilerResult(), "PLC_2", "Station_2");

        var observed = CompileChecker.CompileObserved(project, null, blockPath, owner: null);

        Assert.Equal(expected, observed.DetailsOmitted);
        Assert.True(observed.AllInvocationsAvailable);
    }

    [Fact]
    public void CompileObserved_ReportsALostSessionSeparatelyFromTargetSelection()
    {
        var project = new Siemens.Engineering.Project();
        AddPlc(project, new CompilerResult(), "PLC_DP", "Station_1").CompilerService =
            new FixtureCompiler(new CompilerResult(), new NonRecoverableException("session lost"));

        var observed = CompileChecker.CompileObserved(project, null, null, owner: null);

        Assert.Null(observed.Report);
        Assert.False(observed.SessionAvailable);
        Assert.True(observed.TargetSelectionAvailable);
        Assert.False(observed.AllInvocationsAvailable);
    }

    [Theory]
    [InlineData("Error", "Success", "Error")]
    [InlineData("Error", "Warning", "Error")]
    [InlineData("Success", "Error", "Error")]
    [InlineData("Warning", "Success", "Warning")]
    [InlineData("Success", "Warning", "Warning")]
    [InlineData("Success", "Success", "Success")]
    public void Compile_PlcScopeReportsTheWorstStateOfAnyPlc(
        string firstState,
        string secondState,
        string expected
    )
    {
        // Catches: a later PLC overwriting an earlier PLC's worse state. Counts stay 0, so only
        // the state can carry the failure.
        var project = new Siemens.Engineering.Project();
        AddPlc(project, ResultWithState(firstState), "PLC_DP", "Station_1");
        AddPlc(project, ResultWithState(secondState), "PLC_2", "Station_2");

        var report = CompileChecker.Compile(project, null, null);

        Assert.Equal(new[] { firstState, secondState }, report.Plcs.Select(p => p.State));
        Assert.Equal(expected, report.OverallState);
    }

    private static CompilerResult ResultWithState(string state) =>
        new() { State = Enum.Parse<CompilerResultState>(state) };

    [Fact]
    public void Compile_BlockScopeReportsMissingPlcAsTargetNotFound()
    {
        var error = Assert.Throws<WorkerOperationException>(() =>
            CompileChecker.Compile(
                ProjectWithCompiler(new CompilerResult()),
                null,
                "Missing_PLC/Blocks/Main"
            )
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "Missing_PLC")]
    [InlineData(true, "Missing_PLC")]
    public void Compile_PlcScopeReportsMissingPlcAsTargetNotFound(bool hasPlc, string? plcName)
    {
        var project = hasPlc
            ? ProjectWithCompiler(new CompilerResult())
            : new Siemens.Engineering.Project();

        var error = Assert.Throws<WorkerOperationException>(() =>
            CompileChecker.Compile(project, plcName, null)
        );

        Assert.Equal(WorkerFailureCategories.TargetNotFound, error.FailureCategory);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("severity")]
    public void Compile_NestedReflectedExpectedFailureIsSanitized(string field)
    {
        var result = ResultWithNestedReflectedFailure(
            field,
            new InvalidOperationException("private-project-path-secret")
        );

        var report = CompileChecker.Compile(ProjectWithCompiler(result), null, null);

        var plc = Assert.Single(report.Plcs);
        AssertIdentity(plc);
        Assert.Equal("Error", plc.State);
        Assert.Equal(7, plc.ErrorCount);
        Assert.Equal(3, plc.WarningCount);
        Assert.Equal(
            new[] { "parent", "child", "grandchild" },
            plc.Messages.Select(m => m.Description)
        );
        Assert.Equal(field == "path" ? "" : "child-path", plc.Messages[1].Path);
        Assert.Equal(field == "severity" ? "Information" : "Error", plc.Messages[1].Severity);
        Assert.Single(plc.DiagnosticNotes);
        var json = JsonSerializer.Serialize(report, TiaJson.Presentation);
        Assert.DoesNotContain("private-project-path-secret", json);
        Assert.True(json.Length < 60000);
    }

    public static IEnumerable<object[]> NestedReflectedInfrastructureFailures()
    {
        foreach (var field in new[] { "path", "severity" })
        foreach (
            var kind in new[] { "session", "io", "cancel", "format", "derived-invalid-operation" }
        )
            yield return new object[] { field, kind };
    }

    [Theory]
    [MemberData(nameof(NestedReflectedInfrastructureFailures))]
    public void Compile_NestedReflectedInfrastructureFailurePropagates(string field, string kind)
    {
        Exception failure = kind switch
        {
            "session" => new NonRecoverableException("private-session-path"),
            "io" => new IOException("private-io-path"),
            "cancel" => new OperationCanceledException("private-cancel-path"),
            "format" => new FormatException("private-format-path"),
            "derived-invalid-operation" => new UnexpectedInvalidOperationException(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        var result = ResultWithNestedReflectedFailure(field, failure);

        var propagated = Assert.ThrowsAny<Exception>(() =>
            CompileChecker.Compile(ProjectWithCompiler(result), null, null)
        );

        // Match CompileObject's existing reflection boundary: preserve the real exception.
        Assert.Same(failure, propagated);
    }

    private static CompilerResult ResultWithNestedReflectedFailure(string field, Exception failure)
    {
        CompilerResultMessage child =
            field == "path" ? new FailingPathMessage(failure) : new FailingStateMessage(failure);
        child.Description = "child";
        child.Path = "child-path";
        child.State = CompilerResultState.Error;
        child.Messages.Add(new CompilerResultMessage { Description = "grandchild" });
        var parent = new CompilerResultMessage { Description = "parent" };
        parent.Messages.Add(child);
        var result = new CompilerResult
        {
            State = CompilerResultState.Error,
            ErrorCount = 7,
            WarningCount = 3,
        };
        result.Messages.Add(parent);
        return result;
    }

    private sealed class FailingPathMessage(Exception failure) : CompilerResultMessage
    {
        public new string Path => throw failure;
    }

    private sealed class FailingStateMessage(Exception failure) : CompilerResultMessage
    {
        public new CompilerResultState State => throw failure;
    }

    private sealed class UnexpectedInvalidOperationException : InvalidOperationException { }

    private static void AssertIdentity(TiaMcpServer.Contracts.Plc.PlcCompileInfo plc)
    {
        Assert.Equal("PLC_DP", plc.PlcName);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(plc, TiaJson.Presentation));
        Assert.True(json.RootElement.TryGetProperty("deviceName", out var deviceName));
        Assert.Equal("Station_1", deviceName.GetString());
    }

    private static Siemens.Engineering.Project ProjectWithCompiler(CompilerResult result)
    {
        var project = new Siemens.Engineering.Project();
        AddPlc(project, result, "PLC_DP", "Station_1");
        return project;
    }

    private static PlcSoftware AddPlc(
        Siemens.Engineering.Project project,
        CompilerResult result,
        string softwareName,
        string deviceName
    )
    {
        var (device, software) = NewPlcDevice(result, softwareName, deviceName);
        project.Devices.Items.Add(device);
        return software;
    }

    private static PlcSoftware AddGroupedPlc(
        Siemens.Engineering.Project project,
        CompilerResult result,
        string softwareName,
        string deviceName
    )
    {
        var (device, software) = NewPlcDevice(result, softwareName, deviceName);
        var group = new DeviceUserGroup { Name = "Line 1" };
        group.Devices.Items.Add(device);
        project.DeviceGroups.Items.Add(group);
        return software;
    }

    private static (Device Device, PlcSoftware Software) NewPlcDevice(
        CompilerResult result,
        string softwareName,
        string deviceName
    )
    {
        var software = new PlcSoftware
        {
            Name = softwareName,
            CompilerService = new FixtureCompiler(result),
        };
        var device = new Device { Name = deviceName };
        device.DeviceItems.Items.Add(
            new DeviceItem
            {
                Name = "CPU_1",
                Container = new SoftwareContainer { Software = software },
            }
        );
        return (device, software);
    }

    private sealed class FixtureCompiler(CompilerResult result, Exception? failure = null)
        : ICompilable
    {
        public CompilerResult Compile() => failure is null ? result : throw failure;
    }

    private sealed class CountingCompiler : ICompilable
    {
        public int Calls { get; private set; }

        public CompilerResult Compile()
        {
            Calls++;
            return new CompilerResult();
        }
    }

    private sealed class UnreadablePathMessage : CompilerResultMessage
    {
        public new string Path => throw new InvalidOperationException("private-project-path");
    }
}
